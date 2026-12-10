using System.Net.Http.Json;
using System.Text.Json;
using AppDictionaries.IntegrationTests.Infrastructure;
using static AppDictionaries.IntegrationTests.Infrastructure.GraphQLClient;

namespace AppDictionaries.IntegrationTests;

public sealed class GraphQLTests(ApiFactory factory)
{
    [Fact]
    public async Task Owner_can_create_edit_publish_and_see_history()
    {
        var client = factory.UserClient("alice");
        var id = await DictionaryScenario.CreateAsync(client, UniqueCode("Projects"));
        var key = await DictionaryScenario.UpsertEntryAsync(client, id, "P1");
        await DictionaryScenario.UpsertEntryAsync(client, id, "P2");
        Assert.Equal("1.0.0", await DictionaryScenario.PublishAsync(client, id));

        await DictionaryScenario.UpsertEntryAsync(client, id, "P1", key, label: "Zmieniona");
        var details = (await DictionaryScenario.DetailsAsync(client, id)).Data("dictionary");

        Assert.Equal("1.0.0", details.GetProperty("summary").GetProperty("publishedVersion").GetString());
        Assert.True(details.GetProperty("summary").GetProperty("hasDraft").GetBoolean());
        Assert.Equal("PATCH", details.GetProperty("requiredBump").GetString());
        Assert.Equal(2, details.GetProperty("published").GetProperty("entries").GetArrayLength());
        Assert.True(details.GetProperty("isOwner").GetBoolean());
        Assert.Equal("alice", details.GetProperty("summary").GetProperty("ownerUserId").GetString());
        Assert.Contains("MANAGE_PERMISSIONS", details.GetProperty("myRights").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal(0, details.GetProperty("permissions").GetArrayLength()); // właściciel nie potrzebuje wpisu uprawnień

        Assert.Equal("1.0.1", await DictionaryScenario.PublishAsync(client, id));

        var history = (await client.GraphQL(
            "query($id: UUID!) { dictionaryHistory(dictionaryId: $id, first: 3) { items { eventType userId } nextCursor } }",
            new { id })).Data("dictionaryHistory");
        Assert.Equal(3, history.GetProperty("items").GetArrayLength());
        Assert.Equal("DictionaryVersionPublished", history.GetProperty("items")[0].GetProperty("eventType").GetString());
        Assert.Equal("alice", history.GetProperty("items")[0].GetProperty("userId").GetString());

        var cursor = history.GetProperty("nextCursor").GetInt64();
        var page2 = (await client.GraphQL(
            "query($id: UUID!, $after: Long) { dictionaryHistory(dictionaryId: $id, first: 50, after: $after) { items { eventType } nextCursor } }",
            new { id, after = cursor })).Data("dictionaryHistory");
        Assert.Equal("DictionaryCreated", page2.GetProperty("items").EnumerateArray().Last().GetProperty("eventType").GetString());
        Assert.Equal(JsonValueKind.Null, page2.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task Other_users_cannot_edit_and_do_not_see_draft_or_history()
    {
        var owner = factory.UserClient("bob");
        var id = await DictionaryScenario.CreateAsync(owner, UniqueCode("Secret"));
        await DictionaryScenario.UpsertEntryAsync(owner, id, "A");

        var stranger = factory.UserClient("mallory");
        var edit = await stranger.GraphQL(
            "mutation($id: UUID!) { createDraft(dictionaryId: $id) }", new { id });
        Assert.Equal("forbidden", edit.ErrorCode());

        var details = (await DictionaryScenario.DetailsAsync(stranger, id)).Data("dictionary");
        Assert.Equal(JsonValueKind.Null, details.GetProperty("draft").ValueKind);
        Assert.False(details.GetProperty("isOwner").GetBoolean());
        Assert.Equal(0, details.GetProperty("permissions").GetArrayLength());
        Assert.Equal(0, details.GetProperty("tokenGrants").GetArrayLength());

        var history = (await stranger.GraphQL(
            "query($id: UUID!) { dictionaryHistory(dictionaryId: $id) { items { eventType } } }", new { id })).Data("dictionaryHistory");
        Assert.Equal(0, history.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Group_permissions_grant_access()
    {
        var group = Guid.NewGuid();
        var owner = factory.UserClient("carol");
        var id = await DictionaryScenario.CreateAsync(owner, UniqueCode("Grp"));

        var grant = await owner.GraphQL(
            "mutation($input: GrantPermissionInput!) { grantPermission(input: $input) }",
            new { input = new { dictionaryId = id, principalType = "GROUP", principalId = group.ToString(), rights = new[] { "READ_DRAFT", "EDIT_ENTRIES" } } });
        Assert.True(grant.Data("grantPermission").GetBoolean());

        var member = factory.UserClient("dave", group);
        await DictionaryScenario.UpsertEntryAsync(member, id, "FromGroup");

        var publish = await member.GraphQL(
            "mutation($input: PublishDraftInput!) { publishDraft(input: $input) }", new { input = new { dictionaryId = id } });
        Assert.Equal("forbidden", publish.ErrorCode());

        var revoke = await owner.GraphQL(
            "mutation($input: RevokePermissionInput!) { revokePermission(input: $input) }",
            new { input = new { dictionaryId = id, principalType = "GROUP", principalId = group.ToString() } });
        Assert.True(revoke.Data("revokePermission").GetBoolean());
    }

    [Fact]
    public async Task Metadata_relations_list_archive_and_errors()
    {
        var client = factory.UserClient("erin");
        var parentCode = UniqueCode("Parent");
        var parent = await DictionaryScenario.CreateAsync(client, parentCode);
        var child = await DictionaryScenario.CreateAsync(client, UniqueCode("Child"));

        Assert.True((await client.GraphQL(
            "mutation($id: UUID!, $p: UUID) { setParentDictionary(dictionaryId: $id, parentDictionaryId: $p) }",
            new { id = child, p = parent })).Data("setParentDictionary").GetBoolean());

        var cycle = await client.GraphQL(
            "mutation($id: UUID!, $p: UUID) { setParentDictionary(dictionaryId: $id, parentDictionaryId: $p) }",
            new { id = parent, p = child });
        Assert.Equal("relation.cycle", cycle.ErrorCode());

        Assert.True((await client.GraphQL(
            "mutation($input: UpdateDictionaryMetadataInput!) { updateDictionaryMetadata(input: $input) }",
            new { input = new { dictionaryId = parent, name = "Nowa nazwa", description = "Opis" } })).Data("updateDictionaryMetadata").GetBoolean());

        var details = (await DictionaryScenario.DetailsAsync(client, parent)).Data("dictionary");
        Assert.Equal(1, details.GetProperty("children").GetArrayLength());

        var list = (await client.GraphQL(
            "query($s: String) { dictionaries(search: $s) { id name scopeKind } }", new { s = parentCode })).Data("dictionaries");
        Assert.Equal("Nowa nazwa", Assert.Single(list.EnumerateArray()).GetProperty("name").GetString());

        Assert.True((await client.GraphQL("mutation($id: UUID!) { archiveDictionary(dictionaryId: $id) }", new { id = child }))
            .Data("archiveDictionary").GetBoolean());
        var archivedList = (await client.GraphQL("query($s: String) { dictionaries(search: $s) { id } }", new { s = "Child_" })).Data("dictionaries");
        Assert.DoesNotContain(archivedList.EnumerateArray(), e => e.GetProperty("id").GetGuid() == child);

        var duplicate = await client.GraphQL(
            "mutation($input: CreateDictionaryInput!) { createDictionary(input: $input) { id } }",
            new { input = new { code = parentCode, name = "dup" } });
        Assert.Equal("dictionary.code_duplicate", duplicate.ErrorCode());

        var missing = (await DictionaryScenario.DetailsAsync(client, Guid.NewGuid())).Data("dictionary");
        Assert.Equal(JsonValueKind.Null, missing.ValueKind);
    }

    [Fact]
    public async Task Draft_discard_remove_entry_and_ownership_transfer()
    {
        var client = factory.UserClient("frank");
        var id = await DictionaryScenario.CreateAsync(client, UniqueCode("Draft"));
        var a = await DictionaryScenario.UpsertEntryAsync(client, id, "A");
        await DictionaryScenario.PublishAsync(client, id);

        Assert.NotEqual(Guid.Empty, (await client.GraphQL("mutation($id: UUID!) { createDraft(dictionaryId: $id) }", new { id })).Data("createDraft").GetGuid());
        Assert.True((await client.GraphQL("mutation($id: UUID!, $k: UUID!) { removeEntry(dictionaryId: $id, entryKey: $k) }", new { id, k = a }))
            .Data("removeEntry").GetBoolean());
        Assert.True((await client.GraphQL("mutation($id: UUID!) { discardDraft(dictionaryId: $id) }", new { id })).Data("discardDraft").GetBoolean());

        const string transfer = "mutation($input: TransferOwnershipInput!) { transferOwnership(input: $input) }";
        Assert.Equal("owner.only_owner", (await factory.UserClient("not-owner").GraphQL(
            transfer, new { input = new { dictionaryId = id, newOwnerUserId = "not-owner" } })).ErrorCode());
        Assert.True((await client.GraphQL(transfer, new { input = new { dictionaryId = id, newOwnerUserId = "grace" } })).Data("transferOwnership").GetBoolean());

        var newOwner = (await DictionaryScenario.DetailsAsync(factory.UserClient("grace"), id)).Data("dictionary");
        Assert.True(newOwner.GetProperty("isOwner").GetBoolean());
        Assert.Equal("forbidden", (await client.GraphQL("mutation($id: UUID!) { createDraft(dictionaryId: $id) }", new { id })).ErrorCode());

        var history = (await client.GraphQL(
            "query($id: UUID!) { dictionaryHistory(dictionaryId: $id, first: 1) { items { eventType } } }", new { id }));
        Assert.Equal(0, history.Data("dictionaryHistory").GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Anonymous_and_denied_creation_are_rejected()
    {
        var anonymous = factory.CreateClient();
        var response = await anonymous.PostAsJsonAsync("/graphql", new { query = "{ dictionaries { id } }" });
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.TryGetProperty("errors", out _));

        factory.Permissions.Allowed = false;
        try
        {
            var denied = await factory.UserClient("gina").GraphQL(
                "mutation($input: CreateDictionaryInput!) { createDictionary(input: $input) { id } }",
                new { input = new { code = UniqueCode("Denied"), name = "x" } });
            Assert.Equal("forbidden", denied.ErrorCode());
        }
        finally
        {
            factory.Permissions.Allowed = true;
        }
    }

    [Fact]
    public async Task Token_grants_are_visible_and_editable_in_dictionary()
    {
        var owner = factory.UserClient("henry");
        var app = Guid.NewGuid();
        var created = await DictionaryScenario.CreateWithTokenAsync(owner, UniqueCode("Grants"), parentModuleId: app);
        Assert.NotNull(created.PlainTextToken);

        var details = (await DictionaryScenario.DetailsAsync(owner, created.Id)).Data("dictionary");
        var grant = Assert.Single(details.GetProperty("tokenGrants").EnumerateArray());
        Assert.Equal(app, grant.GetProperty("parentModuleId").GetGuid());
        Assert.True(grant.GetProperty("isActive").GetBoolean());
        Assert.Equal(new[] { "READ_PUBLISHED" }, grant.GetProperty("rights").EnumerateArray().Select(r => r.GetString()).ToArray());

        Assert.True((await DictionaryScenario.GrantTokenAccessAsync(owner, created.Id, app, "READ_PUBLISHED", "READ_DRAFT")).Data("grantTokenAccess").GetBoolean());
        var unknownApp = await DictionaryScenario.GrantTokenAccessAsync(owner, created.Id, Guid.NewGuid(), "READ_PUBLISHED");
        Assert.Equal("apitoken.not_found", unknownApp.ErrorCode());

        // Użytkownik z ManageApiTokens (ale nie właściciel) może zarządzać dostępem tokenów.
        var group = Guid.NewGuid();
        await owner.GraphQL(
            "mutation($input: GrantPermissionInput!) { grantPermission(input: $input) }",
            new { input = new { dictionaryId = created.Id, principalType = "GROUP", principalId = group.ToString(), rights = new[] { "MANAGE_API_TOKENS" } } });
        var member = factory.UserClient("ivy", group);
        Assert.True((await DictionaryScenario.GrantTokenAccessAsync(member, created.Id, app, "READ_PUBLISHED")).Data("grantTokenAccess").GetBoolean());
        Assert.False(string.IsNullOrEmpty(await DictionaryScenario.RegenerateTokenAsync(member, app)));

        var second = await DictionaryScenario.CreateWithTokenAsync(owner, UniqueCode("Grants2"), parentModuleId: app);
        Assert.Null(second.PlainTextToken); // token aplikacji już istnieje – nie ujawniamy go ponownie
    }
}
