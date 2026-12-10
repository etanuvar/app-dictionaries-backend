using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AppDictionaries.IntegrationTests.Infrastructure;
using static AppDictionaries.IntegrationTests.Infrastructure.GraphQLClient;

namespace AppDictionaries.IntegrationTests;

public sealed class RestApiTests(ApiFactory factory)
{
    [Fact]
    public async Task App_dictionary_gets_default_token_that_reads_published_version_with_etag()
    {
        var owner = factory.UserClient("rest-owner");
        var app = Guid.NewGuid();
        var code = UniqueCode("Rest");
        var created = await DictionaryScenario.CreateWithTokenAsync(owner, code, parentModuleId: app);
        Assert.NotNull(created.PlainTextToken);
        await DictionaryScenario.UpsertEntryAsync(owner, created.Id, "A");
        await DictionaryScenario.PublishAsync(owner, created.Id);
        await DictionaryScenario.UpsertEntryAsync(owner, created.Id, "B"); // draft nie jest widoczny bez ReadDraft

        var service = factory.ApiTokenClient(created.PlainTextToken!);
        var url = $"/api/v1/dictionaries/{code}?parentModuleId={app}";
        var response = await service.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("1.0.0", body.GetProperty("version").GetString());
        Assert.Single(body.GetProperty("entries").EnumerateArray());

        var etag = response.Headers.ETag!;
        var conditional = new HttpRequestMessage(HttpMethod.Get, url);
        conditional.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(etag.Tag));
        Assert.Equal(HttpStatusCode.NotModified, (await service.SendAsync(conditional)).StatusCode);

        // Domyślnie tylko ReadPublished: bez wersji archiwalnych i draftu.
        Assert.Equal(HttpStatusCode.NotFound, (await service.GetAsync($"/api/v1/dictionaries/{code}/versions/1.0.0?parentModuleId={app}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await service.GetAsync($"/api/v1/dictionaries/{code}/draft?parentModuleId={app}")).StatusCode);

        var list = await service.GetFromJsonAsync<JsonElement>($"/api/v1/dictionaries?parentModuleId={app}");
        Assert.Equal(code, Assert.Single(list.EnumerateArray()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Token_rights_are_configured_per_dictionary()
    {
        var owner = factory.UserClient("token-owner");
        var app = Guid.NewGuid();
        var code = UniqueCode("Tok");
        var created = await DictionaryScenario.CreateWithTokenAsync(owner, code, parentModuleId: app);
        await DictionaryScenario.UpsertEntryAsync(owner, created.Id, "A");
        await DictionaryScenario.PublishAsync(owner, created.Id);
        await DictionaryScenario.UpsertEntryAsync(owner, created.Id, "B");
        await DictionaryScenario.PublishAsync(owner, created.Id);
        await DictionaryScenario.UpsertEntryAsync(owner, created.Id, "C");

        var grant = await DictionaryScenario.GrantTokenAccessAsync(owner, created.Id, app, "READ_PUBLISHED", "READ_VERSIONS", "READ_DRAFT");
        Assert.True(grant.Data("grantTokenAccess").GetBoolean());

        var service = factory.ApiTokenClient(created.PlainTextToken!);
        var old = await service.GetFromJsonAsync<JsonElement>($"/api/v1/dictionaries/{code}/versions/1.0.0?parentModuleId={app}");
        Assert.Single(old.GetProperty("entries").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await service.GetAsync($"/api/v1/dictionaries/{code}/versions/9.9.9?parentModuleId={app}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await service.GetAsync($"/api/v1/dictionaries/{code}/versions/abc?parentModuleId={app}")).StatusCode);

        var draftResponse = await service.GetAsync($"/api/v1/dictionaries/{code}/draft?parentModuleId={app}");
        Assert.Equal(HttpStatusCode.OK, draftResponse.StatusCode);
        Assert.Null(draftResponse.Headers.ETag);
        var draft = await draftResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, draft.GetProperty("entries").GetArrayLength());

        // Odebranie dostępu – token nie widzi już słownika aplikacji.
        var details = (await DictionaryScenario.DetailsAsync(owner, created.Id)).Data("dictionary");
        var tokenId = Assert.Single(details.GetProperty("tokenGrants").EnumerateArray()).GetProperty("apiTokenId").GetGuid();
        Assert.True((await owner.GraphQL(
            "mutation($input: RevokeTokenAccessInput!) { revokeTokenAccess(input: $input) }",
            new { input = new { dictionaryId = created.Id, apiTokenId = tokenId } })).Data("revokeTokenAccess").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await service.GetAsync($"/api/v1/dictionaries/{code}?parentModuleId={app}")).StatusCode);
    }

    [Fact]
    public async Task Every_token_reads_global_dictionaries_but_not_other_apps()
    {
        var owner = factory.UserClient("global-owner");
        var globalCode = UniqueCode("Glob");
        var global = await DictionaryScenario.CreateAsync(owner, globalCode);
        await DictionaryScenario.UpsertEntryAsync(owner, global, "PL");
        await DictionaryScenario.PublishAsync(owner, global);

        var otherApp = Guid.NewGuid();
        var otherCode = UniqueCode("Foreign");
        var other = await DictionaryScenario.CreateAsync(owner, otherCode, parentModuleId: otherApp);
        await DictionaryScenario.UpsertEntryAsync(owner, other, "X");
        await DictionaryScenario.PublishAsync(owner, other);

        var myApp = Guid.NewGuid();
        var mine = await DictionaryScenario.CreateWithTokenAsync(owner, UniqueCode("Mine"), parentModuleId: myApp);
        var service = factory.ApiTokenClient(mine.PlainTextToken!);

        Assert.Equal(HttpStatusCode.OK, (await service.GetAsync($"/api/v1/dictionaries/{globalCode}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await service.GetAsync($"/api/v1/dictionaries/{globalCode}/versions/1.0.0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await service.GetAsync($"/api/v1/dictionaries/{globalCode}/draft")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await service.GetAsync($"/api/v1/dictionaries/{otherCode}?parentModuleId={otherApp}")).StatusCode);

        var globals = await service.GetFromJsonAsync<JsonElement>("/api/v1/dictionaries");
        Assert.Contains(globals.EnumerateArray(), d => d.GetProperty("code").GetString() == globalCode);
        Assert.Empty((await service.GetFromJsonAsync<JsonElement>($"/api/v1/dictionaries?parentModuleId={otherApp}")).EnumerateArray());
    }

    [Fact]
    public async Task Regenerated_or_revoked_token_stops_working()
    {
        var owner = factory.UserClient("regen-owner");
        var app = Guid.NewGuid();
        var created = await DictionaryScenario.CreateWithTokenAsync(owner, UniqueCode("Regen"), parentModuleId: app);
        var oldToken = created.PlainTextToken!;

        var newToken = await DictionaryScenario.RegenerateTokenAsync(owner, app);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.ApiTokenClient(oldToken).GetAsync("/api/v1/dictionaries")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await factory.ApiTokenClient(newToken).GetAsync("/api/v1/dictionaries")).StatusCode);

        var tokens = (await owner.GraphQL("query($m: UUID) { apiTokens(parentModuleId: $m) { parentModuleId regeneratedAt revokedAt } }", new { m = app }))
            .Data("apiTokens");
        Assert.NotEqual(JsonValueKind.Null, Assert.Single(tokens.EnumerateArray()).GetProperty("regeneratedAt").ValueKind);

        Assert.True((await owner.GraphQL("mutation($m: UUID!) { revokeApiToken(parentModuleId: $m) }", new { m = app })).Data("revokeApiToken").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.ApiTokenClient(newToken).GetAsync("/api/v1/dictionaries")).StatusCode);

        var stranger = factory.UserClient("token-stranger");
        Assert.Equal("forbidden", (await stranger.GraphQL("mutation($m: UUID!) { regenerateApiToken(parentModuleId: $m) { id } }", new { m = app })).ErrorCode());
    }

    [Fact]
    public async Task Requests_without_valid_token_are_rejected()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/v1/dictionaries")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.ApiTokenClient("bad.token").GetAsync("/api/v1/dictionaries")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.ApiTokenClient("nodot").GetAsync("/api/v1/dictionaries")).StatusCode);

        // Użytkownik UI (JWT) nie korzysta z REST – to API jest dla usług.
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.UserClient("ui-user").GetAsync("/api/v1/dictionaries")).StatusCode);
    }

    [Fact]
    public async Task Child_entries_are_resolved_through_parent_entry()
    {
        var owner = factory.UserClient("rel-owner");
        var app = Guid.NewGuid();
        var process = Guid.NewGuid();
        var projectsCode = UniqueCode("Projects");
        var tasksCode = UniqueCode("Tasks");
        var projects = await DictionaryScenario.CreateWithTokenAsync(owner, projectsCode, parentModuleId: app);
        var p1 = await DictionaryScenario.UpsertEntryAsync(owner, projects.Id, "P1");
        var p2 = await DictionaryScenario.UpsertEntryAsync(owner, projects.Id, "P2");
        await DictionaryScenario.PublishAsync(owner, projects.Id);

        var tasks = await DictionaryScenario.CreateAsync(owner, tasksCode, projects.Id, parentModuleId: app, moduleId: process);
        await DictionaryScenario.UpsertEntryAsync(owner, tasks, "T1", parentEntryKey: p1);
        await DictionaryScenario.UpsertEntryAsync(owner, tasks, "T2", parentEntryKey: p1);
        await DictionaryScenario.UpsertEntryAsync(owner, tasks, "T3", parentEntryKey: p2);
        await DictionaryScenario.PublishAsync(owner, tasks);

        var service = factory.ApiTokenClient(projects.PlainTextToken!);
        var q = $"?parentModuleId={app}"; // zakres słownika-rodzica; dziecko szukane po relacji
        var children = await service.GetFromJsonAsync<JsonElement>($"/api/v1/dictionaries/{projectsCode}/entries/P1/children/{tasksCode}{q}");
        Assert.Equal(new[] { "T1", "T2" }, children.EnumerateArray().Select(e => e.GetProperty("code").GetString()).ToArray());
        Assert.All(children.EnumerateArray(), e => Assert.Equal("P1", e.GetProperty("parentCode").GetString()));

        var tasksDto = await service.GetFromJsonAsync<JsonElement>($"/api/v1/dictionaries/{tasksCode}?parentModuleId={app}&moduleId={process}");
        Assert.Equal(projectsCode, tasksDto.GetProperty("parentDictionaryCode").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await service.GetAsync($"/api/v1/dictionaries/{projectsCode}/entries/NOPE/children/{tasksCode}{q}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await service.GetAsync($"/api/v1/dictionaries/{projectsCode}/entries/P1/children/NOPE{q}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await service.GetAsync($"/api/v1/dictionaries/NOPE/entries/P1/children/{tasksCode}{q}")).StatusCode);
    }

    [Fact]
    public async Task Health_endpoint_is_available() =>
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/health")).StatusCode);
}
