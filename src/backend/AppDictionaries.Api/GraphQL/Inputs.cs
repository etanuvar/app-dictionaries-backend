using AppDictionaries.Application.Dictionaries;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Domain.Imports;

namespace AppDictionaries.Api.GraphQL;

public sealed record CreateDictionaryInput(
    string Code,
    string Name,
    string? Description,
    Guid? ParentModuleId,
    Guid? ModuleId,
    Guid? ParentDictionaryId,
    DictionarySourceType SourceType = DictionarySourceType.Manual);

public sealed record UpdateDictionaryMetadataInput(Guid DictionaryId, string Name, string? Description);

public sealed record UpsertEntryInput(
    Guid DictionaryId,
    Guid? EntryKey,
    string Code,
    string Label,
    string? Description,
    int SortOrder,
    bool IsActive,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    Guid? ParentEntryKey,
    string? AttributesJson)
{
    public EntryData ToEntryData() => new(Code, Label, Description, SortOrder, IsActive, ValidFrom, ValidTo, ParentEntryKey, AttributesJson);
}

public sealed record PublishDraftInput(Guid DictionaryId, VersionBump? Bump, string? ChangeNote);

public sealed record GrantPermissionInput(Guid DictionaryId, PrincipalType PrincipalType, string PrincipalId, IReadOnlyList<DictionaryRightName> Rights);

public sealed record RevokePermissionInput(Guid DictionaryId, PrincipalType PrincipalType, string PrincipalId);

public sealed record TransferOwnershipInput(Guid DictionaryId, string NewOwnerUserId);

/// <summary>Nadaje tokenowi aplikacji (ParentModuleId) prawa do słownika.</summary>
public sealed record GrantTokenAccessInput(Guid DictionaryId, Guid ParentModuleId, IReadOnlyList<ApiTokenRightName> Rights);

public sealed record RevokeTokenAccessInput(Guid DictionaryId, Guid ApiTokenId);

public sealed record ConfigureImportSourceInput(
    Guid DictionaryId,
    string ProviderType,
    string ConfigurationJson,
    string MappingJson,
    string CronExpression,
    ImportPublishMode PublishMode,
    bool IsEnabled);

/// <summary>
/// Testowe pobranie danych ze źródła w kreatorze – nic nie zapisuje w bazie. <c>parentModuleId</c> służy
/// do sprawdzenia uprawnień administratora modułu w mikroserwisie uprawnień.
/// </summary>
public sealed record PreviewImportSourceInput(
    string ProviderType,
    string ConfigurationJson,
    string MappingJson,
    Guid? ParentModuleId,
    int MaxRows = 10);
