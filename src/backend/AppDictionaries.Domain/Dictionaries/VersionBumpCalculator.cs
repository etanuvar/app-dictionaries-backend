namespace AppDictionaries.Domain.Dictionaries;

/// <summary>
/// Wylicza minimalne podbicie wersji SemVer na podstawie różnic między wersją opublikowaną a draftem.
/// MAJOR – usunięcie / dezaktywacja wpisu, zmiana kodu, zmiana powiązania z rodzicem.
/// MINOR – nowy wpis. PATCH – zmiana etykiety, opisu, kolejności, ważności lub atrybutów.
/// </summary>
public static class VersionBumpCalculator
{
    public static VersionBump Calculate(IEnumerable<DictionaryEntry> published, IEnumerable<DictionaryEntry> draft)
    {
        var before = published.ToDictionary(e => e.EntryKey);
        var after = draft.ToDictionary(e => e.EntryKey);
        var bump = VersionBump.None;

        foreach (var (key, old) in before)
        {
            if (!after.TryGetValue(key, out var current))
            {
                return VersionBump.Major;
            }

            if (old.Code != current.Code || old.ParentEntryKey != current.ParentEntryKey || (old.IsActive && !current.IsActive))
            {
                return VersionBump.Major;
            }

            if (old.ToData() != current.ToData())
            {
                bump = Max(bump, VersionBump.Patch);
            }
        }

        if (after.Keys.Any(k => !before.ContainsKey(k)))
        {
            bump = Max(bump, VersionBump.Minor);
        }

        return bump;
    }

    private static VersionBump Max(VersionBump a, VersionBump b) => a > b ? a : b;
}
