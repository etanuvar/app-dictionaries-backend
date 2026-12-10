using System.Net;
using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Infrastructure.Permissions;
using AppDictionaries.IntegrationTests.Infrastructure;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AppDictionaries.IntegrationTests;

/// <summary>Klient mikroserwisu uprawnień na podstawionym HttpMessageHandler (bez prawdziwego serwisu).</summary>
public sealed class PermissionServiceClientTests : IDisposable
{
    private static readonly Guid ModuleId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SubModuleId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly MemoryCache _cache = new(new MemoryCacheOptions());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _cache.Dispose();

    private static PermissionServiceOptions Configured() => new() { Enabled = true, BaseUrl = new Uri("https://permissions.test/") };

    private PermissionServiceClient Client(StubHttpMessageHandler http, PermissionServiceOptions options, string? accessToken = null, string userId = "alice") =>
        new(http.CreateClient("permissions"), new TestUser(userId, accessToken), _cache, Options.Create(options), NullLogger<PermissionServiceClient>.Instance);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Disabled_client_returns_configured_answer_without_request(bool allowed)
    {
        var http = StubHttpMessageHandler.Unavailable();
        var options = Configured();
        options.Enabled = false;
        options.AllowedWhenDisabled = allowed;
        options.AllowAllWhenNotConfigured = !allowed; // nie może mieć wpływu
        var client = Client(http, options);

        Assert.Equal(allowed, await client.CanCreateDictionaryAsync(DictionaryScope.Global, Ct));
        Assert.Equal(allowed, await client.IsAdministratorAsync(ModuleId, Ct));
        Assert.Empty(http.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Enabled_client_without_base_url_uses_not_configured_answer(bool allowed)
    {
        var http = StubHttpMessageHandler.Unavailable();
        var client = Client(http, new PermissionServiceOptions { Enabled = true, AllowAllWhenNotConfigured = allowed, AllowedWhenDisabled = !allowed });

        Assert.Equal(allowed, await client.IsAdministratorAsync(null, Ct));
        Assert.Empty(http.Requests);
    }

    [Theory]
    [InlineData("""{"allowed":true}""", true)]
    [InlineData("""{"allowed":false}""", false)]
    public async Task Answer_of_service_is_returned_and_cached(string body, bool expected)
    {
        var http = StubHttpMessageHandler.Json(body);
        var client = Client(http, Configured());

        Assert.Equal(expected, await client.IsAdministratorAsync(ModuleId, Ct));
        Assert.Equal(expected, await client.IsAdministratorAsync(ModuleId, Ct));

        var request = Assert.Single(http.Requests);
        Assert.Equal($"https://permissions.test/api/permissions/is-administrator?moduleId={ModuleId}", request.RequestUri!.AbsoluteUri);
        Assert.Null(request.Headers.Authorization);
    }

    [Fact]
    public async Task Cache_is_separate_per_user_and_scope()
    {
        var http = StubHttpMessageHandler.Json("""{"allowed":true}""");
        var scope = DictionaryScope.Create(ModuleId, SubModuleId);

        await Client(http, Configured()).CanCreateDictionaryAsync(scope, Ct);
        await Client(http, Configured()).CanCreateDictionaryAsync(DictionaryScope.Global, Ct);
        await Client(http, Configured(), userId: "bob").CanCreateDictionaryAsync(scope, Ct);

        Assert.Equal(3, http.Requests.Count);
        Assert.Equal(
            $"https://permissions.test/api/permissions/can-create-dictionary?parentModuleId={ModuleId}&moduleId={SubModuleId}",
            http.Requests[0].RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Server_error_denies_access_and_is_not_cached()
    {
        // Treść mówi „wolno”, ale status 500 ma pierwszeństwo.
        var http = StubHttpMessageHandler.Json("""{"allowed":true}""", HttpStatusCode.InternalServerError);
        var client = Client(http, Configured());

        Assert.False(await client.CanCreateDictionaryAsync(DictionaryScope.Global, Ct));
        Assert.False(await client.CanCreateDictionaryAsync(DictionaryScope.Global, Ct));
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task Unavailable_service_denies_access()
    {
        var options = Configured();
        options.AllowedWhenDisabled = true;
        options.AllowAllWhenNotConfigured = true;

        Assert.False(await Client(StubHttpMessageHandler.Unavailable(), options).IsAdministratorAsync(null, Ct));
    }

    [Fact]
    public async Task User_access_token_is_forwarded_as_bearer()
    {
        var http = StubHttpMessageHandler.Json("""{"allowed":true}""");

        await Client(http, Configured(), accessToken: "user-token").IsAdministratorAsync(null, Ct);

        Assert.Equal("Bearer user-token", Assert.Single(http.Requests).Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task Modules_are_empty_when_disabled_or_not_configured()
    {
        var http = StubHttpMessageHandler.Unavailable();
        var disabled = Configured();
        disabled.Enabled = false;

        Assert.Empty(await Client(http, disabled).GetModulesAsync(Ct));
        Assert.Empty(await Client(http, new PermissionServiceOptions()).GetModulesAsync(Ct));
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task Modules_with_submodules_are_returned_and_cached()
    {
        var http = StubHttpMessageHandler.Json(
            $$"""[{"id":"{{ModuleId}}","name":"Aplikacja","subModules":[{"id":"{{SubModuleId}}","name":"Proces"}]}]""");
        var client = Client(http, Configured(), accessToken: "user-token");

        var module = Assert.Single(await client.GetModulesAsync(Ct));
        Assert.Equal((ModuleId, "Aplikacja"), (module.Id, module.Name));
        Assert.Equal(new PermissionSubModule(SubModuleId, "Proces"), Assert.Single(module.SubModules));

        Assert.Single(await client.GetModulesAsync(Ct));
        var request = Assert.Single(http.Requests);
        Assert.Equal("https://permissions.test/api/permissions/modules", request.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer user-token", request.Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task Modules_are_empty_when_service_fails()
    {
        Assert.Empty(await Client(StubHttpMessageHandler.Json("[]", HttpStatusCode.InternalServerError), Configured()).GetModulesAsync(Ct));
        Assert.Empty(await Client(StubHttpMessageHandler.Unavailable(), Configured()).GetModulesAsync(Ct));
    }

    private sealed record TestUser(string UserId, string? AccessToken) : ICurrentUser
    {
        public string? UserName => UserId;
        public IReadOnlyCollection<Guid> GroupIds => [];
    }
}
