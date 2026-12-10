namespace AppDictionaries.Domain.Dictionaries;

/// <summary>Uprawnienia użytkownika/grupy do zarządzania słownikiem. Właściciel słownika ma zawsze <see cref="All"/>.</summary>
[Flags]
public enum DictionaryRights
{
    None = 0,
    ReadDraft = 1 << 0,
    EditEntries = 1 << 1,
    EditMetadata = 1 << 2,
    Publish = 1 << 3,
    ManageApiTokens = 1 << 4,
    ManagePermissions = 1 << 5,
    All = ReadDraft | EditEntries | EditMetadata | Publish | ManageApiTokens | ManagePermissions,
}

public enum PrincipalType
{
    User = 0,
    Group = 1,
}
