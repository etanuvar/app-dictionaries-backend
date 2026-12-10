using AppDictionaries.Domain.Common;

namespace AppDictionaries.Domain.Dictionaries;

public enum VersionStatus
{
    Draft = 0,
    Published = 1,
    Superseded = 2,
}

public sealed class DictionaryVersion : Entity
{
    private readonly List<DictionaryEntry> _entries = [];

    private DictionaryVersion()
    {
    }

    public Guid DictionaryId { get; private set; }

    /// <summary>Numer wersji; <c>null</c> dopóki wersja jest draftem.</summary>
    public SemanticVersion? Version { get; private set; }

    /// <summary>Wersja opublikowana, z której utworzono draft (<c>null</c> dla pierwszego draftu).</summary>
    public SemanticVersion? BasedOnVersion { get; private set; }

    public VersionStatus Status { get; private set; }
    public string? ChangeNote { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string CreatedBy { get; private set; } = default!;
    public DateTimeOffset? PublishedAt { get; private set; }
    public string? PublishedBy { get; private set; }

    public IReadOnlyCollection<DictionaryEntry> Entries => _entries;

    internal static DictionaryVersion CreateDraft(Guid dictionaryId, DictionaryVersion? source, string userId, DateTimeOffset now)
    {
        var draft = new DictionaryVersion
        {
            Id = Guid.CreateVersion7(),
            DictionaryId = dictionaryId,
            BasedOnVersion = source?.Version,
            Status = VersionStatus.Draft,
            CreatedAt = now,
            CreatedBy = userId,
        };

        if (source is not null)
        {
            draft._entries.AddRange(source._entries.Select(e => e.CopyTo(draft.Id)));
        }

        return draft;
    }

    internal DictionaryEntry? FindEntry(Guid entryKey) => _entries.SingleOrDefault(e => e.EntryKey == entryKey);

    internal DictionaryEntry? FindEntryByCode(string code) =>
        _entries.SingleOrDefault(e => string.Equals(e.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));

    internal DictionaryEntry AddEntry(Guid entryKey, EntryData data)
    {
        EnsureDraft();
        EnsureCodeUnique(data.Code, entryKey);
        var entry = DictionaryEntry.Create(Id, entryKey, data);
        _entries.Add(entry);
        return entry;
    }

    internal void UpdateEntry(DictionaryEntry entry, EntryData data)
    {
        EnsureDraft();
        EnsureCodeUnique(data.Code, entry.EntryKey);
        entry.Update(data);
    }

    internal void RemoveEntry(DictionaryEntry entry)
    {
        EnsureDraft();
        _entries.Remove(entry);
    }

    internal void Publish(SemanticVersion version, string? changeNote, string userId, DateTimeOffset now)
    {
        EnsureDraft();
        Version = version;
        ChangeNote = string.IsNullOrWhiteSpace(changeNote) ? null : changeNote.Trim();
        Status = VersionStatus.Published;
        PublishedAt = now;
        PublishedBy = userId;
    }

    internal void Supersede()
    {
        if (Status != VersionStatus.Published)
        {
            throw new DomainException("version.not_published", "Tylko opublikowana wersja może zostać zastąpiona.", DomainErrorKind.Conflict);
        }

        Status = VersionStatus.Superseded;
    }

    private void EnsureDraft()
    {
        if (Status != VersionStatus.Draft)
        {
            throw new DomainException("version.not_draft", "Zmiany są możliwe tylko w wersji roboczej (draft).", DomainErrorKind.Conflict);
        }
    }

    private void EnsureCodeUnique(string code, Guid entryKey)
    {
        var existing = FindEntryByCode(code);
        if (existing is not null && existing.EntryKey != entryKey)
        {
            throw new DomainException("entry.code_duplicate", $"Wpis o kodzie '{code.Trim()}' już istnieje.", DomainErrorKind.Conflict);
        }
    }
}
