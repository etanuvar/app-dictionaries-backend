using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Domain.Imports;
using Microsoft.Extensions.Logging;

namespace AppDictionaries.Application.Imports;

/// <summary>
/// Wykonuje pojedynczą synchronizację słownika importowanego: pobranie danych z providera,
/// porównanie z draftem/opublikowaną wersją, ewentualna publikacja, zapis logu przebiegu.
/// Wywoływany przez job Hangfire <c>ImportJob</c> (Infrastructure) w osobnym scope DI.
/// </summary>
public sealed class ImportSyncService(
    IDictionaryRepository dictionaries,
    IImportSourceRepository sources,
    IEnumerable<IDictionaryImportProvider> providers,
    IUnitOfWork unitOfWork,
    ICurrentUser user,
    TimeProvider clock,
    ILogger<ImportSyncService> logger)
{
    public async Task<ImportRunStatus> RunAsync(Guid importSourceId, CancellationToken cancellationToken)
    {
        var source = await sources.GetAsync(importSourceId, cancellationToken)
            ?? throw new InvalidOperationException($"Import source {importSourceId} not found.");
        var run = source.StartRun(clock.GetUtcNow());
        sources.AddRun(run);

        try
        {
            var dictionary = await dictionaries.GetAsync(source.DictionaryId, cancellationToken)
                ?? throw new InvalidOperationException($"Dictionary {source.DictionaryId} not found.");
            var provider = providers.FirstOrDefault(p => string.Equals(p.ProviderType, source.ProviderType, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Import provider '{source.ProviderType}' is not registered.");

            var imported = await provider.FetchAsync(source, cancellationToken);
            var parentKeys = dictionary.ParentDictionaryId is { } parentId
                ? await dictionaries.GetPublishedEntryKeysAsync(parentId, cancellationToken)
                : null;

            var desired = imported.Select(e => ToEntryData(e, parentKeys)).ToList();
            var beforeCodes = (dictionary.Draft ?? dictionary.PublishedVersion)?.Entries.ToDictionary(e => e.Code, e => e.ToData(), StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, EntryData>(StringComparer.OrdinalIgnoreCase);

            var now = clock.GetUtcNow();
            dictionary.ApplyImport(desired, user.UserId, now);

            var (added, updated, removed) = Count(beforeCodes, desired);
            string? publishedVersion = null;
            var status = ImportRunStatus.NoChanges;

            if (dictionary.HasPendingChanges())
            {
                status = ImportRunStatus.Succeeded;
                if (source.PublishMode == ImportPublishMode.AutoPublish)
                {
                    publishedVersion = dictionary
                        .Publish(null, "Import automatyczny", parentKeys?.Values.ToHashSet(), user.UserId, now)
                        .ToString();
                }
            }
            else if (dictionary.Draft is not null && dictionary.PublishedVersion is not null)
            {
                // Draft identyczny z opublikowaną wersją – nie zostawiamy pustego draftu.
                dictionary.DiscardDraft(user.UserId, now);
            }

            source.Complete(run, status, added, updated, removed, publishedVersion, clock.GetUtcNow());
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return status;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Import {ImportSourceId} failed", importSourceId);
            throw new ImportFailedException(source.Id, run.Id, ex.Message, ex);
        }
    }

    private static EntryData ToEntryData(ImportedEntry e, IReadOnlyDictionary<string, Guid>? parentKeys)
    {
        Guid? parentKey = null;
        if (!string.IsNullOrWhiteSpace(e.ParentCode))
        {
            if (parentKeys is null || !parentKeys.TryGetValue(e.ParentCode, out var key))
            {
                throw new InvalidOperationException($"Wpis '{e.Code}' wskazuje nieznany wpis rodzica '{e.ParentCode}'.");
            }

            parentKey = key;
        }

        return new EntryData(e.Code, e.Label, e.Description, e.SortOrder, e.IsActive, null, null, parentKey, e.AttributesJson);
    }

    private static (int Added, int Updated, int Removed) Count(IReadOnlyDictionary<string, EntryData> before, IReadOnlyCollection<EntryData> desired)
    {
        var desiredCodes = desired.Select(d => d.Code.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = desired.Count(d => !before.ContainsKey(d.Code.Trim()));
        var updated = desired.Count(d => before.TryGetValue(d.Code.Trim(), out var b) && b != d);
        var removed = before.Keys.Count(k => !desiredCodes.Contains(k));
        return (added, updated, removed);
    }
}

/// <summary>Opakowuje błąd importu – worker zapisuje go jako nieudany przebieg w nowym scope.</summary>
public sealed class ImportFailedException(Guid importSourceId, Guid runId, string message, Exception inner) : Exception(message, inner)
{
    public Guid ImportSourceId { get; } = importSourceId;
    public Guid RunId { get; } = runId;
}
