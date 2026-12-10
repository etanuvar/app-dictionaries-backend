# AppDictionaries V2 – moduł Słowników

Centralne słowniki dla aplikacji zespołu: REST dla usług, GraphQL + React (MFE) dla zarządzania.
Projekt i decyzje architektoniczne: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Struktura

```
AppDictionaries.slnx
src/backend/
  AppDictionaries.Domain          agregaty, zdarzenia domenowe, SemVer, właściciel, uprawnienia, tokeny API
  AppDictionaries.Application     CQRS (własny dispatcher + dekoratory, bez MediatR), porty, handlery komend
  AppDictionaries.Infrastructure  EF Core (MS SQL albo InMemory), audyt, read-modele, Hangfire (import/sync)
  AppDictionaries.Api             ASP.NET Core: REST /api/v1 (usługi, X-Api-Key), GraphQL /graphql (UI, OIDC)
src/frontend/dictionaries-ui      osobne repozytorium (React + Vite + Module Federation)
tests/
  AppDictionaries.UnitTests        xUnit v3
  AppDictionaries.IntegrationTests xUnit v3 + WebApplicationFactory + EF InMemory (bez Dockera)
```

## Wymagania

- .NET SDK 10. **Docker nie jest potrzebny.** MS SQL opcjonalnie – domyślnie wystarczy tryb InMemory.

## Backend

```powershell
dotnet restore
dotnet build
```

### Tryb bez bazy (szybki start, dev)

`appsettings.Development.json` ma `Database:Provider = InMemory` i `SeedDemoData = true` – przy `dotnet run` baza
jest tworzona w pamięci, a w logach pojawi się jednorazowo wartość demo tokenu API dla aplikacji przykładowej.
Panel Hangfire pod `/hangfire` (dostęp tylko z localhost).

```powershell
dotnet run --project src/backend/AppDictionaries.Api
```

### Tryb MS SQL

```powershell
dotnet tool install -g dotnet-ef
dotnet ef migrations add Initial -p src/backend/AppDictionaries.Infrastructure -s src/backend/AppDictionaries.Api -o Persistence/Migrations
# hasło do bazy – w user-secrets, nie w appsettings
dotnet user-secrets set "ConnectionStrings:Dictionaries" "Server=localhost,1433;Database=AppDictionaries;User Id=sa;Password=...;TrustServerCertificate=True" --project src/backend/AppDictionaries.Api
dotnet run --project src/backend/AppDictionaries.Api --launch-profile Production
```

`appsettings.json`: `Database:Provider = SqlServer`, `Database:MigrateOnStartup` (migracje przy starcie), `Cors:AllowedOrigins`.

### Klucze szyfrowania (Data Protection)

Konfiguracja źródeł importu (connection stringi, nagłówki HTTP) jest w bazie zaszyfrowana kluczami ASP.NET Core Data Protection.
`DataProtection:KeysPath` wskazuje katalog na te klucze; puste = domyślna lokalizacja frameworka.

**Na produkcji** (wiele instancji, kontener, IIS bez profilu użytkownika) ustaw wspólny, trwały katalog. Inaczej po restarcie
lub na innej instancji zaszyfrowanej konfiguracji importu może nie dać się odczytać. W tym katalogu klucze leżą
niezaszyfrowane – ogranicz dostęp do konta aplikacji i rób kopię zapasową.
Dalsze utwardzenie (niezaimplementowane): szyfrowanie samych kluczy certyfikatem przez `ProtectKeysWithCertificate`.

### Konfiguracja OIDC (OpenID Connect)

Backend potrzebuje tylko dwóch wartości:

```json
"Auth": { "Authority": "https://<serwer-openid-connect>", "ClientId": "dictionaries-api" }
```

- `Authority` – adres serwera OIDC (wystawca). `ClientId` pusty = nie walidujemy audience; podany = jest audience tokenu.
- `RequireHttpsMetadata` wynika z `Authority` (HTTPS = true).
- Grupy użytkownika czytane są z claimu `groups` (do nadpisania przez `Auth:GroupsClaim`).

### Testy

```powershell
dotnet test tests/AppDictionaries.UnitTests
dotnet test tests/AppDictionaries.IntegrationTests
# Opcjonalnie na prawdziwym MS SQL (np. LocalDB):
$env:DICTIONARIES_TEST_SQL = "Server=(localdb)\\MSSQLLocalDB;Database=AppDictionariesTests;Trusted_Connection=True"
dotnet test tests/AppDictionaries.IntegrationTests
```

Próg pokrycia 80% (coverlet, osobno Domain/Application i Infrastructure/Api).

## Frontend

Frontend (React, mikro-frontend) ma osobne repozytorium `app-dictionaries-frontend`. Lokalnie można je trzymać w `src/frontend/dictionaries-ui` –
ten katalog jest tu ignorowany przez gita. Uruchomienie i konfiguracja: README frontendu.

## Tokeny API aplikacji (service → service)

- Każdy słownik utworzony z `ParentModuleId` dostaje domyślnie token aplikacji z prawem odczytu opublikowanej wersji.
- Jawna wartość tokenu jest zwracana **tylko raz** (po utworzeniu lub regeneracji) – w UI wyświetla ją komponent `TokenSecret`.
- Każdy aktywny token czyta opublikowane słowniki **globalne**.
- Dla każdego słownika właściciel / użytkownik z `MANAGE_API_TOKENS` konfiguruje, co token może (odczyt opublikowanej, archiwalnych wersji, draftu).
- Usługi przekazują token w nagłówku `X-Api-Key: <prefix>.<secret>`; endpointy pod `/api/v1/dictionaries` (w tym `.../draft`, `.../versions/{version}`).
