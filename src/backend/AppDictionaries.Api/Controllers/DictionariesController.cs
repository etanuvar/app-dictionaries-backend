using AppDictionaries.Api.Security;
using AppDictionaries.Application.Abstractions;
using AppDictionaries.Application.Dictionaries;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AppDictionaries.Api.Controllers;

/// <summary>
/// API odczytu dla innych usług (service ↔ service), uwierzytelniane tokenem API aplikacji (nagłówek <c>X-Api-Key</c>).
/// Każdy token czyta słowniki globalne; pozostałe – zgodnie z uprawnieniami nadanymi tokenowi w danym słowniku.
/// </summary>
[ApiController]
[Route("api/v1/dictionaries")]
[Authorize(Policy = AuthPolicies.ServiceRead)]
[EnableRateLimiting(RateLimitPolicies.Service)]
public sealed class DictionariesController(IDispatcher dispatcher) : ControllerBase
{
    /// <summary>Opublikowane słowniki dostępne dla tokenu (brak parametrów = słowniki globalne).</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<PublishedDictionaryInfoDto>>> List(
        [FromQuery] Guid? parentModuleId, [FromQuery] Guid? moduleId, CancellationToken cancellationToken) =>
        Ok(await dispatcher.QueryAsync(new GetPublishedDictionariesQuery(User.ApiTokenId(), parentModuleId, moduleId), cancellationToken));

    /// <summary>Opublikowana wersja słownika (prawo ReadPublished). Obsługuje ETag / If-None-Match.</summary>
    [HttpGet("{code}")]
    public Task<ActionResult<PublishedDictionaryDto>> Get(
        string code, [FromQuery] Guid? parentModuleId, [FromQuery] Guid? moduleId, [FromQuery] bool includeInactive, CancellationToken cancellationToken) =>
        GetVersionInternal(code, parentModuleId, moduleId, null, includeInactive, cancellationToken);

    /// <summary>Bieżący draft słownika (prawo ReadDraft) – np. do testów integracji przed publikacją.</summary>
    [HttpGet("{code}/draft")]
    public Task<ActionResult<PublishedDictionaryDto>> GetDraft(
        string code, [FromQuery] Guid? parentModuleId, [FromQuery] Guid? moduleId, [FromQuery] bool includeInactive, CancellationToken cancellationToken) =>
        GetVersionInternal(code, parentModuleId, moduleId, GetPublishedDictionaryQuery.Draft, includeInactive, cancellationToken);

    /// <summary>Konkretna (także archiwalna) wersja słownika (prawo ReadVersions).</summary>
    [HttpGet("{code}/versions/{version}")]
    public Task<ActionResult<PublishedDictionaryDto>> GetVersion(
        string code, string version, [FromQuery] Guid? parentModuleId, [FromQuery] Guid? moduleId, [FromQuery] bool includeInactive, CancellationToken cancellationToken) =>
        GetVersionInternal(code, parentModuleId, moduleId, version, includeInactive, cancellationToken);

    /// <summary>Wpisy słownika-dziecka powiązane z wpisem słownika-rodzica (np. zadania projektu).</summary>
    [HttpGet("{code}/entries/{entryCode}/children/{childCode}")]
    public async Task<ActionResult<IReadOnlyList<PublishedEntryDto>>> GetChildren(
        string code, string entryCode, string childCode, [FromQuery] Guid? parentModuleId, [FromQuery] Guid? moduleId, CancellationToken cancellationToken)
    {
        var entries = await dispatcher.QueryAsync(
            new GetChildEntriesQuery(User.ApiTokenId(), code, entryCode, childCode, parentModuleId, moduleId), cancellationToken);
        return entries is null ? NotFound() : Ok(entries);
    }

    private async Task<ActionResult<PublishedDictionaryDto>> GetVersionInternal(
        string code, Guid? parentModuleId, Guid? moduleId, string? version, bool includeInactive, CancellationToken cancellationToken)
    {
        var dictionary = await dispatcher.QueryAsync(
            new GetPublishedDictionaryQuery(User.ApiTokenId(), code, parentModuleId, moduleId, version, includeInactive), cancellationToken);
        if (dictionary is null)
        {
            // Brak słownika i brak uprawnień tokenu wyglądają tak samo – nie ujawniamy istnienia słowników.
            return NotFound();
        }

        var etag = $"\"{dictionary.Id:N}:{dictionary.Version}:{(includeInactive ? 1 : 0)}\"";
        if (version != GetPublishedDictionaryQuery.Draft && Request.Headers.IfNoneMatch.Contains(etag))
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        if (version != GetPublishedDictionaryQuery.Draft)
        {
            Response.Headers.ETag = etag;
        }

        return Ok(dictionary);
    }
}

public static class RateLimitPolicies
{
    public const string Service = "service";
}
