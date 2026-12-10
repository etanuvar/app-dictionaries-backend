using AppDictionaries.Application.Abstractions;
using AppDictionaries.Application.Dictionaries;
using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AppDictionaries.Infrastructure.ReadModels;

/// <summary>Uprawnienia tokenu API do słownika: globalne – zawsze odczyt; pozostałe – wg DictionaryTokenGrant.</summary>
internal static class TokenAccess
{
    public static async Task<ApiTokenRights> GetRightsAsync(DictionariesDbContext db, Guid apiTokenId, Dictionary dictionary, CancellationToken cancellationToken)
    {
        var granted = await db.DictionaryTokenGrants.AsNoTracking()
            .Where(g => g.DictionaryId == dictionary.Id && g.ApiTokenId == apiTokenId)
            .Select(g => (ApiTokenRights?)g.Rights)
            .SingleOrDefaultAsync(cancellationToken) ?? ApiTokenRights.None;

        return dictionary.ParentModuleId is null
            ? granted | ApiTokenRights.ReadPublished | ApiTokenRights.ReadVersions
            : granted;
    }

    public static bool Has(this ApiTokenRights rights, ApiTokenRights required) => (rights & required) == required;
}

internal sealed class GetPublishedDictionariesHandler(DictionariesDbContext db)
    : IQueryHandler<GetPublishedDictionariesQuery, IReadOnlyList<PublishedDictionaryInfoDto>>
{
    public async Task<IReadOnlyList<PublishedDictionaryInfoDto>> HandleAsync(GetPublishedDictionariesQuery query, CancellationToken cancellationToken)
    {
        var parentModuleId = query.ParentModuleId;
        var moduleId = query.ModuleId;
        var tokenId = query.ApiTokenId;

        var accessible = db.Dictionaries.Where(d =>
            !d.IsArchived && d.ParentModuleId == parentModuleId && d.ModuleId == moduleId &&
            (d.ParentModuleId == null ||
             db.DictionaryTokenGrants.Any(g => g.DictionaryId == d.Id && g.ApiTokenId == tokenId && (g.Rights & ApiTokenRights.ReadPublished) != 0)));

        var rows = await db.DictionaryVersions.AsNoTracking()
            .Where(v => v.Status == VersionStatus.Published)
            .Join(accessible, v => v.DictionaryId, d => d.Id, (v, d) => new { d.Id, d.Code, d.Name, d.ParentModuleId, d.ModuleId, v.Version, v.PublishedAt })
            .OrderBy(x => x.Code)
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => new PublishedDictionaryInfoDto(r.Id, r.Code, r.Name, r.ParentModuleId, r.ModuleId, r.Version!.ToString(), r.PublishedAt!.Value))
            .ToList();
    }
}

internal sealed class GetPublishedDictionaryHandler(DictionariesDbContext db)
    : IQueryHandler<GetPublishedDictionaryQuery, PublishedDictionaryDto?>
{
    public async Task<PublishedDictionaryDto?> HandleAsync(GetPublishedDictionaryQuery query, CancellationToken cancellationToken)
    {
        var dictionary = await PublishedLookup.FindDictionaryAsync(db, query.Code, query.ParentModuleId, query.ModuleId, cancellationToken);
        if (dictionary is null)
        {
            return null;
        }

        var rights = await TokenAccess.GetRightsAsync(db, query.ApiTokenId, dictionary, cancellationToken);
        var versions = db.DictionaryVersions.AsNoTracking().Where(v => v.DictionaryId == dictionary.Id);

        if (query.Version is null)
        {
            if (!rights.Has(ApiTokenRights.ReadPublished))
            {
                return null;
            }

            versions = versions.Where(v => v.Status == VersionStatus.Published);
        }
        else if (string.Equals(query.Version, GetPublishedDictionaryQuery.Draft, StringComparison.OrdinalIgnoreCase))
        {
            if (!rights.Has(ApiTokenRights.ReadDraft))
            {
                return null;
            }

            versions = versions.Where(v => v.Status == VersionStatus.Draft);
        }
        else
        {
            if (!rights.Has(ApiTokenRights.ReadVersions) || !SemanticVersion.TryParse(query.Version, out var requested))
            {
                return null;
            }

            versions = versions.Where(v => v.Status != VersionStatus.Draft && v.Version == requested);
        }

        var version = await versions.Include(v => v.Entries).SingleOrDefaultAsync(cancellationToken);
        if (version is null)
        {
            return null;
        }

        IReadOnlyDictionary<Guid, string> parentCodes = new Dictionary<Guid, string>();
        string? parentDictionaryCode = null;
        if (dictionary.ParentDictionaryId is { } parentId)
        {
            parentDictionaryCode = await db.Dictionaries.Where(d => d.Id == parentId).Select(d => d.Code).SingleOrDefaultAsync(cancellationToken);
            parentCodes = await PublishedLookup.PublishedCodesByKeyAsync(db, parentId, cancellationToken);
        }

        var entries = version.Entries
            .Where(e => query.IncludeInactive || e.IsActive)
            .OrderBy(e => e.SortOrder).ThenBy(e => e.Code)
            .Select(e => PublishedLookup.ToPublished(e, parentCodes))
            .ToList();

        return new PublishedDictionaryDto(
            dictionary.Id, dictionary.Code, dictionary.Name, dictionary.ParentModuleId, dictionary.ModuleId,
            version.Version?.ToString() ?? GetPublishedDictionaryQuery.Draft, version.PublishedAt, parentDictionaryCode, entries);
    }
}

internal sealed class GetChildEntriesHandler(DictionariesDbContext db)
    : IQueryHandler<GetChildEntriesQuery, IReadOnlyList<PublishedEntryDto>?>
{
    public async Task<IReadOnlyList<PublishedEntryDto>?> HandleAsync(GetChildEntriesQuery query, CancellationToken cancellationToken)
    {
        var parent = await PublishedLookup.FindDictionaryAsync(db, query.ParentCode, query.ParentModuleId, query.ModuleId, cancellationToken);
        if (parent is null || !(await TokenAccess.GetRightsAsync(db, query.ApiTokenId, parent, cancellationToken)).Has(ApiTokenRights.ReadPublished))
        {
            return null;
        }

        var child = await db.Dictionaries.AsNoTracking()
            .SingleOrDefaultAsync(d => d.ParentDictionaryId == parent.Id && d.Code == query.ChildCode && !d.IsArchived, cancellationToken);
        if (child is null || !(await TokenAccess.GetRightsAsync(db, query.ApiTokenId, child, cancellationToken)).Has(ApiTokenRights.ReadPublished))
        {
            return null;
        }

        var parentCodes = await PublishedLookup.PublishedCodesByKeyAsync(db, parent.Id, cancellationToken);
        var parentKey = parentCodes.FirstOrDefault(kv => string.Equals(kv.Value, query.EntryCode, StringComparison.OrdinalIgnoreCase)).Key;
        if (parentKey == Guid.Empty)
        {
            return null;
        }

        var entries = await db.DictionaryEntries.AsNoTracking()
            .Where(e => e.ParentEntryKey == parentKey && e.IsActive &&
                        db.DictionaryVersions.Any(v => v.Id == e.DictionaryVersionId && v.DictionaryId == child.Id && v.Status == VersionStatus.Published))
            .OrderBy(e => e.SortOrder).ThenBy(e => e.Code)
            .ToListAsync(cancellationToken);

        return entries.Select(e => PublishedLookup.ToPublished(e, parentCodes)).ToList();
    }
}

internal sealed class ValidateApiTokenHandler(DictionariesDbContext db)
    : IQueryHandler<ValidateApiTokenQuery, ApiTokenIdentity?>
{
    public async Task<ApiTokenIdentity?> HandleAsync(ValidateApiTokenQuery query, CancellationToken cancellationToken)
    {
        var parts = query.Token.Split('.', 2);
        if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
        {
            return null;
        }

        var prefix = parts[0];
        var token = await db.ApiTokens.AsNoTracking().SingleOrDefaultAsync(t => t.Prefix == prefix, cancellationToken);
        if (token is null || !token.IsActive || !token.Verify(parts[1]))
        {
            return null;
        }

        return new ApiTokenIdentity(token.Id, token.ParentModuleId, token.Name);
    }
}

internal static class PublishedLookup
{
    public static Task<Dictionary?> FindDictionaryAsync(
        DictionariesDbContext db, string code, Guid? parentModuleId, Guid? moduleId, CancellationToken cancellationToken) =>
        db.Dictionaries.AsNoTracking().SingleOrDefaultAsync(
            d => d.Code == code && d.ParentModuleId == parentModuleId && d.ModuleId == moduleId && !d.IsArchived,
            cancellationToken);

    public static async Task<IReadOnlyDictionary<Guid, string>> PublishedCodesByKeyAsync(
        DictionariesDbContext db, Guid dictionaryId, CancellationToken cancellationToken) =>
        await db.DictionaryEntries.AsNoTracking()
            .Where(e => db.DictionaryVersions.Any(v => v.Id == e.DictionaryVersionId && v.DictionaryId == dictionaryId && v.Status == VersionStatus.Published))
            .ToDictionaryAsync(e => e.EntryKey, e => e.Code, cancellationToken);

    public static PublishedEntryDto ToPublished(DictionaryEntry e, IReadOnlyDictionary<Guid, string> parentCodes) => new(
        e.Code, e.Label, e.Description, e.SortOrder, e.IsActive, e.ValidFrom, e.ValidTo,
        e.ParentEntryKey is { } k && parentCodes.TryGetValue(k, out var code) ? code : null,
        e.AttributesJson);
}
