using AppDictionaries.Application.Abstractions;
using AppDictionaries.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

[assembly: AssemblyFixture(typeof(AppDictionaries.IntegrationTests.Infrastructure.ApiFactory))]

namespace AppDictionaries.IntegrationTests.Infrastructure;

/// <summary>
/// Host API do testów integracyjnych – bez Dockera.
/// Domyślnie: EF Core InMemory + Hangfire InMemory (serwer Hangfire wyłączony, joby wołamy bezpośrednio).
/// Opcjonalnie: prawdziwy SQL Server (np. LocalDB) – ustaw zmienną środowiskową <c>DICTIONARIES_TEST_SQL</c>
/// na connection string, np. <c>Server=(localdb)\MSSQLLocalDB;Database=AppDictionariesTests;Trusted_Connection=True</c>.
/// JWT zastąpiony nagłówkami testowymi, mikroserwis uprawnień i źródło importu – stubami.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string SqlEnvironmentVariable = "DICTIONARIES_TEST_SQL";

    private static readonly string? SqlConnectionString = Environment.GetEnvironmentVariable(SqlEnvironmentVariable);

    public static bool UsesSqlServer => !string.IsNullOrWhiteSpace(SqlConnectionString);

    public StubPermissionService Permissions { get; } = new();
    public StubImportProvider ImportProvider { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        if (UsesSqlServer)
        {
            builder.UseSetting("Database:Provider", "SqlServer");
            builder.UseSetting("ConnectionStrings:Dictionaries", SqlConnectionString);
        }
        else
        {
            builder.UseSetting("Database:Provider", "InMemory");
            builder.UseSetting("Database:InMemoryName", $"tests-{Guid.NewGuid():N}");
        }

        builder.UseSetting("Database:MigrateOnStartup", "false");
        builder.UseSetting("Database:SeedDemoData", "false");
        builder.UseSetting("Hangfire:ServerEnabled", "false");
        builder.UseSetting("Auth:Authority", "https://idp.test");

        builder.ConfigureTestServices(services =>
        {
            // Schemat "Bearer" obsługiwany przez handler testowy (nagłówki X-Test-*).
            services.Configure<AuthenticationOptions>(o =>
                o.SchemeMap[JwtBearerDefaults.AuthenticationScheme].HandlerType = typeof(TestAuthHandler));

            services.RemoveAll<IPermissionServiceClient>();
            services.AddSingleton<IPermissionServiceClient>(Permissions);
            services.AddSingleton<IDictionaryImportProvider>(ImportProvider);
        });
    }

    public async ValueTask InitializeAsync()
    {
        if (UsesSqlServer)
        {
            await using var scope = Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<DictionariesDbContext>().Database;
            await db.EnsureDeletedAsync();
            await db.EnsureCreatedAsync();
        }
        else
        {
            _ = Services; // start hosta – InMemory tworzy model przy starcie (Program.cs)
        }
    }

    public HttpClient UserClient(string userId = "alice", params Guid[] groups)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserHeader, userId);
        if (groups.Length > 0)
        {
            client.DefaultRequestHeaders.Add(TestAuthHandler.GroupsHeader, string.Join(',', groups));
        }

        return client;
    }

    public HttpClient ApiTokenClient(string apiToken)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", apiToken);
        return client;
    }
}
