using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Dictionaries;

namespace AppDictionaries.Application.Dictionaries;

/// <summary>Pojedyncze uprawnienie użytkownika/grupy – używane w kontraktach API (zamiast flag bitowych).</summary>
public enum DictionaryRightName
{
    ReadDraft,
    EditEntries,
    EditMetadata,
    Publish,
    ManageApiTokens,
    ManagePermissions,
}

/// <summary>Pojedyncze uprawnienie tokenu API do słownika.</summary>
public enum ApiTokenRightName
{
    ReadPublished,
    ReadVersions,
    ReadDraft,
}

public static class DictionaryRightsMapper
{
    private static readonly (DictionaryRightName Name, DictionaryRights Flag)[] Map =
    [
        (DictionaryRightName.ReadDraft, DictionaryRights.ReadDraft),
        (DictionaryRightName.EditEntries, DictionaryRights.EditEntries),
        (DictionaryRightName.EditMetadata, DictionaryRights.EditMetadata),
        (DictionaryRightName.Publish, DictionaryRights.Publish),
        (DictionaryRightName.ManageApiTokens, DictionaryRights.ManageApiTokens),
        (DictionaryRightName.ManagePermissions, DictionaryRights.ManagePermissions),
    ];

    private static readonly (ApiTokenRightName Name, ApiTokenRights Flag)[] TokenMap =
    [
        (ApiTokenRightName.ReadPublished, ApiTokenRights.ReadPublished),
        (ApiTokenRightName.ReadVersions, ApiTokenRights.ReadVersions),
        (ApiTokenRightName.ReadDraft, ApiTokenRights.ReadDraft),
    ];

    public static DictionaryRights ToFlags(IEnumerable<DictionaryRightName> names) =>
        names.Aggregate(DictionaryRights.None, (acc, n) => acc | Map.First(m => m.Name == n).Flag);

    public static IReadOnlyList<DictionaryRightName> ToNames(DictionaryRights rights) =>
        Map.Where(m => (rights & m.Flag) == m.Flag).Select(m => m.Name).ToList();

    public static ApiTokenRights ToFlags(IEnumerable<ApiTokenRightName> names) =>
        names.Aggregate(ApiTokenRights.None, (acc, n) => acc | TokenMap.First(m => m.Name == n).Flag);

    public static IReadOnlyList<ApiTokenRightName> ToNames(ApiTokenRights rights) =>
        TokenMap.Where(m => (rights & m.Flag) == m.Flag).Select(m => m.Name).ToList();
}
