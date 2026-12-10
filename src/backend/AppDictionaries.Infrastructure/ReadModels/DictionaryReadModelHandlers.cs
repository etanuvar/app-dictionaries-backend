using AppDictionaries.Application.Abstractions;
using AppDictionaries.Application.Dictionaries;
using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AppDictionaries.Infrastructure.ReadModels;

internal static class Mapping
{
    public static DictionarySummaryDto ToSummary(Dictionary d, SemanticVersion? publishedVersion, bool hasDraft) => new(
        d.Id, d.Code, d.Name, d.Description, d.ParentModuleId, d.ModuleId, d.Scope.Kind, d.ParentDictionaryId,
        d.SourceType, d.IsArchived, publishedVersion?.ToString(), hasDraft, d.OwnerUserId, d.UpdatedAt);

    public static DictionaryEntryDto ToDto(DictionaryEntry e) => new(
        e.EntryKey, e.Code, e.Label, e.Description, e.SortOrder, e.IsActive, e.ValidFrom, e.ValidTo, e.ParentEntryKey, e.AttributesJson);

    public static DictionaryVersionDto ToDto(DictionaryVersion v) => new(
        v.Id, v.Version?.ToString(), v.BasedOnVersion?.ToString(), v.Status, v.ChangeNote, v.CreatedAt, v.CreatedBy,
        v.PublishedAt, v.PublishedBy, v.Entries.OrderBy(e => e.SortOrder).ThenBy(e => e.Code).Select(ToDto).ToList());
}

internal sealed class GetDictionariesHandler(DictionariesDbContext db, ICurrentUser user)
    : IQueryHandler<GetDictionariesQuery, IReadOnlyList<DictionarySummaryDto>>
{
    public async Task<IReadOnlyList<DictionarySummaryDto>> HandleAsync(GetDictionariesQuery query, CancellationToken cancellationToken)
    {
        var q = db.Dictionaries.AsNoTracking();

        if (!query.IncludeArchived)
        {
            q = q.Where(d => !d.IsArchived);
        }

        if (query.ParentModuleId is { } parentModuleId)
        {
            q = q.Where(d => d.ParentModuleId == parentModuleId);
        }

        if (query.ModuleId is { } moduleId)
        {
            q = q.Where(d => d.ModuleId == moduleId);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            q = q.Where(d => d.Code.Contains(term) || d.Name.Contains(term));
        }

        var rows = await q
            .OrderBy(d => d.Name)
            .Select(d => new
            {
                Dictionary = d,
                Published = d.Versions.Where(v => v.Status == VersionStatus.Published).Select(v => v.Version).FirstOrDefault(),
                HasDraft = d.Versions.Any(v => v.Status == VersionStatus.Draft),
            })
            .Take(500)
            .ToListAsync(cancellationToken);

        _ = user; // lista jest widoczna dla każdego zalogowanego; szczegóły draftu filtruje GetDictionaryDetails.
        return rows.Select(r => Mapping.ToSummary(r.Dictionary, r.Published, r.HasDraft)).ToList();
    }
}

internal sealed class GetDictionaryDetailsHandler(DictionariesDbContext db, ICurrentUser user)
    : IQueryHandler<GetDictionaryDetailsQuery, DictionaryDetailsDto?>
{
    public async Task<DictionaryDetailsDto?> HandleAsync(GetDictionaryDetailsQuery query, CancellationToken cancellationToken)
    {
        var dictionary = await db.Dictionaries.AsNoTracking()
            .Include(d => d.Versions.Where(v => v.Status != VersionStatus.Superseded)).ThenInclude(v => v.Entries)
            .Include(d => d.Permissions)
            .Include(d => d.TokenGrants)
            .SingleOrDefaultAsync(d => d.Id == query.DictionaryId, cancellationToken);

        if (dictionary is null)
        {
            return null;
        }

        var rights = dictionary.GetEffectiveRights(user.UserId, user.GroupIds);
        bool Has(DictionaryRights r) => (rights & r) == r;

        var versions = await db.DictionaryVersions.AsNoTracking()
            .Where(v => v.DictionaryId == dictionary.Id && v.Status != VersionStatus.Draft)
            .OrderByDescending(v => v.PublishedAt)
            .Select(v => new { v.Id, v.Version, v.Status, v.PublishedAt, v.PublishedBy, v.ChangeNote })
            .ToListAsync(cancellationToken);

        var children = await db.Dictionaries.AsNoTracking()
            .Where(d => d.ParentDictionaryId == dictionary.Id)
            .Select(d => new
            {
                Dictionary = d,
                Published = d.Versions.Where(v => v.Status == VersionStatus.Published).Select(v => v.Version).FirstOrDefault(),
                HasDraft = d.Versions.Any(v => v.Status == VersionStatus.Draft),
            })
            .ToListAsync(cancellationToken);

        var tokenIds = dictionary.TokenGrants.Select(g => g.ApiTokenId).ToList();
        var tokens = Has(DictionaryRights.ManageApiTokens) && tokenIds.Count > 0
            ? await db.ApiTokens.AsNoTracking().Where(t => tokenIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, cancellationToken)
            : new Dictionary<Guid, ApiToken>();

        var canSeeDraft = Has(DictionaryRights.ReadDraft);
        VersionBump? requiredBump = canSeeDraft && dictionary.Draft is not null ? dictionary.CalculateRequiredBump() : null;

        return new DictionaryDetailsDto(
            Mapping.ToSummary(dictionary, dictionary.PublishedVersion?.Version, dictionary.Draft is not null),
            dictionary.IsOwner(user.UserId),
            DictionaryRightsMapper.ToNames(rights),
            dictionary.PublishedVersion is { } published ? Mapping.ToDto(published) : null,
            canSeeDraft && dictionary.Draft is { } draft ? Mapping.ToDto(draft) : null,
            versions.Select(v => new VersionInfoDto(v.Id, v.Version?.ToString(), v.Status, v.PublishedAt, v.PublishedBy, v.ChangeNote)).ToList(),
            Has(DictionaryRights.ManagePermissions)
                ? dictionary.Permissions
                    .Select(p => new PermissionDto(p.PrincipalType, p.PrincipalId, DictionaryRightsMapper.ToNames(p.Rights), p.GrantedAt, p.GrantedBy))
                    .ToList()
                : [],
            dictionary.TokenGrants
                .Where(g => tokens.ContainsKey(g.ApiTokenId))
                .Select(g =>
                {
                    var t = tokens[g.ApiTokenId];
                    return new TokenGrantDto(t.Id, t.ParentModuleId, t.Name, t.Prefix, t.IsActive, DictionaryRightsMapper.ToNames(g.Rights));
                })
                .ToList(),
            children.Select(c => Mapping.ToSummary(c.Dictionary, c.Published, c.HasDraft)).ToList(),
            requiredBump);
    }
}

internal sealed class GetDictionaryHistoryHandler(DictionariesDbContext db, ICurrentUser user)
    : IQueryHandler<GetDictionaryHistoryQuery, HistoryPage?>
{
    public async Task<HistoryPage?> HandleAsync(GetDictionaryHistoryQuery query, CancellationToken cancellationToken)
    {
        var dictionary = await db.Dictionaries.AsNoTracking()
            .Include(d => d.Permissions)
            .SingleOrDefaultAsync(d => d.Id == query.DictionaryId, cancellationToken);
        if (dictionary is null)
        {
            return null;
        }

        if (!dictionary.HasRights(user.UserId, user.GroupIds, DictionaryRights.ReadDraft))
        {
            return new HistoryPage([], null);
        }

        var take = Math.Clamp(query.First, 1, 200);
        var q = db.AuditEvents.AsNoTracking().Where(a => a.AggregateId == query.DictionaryId);
        if (query.After is { } after)
        {
            q = q.Where(a => a.Id < after);
        }

        var items = await q
            .OrderByDescending(a => a.Id)
            .Take(take + 1)
            .Select(a => new AuditEventDto(a.Id, a.EventType, a.DictionaryVersion, a.Payload, a.OccurredAt, a.UserId, a.UserName))
            .ToListAsync(cancellationToken);

        var next = items.Count > take ? items[take - 1].Id : (long?)null;
        return new HistoryPage(items.Take(take).ToList(), next);
    }
}

internal sealed class GetApiTokensHandler(DictionariesDbContext db) : IQueryHandler<GetApiTokensQuery, IReadOnlyList<ApiTokenDto>>
{
    public async Task<IReadOnlyList<ApiTokenDto>> HandleAsync(GetApiTokensQuery query, CancellationToken cancellationToken)
    {
        var q = db.ApiTokens.AsNoTracking();
        if (query.ParentModuleId is { } parentModuleId)
        {
            q = q.Where(t => t.ParentModuleId == parentModuleId);
        }

        var tokens = await q.OrderBy(t => t.Name).ToListAsync(cancellationToken);
        return tokens.Select(t => new ApiTokenDto(t.Id, t.ParentModuleId, t.Name, t.Prefix, t.CreatedAt, t.CreatedBy, t.RegeneratedAt, t.RevokedAt)).ToList();
    }
}
