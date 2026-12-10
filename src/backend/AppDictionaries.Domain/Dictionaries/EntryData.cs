namespace AppDictionaries.Domain.Dictionaries;

/// <summary>Dane wpisu przekazywane do agregatu (z UI albo z importu).</summary>
public sealed record EntryData(
    string Code,
    string Label,
    string? Description = null,
    int SortOrder = 0,
    bool IsActive = true,
    DateOnly? ValidFrom = null,
    DateOnly? ValidTo = null,
    Guid? ParentEntryKey = null,
    string? AttributesJson = null);
