using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.Dictionaries;

namespace AppDictionaries.Application.Dictionaries;

// Strona odczytu. Handlery są w Infrastructure (projekcje EF, AsNoTracking).

// ---------- UI (GraphQL) ----------

public sealed record DictionarySummaryDto(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    Guid? ParentModuleId,
    Guid? ModuleId,
    DictionaryScopeKind ScopeKind,
    Guid? ParentDictionaryId,
    DictionarySourceType SourceType,
    bool IsArchived,
    string? PublishedVersion,
    bool HasDraft,
    string OwnerUserId,
    DateTimeOffset UpdatedAt);

public sealed record DictionaryEntryDto(
    Guid EntryKey,
    string Code,
    string Label,
    string? Description,
    int SortOrder,
    bool IsActive,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    Guid? ParentEntryKey,
    string? AttributesJson);

public sealed record DictionaryVersionDto(
    Guid Id,
    string? Version,
    string? BasedOnVersion,
    VersionStatus Status,
    string? ChangeNote,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    DateTimeOffset? PublishedAt,
    string? PublishedBy,
    IReadOnlyList<DictionaryEntryDto> Entries);

public sealed record PermissionDto(PrincipalType PrincipalType, string PrincipalId, IReadOnlyList<DictionaryRightName> Rights, DateTimeOffset GrantedAt, string GrantedBy);

public sealed record TokenGrantDto(Guid ApiTokenId, Guid ParentModuleId, string TokenName, string Prefix, bool IsActive, IReadOnlyList<ApiTokenRightName> Rights);

public sealed record ApiTokenDto(Guid Id, Guid ParentModuleId, string Name, string Prefix, DateTimeOffset CreatedAt, string CreatedBy, DateTimeOffset? RegeneratedAt, DateTimeOffset? RevokedAt);

public sealed record VersionInfoDto(Guid Id, string? Version, VersionStatus Status, DateTimeOffset? PublishedAt, string? PublishedBy, string? ChangeNote);

public sealed record DictionaryDetailsDto(
    DictionarySummaryDto Summary,
    bool IsOwner,
    IReadOnlyList<DictionaryRightName> MyRights,
    DictionaryVersionDto? Published,
    DictionaryVersionDto? Draft,
    IReadOnlyList<VersionInfoDto> Versions,
    IReadOnlyList<PermissionDto> Permissions,
    IReadOnlyList<TokenGrantDto> TokenGrants,
    IReadOnlyList<DictionarySummaryDto> Children,
    VersionBump? RequiredBump);

public sealed record GetDictionariesQuery(string? Search, Guid? ParentModuleId, Guid? ModuleId, bool IncludeArchived = false)
    : IQuery<IReadOnlyList<DictionarySummaryDto>>;

/// <summary>Szczegóły słownika. Draft, uprawnienia i dostęp tokenów są widoczne tylko dla osób z odpowiednimi prawami.</summary>
public sealed record GetDictionaryDetailsQuery(Guid DictionaryId) : IQuery<DictionaryDetailsDto?>;

public sealed record AuditEventDto(long Id, string EventType, string? DictionaryVersion, string Payload, DateTimeOffset OccurredAt, string UserId, string? UserName);

public sealed record HistoryPage(IReadOnlyList<AuditEventDto> Items, long? NextCursor);

public sealed record GetDictionaryHistoryQuery(Guid DictionaryId, int First = 50, long? After = null) : IQuery<HistoryPage?>;

/// <summary>Tokeny API aplikacji (metadane, bez sekretów).</summary>
public sealed record GetApiTokensQuery(Guid? ParentModuleId) : IQuery<IReadOnlyList<ApiTokenDto>>;

// ---------- Service-to-service (REST, uwierzytelnianie tokenem API) ----------
// Każde zapytanie niesie ApiTokenId – handler zwraca tylko to, do czego token ma prawo
// (słowniki globalne: zawsze odczyt; pozostałe: wg DictionaryTokenGrant).

public sealed record PublishedEntryDto(
    string Code,
    string Label,
    string? Description,
    int SortOrder,
    bool IsActive,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    string? ParentCode,
    string? AttributesJson);

public sealed record PublishedDictionaryDto(
    Guid Id,
    string Code,
    string Name,
    Guid? ParentModuleId,
    Guid? ModuleId,
    string Version,
    DateTimeOffset? PublishedAt,
    string? ParentDictionaryCode,
    IReadOnlyList<PublishedEntryDto> Entries);

public sealed record PublishedDictionaryInfoDto(Guid Id, string Code, string Name, Guid? ParentModuleId, Guid? ModuleId, string Version, DateTimeOffset PublishedAt);

public sealed record GetPublishedDictionariesQuery(Guid ApiTokenId, Guid? ParentModuleId, Guid? ModuleId) : IQuery<IReadOnlyList<PublishedDictionaryInfoDto>>;

/// <summary>
/// Wersja słownika po kodzie w zakresie: opublikowana (<c>Version = null</c>), archiwalna (np. <c>"1.2.0"</c>,
/// wymaga ReadVersions) lub robocza (<c>Version = "draft"</c>, wymaga ReadDraft).
/// </summary>
public sealed record GetPublishedDictionaryQuery(Guid ApiTokenId, string Code, Guid? ParentModuleId, Guid? ModuleId, string? Version = null, bool IncludeInactive = false)
    : IQuery<PublishedDictionaryDto?>
{
    public const string Draft = "draft";
}

/// <summary>Wpisy słownika-dziecka powiązane z danym wpisem słownika-rodzica.</summary>
public sealed record GetChildEntriesQuery(Guid ApiTokenId, string ParentCode, string EntryCode, string ChildCode, Guid? ParentModuleId, Guid? ModuleId)
    : IQuery<IReadOnlyList<PublishedEntryDto>?>;

// ---------- Tokeny API ----------

public sealed record ApiTokenIdentity(Guid ApiTokenId, Guid ParentModuleId, string Name);

public sealed record ValidateApiTokenQuery(string Token) : IQuery<ApiTokenIdentity?>;
