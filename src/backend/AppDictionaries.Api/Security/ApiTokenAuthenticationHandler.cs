using System.Security.Claims;
using System.Text.Encodings.Web;
using AppDictionaries.Application.Abstractions;
using AppDictionaries.Application.Dictionaries;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace AppDictionaries.Api.Security;

/// <summary>Uwierzytelnianie tokenem API aplikacji (<c>X-Api-Key: prefix.secret</c>) dla wywołań service-to-service.</summary>
internal sealed class ApiTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IDispatcher dispatcher)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ApiTokenDefaults.HeaderName, out var values) || string.IsNullOrWhiteSpace(values.ToString()))
        {
            return AuthenticateResult.NoResult();
        }

        var identity = await dispatcher.QueryAsync(new ValidateApiTokenQuery(values.ToString().Trim()), Context.RequestAborted);
        if (identity is null)
        {
            return AuthenticateResult.Fail("Invalid API token.");
        }

        var claims = new[]
        {
            new Claim("sub", $"apitoken:{identity.ApiTokenId}"),
            new Claim("name", identity.Name),
            new Claim(ApiTokenDefaults.TokenIdClaim, identity.ApiTokenId.ToString()),
            new Claim(ApiTokenDefaults.ParentModuleIdClaim, identity.ParentModuleId.ToString()),
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }
}
