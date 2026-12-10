using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Domain.Imports;

namespace AppDictionaries.UnitTests.Application;

internal sealed class FakeUser(string userId = TestData.Owner, params Guid[] groups) : ICurrentUser
{
    public string UserId { get; set; } = userId;
    public string? UserName => "Test";
    public IReadOnlyCollection<Guid> GroupIds { get; } = groups;
    public string? AccessToken => null;
}

internal sealed class FakeClock() : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => TestData.Now;
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int Saves { get; private set; }
    public Exception? ThrowOnSave { get; set; }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        if (ThrowOnSave is not null)
        {
            throw ThrowOnSave;
        }

        Saves++;
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryDictionaryRepository : IDictionaryRepository
{
    public List<Dictionary> Items { get; } = [];

    public Task<Dictionary?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(d => d.Id == id));

    public Task<bool> CodeExistsAsync(string code, DictionaryScope scope, CancellationToken cancellationToken) =>
        Task.FromResult(Items.Any(d => d.Code == code && d.Scope == scope));

    public Task<Guid?> GetParentIdAsync(Guid dictionaryId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(d => d.Id == dictionaryId)?.ParentDictionaryId);

    public Task<IReadOnlyDictionary<string, Guid>?> GetPublishedEntryKeysAsync(Guid dictionaryId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, Guid>?>(
            Items.SingleOrDefault(d => d.Id == dictionaryId)?.PublishedVersion?.Entries.ToDictionary(e => e.Code, e => e.EntryKey));

    public Task<IReadOnlyList<Dictionary>> GetByParentModuleAsync(Guid parentModuleId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Dictionary>>(Items.Where(d => d.ParentModuleId == parentModuleId).ToList());

    public void Add(Dictionary dictionary) => Items.Add(dictionary);
}

internal sealed class InMemoryApiTokenRepository : IApiTokenRepository
{
    public List<ApiToken> Items { get; } = [];

    public Task<ApiToken?> GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Items.SingleOrDefault(t => t.Id == id));

    public Task<ApiToken?> GetByParentModuleAsync(Guid parentModuleId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(t => t.ParentModuleId == parentModuleId));

    public void Add(ApiToken token) => Items.Add(token);
}

internal sealed class FakeImportScheduler : IImportScheduler
{
    public System.Collections.Generic.Dictionary<Guid, string> Scheduled { get; } = new();
    public List<Guid> Triggered { get; } = [];

    public void Schedule(Guid importSourceId, string cronExpression)
    {
        if (cronExpression.Contains('!'))
        {
            throw new ArgumentException("Invalid CRON", nameof(cronExpression));
        }

        Scheduled[importSourceId] = cronExpression;
    }

    public void Unschedule(Guid importSourceId) => Scheduled.Remove(importSourceId);

    public void TriggerNow(Guid importSourceId) => Triggered.Add(importSourceId);
}

internal sealed class InMemoryImportSourceRepository : IImportSourceRepository
{
    public List<ImportSource> Items { get; } = [];
    public List<ImportRun> Runs { get; } = [];

    public Task<ImportSource?> GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Items.SingleOrDefault(s => s.Id == id));

    public Task<ImportSource?> GetByDictionaryAsync(Guid dictionaryId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(s => s.DictionaryId == dictionaryId));

    public void Add(ImportSource source) => Items.Add(source);

    public void AddRun(ImportRun run) => Runs.Add(run);
}

internal sealed class FakePermissionService(bool allowed = true) : IPermissionServiceClient
{
    public bool Allowed { get; set; } = allowed;
    public bool IsAdministrator { get; set; } = true;
    public List<PermissionModule> Modules { get; } = [];

    public Task<bool> CanCreateDictionaryAsync(DictionaryScope scope, CancellationToken cancellationToken) => Task.FromResult(Allowed);

    public Task<bool> IsAdministratorAsync(Guid? moduleId, CancellationToken cancellationToken) => Task.FromResult(IsAdministrator);

    public Task<IReadOnlyList<PermissionModule>> GetModulesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PermissionModule>>(Modules);
}

internal sealed class FakeImportSourcePreview : AppDictionaries.Application.Imports.IImportSourcePreview
{
    public AppDictionaries.Application.Imports.ImportPreviewResult Result { get; set; } = new([], 0, null);

    public Task<Result<AppDictionaries.Application.Imports.ImportPreviewResult>> PreviewAsync(
        AppDictionaries.Application.Imports.PreviewImportSourceQuery query, CancellationToken cancellationToken) =>
        Task.FromResult<Result<AppDictionaries.Application.Imports.ImportPreviewResult>>(Result);
}

internal sealed class FakeImportProvider : IDictionaryImportProvider
{
    public string ProviderType => "fake";
    public List<ImportedEntry> Entries { get; set; } = [];
    public Exception? Throw { get; set; }

    public Task<IReadOnlyList<ImportedEntry>> FetchAsync(ImportSource source, CancellationToken cancellationToken) =>
        Throw is null ? Task.FromResult<IReadOnlyList<ImportedEntry>>(Entries) : throw Throw;
}
