using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AppDictionaries.Infrastructure.Persistence;
using AppDictionaries.IntegrationTests.Infrastructure;
using Hangfire.AspNetCore;
using Hangfire.Logging;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AppDictionaries.IntegrationTests;

/// <summary>Tryb „bez bazy”: Database:Provider=InMemory + SeedDemoData – tak jak w appsettings.Development.json.</summary>
public sealed class DemoDataTests(ApiFactory factory)
{
    [Fact]
    public async Task InMemory_mode_with_demo_data_works_end_to_end()
    {
        if (ApiFactory.UsesSqlServer)
        {
            return; // scenariusz dotyczy wyłącznie trybu InMemory
        }

        await using var demo = factory.WithWebHostBuilder(b => b
            .UseSetting("Database:InMemoryName", $"demo-{Guid.NewGuid():N}")
            .UseSetting("Database:SeedDemoData", "true")
            .UseSetting("Database:DemoOwnerUserId", "demo-user"));

        var user = demo.CreateClient();

        // Hangfire trzyma logger statycznie: start drugiego hosta go podmienia, a po jego zamknięciu zostałby usunięty LoggerFactory.
        LogProvider.SetCurrentLogProvider(new AspNetCoreLogProvider(factory.Services.GetRequiredService<ILoggerFactory>()));

        user.DefaultRequestHeaders.Add(TestAuthHandler.UserHeader, "demo-user");

        var list = (await user.GraphQL("{ dictionaries { code ownerUserId publishedVersion } }")).Data("dictionaries");
        var codes = list.EnumerateArray().Select(d => d.GetProperty("code").GetString()).Order().ToArray();
        Assert.Equal(new[] { "Countries", "Projects", "Tasks" }, codes);
        Assert.All(list.EnumerateArray(), d => Assert.Equal("demo-user", d.GetProperty("ownerUserId").GetString()));

        // Token demo jest tylko w logu – właściciel może wygenerować nową wartość.
        var token = (await user.GraphQL(
            "mutation($m: UUID!) { regenerateApiToken(parentModuleId: $m) { plainTextToken } }",
            new { m = DemoDataSeeder.DemoApplicationId })).Data("regenerateApiToken").GetProperty("plainTextToken").GetString()!;

        var service = demo.CreateClient();
        service.DefaultRequestHeaders.Add("X-Api-Key", token);
        var app = DemoDataSeeder.DemoApplicationId;
        var tasks = await service.GetFromJsonAsync<JsonElement>($"/api/v1/dictionaries/Projects/entries/P-001/children/Tasks?parentModuleId={app}");
        Assert.Equal(2, tasks.GetArrayLength());

        var draft = await service.GetAsync($"/api/v1/dictionaries/Tasks/draft?parentModuleId={app}&moduleId={DemoDataSeeder.DemoProcessId}");
        Assert.Equal(HttpStatusCode.OK, draft.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await service.GetAsync("/api/v1/dictionaries/Countries")).StatusCode);
    }
}
