using AppDictionaries.Application.Abstractions;
using AppDictionaries.Infrastructure.Persistence;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AppDictionaries.Infrastructure.Imports;

/// <summary>Harmonogram importów jako recurring jobs Hangfire (id: <c>dictionary-import-{sourceId}</c>).</summary>
internal sealed class HangfireImportScheduler(IRecurringJobManager recurringJobs) : IImportScheduler
{
    internal static string JobId(Guid importSourceId) => $"dictionary-import-{importSourceId:N}";

    public void Schedule(Guid importSourceId, string cronExpression) =>
        recurringJobs.AddOrUpdate<ImportJob>(
            JobId(importSourceId),
            job => job.RunAsync(importSourceId, CancellationToken.None),
            cronExpression,
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });

    public void Unschedule(Guid importSourceId) => recurringJobs.RemoveIfExists(JobId(importSourceId));

    public void TriggerNow(Guid importSourceId) => recurringJobs.Trigger(JobId(importSourceId));
}

/// <summary>
/// Przy starcie odtwarza harmonogramy ze źródeł w bazie (potrzebne zwłaszcza przy magazynie Hangfire w pamięci).
/// </summary>
internal sealed class ImportScheduleBootstrapper(IServiceScopeFactory scopeFactory, ILogger<ImportScheduleBootstrapper> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DictionariesDbContext>();
        var scheduler = scope.ServiceProvider.GetRequiredService<IImportScheduler>();

        List<AppDictionaries.Domain.Imports.ImportSource> sources;
        try
        {
            sources = await db.ImportSources.AsNoTracking().ToListAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Np. baza bez schematu (pierwsze uruchomienie przed migracją) – aplikacja ma wstać, harmonogram odtworzy kolejny start.
            logger.LogWarning(ex, "Import schedules could not be restored at startup");
            return;
        }

        foreach (var source in sources)
        {
            try
            {
                if (source.IsEnabled)
                {
                    scheduler.Schedule(source.Id, source.CronExpression);
                }
                else
                {
                    scheduler.Unschedule(source.Id);
                }
            }
            catch (ArgumentException ex)
            {
                logger.LogError(ex, "Invalid CRON for import source {ImportSourceId}", source.Id);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
