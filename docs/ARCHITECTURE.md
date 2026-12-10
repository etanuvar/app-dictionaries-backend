# AppDictionaries V2 – projekt modułu Słowników

> Status: **po uwagach z 2026-12-10** – uproszczony OIDC (tylko Authority + ClientId), tokeny API na poziomie aplikacji, właściciel słownika, Hangfire zamiast własnego workera, przełącznik bazy SqlServer/InMemory, testy integracyjne bez Dockera.

## 1. Cel i zakres

Centralny moduł słowników dla aplikacji zespołu:

- **Konsumenci (service ↔ service)** pobierają opublikowane słowniki przez **REST (kontrolery)**.
- **Aplikacja zarządzająca (React)** korzysta z **GraphQL** (zarządzanie, dodawanie, edycja, publikacja, historia).
- Komponent listy/edycji słowników jest **mikro-frontendem (Module Federation)** osadzanym w innych aplikacjach React.
- Uwierzytelnianie UI → API: **OpenID Connect** (istniejący IdP), API waliduje JWT.
- Storage: **MS SQL + EF Core 10**.
- Backend: **CQRS bez MediatR i bez bibliotek komercyjnych** (własny, mały dispatcher + dekoratory).
- **Tabela audytowa** zdarzeń domenowych (audyt + historia zmian słownika w UI).

## 2. Architektura rozwiązania

```
┌──────────────────────┐   OIDC (PKCE)   ┌───────────────┐
│ dictionaries-ui      │ ──────────────► │  IdP (OIDC)   │
│ (React host + MFE)   │ ◄── access token└───────────────┘
└─────────┬────────────┘
          │ GraphQL (Bearer JWT)
┌─────────▼──────────────────────────────────────────────┐
│ AppDictionaries.Api  (.NET 10)                          │
│  /graphql  – HotChocolate (MIT)  → UI                   │
│  /api/v1/* – Controllers         → service-to-service   │
│  Hangfire (recurring + Trigger) → ImportJob               │
├─────────────────────────────────────────────────────────┤
│ Application: Commands / Queries / Handlers / Dispatcher │
│ Domain: agregaty, zdarzenia domenowe, reguły SemVer     │
│ Infrastructure: EF Core, audyt, klient uprawnień,       │
│                 providery importu                       │
└─────────┬───────────────────────────────┬───────────────┘
          │                               │ HTTP
      ┌───▼────┐                 ┌────────▼───────────────┐
      │ MS SQL │                 │ Permission microservice │
      └────────┘                 │ + źródła importu        │
                                 └────────────────────────┘
```

### Projekty (.NET)

| Projekt | Odpowiedzialność | Zależności |
|---|---|---|
| `AppDictionaries.Domain` | Agregaty, value objects, zdarzenia domenowe, reguły (SemVer, zakresy, uprawnienia) | brak |
| `AppDictionaries.Application` | CQRS: `ICommand/IQuery`, handlery, dispatcher, dekoratory (walidacja, transakcja, logowanie), porty (`IDictionaryRepository`, `IPermissionServiceClient`, `ICurrentUser`, `IImportProvider`) | Domain |
| `AppDictionaries.Infrastructure` | EF Core (SqlServer albo InMemory), konfiguracje, audyt w `SaveChangesAsync`, repozytoria, read-modele, klient HTTP uprawnień, providery importu, Hangfire (recurring jobs dla importu) | Application |
| `AppDictionaries.Api` | Host ASP.NET Core: JWT/OIDC (Authority + ClientId), token API (X-Api-Key), kontrolery REST, GraphQL, health checks, panel Hangfire (dev) | Infrastructure |
| `tests/*` | testy jednostkowe domeny i aplikacji (xUnit v3) | |

Frontend (osobne repozytorium, lokalnie `src/frontend/dictionaries-ui`) – Vite + React + TypeScript + `@module-federation/vite`.

## 3. Model domeny

### 3.1 Zakresy słownika (scope)

| Zakres | `ParentModuleId` | `ModuleId` |
|---|---|---|
| Globalny | `NULL` | `NULL` |
| Aplikacji | GUID aplikacji | `NULL` |
| Procesu | GUID aplikacji | GUID procesu |

`DictionaryScope` jest value objectem walidującym te kombinacje (`ModuleId` bez `ParentModuleId` jest niedozwolony). Zakres jest **niezmienny** po utworzeniu słownika.

Unikalność: `Code` jest unikalny w ramach zakresu – indeks unikalny `(Code, ParentModuleId, ModuleId)`. W SQL Server `NULL` w indeksie unikalnym traktowany jest jak wartość, więc działa to także dla słowników globalnych.

Opcjonalnie (do decyzji): **rozwiązywanie z fallbackiem** w REST – zapytanie o słownik procesu zwraca słownik procesu, a gdy go nie ma, aplikacji, a potem globalny.

### 3.2 Agregat `Dictionary`

```
Dictionary (Aggregate Root)
 ├─ Id (Guid), Code, Name, Description
 ├─ OwnerUserId                   ← twórca słownika; ma wszystkie prawa, przekazuje własność
 ├─ Scope (ParentModuleId?, ModuleId?)
 ├─ ParentDictionaryId?          ← relacja rodzic/dziecko
 ├─ SourceType: Manual | Imported
 ├─ IsArchived, CreatedAt/By, RowVersion
 ├─ Versions: DictionaryVersion[]
 ├─ Permissions: DictionaryPermission[]            ← Group/User + flagi
 └─ TokenGrants: DictionaryTokenGrant[]            ← dostęp konkretnych tokenów API

ApiToken (osobny agregat, per aplikacja)
 ├─ Id, ParentModuleId (unikalny), Name, Prefix, KeyHash (SHA-256)
 ├─ CreatedAt/By, RegeneratedAt?, RevokedAt?
 └─ IsActive  (hash sekretu w bazie – jawna wartość pokazywana tylko raz)
```

Konfiguracja importu (`ImportSource`) i logi przebiegów (`ImportRun`) są osobnymi encjami (nie powiększają agregatu ładowanego przy każdej edycji).

### 3.3 Relacje słowników

- Słownik może mieć **jednego rodzica** (`ParentDictionaryId`), rodzic może mieć wiele dzieci. Przykład: `Projekty` (rodzic) → `Zadania` (dziecko).
- Wpis dziecka wskazuje wpis rodzica przez **`ParentEntryKey`** (stabilny klucz, nie Id wiersza), więc nowe wersje rodzica nie zrywają powiązań.
- Walidacja przy publikacji dziecka: każdy `ParentEntryKey` musi istnieć w **opublikowanej** wersji rodzica. Przy publikacji rodzica, który usuwa wpisy używane przez dzieci, zwracamy ostrzeżenie/błąd (do decyzji: blokada vs. ostrzeżenie + wymuszony MAJOR).
- Cykl relacji (A→B→A) jest zabroniony.
- Zakres dziecka nie może być szerszy niż zakres rodzica (np. słownik globalny nie może być dzieckiem słownika procesu).

### 3.4 Wersjonowanie (SemVer, draft/publish)

- W danym momencie: **maksymalnie 1 wersja `Published`** i **maksymalnie 1 `Draft`** (wymuszone w domenie i indeksami filtrowanymi w SQL).
- `CreateDraft` kopiuje wpisy z wersji opublikowanej (te same `EntryKey`). Pierwsza wersja słownika to draft `0.1.0` → pierwsza publikacja `1.0.0`.
- Draft można wielokrotnie zapisywać (`UpsertEntry`, `RemoveEntry`, `ReorderEntries`), można go też odrzucić (`DiscardDraft`).
- `PublishDraft`: poprzednia wersja → `Superseded`, draft → `Published` z numerem wyliczonym z różnicy:

| Zmiana względem opublikowanej | Podbicie |
|---|---|
| Usunięcie wpisu, zmiana `Code`, dezaktywacja, zmiana `ParentEntryKey` | **MAJOR** |
| Dodanie wpisu, nowy atrybut | **MINOR** |
| Zmiana `Label/Description/SortOrder/atrybutów` | **PATCH** |

  Użytkownik może wybrać wyższy poziom, ale nie niższy niż wyliczony. Zmiana wyłącznie metadanych słownika (nazwa, opis) **nie** tworzy wersji – jest audytowana.
- Wersje `Superseded` są tylko do odczytu (REST: `GET .../versions/{semver}`), retencja do decyzji.
- Konsumenci dostają `ETag = "<id>:<semver>"` i mogą robić `If-None-Match` → `304`.

### 3.5 Uprawnienia

Dwa poziomy:

1. **Tworzenie słownika** – pytamy zewnętrzny mikroserwis uprawnień:
   `IPermissionServiceClient.CanCreateDictionaryAsync(userId, scope)`. Wynik krótko cache’owany (np. 60 s, `IMemoryCache`). Twórca dostaje rolę `Owner` na słowniku.
2. **Zarządzanie konkretnym słownikiem** – lokalna tabela `DictionaryPermission`:

| Kolumna | Opis |
|---|---|
| `PrincipalType` | `User` / `Group` |
| `PrincipalId` | `UserId` (string, `sub` z tokenu) lub GUID grupy |
| `Rights` | flagi (bitmask) |

Każdy słownik ma dokładnie jednego **właściciela** (`OwnerUserId` = `sub` twórcy). Właściciel ma komplet praw bez
wpisu w tabeli uprawnień, może przekazać własność komuś innemu (`TransferOwnership`) i jako jedyny może to zrobić.

Flagi `DictionaryRights` (bez `Owner` – ta rola jest poza listą flag):

| Flaga | Zakres |
|---|---|
| `ReadDraft` | podgląd draftu i historii |
| `EditEntries` | tworzenie/edycja/usuwanie wpisów w drafcie |
| `EditMetadata` | nazwa, opis, relacja do rodzica, archiwizacja |
| `Publish` | publikacja i odrzucenie draftu |
| `ManageApiTokens` | konfiguracja dostępu tokenów aplikacji w tym słowniku, regeneracja/unieważnianie tokenu aplikacji |
| `ManagePermissions` | nadawanie/odbieranie uprawnień |

Efektywne uprawnienia = (właściciel ⇒ wszystkie) ∪ suma flag użytkownika i jego grup. `ManagePermissions` nie może nadać flag, których sam nie ma.

Sprawdzanie realizują handlery komend w warstwie Application (`DictionaryAccess.LoadAuthorizedAsync(id, user, wymaganePrawo)`) – jawnie, w jednym miejscu na komendę. Query handlery filtrują dane wrażliwe (draft, uprawnienia, klucze, historia) wg efektywnych praw.

### 3.6 Tokeny API (service ↔ service)

- Token aplikacji: **jeden `ApiToken` na `ParentModuleId`**. Nazwa domyślna „Aplikacja {guid}”.
- Słownik utworzony w kontekście `ParentModuleId` dostaje domyślnie `DictionaryTokenGrant` z prawem `ReadPublished` – token aplikacji od razu widzi nową opublikowaną wersję.
- `DictionaryTokenGrant`: `(DictionaryId, ApiTokenId, Rights)`. Prawa tokenu (`ApiTokenRights`): `ReadPublished`, `ReadVersions` (archiwalne), `ReadDraft` – ustawiane per słownik.
- **Każdy aktywny token czyta opublikowane wersje słowników globalnych** (poziom domeny – nie trzeba nadawać).
- Słownik ma listę aktywnych grantów tokenów w UI (`AccessPanel`). Zarządzać mogą: właściciel, osoby z `MANAGE_API_TOKENS`.
- Nagłówek `X-Api-Key: <prefix>.<secret>`; w bazie tylko hash SHA-256. Jawna wartość widoczna **tylko raz** po `createDictionary` lub `regenerateApiToken`.
- Polityka `ServiceRead` = token API. Scope OIDC dla service-to-service został wycofany.

## 4. Zdarzenia domenowe i audyt

Agregaty zbierają zdarzenia (`IDomainEvent`). `DictionariesDbContext.SaveChangesAsync` (override) zamienia je na wiersze `AuditEvent` **w tej samej transakcji** co zmiana stanu.

Tabela `audit.AuditEvent`:

| Kolumna | Typ |
|---|---|
| `Id` | `bigint identity` (PK, kolejność) |
| `EventId` | `uniqueidentifier` |
| `AggregateType` | `nvarchar(100)` (`Dictionary`, `ImportSource`) |
| `AggregateId` | `uniqueidentifier` (indeks) |
| `EventType` | `nvarchar(200)` (np. `DictionaryEntryUpdated`) |
| `EventSchemaVersion` | `int` |
| `DictionaryVersion` | `nvarchar(32) null` |
| `Payload` | `nvarchar(max)` JSON (dla edycji: wartości przed/po) |
| `OccurredAt` | `datetimeoffset` |
| `UserId`, `UserName` | `nvarchar` (dla joba: `system:sync`) |
| `CorrelationId` | `nvarchar(64)` |

Tabela jest **append-only** (brak update/delete w aplikacji; rekomendacja: osobny użytkownik DB bez `UPDATE/DELETE` na schemacie `audit`).

Katalog zdarzeń (początkowy): `DictionaryCreated`, `DictionaryMetadataUpdated`, `DictionaryArchived`, `DictionaryParentChanged`, `DraftCreated`, `DraftDiscarded`, `DictionaryEntryAdded`, `DictionaryEntryUpdated`, `DictionaryEntryRemoved`, `DictionaryVersionPublished`, `PermissionGranted`, `PermissionRevoked`, `ApiKeyCreated`, `ApiKeyRevoked`, `ImportSourceConfigured`, `ImportCompleted`, `ImportFailed`.

Historia w UI: query GraphQL `dictionaryHistory(dictionaryId, first, after)` – stronicowanie po `Id`.
Opcjonalnie w przyszłości: ta sama tabela jako outbox do publikacji zdarzeń (np. „słownik X opublikowany w wersji 2.0.0”) na szynę, żeby konsumenci mogli unieważniać cache.

## 5. CQRS bez MediatR

```csharp
public interface ICommand<TResult>;
public interface ICommandHandler<TCommand, TResult> where TCommand : ICommand<TResult>
{ Task<Result<TResult>> HandleAsync(TCommand command, CancellationToken ct); }

public interface IQuery<TResult>;
public interface IQueryHandler<TQuery, TResult> where TQuery : IQuery<TResult>
{ Task<TResult> HandleAsync(TQuery query, CancellationToken ct); }
```

- `IDispatcher` rozwiązuje handler z DI (`ICommandHandler<TCommand,TResult>`) – zero refleksji w runtime poza rejestracją.
- Rejestracja: skanowanie assembly Application przy starcie (własna metoda rozszerzająca), dekoratory nakładane własnym helperem `Decorate<TService, TDecorator>()` (bez Scrutora).
- Dekoratory komend (kolejność od zewnątrz): `Logging` → `Validation` → `UnitOfWork` (zapis + zamiana `DomainException`/konfliktów współbieżności na `Result`).
- Walidacja: proste `IValidator<T>` w kodzie (bez FluentValidation, aby nie mnożyć zależności; FluentValidation ma licencję Apache 2.0, więc można ją dodać, jeśli zespół woli).
- Strona odczytu: query handlery czytają bezpośrednio z `DbContext` (`AsNoTracking`, projekcje do DTO). Strona zapisu: repozytorium agregatu + `IUnitOfWork`.
- Wynik komend: `Result<T>` z typem błędu (`NotFound`, `Forbidden`, `Validation`, `Conflict`) mapowanym na HTTP/GraphQL errors.

## 6. Import i synchronizacja (Hangfire)

- `ImportSource`: `Id, DictionaryId, ProviderType, ConfigurationJson, MappingJson, CronExpression, PublishMode (AutoPublish | LeaveDraft), IsEnabled, LastRunAt, LastStatus`. **Kolumny `ConfigurationJson` i `MappingJson` są szyfrowane** (ASP.NET Core Data Protection, cel `AppDictionaries.ImportSource.Configuration.v1`, prefiks wartości `enc:v1:`) – connection stringi i klucze API nie są widoczne w logach ani w kopii bazy.
- Providery: `http-json` (HTTP + JSON) i `sql-server` (MS SQL przez `Microsoft.Data.SqlClient`). Konfiguracja SQL: `{ connectionString, query, commandTimeoutSeconds }`; mapowanie kolumn: `{ code, label, description?, parentCode?, sortOrder?, isActive?, attributes? }`.
- **Kreator (`/import`)** – nowa zakładka w UI. Krok po kroku: 1) wybór providera, 2) zakres (global / aplikacja / aplikacja + proces; listę aplikacji i procesów – `module`/`subModule` – pobiera z mikroserwisu uprawnień, a gdy ten jest wyłączony, pozwala wpisać GUID ręcznie), 3) konfiguracja i mapowanie, 4) **test fetch** (`previewImportSource` – pobiera 10 rekordów bez zapisu), 5) zapis słownika + źródła. Włączenie synchronizacji w kreatorze jest opcjonalne (`isEnabled = false` domyślnie) – można ją włączyć później. Zapisanie wymaga uprawnień administratora modułu w mikroserwisie uprawnień (patrz 5.2).
- Harmonogramem zarządza **Hangfire** (`Hangfire.Core`, `Hangfire.AspNetCore`, `Hangfire.SqlServer` / `Hangfire.InMemory` – wszystkie open-source, LGPL-3.0).
  - Storage: ten sam SQL co dane (schemat `hangfire`), a w trybie InMemory – pamięć procesu.
  - `HangfireImportScheduler` rejestruje recurring job `dictionary-import-{id:N}` z wyrażeniem CRON (5 lub 6 pól), wyłączenie źródła usuwa job.
  - `ImportJob.RunAsync(importSourceId)` ma `[DisableConcurrentExecution(600)]` i `[AutomaticRetry(Attempts = 0)]` – import tego samego źródła nie rusza równolegle (także na wielu instancjach), a błąd zapisywany jest jako `ImportRun` w audycie (`ImportFailed`).
  - Panel `/hangfire` domyślnie wyłączony; w Development włączony, dostęp z localhost.
- Ręczne uruchomienie: mutacja `runImportNow(importSourceId)` → `recurringJobs.Trigger(...)` (wykonuje job natychmiast).
- Konfiguracja `Hangfire`: `ServerEnabled` (można wyłączyć na instancji API), `WorkerCount`, `DashboardEnabled`.

## 7. API

### 7.1 REST (service ↔ service) – `/api/v1`

Autoryzacja: nagłówek `X-Api-Key: <prefix>.<secret>` (polityka `ServiceRead`). Odpowiedź zawiera tylko to, na co token ma prawo.

| Metoda | Ścieżka | Wymagane prawo tokenu |
|---|---|---|
| GET | `/dictionaries?parentModuleId=&moduleId=` | lista słowników, do których token ma `ReadPublished` (plus zawsze: globalne) |
| GET | `/dictionaries/{code}?parentModuleId=&moduleId=&includeInactive=false` | `ReadPublished` (ETag) |
| GET | `/dictionaries/{code}/draft?…` | `ReadDraft` (bez ETag – draft się zmienia) |
| GET | `/dictionaries/{code}/versions/{version}?…` | `ReadVersions` |
| GET | `/dictionaries/{code}/entries/{entryCode}/children/{childCode}?…` | `ReadPublished` na słowniku-rodzicu i dziecku |

OpenAPI przez `Microsoft.AspNetCore.OpenApi`.

### 7.2 GraphQL (UI) – `/graphql`

HotChocolate (licencja MIT). Wszystkie operacje wymagają JWT użytkownika.

- **Query**: `dictionaries(search, parentModuleId, moduleId)`, `dictionary(id)` (z `published`, `draft`, `versions`, `permissions`, `myRights`, `children`), `dictionaryHistory(dictionaryId, first, after)`, `importRuns(importSourceId)`.
- **Mutation**: `createDictionary` (zwraca `CreateDictionaryResult { id, generatedApiToken? }` – token aplikacji pokazywany raz), `updateDictionaryMetadata`, `archiveDictionary`, `setParentDictionary`, `createDraft`, `upsertEntry`, `removeEntry`, `discardDraft`, `publishDraft(bump?)`, `grantPermission`, `revokePermission`, `transferOwnership`, `grantTokenAccess`, `revokeTokenAccess`, `regenerateApiToken(parentModuleId)` (sekret tylko raz), `revokeApiToken(parentModuleId)`, `configureImportSource` (cronExpression), `runImportNow`.
- **Query (kreator importu)**: `importModules` – lista aplikacji i procesów z mikroserwisu uprawnień; `previewImportSource(input)` – pobiera testowo pierwsze N rekordów ze źródła i zwraca je po mapowaniu (wymaga uprawnień administratora modułu).
- Mutacje to cienka warstwa → `IDispatcher.SendAsync(command)`.

## 8. Frontend i mikro-frontend

- `dictionaries-ui` (Vite + React + TS) działa **samodzielnie** (host z logowaniem OIDC) i **eksponuje** przez Module Federation:
  - `./DictionaryManager` – lista słowników + edycja draftu,
  - `./DictionaryList` – sama lista (do osadzenia z filtrem zakresu).
- Kontrakt osadzania (props):
  ```ts
  interface DictionaryManagerProps {
    apiBaseUrl: string;
    getAccessToken: () => Promise<string | null | undefined>;  // token dostarcza aplikacja-host
    parentModuleId?: string;                                    // zawężenie do aplikacji
    moduleId?: string;                                          // zawężenie do procesu
    readOnly?: boolean;
    theme?: Record<string, string>;                             // nadpisanie tokenów CSS
    title?: string;
  }
  ```
  MFE **nie loguje się sam** – host przekazuje funkcję zwracającą token (ten sam IdP, audience API słowników). W trybie standalone token dostarcza `react-oidc-context`.
- `react` i `react-dom` współdzielone jako `singleton`.
- Klient GraphQL: lekki `fetch` (bez Apollo, by MFE był mały); w razie potrzeby można dodać `urql`.

### 8.1 Stylistyka i modyfikacja stylów

- Wszystkie kolory, fonty, odstępy i zaokrąglenia są **tokenami CSS** w jednym pliku: `src/theme/tokens.css` (prefiks `--dict-`, zakres `.dict-root`, więc nie kolidują ze stylami hosta).
- Komponenty (`src/theme/components.css`) używają wyłącznie tokenów – zmiana wyglądu = zmiana wartości tokenów.
- Paleta: granat jako kolor wiodący (`--dict-color-primary`), jasnoszare tła, białe karty, oszczędny złoty akcent.
- Host MFE może nadpisać tokeny propem `theme` (np. `theme={{ 'color-primary': '#0a2d5c' }}`) albo własnym CSS na elemencie nadrzędnym.

## 9. Bezpieczeństwo (OIDC)

- UI: Authorization Code + PKCE (`oidc-client-ts`), token w pamięci, silent renew.
  Konfiguracja: `VITE_API_BASE_URL`, `VITE_OIDC_AUTHORITY`, `VITE_OIDC_CLIENT_ID` (scope w kodzie: `openid profile`).
- API: `AddJwtBearer` tylko z `Auth:Authority` i opcjonalnego `Auth:ClientId` (walidowany jako audience; pusty = audience nie jest wymagane).
  `RequireHttpsMetadata` wynika z `Authority`. `sub` → `UserId`, claim grup (`Auth:GroupsClaim`, domyślnie `groups`) → grupy.
- Polityki: `UiUser` (JWT użytkownika), `ServiceRead` (token API w nagłówku `X-Api-Key`).
- CORS: `Cors:AllowedOrigins`.
- Rate limiting (`Microsoft.AspNetCore.RateLimiting`) dla REST.
- Przełącznik bazy: `Database:Provider = SqlServer | InMemory` (`SeedDemoData = true` w dev wypełnia 3 przykładowe słowniki i token API aplikacji demo – jego wartość trafia **tylko do logu**, raz).
- Przełącznik mikroserwisu uprawnień: `PermissionService:Enabled` (`false` = tryb testowy bez mikroserwisu, zwraca odpowiedź wg `AllowedWhenDisabled`), `BaseUrl`, `CanCreatePath`, `IsAdministratorPath`, `ModulesPath`, `CacheSeconds`. W Dev `Enabled=false`, `AllowedWhenDisabled=true`; na produkcji fail-closed.
- Klucze Data Protection (szyfrowanie konfiguracji importu): `DataProtection:KeysPath`, puste = domyślna lokalizacja frameworka. Na produkcji (wiele instancji / IIS bez profilu) wymagany wspólny, trwały katalog z ograniczonym dostępem – inaczej po restarcie zaszyfrowanej konfiguracji importu może nie dać się odczytać.

## 10. Schemat bazy (skrót)

Schemat `dict`: `Dictionary`, `DictionaryVersion`, `DictionaryEntry`, `DictionaryPermission`, `DictionaryTokenGrant`, `ApiToken`, `ImportSource`, `ImportRun`.
Schemat `audit`: `AuditEvent`. Schemat `hangfire`: tabele zadań Hangfire (tworzone automatycznie w SqlServer; w InMemory – w pamięci).

Kluczowe indeksy:
- `UX_Dictionary_Code_Scope (Code, ParentModuleId, ModuleId)`, `IX_Dictionary_Owner (OwnerUserId)`
- `UX_DictionaryVersion_Published (DictionaryId) WHERE Status = 1`
- `UX_DictionaryVersion_Draft (DictionaryId) WHERE Status = 0`
- `UX_DictionaryEntry_Version_Code (DictionaryVersionId, Code)`, `IX_DictionaryEntry_Version_ParentEntryKey`
- `UX_DictionaryPermission (DictionaryId, PrincipalType, PrincipalId)`
- `UX_DictionaryTokenGrant (DictionaryId, ApiTokenId)`
- `UX_ApiToken_Prefix (Prefix)`, `UX_ApiToken_ParentModule (ParentModuleId)`
- `IX_AuditEvent_Aggregate (AggregateId, Id)`

Optymistyczna współbieżność: `RowVersion` na `Dictionary` (każda zmiana draftu podbija wersję agregatu).

## 11. Testy i jakość

| Warstwa | Typ | Narzędzia | Zakres |
|---|---|---|---|
| Backend | jednostkowe | xUnit v3, coverlet | `AppDictionaries.UnitTests` – domena (SemVer, zakresy, relacje, uprawnienia, klucze, import) i Application (dispatcher, dekoratory, handlery na fałszywych portach) |
| Backend | integracyjne | xUnit v3, `WebApplicationFactory`, EF InMemory (domyślnie) albo prawdziwy SQL Server przez `DICTIONARIES_TEST_SQL` | `AppDictionaries.IntegrationTests` – GraphQL, REST (ETag, tokeny API, grants), audyt, `ImportJob` Hangfire (serwer wyłączony, job wołany bezpośrednio) |
| Frontend | jednostkowe | Vitest, Testing Library | klient GraphQL, API, motyw, formularze |
| Frontend | integracyjne | Vitest + MSW (fałszywy backend GraphQL) | pełny `DictionaryManager` i moduły MFE przez prawdziwy `fetch` |

Próg pokrycia **80%** jest wymuszany: w .NET przez `coverlet.msbuild` (`Threshold=80`, test kończy się błędem poniżej progu), we froncie przez `coverage.thresholds` w `vite.config.ts` (linie, gałęzie, funkcje, instrukcje).

## 12. Plan iteracji

1. **Fundament**: solucja, domena, CQRS, EF + migracja, audyt, REST odczytu, testy domeny.
2. **Zarządzanie**: GraphQL (CRUD, draft/publish), uprawnienia + integracja z mikroserwisem, UI standalone z OIDC.
3. **MFE**: eksport komponentów, kontrakt props, przykład osadzenia w hoście.
4. **Relacje**: rodzic/dziecko, walidacje przy publikacji, endpoint children.
5. **Import/sync**: `ImportSource`, provider HTTP, worker, UI konfiguracji i logów.
6. **Klucze API**, rate limiting, cache/ETag, telemetry (OpenTelemetry).

## 13. Otwarte pytania

1. Kontrakt mikroserwisu uprawnień (endpoint, payload) – w szkielecie jest założony `GET {base}/api/permissions/can-create-dictionary?parentModuleId=&moduleId=` z tokenem użytkownika (on-behalf-of / przekazanie tokenu).
2. Skąd brać grupy użytkownika: claim `groups` w tokenie czy zapytanie do mikroserwisu?
3. Fallback zakresu (proces → aplikacja → globalny) w REST – potrzebny?
4. Usunięcie wpisu rodzica używanego przez dziecko: blokada czy ostrzeżenie?
5. Wielojęzyczność etykiet (osobna tabela tłumaczeń czy JSON w atrybutach)?
6. Retencja wersji `Superseded` i audytu.
