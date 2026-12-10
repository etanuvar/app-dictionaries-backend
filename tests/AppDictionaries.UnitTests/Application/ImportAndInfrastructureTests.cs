using AppDictionaries.Application.Abstractions;
using AppDictionaries.Application.Dictionaries;
using AppDictionaries.Application.Imports;
using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Domain.Imports;
using Microsoft.Extensions.DependencyInjection;

namespace AppDictionaries.UnitTests.Application;

public sealed class ImportHandlerTests
{
    private static async Task<Guid> ImportedDictionary(Harness h) =>
        (await h.Send(new CreateDictionaryCommand("Ext", "Zewnętrzny", null, null, null, null, DictionarySourceType.Imported))).Value.Id;

    private static ConfigureImportSourceCommand Configure(
        Guid id, string provider = "fake", ImportPublishMode mode = ImportPublishMode.AutoPublish, string cron = "0 * * * *", bool enabled = true) =>
        new(id, provider, "{}", "{}", cron, mode, enabled);

    [Fact]
    public async Task Configure_creates_then_updates_source()
    {
        await using var h = new Harness();
        var id = await ImportedDictionary(h);

        var first = await h.Send(Configure(id));
        var second = await h.Send(Configure(id, mode: ImportPublishMode.LeaveDraft));

        Assert.Equal(first.Value, second.Value);
        Assert.Equal(ImportPublishMode.LeaveDraft, Assert.Single(h.Sources.Items).PublishMode);
        Assert.Equal("0 * * * *", h.Scheduler.Scheduled[first.Value]);

        // Wyłączenie źródła usuwa zadanie cykliczne Hangfire.
        Assert.True((await h.Send(Configure(id, enabled: false))).IsSuccess);
        Assert.Empty(h.Scheduler.Scheduled);
    }

    [Fact]
    public async Task Configure_rejects_invalid_cron()
    {
        await using var h = new Harness();
        var id = await ImportedDictionary(h);

        Assert.Equal("import.cron_invalid", (await h.Send(Configure(id, cron: "co godzinę"))).Error!.Code);
        Assert.Equal("import.cron_invalid", (await h.Send(Configure(id, cron: "0 * * * !"))).Error!.Code);
        Assert.Equal(1, h.UnitOfWork.Saves); // zapisany tylko słownik, źródło importu nie
    }

    [Fact]
    public async Task Configure_rejects_manual_dictionary_and_unknown_provider()
    {
        await using var h = new Harness();
        var manual = (await h.Send(new CreateDictionaryCommand("Man", "M", null, null, null))).Value.Id;
        Assert.Equal("import.not_imported_dictionary", (await h.Send(Configure(manual))).Error!.Code);

        var imported = await ImportedDictionary(h);
        Assert.Equal("import.provider_unknown", (await h.Send(Configure(imported, "nope"))).Error!.Code);
        Assert.Equal(ErrorType.NotFound, (await h.Send(Configure(Guid.NewGuid()))).Error!.Type);
    }

    [Fact]
    public async Task Run_now_triggers_hangfire_job()
    {
        await using var h = new Harness();
        var id = await ImportedDictionary(h);
        var sourceId = (await h.Send(Configure(id))).Value;

        Assert.True((await h.Send(new RunImportNowCommand(sourceId))).IsSuccess);
        Assert.Equal(sourceId, Assert.Single(h.Scheduler.Triggered));
        Assert.Equal(ErrorType.NotFound, (await h.Send(new RunImportNowCommand(Guid.NewGuid()))).Error!.Type);

        h.User.UserId = "other";
        Assert.Equal(ErrorType.Forbidden, (await h.Send(new RunImportNowCommand(sourceId))).Error!.Type);
    }

    [Fact]
    public async Task Sync_publishes_changes_and_reports_no_changes_on_second_run()
    {
        await using var h = new Harness();
        var id = await ImportedDictionary(h);
        var sourceId = (await h.Send(Configure(id))).Value;
        h.Provider.Entries = [new ImportedEntry("A", "Alfa"), new ImportedEntry("B", "Beta", AttributesJson: "{\"x\":1}")];
        var sync = h.Services.GetRequiredService<ImportSyncService>();

        Assert.Equal(ImportRunStatus.Succeeded, await sync.RunAsync(sourceId, CancellationToken.None));
        var dictionary = h.Dictionaries.Items.Single(d => d.Id == id);
        Assert.Equal("1.0.0", dictionary.PublishedVersion!.Version!.ToString());

        Assert.Equal(ImportRunStatus.NoChanges, await sync.RunAsync(sourceId, CancellationToken.None));
        Assert.Null(dictionary.Draft);

        h.Provider.Entries = [new ImportedEntry("A", "Alfa 2")];
        Assert.Equal(ImportRunStatus.Succeeded, await sync.RunAsync(sourceId, CancellationToken.None));
        Assert.Equal("2.0.0", dictionary.PublishedVersion!.Version!.ToString());

        var lastRun = h.Sources.Runs.Last();
        Assert.Equal((0, 1, 1), (lastRun.Added, lastRun.Updated, lastRun.Removed));
    }

    [Fact]
    public async Task Sync_in_leave_draft_mode_keeps_draft()
    {
        await using var h = new Harness();
        var id = await ImportedDictionary(h);
        var sourceId = (await h.Send(Configure(id, mode: ImportPublishMode.LeaveDraft))).Value;
        h.Provider.Entries = [new ImportedEntry("A", "Alfa")];

        await h.Services.GetRequiredService<ImportSyncService>().RunAsync(sourceId, CancellationToken.None);
        var dictionary = h.Dictionaries.Items.Single(d => d.Id == id);
        Assert.Null(dictionary.PublishedVersion);
        Assert.Single(dictionary.Draft!.Entries);
    }

    [Fact]
    public async Task Sync_resolves_parent_codes_and_fails_on_unknown_parent()
    {
        await using var h = new Harness();
        var parent = (await h.Send(new CreateDictionaryCommand("Projects", "P", null, null, null))).Value.Id;
        await h.Send(new UpsertEntryCommand(parent, null, new EntryData("P1", "P1")));
        await h.Send(new PublishDraftCommand(parent, null, null));
        var child = (await h.Send(new CreateDictionaryCommand("Tasks", "T", null, null, null, parent, DictionarySourceType.Imported))).Value.Id;
        var sourceId = (await h.Send(Configure(child))).Value;
        var sync = h.Services.GetRequiredService<ImportSyncService>();

        h.Provider.Entries = [new ImportedEntry("T1", "Zadanie", ParentCode: "P1")];
        Assert.Equal(ImportRunStatus.Succeeded, await sync.RunAsync(sourceId, CancellationToken.None));

        h.Provider.Entries = [new ImportedEntry("T2", "Zadanie", ParentCode: "NOPE")];
        var ex = await Assert.ThrowsAsync<ImportFailedException>(() => sync.RunAsync(sourceId, CancellationToken.None));
        Assert.Equal(sourceId, ex.ImportSourceId);
    }

    [Fact]
    public async Task Sync_wraps_provider_errors_and_rejects_unknown_source()
    {
        await using var h = new Harness();
        var id = await ImportedDictionary(h);
        var sourceId = (await h.Send(Configure(id))).Value;
        h.Provider.Throw = new HttpRequestException("down");
        var sync = h.Services.GetRequiredService<ImportSyncService>();

        await Assert.ThrowsAsync<ImportFailedException>(() => sync.RunAsync(sourceId, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sync.RunAsync(Guid.NewGuid(), CancellationToken.None));
    }
}

public sealed class ImportWizardTests
{
    [Fact]
    public async Task Preview_requires_administrator_rights()
    {
        await using var h = new Harness();
        h.Permissions.IsAdministrator = false;

        var result = await h.Dispatcher.QueryAsync(new PreviewImportSourceQuery("http-json", "{}", "{}", Guid.NewGuid()));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
    }

    [Fact]
    public async Task Preview_delegates_to_port_when_administrator()
    {
        await using var h = new Harness();
        h.Preview.Result = new ImportPreviewResult([new ImportPreviewRow("a", "A", null, 0, true, null, null)], 1, null);

        var result = await h.Dispatcher.QueryAsync(new PreviewImportSourceQuery("http-json", "{}", "{}", null));

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value.RowCount);
    }

    [Fact]
    public async Task Import_modules_come_from_permission_service()
    {
        await using var h = new Harness();
        h.Permissions.Modules.Add(new PermissionModule(Guid.NewGuid(), "App A", [new PermissionSubModule(Guid.NewGuid(), "Proc")]));

        var modules = await h.Dispatcher.QueryAsync(new GetImportModulesQuery());

        Assert.Single(modules);
        Assert.Equal("App A", modules[0].Name);
    }

    [Fact]
    public async Task Configure_requires_administrator_rights_on_parent_module()
    {
        await using var h = new Harness();
        h.Permissions.IsAdministrator = false;
        var id = (await h.Send(new CreateDictionaryCommand(
            "AppImp", "Imp aplikacji", null, Guid.NewGuid(), null, null, DictionarySourceType.Imported))).Value.Id;

        var res = await h.Send(new ConfigureImportSourceCommand(id, "fake", "{}", "{}", "0 * * * *", ImportPublishMode.AutoPublish, true));

        Assert.False(res.IsSuccess);
        Assert.Equal(ErrorType.Forbidden, res.Error!.Type);
    }
}

public sealed class ApplicationInfrastructureTests
{
    [Fact]
    public void Rights_mapper_round_trips()
    {
        var flags = DictionaryRightsMapper.ToFlags([DictionaryRightName.Publish, DictionaryRightName.ReadDraft]);
        Assert.Equal(DictionaryRights.Publish | DictionaryRights.ReadDraft, flags);
        Assert.Equal(new[] { DictionaryRightName.ReadDraft, DictionaryRightName.Publish }, DictionaryRightsMapper.ToNames(flags));
        Assert.Equal(6, DictionaryRightsMapper.ToNames(DictionaryRights.All).Count);

        var tokenFlags = DictionaryRightsMapper.ToFlags([ApiTokenRightName.ReadDraft, ApiTokenRightName.ReadPublished]);
        Assert.Equal(ApiTokenRights.ReadPublished | ApiTokenRights.ReadDraft, tokenFlags);
        Assert.Equal(new[] { ApiTokenRightName.ReadPublished, ApiTokenRightName.ReadDraft }, DictionaryRightsMapper.ToNames(tokenFlags));
        Assert.Equal(3, DictionaryRightsMapper.ToNames(ApiTokenRights.All).Count);
    }

    [Fact]
    public void Result_exposes_value_or_error()
    {
        Result<int> ok = 5;
        Result<int> failed = Error.NotFound("x", "brak");

        Assert.Equal(5, ok.Match(v => v, _ => -1));
        Assert.Equal(-1, failed.Match(v => v, _ => -1));
        Assert.Throws<InvalidOperationException>(() => failed.Value);
        Assert.Equal(ErrorType.Validation, Error.Validation("a", "b").Type);
        Assert.Equal(ErrorType.Conflict, Error.Conflict("a", "b").Type);
        Assert.Equal("forbidden", Error.Forbidden().Code);
    }

    [Fact]
    public async Task Dispatcher_rejects_null_and_routes_queries()
    {
        await using var h = new Harness();
        await Assert.ThrowsAsync<ArgumentNullException>(() => h.Dispatcher.SendAsync<Guid>(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => h.Dispatcher.QueryAsync<int>(null!));

        var services = new ServiceCollection();
        services.AddScoped<IQueryHandler<PingQuery, string>, PingHandler>();
        await using var sp = services.BuildServiceProvider();
        var dispatcher = new Dispatcher(sp);
        Assert.Equal("pong:1", await dispatcher.QueryAsync(new PingQuery(1)));
        Assert.Equal("pong:2", await dispatcher.QueryAsync(new PingQuery(2)));
    }

    public sealed record PingQuery(int N) : IQuery<string>;

    public sealed class PingHandler : IQueryHandler<PingQuery, string>
    {
        public Task<string> HandleAsync(PingQuery query, CancellationToken cancellationToken) => Task.FromResult($"pong:{query.N}");
    }
}
