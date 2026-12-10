using AppDictionaries.Domain.Common;

namespace AppDictionaries.Domain.Imports;

public enum ImportPublishMode
{
    /// <summary>Po imporcie wersja jest publikowana automatycznie (z wyliczonym SemVer).</summary>
    AutoPublish = 0,

    /// <summary>Import zostawia draft do ręcznej publikacji.</summary>
    LeaveDraft = 1,
}

public enum ImportRunStatus
{
    Running = 0,
    Succeeded = 1,
    NoChanges = 2,
    Failed = 3,
}

public sealed record ImportSourceConfigured(Guid AggregateId, DateTimeOffset OccurredAt, Guid DictionaryId, string ProviderType, string CronExpression, bool IsEnabled)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record ImportCompleted(Guid AggregateId, DateTimeOffset OccurredAt, Guid DictionaryId, Guid RunId, ImportRunStatus Status, string? PublishedVersion)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record ImportFailed(Guid AggregateId, DateTimeOffset OccurredAt, Guid DictionaryId, Guid RunId, string Error)
    : DomainEvent(AggregateId, OccurredAt);

/// <summary>Konfiguracja źródła danych dla słownika importowanego. Harmonogram (CRON) wykonuje Hangfire.</summary>
public sealed class ImportSource : AggregateRoot
{
    private ImportSource()
    {
    }

    public Guid DictionaryId { get; private set; }
    public string ProviderType { get; private set; } = default!;
    public string ConfigurationJson { get; private set; } = "{}";
    public string MappingJson { get; private set; } = "{}";
    /// <summary>Wyrażenie CRON harmonogramu (np. <c>*/30 * * * *</c>), UTC.</summary>
    public string CronExpression { get; private set; } = default!;
    public ImportPublishMode PublishMode { get; private set; }
    public bool IsEnabled { get; private set; }
    public DateTimeOffset? LastRunAt { get; private set; }
    public ImportRunStatus? LastStatus { get; private set; }

    public static ImportSource Create(
        Guid dictionaryId, string providerType, string configurationJson, string mappingJson, string cronExpression,
        ImportPublishMode publishMode, bool isEnabled, DateTimeOffset now)
    {
        var source = new ImportSource { Id = Guid.CreateVersion7(), DictionaryId = dictionaryId };
        source.Configure(providerType, configurationJson, mappingJson, cronExpression, publishMode, isEnabled, now);
        return source;
    }

    public void Configure(
        string providerType, string configurationJson, string mappingJson, string cronExpression,
        ImportPublishMode publishMode, bool isEnabled, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(providerType))
        {
            throw new DomainException("import.provider_required", "Typ providera importu jest wymagany.");
        }

        if (string.IsNullOrWhiteSpace(cronExpression) || cronExpression.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Length is < 5 or > 6)
        {
            throw new DomainException("import.cron_invalid", "Harmonogram musi być wyrażeniem CRON (5 lub 6 pól), np. '*/30 * * * *'.");
        }

        ProviderType = providerType.Trim();
        ConfigurationJson = string.IsNullOrWhiteSpace(configurationJson) ? "{}" : configurationJson;
        MappingJson = string.IsNullOrWhiteSpace(mappingJson) ? "{}" : mappingJson;
        CronExpression = cronExpression.Trim();
        PublishMode = publishMode;
        IsEnabled = isEnabled;
        Raise(new ImportSourceConfigured(Id, now, DictionaryId, ProviderType, CronExpression, isEnabled));
    }

    public ImportRun StartRun(DateTimeOffset now) => ImportRun.Start(Id, now);

    public void Complete(ImportRun run, ImportRunStatus status, int added, int updated, int removed, string? publishedVersion, DateTimeOffset now)
    {
        run.Finish(status, added, updated, removed, null, now);
        AfterRun(status, now);
        Raise(new ImportCompleted(Id, now, DictionaryId, run.Id, status, publishedVersion));
    }

    public void Fail(ImportRun run, string error, DateTimeOffset now)
    {
        run.Finish(ImportRunStatus.Failed, 0, 0, 0, error, now);
        AfterRun(ImportRunStatus.Failed, now);
        Raise(new ImportFailed(Id, now, DictionaryId, run.Id, error));
    }

    private void AfterRun(ImportRunStatus status, DateTimeOffset now)
    {
        LastRunAt = now;
        LastStatus = status;
    }
}

public sealed class ImportRun : Entity
{
    private ImportRun()
    {
    }

    public Guid ImportSourceId { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }
    public ImportRunStatus Status { get; private set; }
    public int Added { get; private set; }
    public int Updated { get; private set; }
    public int Removed { get; private set; }
    public string? Error { get; private set; }

    internal static ImportRun Start(Guid importSourceId, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(), ImportSourceId = importSourceId, StartedAt = now, Status = ImportRunStatus.Running };

    internal void Finish(ImportRunStatus status, int added, int updated, int removed, string? error, DateTimeOffset now)
    {
        Status = status;
        Added = added;
        Updated = updated;
        Removed = removed;
        Error = error is { Length: > 4000 } ? error[..4000] : error;
        FinishedAt = now;
    }
}
