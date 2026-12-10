using AppDictionaries.Application.Abstractions;
using AppDictionaries.Application.Imports;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AppDictionaries.Infrastructure.Imports;

/// <summary>
/// Zadanie Hangfire synchronizujące jeden słownik importowany.
/// <see cref="DisableConcurrentExecutionAttribute"/> chroni przed równoległym importem tego samego źródła (także przy wielu instancjach).
/// </summary>
public sealed class ImportJob(IServiceScopeFactory scopeFactory, TimeProvider clock, ILogger<ImportJob> logger)
{
    [DisableConcurrentExecution(timeoutInSeconds: 600)]
    [AutomaticRetry(Attempts = 0)]
    public async Task RunAsync(Guid importSourceId, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var status = await scope.ServiceProvider.GetRequiredService<ImportSyncService>().RunAsync(importSourceId, cancellationToken);
            logger.LogInformation("Import {ImportSourceId} finished with {Status}", importSourceId, status);
        }
        catch (ImportFailedException ex)
        {
            await RecordFailureAsync(importSourceId, ex.Message, cancellationToken);
        }
        catch (InvalidOperationException ex)
        {
            // Źródło usunięte – zadanie zostanie wyrejestrowane przy następnym starcie / konfiguracji.
            logger.LogWarning(ex, "Import source {ImportSourceId} cannot be run", importSourceId);
        }
    }

    private async Task RecordFailureAsync(Guid importSourceId, string error, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var sources = scope.ServiceProvider.GetRequiredService<IImportSourceRepository>();
        var source = await sources.GetAsync(importSourceId, cancellationToken);
        if (source is null)
        {
            return;
        }

        var run = source.StartRun(clock.GetUtcNow());
        sources.AddRun(run);
        source.Fail(run, error, clock.GetUtcNow());
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
    }
}
