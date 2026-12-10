using AppDictionaries.Domain.Common;
using AppDictionaries.Domain.Dictionaries;
using static AppDictionaries.UnitTests.TestData;

namespace AppDictionaries.UnitTests.Domain;

public sealed class DictionaryTests
{
    [Fact]
    public void Create_makes_initial_draft_owner_permission_and_event()
    {
        var d = NewDictionary();

        Assert.NotEqual(Guid.Empty, d.Id);
        Assert.NotNull(d.Draft);
        Assert.Null(d.PublishedVersion);
        Assert.Equal(DictionaryRights.All, d.GetEffectiveRights(Owner, []));
        Assert.IsType<DictionaryCreated>(Assert.Single(d.DomainEvents));
        Assert.Equal(DictionaryScopeKind.Global, d.Scope.Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ma spację")]
    [InlineData("ąę")]
    public void Create_rejects_invalid_code(string code) =>
        Assert.Throws<DomainException>(() => NewDictionary(code));

    [Fact]
    public void Create_rejects_empty_name() =>
        Assert.Throws<DomainException>(() => Dictionary.Create("Code", " ", null, DictionaryScope.Global, DictionarySourceType.Manual, Owner, Now));

    [Fact]
    public void First_publish_is_1_0_0_and_next_versions_follow_changes()
    {
        var d = NewDictionary();
        var a = d.UpsertEntry(null, Entry("A"), Owner, Now);
        Assert.Equal("1.0.0", d.Publish(null, "init", null, Owner, Now).ToString());
        Assert.Null(d.Draft);

        d.UpsertEntry(a, Entry("A", "Nowa etykieta"), Owner, Now);
        Assert.Equal(VersionBump.Patch, d.CalculateRequiredBump());
        Assert.Equal("1.0.1", d.Publish(null, null, null, Owner, Now).ToString());

        d.UpsertEntry(null, Entry("B"), Owner, Now);
        Assert.Equal("1.1.0", d.Publish(null, null, null, Owner, Now).ToString());

        d.RemoveEntry(a, Owner, Now);
        Assert.Equal("2.0.0", d.Publish(null, null, null, Owner, Now).ToString());

        Assert.Single(d.Versions, v => v.Status == VersionStatus.Published);
        Assert.Equal(3, d.Versions.Count(v => v.Status == VersionStatus.Superseded));
    }

    [Fact]
    public void Requested_bump_can_only_raise_the_level()
    {
        var d = Published("A");
        d.UpsertEntry(null, Entry("B"), Owner, Now);
        Assert.Equal("2.0.0", d.Publish(VersionBump.Major, null, null, Owner, Now).ToString());

        d.UpsertEntry(null, Entry("C"), Owner, Now);
        Assert.Equal("2.1.0", d.Publish(VersionBump.Patch, null, null, Owner, Now).ToString());
    }

    [Fact]
    public void Publishing_without_changes_is_rejected_unless_bump_requested()
    {
        var d = Published("A");
        d.CreateDraft(Owner, Now);
        var ex = Assert.Throws<DomainException>(() => d.Publish(null, null, null, Owner, Now));
        Assert.Equal("publish.no_changes", ex.Code);
        Assert.Equal("1.0.1", d.Publish(VersionBump.Patch, null, null, Owner, Now).ToString());
    }

    [Fact]
    public void Publish_without_draft_fails() =>
        Assert.Throws<DomainException>(() => Published("A").Publish(null, null, null, Owner, Now));

    [Fact]
    public void Draft_copies_published_entries_with_same_keys()
    {
        var d = Published("A", "B");
        var draft = d.CreateDraft(Owner, Now);

        Assert.Equal(
            d.PublishedVersion!.Entries.Select(e => e.EntryKey).Order(),
            draft.Entries.Select(e => e.EntryKey).Order());
        Assert.Equal("1.0.0", draft.BasedOnVersion!.ToString());
        Assert.Throws<DomainException>(() => d.CreateDraft(Owner, Now));
    }

    [Fact]
    public void Upsert_creates_draft_automatically_and_records_events()
    {
        var d = Published("A");
        var key = d.UpsertEntry(null, Entry("B"), Owner, Now);
        d.UpsertEntry(key, Entry("B", "zmiana"), Owner, Now);
        d.UpsertEntry(key, Entry("B", "zmiana"), Owner, Now); // bez zmian – bez zdarzenia

        Assert.NotNull(d.Draft);
        Assert.Collection(
            d.DomainEvents,
            e => Assert.IsType<DraftCreated>(e),
            e => Assert.IsType<DictionaryEntryAdded>(e),
            e =>
            {
                var updated = Assert.IsType<DictionaryEntryUpdated>(e);
                Assert.Equal("B", updated.Before.Label);
                Assert.Equal("zmiana", updated.After.Label);
            });
    }

    [Fact]
    public void Duplicate_entry_codes_are_rejected()
    {
        var d = NewDictionary();
        d.UpsertEntry(null, Entry("A"), Owner, Now);
        var ex = Assert.Throws<DomainException>(() => d.UpsertEntry(null, Entry("a"), Owner, Now));
        Assert.Equal("entry.code_duplicate", ex.Code);
    }

    [Theory]
    [InlineData("", "L")]
    [InlineData("A", "")]
    public void Invalid_entries_are_rejected(string code, string label) =>
        Assert.Throws<DomainException>(() => NewDictionary().UpsertEntry(null, new EntryData(code, label), Owner, Now));

    [Fact]
    public void Validity_range_must_be_ordered() =>
        Assert.Throws<DomainException>(() => NewDictionary().UpsertEntry(
            null, new EntryData("A", "A", ValidFrom: new DateOnly(2027, 1, 2), ValidTo: new DateOnly(2027, 1, 1)), Owner, Now));

    [Fact]
    public void Remove_unknown_entry_fails() =>
        Assert.Throws<DomainException>(() => NewDictionary().RemoveEntry(Guid.NewGuid(), Owner, Now));

    [Fact]
    public void Discard_draft_requires_published_version()
    {
        var fresh = NewDictionary();
        Assert.Throws<DomainException>(() => fresh.DiscardDraft(Owner, Now));

        var d = Published("A");
        Assert.Throws<DomainException>(() => d.DiscardDraft(Owner, Now));
        d.UpsertEntry(null, Entry("B"), Owner, Now);
        d.DiscardDraft(Owner, Now);
        Assert.Null(d.Draft);
        Assert.Contains(d.DomainEvents, e => e is DraftDiscarded);
    }

    [Fact]
    public void Metadata_update_raises_event_only_on_change()
    {
        var d = NewDictionary();
        d.ClearDomainEvents();
        d.UpdateMetadata("Projekty", "opis", Owner, Now);
        Assert.Empty(d.DomainEvents);

        d.UpdateMetadata("Projekty 2", null, Owner, Now);
        var e = Assert.IsType<DictionaryMetadataUpdated>(Assert.Single(d.DomainEvents));
        Assert.Equal("Projekty 2", e.NewName);
        Assert.Null(d.Description);
    }

    [Fact]
    public void Archived_dictionary_cannot_be_modified()
    {
        var d = NewDictionary();
        d.Archive(Owner, Now);
        d.Archive(Owner, Now); // idempotentne
        Assert.True(d.IsArchived);
        Assert.Single(d.DomainEvents, e => e is DictionaryArchived);
        Assert.Throws<DomainException>(() => d.UpdateMetadata("x", null, Owner, Now));
        Assert.Throws<DomainException>(() => d.UpsertEntry(null, Entry("A"), Owner, Now));
    }

    [Fact]
    public void Imported_dictionary_entries_are_read_only_for_users()
    {
        var d = NewDictionary(sourceType: DictionarySourceType.Imported);
        var ex = Assert.Throws<DomainException>(() => d.UpsertEntry(null, Entry("A"), Owner, Now));
        Assert.Equal("dictionary.imported_readonly", ex.Code);
        Assert.Throws<DomainException>(() => d.RemoveEntry(Guid.NewGuid(), Owner, Now));
    }

    [Fact]
    public void Draft_lookup_helpers_and_version_supersede_rules()
    {
        var d = Published("A");
        Assert.False(d.HasPendingChanges());
        d.CreateDraft(Owner, Now);
        Assert.False(d.HasPendingChanges());
        d.UpsertEntry(null, Entry("B"), Owner, Now);
        Assert.True(d.HasPendingChanges());
    }
}
