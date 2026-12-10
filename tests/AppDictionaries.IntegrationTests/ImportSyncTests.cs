using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Domain.Imports;
using AppDictionaries.Infrastructure.Imports;
using AppDictionaries.Infrastructure.Persistence;
using AppDictionaries.IntegrationTests.Infrastructure;
using Hangfire;
using Hangfire.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static AppDictionaries.IntegrationTests.Infrastructure.GraphQLClient;

namespace AppDictionaries.IntegrationTests;

public sealed class ImportSyncTests(ApiFactory factory)
{
    private async Task<(Guid DictionaryId, Guid SourceId)> ImportedDictionaryAsync(HttpClient owner, string mode = "AUTO_PUBLISH")
    {
        var id = await DictionaryScenario.CreateAsync(owner, UniqueCode("Imported"), sourceType: "IMPORTED");
        var sourceId = (await owner.GraphQL(
            "mutation($input: ConfigureImportSourceInput!) { configureImportSource(input: $input) }",
            new { input = new { dictionaryId = id, providerType = "stub", configurationJson = "{}", mappingJson = "{}", cronExpression = "0 * * * *", publishMode = mode, isEnabled = true } }))
            .Data("configureImportSource").GetGuid();
        return (id, sourceId);
    }

    private Task RunJobAsync(Guid sourceId) =>
        ActivatorUtilities.CreateInstance<ImportJob>(factory.Services).RunAsync(sourceId, CancellationToken.None);

    private List<RecurringJobDto> RecurringJobs()
    {
        using var connection = factory.Services.GetRequiredService<JobStorage>().GetConnection();
        return connection.GetRecurringJobs();
    }

    [Fact]
    public async Task Configuring_source_registers_hangfire_recurring_job_and_job_imports()
    {
        var owner = factory.UserClient("import-owner");
        var (id, sourceId) = await ImportedDictionaryAsync(owner);
        var job = Assert.Single(RecurringJobs(), j => j.Id == $"dictionary-import-{sourceId:N}");
        Assert.Equal("0 * * * *", job.Cron);

        factory.ImportProvider.Data[id] = [new ImportedEntry("A", "Alfa"), new ImportedEntry("B", "Beta")];
        await RunJobAsync(sourceId);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DictionariesDbContext>();
        var source = await db.ImportSources.AsNoTracking().SingleAsync(s => s.Id == sourceId);
        Assert.Equal(ImportRunStatus.Succeeded, source.LastStatus);
        var published = await db.DictionaryVersions.AsNoTracking().Where(v => v.DictionaryId == id && v.Status == VersionStatus.Published).ToListAsync();
        Assert.Equal("1.0.0", Assert.Single(published).Version!.ToString());

        var audit = await db.AuditEvents.AsNoTracking().Where(a => a.AggregateId == id).Select(a => a.UserId).Distinct().ToListAsync();
        Assert.Contains("system:sync", audit);

        // Ręczne uruchomienie przez GraphQL kolejkuje job Hangfire; tu wywołujemy go bezpośrednio (serwer Hangfire wyłączony w testach).
        Assert.True((await owner.GraphQL("mutation($id: UUID!) { runImportNow(importSourceId: $id) }", new { id = sourceId })).Data("runImportNow").GetBoolean());
        await RunJobAsync(sourceId);
        var runs = await db.ImportRuns.AsNoTracking().Where(r => r.ImportSourceId == sourceId).OrderBy(r => r.StartedAt).ToListAsync();
        Assert.Equal(ImportRunStatus.NoChanges, runs.Last().Status);

        // Wyłączenie źródła usuwa zadanie cykliczne.
        await owner.GraphQL(
            "mutation($input: ConfigureImportSourceInput!) { configureImportSource(input: $input) }",
            new { input = new { dictionaryId = id, providerType = "stub", configurationJson = "{}", mappingJson = "{}", cronExpression = "0 * * * *", publishMode = "AUTO_PUBLISH", isEnabled = false } });
        Assert.DoesNotContain(RecurringJobs(), j => j.Id == $"dictionary-import-{sourceId:N}");
    }

    [Fact]
    public async Task Failed_import_is_recorded_and_unknown_source_is_ignored()
    {
        var owner = factory.UserClient("import-owner-2");
        var (id, sourceId) = await ImportedDictionaryAsync(owner, "LEAVE_DRAFT");
        factory.ImportProvider.Data.Remove(id);

        await RunJobAsync(sourceId);
        await RunJobAsync(Guid.NewGuid()); // nie rzuca – tylko log

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DictionariesDbContext>();
        var run = await db.ImportRuns.AsNoTracking().Where(r => r.ImportSourceId == sourceId).OrderByDescending(r => r.StartedAt).FirstAsync();
        Assert.Equal(ImportRunStatus.Failed, run.Status);
        Assert.Contains(await db.AuditEvents.AsNoTracking().Where(a => a.AggregateId == sourceId).Select(a => a.EventType).ToListAsync(), t => t == "ImportFailed");
    }

    [Fact]
    public async Task Invalid_cron_is_rejected()
    {
        var owner = factory.UserClient("import-owner-4");
        var id = await DictionaryScenario.CreateAsync(owner, UniqueCode("Cron"), sourceType: "IMPORTED");
        var result = await owner.GraphQL(
            "mutation($input: ConfigureImportSourceInput!) { configureImportSource(input: $input) }",
            new { input = new { dictionaryId = id, providerType = "stub", configurationJson = "{}", mappingJson = "{}", cronExpression = "99 99 * * *", publishMode = "AUTO_PUBLISH", isEnabled = true } });
        Assert.Equal("import.cron_invalid", result.ErrorCode());
    }

    [Fact]
    public void Http_json_mapping_reads_nested_items_and_attributes()
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse("""
            { "data": { "items": [
                { "id": "P1", "name": "Projekt 1", "order": "2", "active": "false", "program": "X", "owner": { "login": "a" } },
                { "id": "P2" }
            ] } }
            """);
        var mapping = new ImportMapping("id", "name", null, "order", "active", "program", ["owner"]);

        var entries = HttpJsonImportProvider.Map(json, "data.items", mapping);

        Assert.Equal(2, entries.Count);
        Assert.Equal(("P1", "Projekt 1", 2, false, "X"), (entries[0].Code, entries[0].Label, entries[0].SortOrder, entries[0].IsActive, entries[0].ParentCode));
        Assert.Contains("login", entries[0].AttributesJson);
        Assert.Equal("P2", entries[1].Label);
        Assert.Throws<InvalidOperationException>(() => HttpJsonImportProvider.Map(json, "data", mapping));
    }

    [Fact]
    public async Task Configuring_unknown_provider_fails()
    {
        var owner = factory.UserClient("import-owner-3");
        var id = await DictionaryScenario.CreateAsync(owner, UniqueCode("Imp"), sourceType: "IMPORTED");
        var result = await owner.GraphQL(
            "mutation($input: ConfigureImportSourceInput!) { configureImportSource(input: $input) }",
            new { input = new { dictionaryId = id, providerType = "nope", configurationJson = "{}", mappingJson = "{}", cronExpression = "0 * * * *", publishMode = "AUTO_PUBLISH", isEnabled = true } });
        Assert.Equal("import.provider_unknown", result.ErrorCode());
    }
}
