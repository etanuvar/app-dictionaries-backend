using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Common;
using AppDictionaries.Domain.Dictionaries;
using static AppDictionaries.UnitTests.TestData;

namespace AppDictionaries.UnitTests.Domain;

public sealed class RelationTests
{
    [Fact]
    public void Child_entries_must_point_to_published_parent_entries()
    {
        var projects = Published("P1", "P2");
        var p1 = projects.PublishedVersion!.Entries.Single(e => e.Code == "P1").EntryKey;

        var tasks = NewDictionary("Tasks");
        Assert.Throws<DomainException>(() => tasks.UpsertEntry(null, Entry("T1", parent: p1), Owner, Now));

        tasks.SetParent(projects, Owner, Now);
        tasks.UpsertEntry(null, Entry("T1", parent: p1), Owner, Now);
        var publishedKeys = projects.PublishedVersion.Entries.Select(e => e.EntryKey).ToHashSet();

        Assert.Throws<DomainException>(() => tasks.Publish(null, null, null, Owner, Now));
        Assert.Equal("1.0.0", tasks.Publish(null, null, publishedKeys, Owner, Now).ToString());

        tasks.UpsertEntry(null, Entry("T2", parent: Guid.NewGuid()), Owner, Now);
        var ex = Assert.Throws<DomainException>(() => tasks.Publish(null, null, publishedKeys, Owner, Now));
        Assert.Equal("publish.parent_entry_missing", ex.Code);
    }

    [Fact]
    public void Changing_parent_link_is_a_major_change()
    {
        var projects = Published("P1", "P2");
        var keys = projects.PublishedVersion!.Entries.ToDictionary(e => e.Code, e => e.EntryKey);
        var tasks = NewDictionary("Tasks");
        tasks.SetParent(projects, Owner, Now);
        var t1 = tasks.UpsertEntry(null, Entry("T1", parent: keys["P1"]), Owner, Now);
        tasks.Publish(null, null, keys.Values.ToHashSet(), Owner, Now);

        tasks.UpsertEntry(t1, Entry("T1", parent: keys["P2"]), Owner, Now);
        Assert.Equal(VersionBump.Major, tasks.CalculateRequiredBump());
    }

    [Fact]
    public void Self_relation_and_wider_child_scope_are_rejected()
    {
        var d = NewDictionary();
        Assert.Throws<DomainException>(() => d.SetParent(d, Owner, Now));

        var processParent = NewDictionary("P", DictionaryScope.Create(Guid.NewGuid(), Guid.NewGuid()));
        Assert.Throws<DomainException>(() => d.SetParent(processParent, Owner, Now));
    }

    [Fact]
    public void Setting_same_parent_twice_raises_single_event_and_null_clears()
    {
        var parent = NewDictionary("Parent");
        var child = NewDictionary("Child");
        child.ClearDomainEvents();
        child.SetParent(parent, Owner, Now);
        child.SetParent(parent, Owner, Now);
        Assert.Single(child.DomainEvents);

        child.SetParent(null, Owner, Now);
        Assert.Null(child.ParentDictionaryId);
    }
}

public sealed class PermissionTests
{
    private static readonly Guid Group = Guid.NewGuid();
    private const DictionaryRights All = DictionaryRights.All;

    [Fact]
    public void Creator_is_owner_with_all_rights_without_permission_row()
    {
        var d = NewDictionary();
        Assert.Equal(Owner, d.OwnerUserId);
        Assert.True(d.IsOwner(Owner));
        Assert.Empty(d.Permissions);
        Assert.Equal(All, d.GetEffectiveRights(Owner, []));
        Assert.Contains(d.DomainEvents, e => e is DictionaryCreated c && c.OwnerUserId == Owner);
    }

    [Fact]
    public void Rights_are_combined_from_user_and_groups()
    {
        var d = NewDictionary();
        d.GrantPermission(PrincipalType.User, "u1", DictionaryRights.ReadDraft, All, Owner, Now);
        d.GrantPermission(PrincipalType.Group, Group.ToString(), DictionaryRights.EditEntries, All, Owner, Now);

        Assert.Equal(DictionaryRights.ReadDraft | DictionaryRights.EditEntries, d.GetEffectiveRights("u1", [Group]));
        Assert.True(d.HasRights("u1", [Group], DictionaryRights.EditEntries));
        Assert.False(d.HasRights("u1", [], DictionaryRights.EditEntries));
        Assert.Equal(DictionaryRights.None, d.GetEffectiveRights("stranger", []));
    }

    [Fact]
    public void Granting_again_replaces_rights()
    {
        var d = NewDictionary();
        d.GrantPermission(PrincipalType.User, "u1", DictionaryRights.ReadDraft, All, Owner, Now);
        d.GrantPermission(PrincipalType.User, "u1", DictionaryRights.Publish, All, Owner, Now);
        Assert.Equal(DictionaryRights.Publish, d.GetEffectiveRights("u1", []));
        Assert.Single(d.Permissions);
    }

    [Fact]
    public void Cannot_grant_rights_you_do_not_have()
    {
        var d = NewDictionary();
        var ex = Assert.Throws<DomainException>(() => d.GrantPermission(
            PrincipalType.User, "u2", DictionaryRights.Publish, DictionaryRights.ManagePermissions, "manager", Now));
        Assert.Equal(DomainErrorKind.Forbidden, ex.Kind);
    }

    [Fact]
    public void Invalid_grants_and_revokes_are_rejected()
    {
        var d = NewDictionary();
        Assert.Throws<DomainException>(() => d.GrantPermission(PrincipalType.User, "u", DictionaryRights.None, All, Owner, Now));
        Assert.Throws<DomainException>(() => d.GrantPermission(PrincipalType.Group, "not-a-guid", DictionaryRights.ReadDraft, All, Owner, Now));
        Assert.Throws<DomainException>(() => d.GrantPermission(PrincipalType.User, " ", DictionaryRights.ReadDraft, All, Owner, Now));
        Assert.Throws<DomainException>(() => d.RevokePermission(PrincipalType.User, "missing", Owner, Now));
    }

    [Fact]
    public void Revoke_removes_permission_and_raises_event()
    {
        var d = NewDictionary();
        d.GrantPermission(PrincipalType.Group, Group.ToString().ToUpperInvariant(), DictionaryRights.ReadDraft, All, Owner, Now);
        d.RevokePermission(PrincipalType.Group, Group.ToString().ToUpperInvariant(), Owner, Now);
        Assert.Empty(d.Permissions);
        Assert.Contains(d.DomainEvents, e => e is PermissionRevoked);
    }

    [Fact]
    public void Only_owner_can_transfer_ownership()
    {
        var d = NewDictionary();
        d.GrantPermission(PrincipalType.User, "admin", All, All, Owner, Now);
        Assert.Equal(DomainErrorKind.Forbidden, Assert.Throws<DomainException>(() => d.TransferOwnership("admin", "admin", Now)).Kind);
        Assert.Throws<DomainException>(() => d.TransferOwnership(" ", Owner, Now));

        d.ClearDomainEvents();
        d.TransferOwnership(Owner, Owner, Now);
        Assert.Empty(d.DomainEvents);

        d.TransferOwnership(" new-owner ", Owner, Now);
        Assert.Equal("new-owner", d.OwnerUserId);
        Assert.False(d.IsOwner(Owner));
        Assert.Single(d.DomainEvents, e => e is OwnershipTransferred t && t.OldOwnerUserId == Owner);
    }
}

public sealed class ApiTokenTests
{
    private static readonly Guid App = Guid.NewGuid();

    [Fact]
    public void Generated_token_verifies_regenerates_and_revokes()
    {
        var (token, plain) = ApiToken.Generate(App, " Aplikacja X ", Owner, Now);
        var parts = plain.Split('.');
        Assert.Equal(token.Prefix, parts[0]);
        Assert.Equal("Aplikacja X", token.Name);
        Assert.True(token.Verify(parts[1]));
        Assert.False(token.Verify("wrong"));
        Assert.DoesNotContain(parts[1], token.KeyHash);
        Assert.True(token.IsActive);

        token.Revoke(Now);
        token.Revoke(Now);
        Assert.False(token.IsActive);
        Assert.Single(token.DomainEvents, e => e is ApiTokenRevoked);

        var newPlain = token.Regenerate(Now.AddDays(1));
        Assert.True(token.IsActive);
        Assert.Equal(Now.AddDays(1), token.RegeneratedAt);
        Assert.False(token.Verify(parts[1]));
        Assert.True(token.Verify(newPlain.Split('.')[1]));
    }

    [Fact]
    public void Invalid_tokens_are_rejected()
    {
        Assert.Throws<DomainException>(() => ApiToken.Generate(Guid.Empty, "x", Owner, Now));
        Assert.Throws<DomainException>(() => ApiToken.Generate(App, "", Owner, Now));
        Assert.Throws<DomainException>(() => ApiToken.Generate(App, new string('x', 201), Owner, Now));
    }

    [Fact]
    public void Every_token_reads_global_dictionaries_but_app_dictionaries_need_grant()
    {
        var tokenId = Guid.NewGuid();
        var global = NewDictionary();
        Assert.Equal(ApiTokenRights.ReadPublished | ApiTokenRights.ReadVersions, global.GetTokenRights(tokenId));

        var app = NewDictionary("App", DictionaryScope.Create(App, null));
        Assert.Equal(ApiTokenRights.None, app.GetTokenRights(tokenId));

        app.GrantTokenAccess(tokenId, ApiTokenRights.ReadPublished, Owner, Now);
        Assert.Equal(ApiTokenRights.ReadPublished, app.GetTokenRights(tokenId));

        app.ClearDomainEvents();
        app.GrantTokenAccess(tokenId, ApiTokenRights.ReadPublished, Owner, Now);
        Assert.Empty(app.DomainEvents);

        app.GrantTokenAccess(tokenId, ApiTokenRights.All, Owner, Now);
        Assert.Equal(ApiTokenRights.All, app.GetTokenRights(tokenId));
        Assert.Single(app.TokenGrants);

        app.RevokeTokenAccess(tokenId, Owner, Now);
        Assert.Empty(app.TokenGrants);
        Assert.Contains(app.DomainEvents, e => e is TokenAccessRevoked);
    }

    [Fact]
    public void Invalid_token_grants_are_rejected()
    {
        var d = NewDictionary("App", DictionaryScope.Create(App, null));
        Assert.Throws<DomainException>(() => d.GrantTokenAccess(Guid.NewGuid(), ApiTokenRights.None, Owner, Now));
        Assert.Throws<DomainException>(() => d.RevokeTokenAccess(Guid.NewGuid(), Owner, Now));
        d.Archive(Owner, Now);
        Assert.Throws<DomainException>(() => d.GrantTokenAccess(Guid.NewGuid(), ApiTokenRights.ReadPublished, Owner, Now));
    }
}
