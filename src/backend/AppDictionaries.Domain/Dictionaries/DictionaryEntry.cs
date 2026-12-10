using System.Text.RegularExpressions;
using AppDictionaries.Domain.Common;

namespace AppDictionaries.Domain.Dictionaries;

/// <summary>
/// Wpis słownika w konkretnej wersji. <see cref="EntryKey"/> jest stabilny między wersjami
/// i służy do wiązania wpisów słownika-dziecka z wpisem słownika-rodzica.
/// </summary>
public sealed partial class DictionaryEntry : Entity
{
    private DictionaryEntry()
    {
    }

    public Guid DictionaryVersionId { get; private set; }
    public Guid EntryKey { get; private set; }
    public string Code { get; private set; } = default!;
    public string Label { get; private set; } = default!;
    public string? Description { get; private set; }
    public int SortOrder { get; private set; }
    public bool IsActive { get; private set; }
    public DateOnly? ValidFrom { get; private set; }
    public DateOnly? ValidTo { get; private set; }
    public Guid? ParentEntryKey { get; private set; }
    public string? AttributesJson { get; private set; }

    internal static DictionaryEntry Create(Guid versionId, Guid entryKey, EntryData data)
    {
        Validate(data);
        var entry = new DictionaryEntry { Id = Guid.CreateVersion7(), DictionaryVersionId = versionId, EntryKey = entryKey };
        entry.Apply(data);
        return entry;
    }

    internal DictionaryEntry CopyTo(Guid versionId) => Create(versionId, EntryKey, ToData());

    internal void Update(EntryData data)
    {
        Validate(data);
        Apply(data);
    }

    public EntryData ToData() =>
        new(Code, Label, Description, SortOrder, IsActive, ValidFrom, ValidTo, ParentEntryKey, AttributesJson);

    private void Apply(EntryData data)
    {
        Code = data.Code.Trim();
        Label = data.Label.Trim();
        Description = string.IsNullOrWhiteSpace(data.Description) ? null : data.Description.Trim();
        SortOrder = data.SortOrder;
        IsActive = data.IsActive;
        ValidFrom = data.ValidFrom;
        ValidTo = data.ValidTo;
        ParentEntryKey = data.ParentEntryKey;
        AttributesJson = string.IsNullOrWhiteSpace(data.AttributesJson) ? null : data.AttributesJson;
    }

    private static void Validate(EntryData data)
    {
        if (string.IsNullOrWhiteSpace(data.Code) || !CodePattern().IsMatch(data.Code.Trim()))
        {
            throw new DomainException("entry.code_invalid", "Kod wpisu jest wymagany (litery, cyfry, '_', '-', '.', maks. 100 znaków).");
        }

        if (string.IsNullOrWhiteSpace(data.Label) || data.Label.Length > 500)
        {
            throw new DomainException("entry.label_invalid", "Etykieta wpisu jest wymagana (maks. 500 znaków).");
        }

        if (data.ValidFrom is not null && data.ValidTo is not null && data.ValidFrom > data.ValidTo)
        {
            throw new DomainException("entry.validity_range", "Data 'od' nie może być późniejsza niż 'do'.");
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,100}$")]
    private static partial Regex CodePattern();
}
