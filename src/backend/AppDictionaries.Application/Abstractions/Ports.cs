using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Domain.Imports;

namespace AppDictionaries.Application.Abstractions;

public interface ICurrentUser
{
    /// <summary>Identyfikator użytkownika (claim <c>sub</c>) lub <c>system:*</c> dla procesów w tle.</summary>
    string UserId { get; }

    string? UserName { get; }

    IReadOnlyCollection<Guid> GroupIds { get; }

    /// <summary>Token dostępowy użytkownika – przekazywany do mikroserwisu uprawnień.</summary>
    string? AccessToken { get; }
}

public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Zgłaszany przez infrastrukturę przy konflikcie optymistycznej współbieżności.</summary>
public sealed class ConcurrencyConflictException(string message, Exception? inner = null) : Exception(message, inner);

public interface IDictionaryRepository
{
    /// <summary>Ładuje agregat z wersją opublikowaną, draftem, uprawnieniami i kluczami (bez wersji archiwalnych).</summary>
    Task<Dictionary?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, DictionaryScope scope, CancellationToken cancellationToken);

    /// <summary>Identyfikator rodzica danego słownika (do wykrywania cykli).</summary>
    Task<Guid?> GetParentIdAsync(Guid dictionaryId, CancellationToken cancellationToken);

    /// <summary>Kod → EntryKey wpisów opublikowanej wersji słownika (np. słownika-rodzica).</summary>
    Task<IReadOnlyDictionary<string, Guid>?> GetPublishedEntryKeysAsync(Guid dictionaryId, CancellationToken cancellationToken);

    /// <summary>Słowniki aplikacji (z uprawnieniami) – do sprawdzania praw do zarządzania tokenem aplikacji.</summary>
    Task<IReadOnlyList<Dictionary>> GetByParentModuleAsync(Guid parentModuleId, CancellationToken cancellationToken);

    void Add(Dictionary dictionary);
}

public interface IApiTokenRepository
{
    Task<ApiToken?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<ApiToken?> GetByParentModuleAsync(Guid parentModuleId, CancellationToken cancellationToken);

    void Add(ApiToken token);
}

/// <summary>Harmonogram importów (implementacja: Hangfire recurring jobs).</summary>
public interface IImportScheduler
{
    /// <summary>Rejestruje/aktualizuje cykliczne zadanie. Rzuca <see cref="ArgumentException"/> dla niepoprawnego CRON.</summary>
    void Schedule(Guid importSourceId, string cronExpression);

    void Unschedule(Guid importSourceId);

    void TriggerNow(Guid importSourceId);
}

public interface IImportSourceRepository
{
    Task<ImportSource?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<ImportSource?> GetByDictionaryAsync(Guid dictionaryId, CancellationToken cancellationToken);

    void Add(ImportSource source);

    void AddRun(ImportRun run);
}

/// <summary>Aplikacja (module) hosta uprawnień i jej procesy (subModule).</summary>
public sealed record PermissionModule(Guid Id, string Name, IReadOnlyList<PermissionSubModule> SubModules);

public sealed record PermissionSubModule(Guid Id, string Name);

/// <summary>
/// Klient zewnętrznego mikroserwisu uprawnień. Można wyłączyć w konfiguracji
/// (<c>PermissionService:Enabled = false</c>) – wtedy zwraca stałe odpowiedzi do testów.
/// </summary>
public interface IPermissionServiceClient
{
    Task<bool> CanCreateDictionaryAsync(DictionaryScope scope, CancellationToken cancellationToken);

    /// <summary>Czy bieżący użytkownik jest administratorem (grupa admin aplikacji) w tym module.</summary>
    Task<bool> IsAdministratorAsync(Guid? moduleId, CancellationToken cancellationToken);

    /// <summary>Lista aplikacji (module) i ich procesów (subModule) widocznych dla bieżącego użytkownika.</summary>
    Task<IReadOnlyList<PermissionModule>> GetModulesAsync(CancellationToken cancellationToken);
}

/// <summary>Rekord zwrócony przez źródło importu (po zastosowaniu mapowania).</summary>
public sealed record ImportedEntry(
    string Code,
    string Label,
    string? Description = null,
    int SortOrder = 0,
    bool IsActive = true,
    string? ParentCode = null,
    string? AttributesJson = null);

/// <summary>Provider źródła danych dla importu. Kolejne źródła = kolejne implementacje.</summary>
public interface IDictionaryImportProvider
{
    string ProviderType { get; }

    Task<IReadOnlyList<ImportedEntry>> FetchAsync(ImportSource source, CancellationToken cancellationToken);
}
