using AppDictionaries.Domain.Dictionaries;

namespace AppDictionaries.UnitTests;

internal static class TestData
{
    public const string Owner = "user-owner";
    public static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    public static Dictionary NewDictionary(
        string code = "Projects",
        DictionaryScope? scope = null,
        DictionarySourceType sourceType = DictionarySourceType.Manual) =>
        Dictionary.Create(code, "Projekty", "opis", scope ?? DictionaryScope.Global, sourceType, Owner, Now);

    public static EntryData Entry(string code, string? label = null, Guid? parent = null) =>
        new(code, label ?? code.ToUpperInvariant(), ParentEntryKey: parent);

    /// <summary>Słownik z opublikowaną wersją 1.0.0 zawierającą podane wpisy.</summary>
    public static Dictionary Published(params string[] codes)
    {
        var d = NewDictionary();
        foreach (var code in codes)
        {
            d.UpsertEntry(null, Entry(code), Owner, Now);
        }

        d.Publish(null, null, null, Owner, Now);
        d.ClearDomainEvents();
        return d;
    }
}
