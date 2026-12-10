using AppDictionaries.Application.Abstractions;
using AppDictionaries.Application.Dictionaries;
using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Dictionaries;

namespace AppDictionaries.UnitTests.Application;

public sealed class DictionaryHandlerTests
{
    private static readonly Guid App = Guid.NewGuid();

    [Fact]
    public async Task Create_dictionary_saves_and_assigns_owner()
    {
        await using var h = new Harness();
        var result = await h.Send(new CreateDictionaryCommand("Projects", "Projekty", null, App, null));

        Assert.True(result.IsSuccess);
        var d = Assert.Single(h.Dictionaries.Items);
        Assert.Equal(result.Value.Id, d.Id);
        Assert.Equal(DictionaryScopeKind.Application, d.Scope.Kind);
        Assert.Equal(TestData.Owner, d.OwnerUserId);
        Assert.Equal(1, h.UnitOfWork.Saves);

        // Pierwszy słownik aplikacji tworzy token API tej aplikacji z prawem odczytu opublikowanej wersji.
        var token = Assert.Single(h.Tokens.Items);
        Assert.Equal(App, token.ParentModuleId);
        Assert.Equal(token.Id, result.Value.GeneratedApiToken!.Id);
        Assert.StartsWith(token.Prefix + ".", result.Value.GeneratedApiToken.PlainTextToken);
        Assert.Equal(ApiTokenRights.ReadPublished, d.GetTokenRights(token.Id));

        // Kolejny słownik tej aplikacji korzysta z istniejącego tokenu – bez ponownego ujawniania wartości.
        var second = await h.Send(new CreateDictionaryCommand("Tasks", "Zadania", null, App, Guid.NewGuid()));
        Assert.Null(second.Value.GeneratedApiToken);
        Assert.Single(h.Tokens.Items);
        Assert.Equal(ApiTokenRights.ReadPublished, h.Dictionaries.Items.Single(x => x.Id == second.Value.Id).GetTokenRights(token.Id));
    }

    [Fact]
    public async Task Global_dictionary_does_not_create_token()
    {
        await using var h = new Harness();
        var result = await h.Send(new CreateDictionaryCommand("Countries", "Kraje", null, null, null));
        Assert.Null(result.Value.GeneratedApiToken);
        Assert.Empty(h.Tokens.Items);
    }

    [Fact]
    public async Task Create_is_forbidden_when_permission_service_denies()
    {
        await using var h = new Harness();
        h.Permissions.Allowed = false;
        var result = await h.Send(new CreateDictionaryCommand("Projects", "Projekty", null, null, null));

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        Assert.Equal(0, h.UnitOfWork.Saves);
    }

    [Fact]
    public async Task Create_rejects_duplicate_code_in_scope()
    {
        await using var h = new Harness();
        await h.Send(new CreateDictionaryCommand("Projects", "Projekty", null, null, null));
        var result = await h.Send(new CreateDictionaryCommand("Projects", "Inne", null, null, null));
        Assert.Equal(ErrorType.Conflict, result.Error!.Type);

        var otherScope = await h.Send(new CreateDictionaryCommand("Projects", "Inne", null, App, null));
        Assert.True(otherScope.IsSuccess);
    }

    [Fact]
    public async Task Validator_stops_invalid_command_before_handler()
    {
        await using var h = new Harness();
        var result = await h.Send(new CreateDictionaryCommand("", "", null, null, Guid.NewGuid()));
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Empty(h.Dictionaries.Items);
    }

    [Fact]
    public async Task Domain_exception_is_translated_to_validation_error()
    {
        await using var h = new Harness();
        var result = await h.Send(new CreateDictionaryCommand("ma spację", "X", null, null, null));
        Assert.Equal("dictionary.code_invalid", result.Error!.Code);
    }

    [Fact]
    public async Task Create_with_parent_links_dictionaries()
    {
        await using var h = new Harness();
        var parent = (await h.Send(new CreateDictionaryCommand("Projects", "P", null, null, null))).Value.Id;
        var child = await h.Send(new CreateDictionaryCommand("Tasks", "T", null, null, null, parent));
        Assert.Equal(parent, h.Dictionaries.Items.Single(d => d.Id == child.Value.Id).ParentDictionaryId);

        var missing = await h.Send(new CreateDictionaryCommand("Other", "O", null, null, null, Guid.NewGuid()));
        Assert.Equal(ErrorType.NotFound, missing.Error!.Type);
    }

    [Fact]
    public async Task Full_draft_lifecycle_through_dispatcher()
    {
        await using var h = new Harness();
        var id = (await h.Send(new CreateDictionaryCommand("Projects", "Projekty", null, null, null))).Value.Id;

        var key = (await h.Send(new UpsertEntryCommand(id, null, new EntryData("P1", "Projekt 1")))).Value;
        Assert.Equal("1.0.0", (await h.Send(new PublishDraftCommand(id, null, "start"))).Value);

        Assert.True((await h.Send(new CreateDraftCommand(id))).IsSuccess);
        Assert.True((await h.Send(new UpsertEntryCommand(id, key, new EntryData("P1", "Projekt 1 – zmiana")))).IsSuccess);
        Assert.True((await h.Send(new DiscardDraftCommand(id))).IsSuccess);

        Assert.True((await h.Send(new RemoveEntryCommand(id, key))).IsSuccess);
        Assert.Equal("2.0.0", (await h.Send(new PublishDraftCommand(id, null, null))).Value);

        Assert.True((await h.Send(new UpdateDictionaryMetadataCommand(id, "Nowa nazwa", "opis"))).IsSuccess);
        Assert.True((await h.Send(new ArchiveDictionaryCommand(id))).IsSuccess);

        var afterArchive = await h.Send(new CreateDraftCommand(id));
        Assert.Equal(ErrorType.Conflict, afterArchive.Error!.Type);
    }

    [Fact]
    public async Task Users_without_rights_are_forbidden_and_unknown_dictionary_is_not_found()
    {
        await using var h = new Harness();
        var id = (await h.Send(new CreateDictionaryCommand("Projects", "Projekty", null, null, null))).Value.Id;
        h.User.UserId = "someone-else";

        ICommand<Unit>[] commands =
        [
            new UpdateDictionaryMetadataCommand(id, "x", null),
            new ArchiveDictionaryCommand(id),
            new RemoveEntryCommand(id, Guid.NewGuid()),
            new DiscardDraftCommand(id),
            new RevokePermissionCommand(id, PrincipalType.User, "x"),
            new RevokeTokenAccessCommand(id, Guid.NewGuid()),
            new GrantTokenAccessCommand(id, App, [ApiTokenRightName.ReadPublished]),
            new TransferOwnershipCommand(id, "someone-else"),
            new SetParentDictionaryCommand(id, null),
        ];

        foreach (var command in commands)
        {
            var result = await h.Dispatcher.SendAsync(command);
            Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        }

        Assert.Equal(ErrorType.Forbidden, (await h.Send(new UpsertEntryCommand(id, null, new EntryData("A", "A")))).Error!.Type);
        Assert.Equal(ErrorType.Forbidden, (await h.Send(new CreateDraftCommand(id))).Error!.Type);
        Assert.Equal(ErrorType.Forbidden, (await h.Send(new PublishDraftCommand(id, null, null))).Error!.Type);
        Assert.Equal(ErrorType.NotFound, (await h.Send(new ArchiveDictionaryCommand(Guid.NewGuid()))).Error!.Type);
    }

    [Fact]
    public async Task Set_parent_detects_cycles()
    {
        await using var h = new Harness();
        var a = (await h.Send(new CreateDictionaryCommand("A", "A", null, null, null))).Value.Id;
        var b = (await h.Send(new CreateDictionaryCommand("B", "B", null, null, null, a))).Value.Id;

        var cycle = await h.Send(new SetParentDictionaryCommand(a, b));
        Assert.Equal("relation.cycle", cycle.Error!.Code);

        var missing = await h.Send(new SetParentDictionaryCommand(a, Guid.NewGuid()));
        Assert.Equal(ErrorType.NotFound, missing.Error!.Type);

        Assert.True((await h.Send(new SetParentDictionaryCommand(b, null))).IsSuccess);
    }

    [Fact]
    public async Task Publish_child_uses_parent_published_keys()
    {
        await using var h = new Harness();
        var projects = (await h.Send(new CreateDictionaryCommand("Projects", "P", null, null, null))).Value.Id;
        var p1 = (await h.Send(new UpsertEntryCommand(projects, null, new EntryData("P1", "P1")))).Value;
        await h.Send(new PublishDraftCommand(projects, null, null));

        var tasks = (await h.Send(new CreateDictionaryCommand("Tasks", "T", null, null, null, projects))).Value.Id;
        await h.Send(new UpsertEntryCommand(tasks, null, new EntryData("T1", "T1", ParentEntryKey: p1)));
        Assert.Equal("1.0.0", (await h.Send(new PublishDraftCommand(tasks, null, null))).Value);
    }

    [Fact]
    public async Task Permissions_and_ownership_through_handlers()
    {
        await using var h = new Harness();
        var id = (await h.Send(new CreateDictionaryCommand("Projects", "P", null, null, null))).Value.Id;

        var grant = await h.Send(new GrantPermissionCommand(id, PrincipalType.User, "u2", [DictionaryRightName.EditEntries, DictionaryRightName.ReadDraft]));
        Assert.True(grant.IsSuccess);
        Assert.True((await h.Send(new RevokePermissionCommand(id, PrincipalType.User, "u2"))).IsSuccess);

        Assert.Equal(ErrorType.NotFound, (await h.Send(new TransferOwnershipCommand(Guid.NewGuid(), "x"))).Error!.Type);
        Assert.True((await h.Send(new TransferOwnershipCommand(id, "new-owner"))).IsSuccess);
        Assert.Equal("new-owner", h.Dictionaries.Items.Single().OwnerUserId);

        // Poprzedni właściciel nie ma już żadnych praw.
        Assert.Equal(ErrorType.Forbidden, (await h.Send(new GrantPermissionCommand(id, PrincipalType.User, "u3", [DictionaryRightName.ReadDraft]))).Error!.Type);
    }

    [Fact]
    public async Task Token_access_can_be_configured_per_dictionary()
    {
        await using var h = new Harness();
        var created = (await h.Send(new CreateDictionaryCommand("Projects", "P", null, App, null))).Value;
        var tokenId = created.GeneratedApiToken!.Id;
        var other = Guid.NewGuid();

        var grant = await h.Send(new GrantTokenAccessCommand(created.Id, App, [ApiTokenRightName.ReadPublished, ApiTokenRightName.ReadDraft]));
        Assert.True(grant.IsSuccess);
        Assert.Equal(ApiTokenRights.ReadPublished | ApiTokenRights.ReadDraft, h.Dictionaries.Items.Single().GetTokenRights(tokenId));

        Assert.Equal(ErrorType.NotFound, (await h.Send(new GrantTokenAccessCommand(created.Id, other, [ApiTokenRightName.ReadPublished]))).Error!.Type);

        Assert.True((await h.Send(new RevokeTokenAccessCommand(created.Id, tokenId))).IsSuccess);
        Assert.Equal(ApiTokenRights.None, h.Dictionaries.Items.Single().GetTokenRights(tokenId));
    }

    [Fact]
    public async Task Api_token_can_be_regenerated_and_revoked_by_authorized_users()
    {
        await using var h = new Harness();
        var created = (await h.Send(new CreateDictionaryCommand("Projects", "P", null, App, null))).Value;
        var first = created.GeneratedApiToken!;

        var regenerated = await h.Send(new RegenerateApiTokenCommand(App));
        Assert.Equal(first.Id, regenerated.Value.Id);
        Assert.NotEqual(first.PlainTextToken, regenerated.Value.PlainTextToken);

        Assert.True((await h.Send(new RevokeApiTokenCommand(App))).IsSuccess);
        Assert.False(h.Tokens.Items.Single().IsActive);

        // Nowa aplikacja bez tokenu: regeneracja tworzy token (twórca słownika ma ManageApiTokens).
        var otherApp = Guid.NewGuid();
        Assert.Equal(ErrorType.NotFound, (await h.Send(new RevokeApiTokenCommand(otherApp))).Error!.Type);
        h.User.UserId = "stranger";
        Assert.Equal(ErrorType.Forbidden, (await h.Send(new RegenerateApiTokenCommand(otherApp))).Error!.Type);
        Assert.Equal(ErrorType.Forbidden, (await h.Send(new RegenerateApiTokenCommand(App))).Error!.Type);
        Assert.Equal(ErrorType.Forbidden, (await h.Send(new RevokeApiTokenCommand(App))).Error!.Type);

        h.User.UserId = TestData.Owner;
        h.Tokens.Items.Clear();
        var fresh = await h.Send(new RegenerateApiTokenCommand(App));
        Assert.True(fresh.IsSuccess);
        Assert.Single(h.Tokens.Items);
    }

    [Fact]
    public async Task Concurrency_conflict_becomes_conflict_error()
    {
        await using var h = new Harness();
        h.UnitOfWork.ThrowOnSave = new ConcurrencyConflictException("conflict");
        var result = await h.Send(new CreateDictionaryCommand("Projects", "P", null, null, null));
        Assert.Equal("concurrency", result.Error!.Code);
    }
}
