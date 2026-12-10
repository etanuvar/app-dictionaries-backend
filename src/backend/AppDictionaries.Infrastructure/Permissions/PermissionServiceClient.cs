using System.Net.Http.Headers;
using System.Net.Http.Json;
using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.Dictionaries;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AppDictionaries.Infrastructure.Permissions;

public sealed class PermissionServiceOptions
{
    public const string SectionName = "PermissionService";

    /// <summary>
    /// Główny przełącznik: <c>false</c> wyłącza mikroserwis uprawnień (tryb testowy – patrz <see cref="AllowedWhenDisabled"/>).
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Adres bazowy mikroserwisu uprawnień. Wymagany, gdy <c>Enabled = true</c>.</summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>Ścieżka endpointu „czy użytkownik może utworzyć słownik”.</summary>
    public string CanCreatePath { get; set; } = "api/permissions/can-create-dictionary";

    /// <summary>Ścieżka endpointu „czy użytkownik jest administratorem modułu”.</summary>
    public string IsAdministratorPath { get; set; } = "api/permissions/is-administrator";

    /// <summary>Ścieżka endpointu zwracającego listę modułów i ich procesów (subModule).</summary>
    public string ModulesPath { get; set; } = "api/permissions/modules";

    public int CacheSeconds { get; set; } = 60;

    /// <summary>
    /// Odpowiedź gdy klient jest wyłączony: <c>true</c> = wszystko wolno (dev/testy),
    /// <c>false</c> = nic nie wolno (fail-closed na produkcji). Domyślnie <c>false</c>.
    /// </summary>
    public bool AllowedWhenDisabled { get; set; }

    /// <summary>Starsza nazwa (poprzednie wydanie) – wciąż honorowana, gdy <see cref="Enabled"/> = true i brak <see cref="BaseUrl"/>.</summary>
    public bool AllowAllWhenNotConfigured { get; set; }
}

/// <summary>
/// Pyta zewnętrzny mikroserwis o uprawnienia bieżącego użytkownika. Włączany/wyłączany w konfiguracji
/// – wyłączony (lub bez adresu) zwraca ustaloną odpowiedź do testów i puste listy.
/// </summary>
internal sealed class PermissionServiceClient(
    HttpClient httpClient,
    ICurrentUser user,
    IMemoryCache cache,
    IOptions<PermissionServiceOptions> options,
    ILogger<PermissionServiceClient> logger) : IPermissionServiceClient
{
    public Task<bool> CanCreateDictionaryAsync(DictionaryScope scope, CancellationToken cancellationToken) =>
        AskBoolAsync(
            cacheKey: $"perm:create:{user.UserId}:{scope}",
            path: $"{options.Value.CanCreatePath}?parentModuleId={scope.ParentModuleId}&moduleId={scope.ModuleId}",
            scopeLog: scope.ToString(),
            cancellationToken);

    public Task<bool> IsAdministratorAsync(Guid? moduleId, CancellationToken cancellationToken) =>
        AskBoolAsync(
            cacheKey: $"perm:admin:{user.UserId}:{moduleId}",
            path: $"{options.Value.IsAdministratorPath}?moduleId={moduleId}",
            scopeLog: moduleId?.ToString() ?? "global",
            cancellationToken);

    public async Task<IReadOnlyList<PermissionModule>> GetModulesAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.Enabled || settings.BaseUrl is null)
        {
            // Bez mikroserwisu nie znamy modułów – wracamy pustą listę; kreator pozwoli wpisać GUID-y ręcznie.
            return [];
        }

        var cacheKey = $"perm:modules:{user.UserId}";
        if (cache.TryGetValue<IReadOnlyList<PermissionModule>>(cacheKey, out var cached) && cached is not null)
        {
            return cached;
        }

        using var request = BuildRequest(HttpMethod.Get, settings.ModulesPath);
        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Permission service returned {StatusCode} for modules", (int)response.StatusCode);
                return [];
            }

            var modules = await response.Content.ReadFromJsonAsync<IReadOnlyList<PermissionModule>>(cancellationToken) ?? [];
            cache.Set(cacheKey, modules, TimeSpan.FromSeconds(settings.CacheSeconds));
            return modules;
        }
        catch (HttpRequestException ex)
        {
            logger.LogError(ex, "Permission service is unavailable");
            return [];
        }
    }

    private async Task<bool> AskBoolAsync(string cacheKey, string path, string scopeLog, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            return settings.AllowedWhenDisabled;
        }

        if (settings.BaseUrl is null)
        {
            return settings.AllowAllWhenNotConfigured;
        }

        if (cache.TryGetValue(cacheKey, out bool cached))
        {
            return cached;
        }

        using var request = BuildRequest(HttpMethod.Get, path);
        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Permission service returned {StatusCode} for {Scope}", (int)response.StatusCode, scopeLog);
                return false;
            }

            var body = await response.Content.ReadFromJsonAsync<AllowedResponse>(cancellationToken);
            var allowed = body?.Allowed ?? false;
            cache.Set(cacheKey, allowed, TimeSpan.FromSeconds(settings.CacheSeconds));
            return allowed;
        }
        catch (HttpRequestException ex)
        {
            // Fail-closed – brak odpowiedzi = brak uprawnień.
            logger.LogError(ex, "Permission service is unavailable");
            return false;
        }
    }

    private HttpRequestMessage BuildRequest(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, new Uri(options.Value.BaseUrl!, path));
        if (!string.IsNullOrEmpty(user.AccessToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        }

        return request;
    }

    private sealed record AllowedResponse(bool Allowed);
}
