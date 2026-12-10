using System.Text.RegularExpressions;
using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Common;

namespace AppDictionaries.Domain.Dictionaries;

public enum DictionarySourceType
{
    Manual = 0,
    Imported = 1,
}

/// <summary>
/// Agregat słownika. Pilnuje niezmienników: maks. jedna wersja opublikowana i jedna robocza,
/// zmiany wpisów tylko w drafcie, publikacja z wyliczonym podbiciem SemVer, zawsze dokładnie jeden właściciel (UserId).
/// </summary>
public sealed partial class Dictionary : AggregateRoot
{
    private readonly List<DictionaryVersion> _versions = [];
    private readonly List<DictionaryPermission> _permissions = [];
    private readonly List<DictionaryTokenGrant> _tokenGrants = [];

    private Dictionary()
    {
    }

    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public string? Description { get; private set; }
    public Guid? ParentModuleId { get; private set; }
    public Guid? ModuleId { get; private set; }
    public Guid? ParentDictionaryId { get; private set; }
    public DictionarySourceType SourceType { get; private set; }
    public bool IsArchived { get; private set; }
    /// <summary>Właściciel (UserId) – zawsze ustawiony, ma pełne prawa i zarządza uprawnieniami.</summary>
    public string OwnerUserId { get; private set; } = default!;
    public DateTimeOffset CreatedAt { get; private set; }
    public string CreatedBy { get; private set; } = default!;
    public DateTimeOffset UpdatedAt { get; private set; }
    public string UpdatedBy { get; private set; } = default!;
    public byte[] RowVersion { get; private set; } = [];

    public DictionaryScope Scope => DictionaryScope.Create(ParentModuleId, ModuleId);

    public IReadOnlyCollection<DictionaryVersion> Versions => _versions;
    public IReadOnlyCollection<DictionaryPermission> Permissions => _permissions;
    public IReadOnlyCollection<DictionaryTokenGrant> TokenGrants => _tokenGrants;

    public DictionaryVersion? PublishedVersion => _versions.SingleOrDefault(v => v.Status == VersionStatus.Published);
    public DictionaryVersion? Draft => _versions.SingleOrDefault(v => v.Status == VersionStatus.Draft);

    public static Dictionary Create(
        string code,
        string name,
        string? description,
        DictionaryScope scope,
        DictionarySourceType sourceType,
        string userId,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(code) || !CodePattern().IsMatch(code.Trim()))
        {
            throw new DomainException("dictionary.code_invalid", "Kod słownika jest wymagany (litery, cyfry, '_', '-', '.', maks. 100 znaków).");
        }

        ValidateName(name);

        var dictionary = new Dictionary
        {
            Id = Guid.CreateVersion7(),
            Code = code.Trim(),
            Name = name.Trim(),
            Description = Normalize(description),
            ParentModuleId = scope.ParentModuleId,
            ModuleId = scope.ModuleId,
            SourceType = sourceType,
            OwnerUserId = userId,
            CreatedAt = now,
            CreatedBy = userId,
        };

        dictionary.Touch(userId, now);
        dictionary._versions.Add(DictionaryVersion.CreateDraft(dictionary.Id, null, userId, now));
        dictionary.Raise(new DictionaryCreated(
            dictionary.Id, now, dictionary.Code, dictionary.Name, scope.ParentModuleId, scope.ModuleId, sourceType, userId));
        return dictionary;
    }

    // ---------- Uprawnienia ----------

    public bool IsOwner(string userId) => string.Equals(OwnerUserId, userId, StringComparison.Ordinal);

    public DictionaryRights GetEffectiveRights(string userId, IReadOnlyCollection<Guid> groupIds) =>
        IsOwner(userId)
            ? DictionaryRights.All
            : _permissions.Where(p => p.Matches(userId, groupIds)).Aggregate(DictionaryRights.None, (acc, p) => acc | p.Rights);

    public bool HasRights(string userId, IReadOnlyCollection<Guid> groupIds, DictionaryRights required) =>
        (GetEffectiveRights(userId, groupIds) & required) == required;

    public void GrantPermission(
        PrincipalType principalType, string principalId, DictionaryRights rights, DictionaryRights actorRights, string userId, DateTimeOffset now)
    {
        if (rights == DictionaryRights.None)
        {
            throw new DomainException("permission.rights_required", "Wybierz co najmniej jedno uprawnienie.");
        }

        if ((rights & ~actorRights) != DictionaryRights.None)
        {
            throw new DomainException("permission.escalation", "Nie możesz nadać uprawnień, których sam nie posiadasz.", DomainErrorKind.Forbidden);
        }

        var permission = DictionaryPermission.Create(Id, principalType, principalId, rights, userId, now);
        var existing = FindPermission(permission.PrincipalType, permission.PrincipalId);
        if (existing is null)
        {
            _permissions.Add(permission);
        }
        else
        {
            existing.Change(rights, userId, now);
        }

        Touch(userId, now);
        Raise(new PermissionGranted(Id, now, permission.PrincipalType, permission.PrincipalId, rights));
    }

    public void RevokePermission(PrincipalType principalType, string principalId, string userId, DateTimeOffset now)
    {
        var normalized = principalType == PrincipalType.Group && Guid.TryParse(principalId, out var g) ? g.ToString() : principalId.Trim();
        var existing = FindPermission(principalType, normalized)
            ?? throw new DomainException("permission.not_found", "Nie znaleziono uprawnienia.", DomainErrorKind.Conflict);

        _permissions.Remove(existing);
        Touch(userId, now);
        Raise(new PermissionRevoked(Id, now, principalType, normalized));
    }

    // ---------- Metadane ----------

    public void UpdateMetadata(string name, string? description, string userId, DateTimeOffset now)
    {
        EnsureNotArchived();
        ValidateName(name);
        var (oldName, oldDescription) = (Name, Description);
        Name = name.Trim();
        Description = Normalize(description);

        if (oldName == Name && oldDescription == Description)
        {
            return;
        }

        Touch(userId, now);
        Raise(new DictionaryMetadataUpdated(Id, now, oldName, Name, oldDescription, Description));
    }

    /// <summary>Ustawia słownik-rodzica. Wykrycie cykli wymaga danych spoza agregatu – robi to handler komendy.</summary>
    public void SetParent(Dictionary? parent, string userId, DateTimeOffset now)
    {
        EnsureNotArchived();
        if (parent is not null)
        {
            if (parent.Id == Id)
            {
                throw new DomainException("relation.self", "Słownik nie może być swoim rodzicem.");
            }

            if (!parent.Scope.CanBeParentOf(Scope))
            {
                throw new DomainException("relation.scope", "Zakres słownika-rodzica nie może być węższy niż zakres dziecka.");
            }
        }

        var old = ParentDictionaryId;
        if (old == parent?.Id)
        {
            return;
        }

        ParentDictionaryId = parent?.Id;
        Touch(userId, now);
        Raise(new DictionaryParentChanged(Id, now, old, ParentDictionaryId));
    }

    public void Archive(string userId, DateTimeOffset now)
    {
        if (IsArchived)
        {
            return;
        }

        IsArchived = true;
        Touch(userId, now);
        Raise(new DictionaryArchived(Id, now));
    }

    // ---------- Draft i wpisy ----------

    public DictionaryVersion CreateDraft(string userId, DateTimeOffset now)
    {
        EnsureNotArchived();
        if (Draft is not null)
        {
            throw new DomainException("draft.exists", "Słownik ma już wersję roboczą.", DomainErrorKind.Conflict);
        }

        var draft = DictionaryVersion.CreateDraft(Id, PublishedVersion, userId, now);
        _versions.Add(draft);
        Touch(userId, now);
        Raise(new DraftCreated(Id, now, draft.Id, PublishedVersion?.Version?.ToString()));
        return draft;
    }

    /// <summary>Dodaje lub aktualizuje wpis w drafcie (tworzy draft, jeśli go brak). Zwraca EntryKey.</summary>
    public Guid UpsertEntry(Guid? entryKey, EntryData data, string userId, DateTimeOffset now) =>
        UpsertEntryInternal(entryKey, data, userId, now, fromImport: false);

    public void RemoveEntry(Guid entryKey, string userId, DateTimeOffset now)
    {
        EnsureManualEditable(fromImport: false);
        RemoveEntryInternal(entryKey, userId, now);
    }

    public void DiscardDraft(string userId, DateTimeOffset now)
    {
        var draft = Draft ?? throw new DomainException("draft.missing", "Brak wersji roboczej.", DomainErrorKind.Conflict);
        if (PublishedVersion is null)
        {
            throw new DomainException("draft.only_version", "Nie można odrzucić jedynej wersji nieopublikowanego słownika.", DomainErrorKind.Conflict);
        }

        _versions.Remove(draft);
        Touch(userId, now);
        Raise(new DraftDiscarded(Id, now, draft.Id));
    }

    /// <summary>Minimalne podbicie wersji wynikające z różnic draft vs. opublikowana.</summary>
    public VersionBump CalculateRequiredBump()
    {
        var draft = Draft ?? throw new DomainException("draft.missing", "Brak wersji roboczej.", DomainErrorKind.Conflict);
        return PublishedVersion is null
            ? VersionBump.Major
            : VersionBumpCalculator.Calculate(PublishedVersion.Entries, draft.Entries);
    }

    /// <summary>
    /// Publikuje draft. <paramref name="validParentEntryKeys"/> – klucze wpisów z opublikowanej wersji słownika-rodzica
    /// (wymagane, gdy słownik ma rodzica).
    /// </summary>
    public SemanticVersion Publish(
        VersionBump? requestedBump,
        string? changeNote,
        IReadOnlySet<Guid>? validParentEntryKeys,
        string userId,
        DateTimeOffset now)
    {
        EnsureNotArchived();
        var draft = Draft ?? throw new DomainException("draft.missing", "Brak wersji roboczej do publikacji.", DomainErrorKind.Conflict);
        ValidateParentLinks(draft, validParentEntryKeys);

        var published = PublishedVersion;
        var required = CalculateRequiredBump();
        if (published is not null && required == VersionBump.None && (requestedBump ?? VersionBump.None) == VersionBump.None)
        {
            throw new DomainException("publish.no_changes", "Draft nie zawiera zmian względem opublikowanej wersji.", DomainErrorKind.Conflict);
        }

        var bump = requestedBump is not null && requestedBump > required ? requestedBump.Value : required;
        var newVersion = published?.Version is { } current ? current.Bump(bump) : SemanticVersion.Initial;

        published?.Supersede();
        draft.Publish(newVersion, changeNote, userId, now);
        Touch(userId, now);
        Raise(new DictionaryVersionPublished(Id, now, draft.Id, newVersion.ToString(), published?.Version?.ToString(), bump, changeNote));
        return newVersion;
    }

    /// <summary>
    /// Zastępuje zawartość draftu danymi z importu (dopasowanie po kodzie, zachowanie EntryKey).
    /// Zwraca <c>true</c>, jeśli były jakiekolwiek zmiany.
    /// </summary>
    public bool ApplyImport(IReadOnlyCollection<EntryData> desired, string userId, DateTimeOffset now)
    {
        EnsureNotArchived();
        var duplicates = desired.GroupBy(d => d.Code.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicates.Count > 0)
        {
            throw new DomainException("import.duplicate_codes", $"Źródło zwróciło zduplikowane kody: {string.Join(", ", duplicates)}.");
        }

        var draft = Draft ?? CreateDraft(userId, now);
        var changed = false;
        var desiredCodes = new HashSet<string>(desired.Select(d => d.Code.Trim()), StringComparer.OrdinalIgnoreCase);

        foreach (var stale in draft.Entries.Where(e => !desiredCodes.Contains(e.Code)).ToList())
        {
            RemoveEntryInternal(stale.EntryKey, userId, now);
            changed = true;
        }

        foreach (var data in desired)
        {
            var existing = draft.FindEntryByCode(data.Code);
            if (existing is not null && existing.ToData() == Normalized(data))
            {
                continue;
            }

            UpsertEntryInternal(existing?.EntryKey, data, userId, now, fromImport: true);
            changed = true;
        }

        return changed;
    }

    public bool HasPendingChanges() =>
        Draft is not null && (PublishedVersion is null || CalculateRequiredBump() != VersionBump.None);

    // ---------- Właściciel ----------

    /// <summary>Przekazuje własność innemu użytkownikowi. Słownik zawsze ma dokładnie jednego właściciela.</summary>
    public void TransferOwnership(string newOwnerUserId, string userId, DateTimeOffset now)
    {
        if (!IsOwner(userId))
        {
            throw new DomainException("owner.only_owner", "Tylko właściciel może przekazać własność słownika.", DomainErrorKind.Forbidden);
        }

        if (string.IsNullOrWhiteSpace(newOwnerUserId))
        {
            throw new DomainException("owner.required", "Nowy właściciel jest wymagany.");
        }

        var old = OwnerUserId;
        if (IsOwner(newOwnerUserId.Trim()))
        {
            return;
        }

        OwnerUserId = newOwnerUserId.Trim();
        Touch(userId, now);
        Raise(new OwnershipTransferred(Id, now, old, OwnerUserId));
    }

    // ---------- Tokeny API ----------

    /// <summary>Uprawnienia tokenu do tego słownika. Każdy aktywny token może czytać opublikowane wersje słowników globalnych.</summary>
    public ApiTokenRights GetTokenRights(Guid apiTokenId)
    {
        var granted = _tokenGrants.SingleOrDefault(g => g.ApiTokenId == apiTokenId)?.Rights ?? ApiTokenRights.None;
        return Scope.Kind == DictionaryScopeKind.Global
            ? granted | ApiTokenRights.ReadPublished | ApiTokenRights.ReadVersions
            : granted;
    }

    public void GrantTokenAccess(Guid apiTokenId, ApiTokenRights rights, string userId, DateTimeOffset now)
    {
        EnsureNotArchived();
        if (rights == ApiTokenRights.None)
        {
            throw new DomainException("token.rights_required", "Wybierz co najmniej jedno uprawnienie tokenu.");
        }

        var existing = _tokenGrants.SingleOrDefault(g => g.ApiTokenId == apiTokenId);
        if (existing is null)
        {
            _tokenGrants.Add(DictionaryTokenGrant.Create(Id, apiTokenId, rights, userId, now));
        }
        else if (existing.Rights != rights)
        {
            existing.Change(rights, userId, now);
        }
        else
        {
            return;
        }

        Touch(userId, now);
        Raise(new TokenAccessGranted(Id, now, apiTokenId, rights));
    }

    public void RevokeTokenAccess(Guid apiTokenId, string userId, DateTimeOffset now)
    {
        var existing = _tokenGrants.SingleOrDefault(g => g.ApiTokenId == apiTokenId)
            ?? throw new DomainException("token.grant_not_found", "Token nie ma dostępu do tego słownika.", DomainErrorKind.Conflict);
        _tokenGrants.Remove(existing);
        Touch(userId, now);
        Raise(new TokenAccessRevoked(Id, now, apiTokenId));
    }

    // ---------- Prywatne ----------

    private Guid UpsertEntryInternal(Guid? entryKey, EntryData data, string userId, DateTimeOffset now, bool fromImport)
    {
        EnsureManualEditable(fromImport);
        if (data.ParentEntryKey is not null && ParentDictionaryId is null)
        {
            throw new DomainException("entry.parent_without_relation", "Wpis wskazuje rodzica, ale słownik nie ma słownika-rodzica.");
        }

        var draft = Draft ?? CreateDraft(userId, now);
        var existing = entryKey is null ? null : draft.FindEntry(entryKey.Value);

        if (existing is null)
        {
            var key = entryKey ?? Guid.CreateVersion7();
            var added = draft.AddEntry(key, data);
            Touch(userId, now);
            Raise(new DictionaryEntryAdded(Id, now, key, added.ToData()));
            return key;
        }

        var before = existing.ToData();
        draft.UpdateEntry(existing, data);
        if (before != existing.ToData())
        {
            Touch(userId, now);
            Raise(new DictionaryEntryUpdated(Id, now, existing.EntryKey, before, existing.ToData()));
        }

        return existing.EntryKey;
    }

    private void RemoveEntryInternal(Guid entryKey, string userId, DateTimeOffset now)
    {
        var draft = Draft ?? CreateDraft(userId, now);
        var entry = draft.FindEntry(entryKey)
            ?? throw new DomainException("entry.not_found", "Nie znaleziono wpisu w wersji roboczej.", DomainErrorKind.Conflict);
        draft.RemoveEntry(entry);
        Touch(userId, now);
        Raise(new DictionaryEntryRemoved(Id, now, entryKey, entry.ToData()));
    }

    private void ValidateParentLinks(DictionaryVersion draft, IReadOnlySet<Guid>? validParentEntryKeys)
    {
        var linked = draft.Entries.Where(e => e.ParentEntryKey is not null).ToList();
        if (linked.Count == 0)
        {
            return;
        }

        if (ParentDictionaryId is null || validParentEntryKeys is null)
        {
            throw new DomainException("publish.parent_missing", "Wpisy wskazują rodzica, ale słownik-rodzic nie ma opublikowanej wersji.");
        }

        var broken = linked.Where(e => !validParentEntryKeys.Contains(e.ParentEntryKey!.Value)).Select(e => e.Code).ToList();
        if (broken.Count > 0)
        {
            throw new DomainException(
                "publish.parent_entry_missing",
                $"Wpisy wskazują nieistniejące wpisy słownika-rodzica: {string.Join(", ", broken)}.");
        }
    }

    private void EnsureManualEditable(bool fromImport)
    {
        EnsureNotArchived();
        if (SourceType == DictionarySourceType.Imported && !fromImport)
        {
            throw new DomainException("dictionary.imported_readonly", "Wpisy słownika importowanego są tylko do odczytu.", DomainErrorKind.Conflict);
        }
    }

    private void EnsureNotArchived()
    {
        if (IsArchived)
        {
            throw new DomainException("dictionary.archived", "Słownik jest zarchiwizowany.", DomainErrorKind.Conflict);
        }
    }

    private DictionaryPermission? FindPermission(PrincipalType type, string principalId) =>
        _permissions.SingleOrDefault(p => p.PrincipalType == type && p.PrincipalId == principalId);

    private void Touch(string userId, DateTimeOffset now)
    {
        UpdatedAt = now;
        UpdatedBy = userId;
    }

    private static EntryData Normalized(EntryData d) => d with
    {
        Code = d.Code.Trim(),
        Label = d.Label.Trim(),
        Description = string.IsNullOrWhiteSpace(d.Description) ? null : d.Description.Trim(),
        AttributesJson = string.IsNullOrWhiteSpace(d.AttributesJson) ? null : d.AttributesJson,
    };

    private static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200)
        {
            throw new DomainException("dictionary.name_invalid", "Nazwa słownika jest wymagana (maks. 200 znaków).");
        }
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,100}$")]
    private static partial Regex CodePattern();
}
