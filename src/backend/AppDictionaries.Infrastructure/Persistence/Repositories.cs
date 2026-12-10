using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Domain.Imports;
using Microsoft.EntityFrameworkCore;

namespace AppDictionaries.Infrastructure.Persistence;

internal sealed class DictionaryRepository(DictionariesDbContext db) : IDictionaryRepository
{
    public Task<Dictionary?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.Dictionaries
            .Include(d => d.Versions.Where(v => v.Status != VersionStatus.Superseded))
                .ThenInclude(v => v.Entries)
            .Include(d => d.Permissions)
            .Include(d => d.TokenGrants)
            .SingleOrDefaultAsync(d => d.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Dictionary>> GetByParentModuleAsync(Guid parentModuleId, CancellationToken cancellationToken) =>
        await db.Dictionaries.Include(d => d.Permissions).Where(d => d.ParentModuleId == parentModuleId).ToListAsync(cancellationToken);

    public Task<bool> CodeExistsAsync(string code, DictionaryScope scope, CancellationToken cancellationToken)
    {
        var parentModuleId = scope.ParentModuleId;
        var moduleId = scope.ModuleId;
        return db.Dictionaries.AnyAsync(
            d => d.Code == code && d.ParentModuleId == parentModuleId && d.ModuleId == moduleId,
            cancellationToken);
    }

    public Task<Guid?> GetParentIdAsync(Guid dictionaryId, CancellationToken cancellationToken) =>
        db.Dictionaries.Where(d => d.Id == dictionaryId).Select(d => d.ParentDictionaryId).SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<string, Guid>?> GetPublishedEntryKeysAsync(Guid dictionaryId, CancellationToken cancellationToken)
    {
        var versionId = await db.DictionaryVersions
            .Where(v => v.DictionaryId == dictionaryId && v.Status == VersionStatus.Published)
            .Select(v => (Guid?)v.Id)
            .SingleOrDefaultAsync(cancellationToken);

        if (versionId is null)
        {
            return null;
        }

        return await db.DictionaryEntries
            .Where(e => e.DictionaryVersionId == versionId)
            .ToDictionaryAsync(e => e.Code, e => e.EntryKey, StringComparer.OrdinalIgnoreCase, cancellationToken);
    }

    public void Add(Dictionary dictionary) => db.Dictionaries.Add(dictionary);
}

internal sealed class ImportSourceRepository(DictionariesDbContext db) : IImportSourceRepository
{
    public Task<ImportSource?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.ImportSources.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);

    public Task<ImportSource?> GetByDictionaryAsync(Guid dictionaryId, CancellationToken cancellationToken) =>
        db.ImportSources.SingleOrDefaultAsync(s => s.DictionaryId == dictionaryId, cancellationToken);

    public void Add(ImportSource source) => db.ImportSources.Add(source);

    public void AddRun(ImportRun run) => db.ImportRuns.Add(run);
}

internal sealed class ApiTokenRepository(DictionariesDbContext db) : IApiTokenRepository
{
    public Task<ApiToken?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.ApiTokens.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);

    public Task<ApiToken?> GetByParentModuleAsync(Guid parentModuleId, CancellationToken cancellationToken) =>
        db.ApiTokens.SingleOrDefaultAsync(t => t.ParentModuleId == parentModuleId, cancellationToken);

    public void Add(ApiToken token) => db.ApiTokens.Add(token);
}
