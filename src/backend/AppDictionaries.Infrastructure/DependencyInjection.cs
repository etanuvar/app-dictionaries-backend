using AppDictionaries.Application;
using AppDictionaries.Application.Abstractions;
using AppDictionaries.Infrastructure.Imports;
using AppDictionaries.Infrastructure.Permissions;
using AppDictionaries.Infrastructure.Persistence;
using Hangfire;
using Hangfire.InMemory;
using Hangfire.SqlServer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AppDictionaries.Infrastructure;

/// <summary>Gdzie trzymane są dane: prawdziwy MS SQL albo pamięć procesu (testy / uruchomienie bez bazy).</summary>
public enum DatabaseProvider
{
    SqlServer,
    InMemory,
}

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Przełącznik: <c>SqlServer</c> (domyślnie) lub <c>InMemory</c> – bez połączenia z bazą, dane giną po restarcie.</summary>
    public DatabaseProvider Provider { get; set; } = DatabaseProvider.SqlServer;

    /// <summary>Nazwa bazy w trybie InMemory (różne nazwy = odizolowane dane, np. w testach).</summary>
    public string InMemoryName { get; set; } = "AppDictionaries";

    /// <summary>Tylko SqlServer: zastosuj migracje EF przy starcie.</summary>
    public bool MigrateOnStartup { get; set; }

    /// <summary>Tylko InMemory: wypełnij przykładowymi słownikami.</summary>
    public bool SeedDemoData { get; set; }

    /// <summary>Właściciel słowników demo (UserId / claim <c>sub</c>).</summary>
    public string DemoOwnerUserId { get; set; } = "demo-user";
}

public sealed class HangfireOptions
{
    public const string SectionName = "Hangfire";

    /// <summary>Czy ta instancja wykonuje zadania (serwer Hangfire). Wyłącz np. w testach.</summary>
    public bool ServerEnabled { get; set; } = true;

    public int WorkerCount { get; set; } = 2;

    /// <summary>Panel /hangfire (domyślnie dostępny tylko z localhost).</summary>
    public bool DashboardEnabled { get; set; }
}

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var database = configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>() ?? new DatabaseOptions();
        var hangfire = configuration.GetSection(HangfireOptions.SectionName).Get<HangfireOptions>() ?? new HangfireOptions();
        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));
        services.Configure<HangfireOptions>(configuration.GetSection(HangfireOptions.SectionName));
        var connectionString = configuration.GetConnectionString("Dictionaries");

        services.AddDbContext<DictionariesDbContext>(options =>
        {
            if (database.Provider == DatabaseProvider.InMemory)
            {
                options.UseInMemoryDatabase(database.InMemoryName);
            }
            else
            {
                // Split query globalnie (Include wersji + wpisów + uprawnień) – działa też, gdy przełączymy się na InMemory.
                options.UseSqlServer(connectionString, sql => sql
                    .MigrationsHistoryTable("__EFMigrationsHistory", Schemas.Dictionaries)
                    .UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));
            }
        });

        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<DictionariesDbContext>());
        services.AddScoped<IDictionaryRepository, DictionaryRepository>();
        services.AddScoped<IImportSourceRepository, ImportSourceRepository>();
        services.AddScoped<IApiTokenRepository, ApiTokenRepository>();
        services.AddQueryHandlers(typeof(DependencyInjection).Assembly);

        services.AddMemoryCache();
        services.Configure<PermissionServiceOptions>(configuration.GetSection(PermissionServiceOptions.SectionName));
        services.AddHttpClient<IPermissionServiceClient, PermissionServiceClient>(c => c.Timeout = TimeSpan.FromSeconds(5));

        services.AddHttpClient(HttpJsonImportProvider.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddScoped<IDictionaryImportProvider, HttpJsonImportProvider>();
        services.AddScoped<IDictionaryImportProvider, SqlImportProvider>();
        services.AddScoped<Application.Imports.IImportSourcePreview, ImportSourcePreview>();

        // Data Protection chroni konfigurację źródeł importu. Klucze: katalog z DataProtection:KeysPath,
        // a gdy pusty – domyślna lokalizacja frameworka (zwykle profil użytkownika procesu; bez profilu klucze mogą żyć tylko w pamięci).
        var dataProtection = services.AddDataProtection().SetApplicationName("AppDictionaries");
        var keysPath = configuration["DataProtection:KeysPath"];
        if (!string.IsNullOrWhiteSpace(keysPath))
        {
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        }

        services.AddSingleton<ImportConfigurationProtector>();

        // Hangfire (LGPL-3.0, wersja open-source): magazyn zadań w tej samej bazie SQL albo w pamięci.
        services.AddHangfire(cfg =>
        {
            cfg.SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                .UseSimpleAssemblyNameTypeSerializer()
                .UseRecommendedSerializerSettings();
            if (database.Provider == DatabaseProvider.InMemory)
            {
                cfg.UseInMemoryStorage(new InMemoryStorageOptions());
            }
            else
            {
                cfg.UseSqlServerStorage(connectionString, new SqlServerStorageOptions { SchemaName = "hangfire", PrepareSchemaIfNecessary = true });
            }
        });

        if (hangfire.ServerEnabled)
        {
            services.AddHangfireServer(o => o.WorkerCount = hangfire.WorkerCount);
        }

        services.AddTransient<ImportJob>();
        services.AddSingleton<IImportScheduler, HangfireImportScheduler>();
        services.AddHostedService<ImportScheduleBootstrapper>();

        return services;
    }
}
