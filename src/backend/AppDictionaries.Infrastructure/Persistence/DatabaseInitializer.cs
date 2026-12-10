using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AppDictionaries.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    /// <summary>
    /// InMemory: tworzy model i (opcjonalnie) dane demo. SqlServer: stosuje migracje, jeśli <c>MigrateOnStartup</c>.
    /// </summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var options = sp.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        var db = sp.GetRequiredService<DictionariesDbContext>();
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseInitializer));

        if (options.Provider == DatabaseProvider.InMemory)
        {
            logger.LogWarning("Baza danych: tryb InMemory – dane nie są trwałe i znikną po restarcie.");
            await db.Database.EnsureCreatedAsync(cancellationToken);
            if (options.SeedDemoData)
            {
                await DemoDataSeeder.SeedAsync(db, options.DemoOwnerUserId, sp.GetRequiredService<TimeProvider>(), logger, cancellationToken);
            }
        }
        else if (options.MigrateOnStartup)
        {
            await db.Database.MigrateAsync(cancellationToken);
        }
    }
}
