using System.Security.Claims;
using AppDictionaries.Application.Abstractions;
using Microsoft.Extensions.Options;

namespace AppDictionaries.Api.Security;

/// <summary>
/// Bieżący użytkownik z tokenu (claim <c>sub</c>, grupy z konfigurowalnego claimu).
/// Poza żądaniem HTTP (job synchronizacji) zwraca użytkownika systemowego.
/// </summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor, IOptions<AuthSettings> settings) : ICurrentUser
{
    public const string SystemUserId = "system:sync";

    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public string UserId =>
        Principal?.FindFirstValue("sub") ?? Principal?.FindFirstValue(ClaimTypes.NameIdentifier) ?? SystemUserId;

    public string? UserName =>
        Principal?.FindFirstValue("name") ?? Principal?.FindFirstValue("preferred_username") ?? (Principal is null ? "Synchronizacja" : null);

    public IReadOnlyCollection<Guid> GroupIds =>
        Principal?.FindAll(settings.Value.GroupsClaim)
            .Select(c => Guid.TryParse(c.Value, out var g) ? g : Guid.Empty)
            .Where(g => g != Guid.Empty)
            .ToHashSet() ?? [];

    public string? AccessToken
    {
        get
        {
            var header = accessor.HttpContext?.Request.Headers.Authorization.ToString();
            return header is not null && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..] : null;
        }
    }
}
