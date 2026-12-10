using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace AppDictionaries.Api.Security;

internal static class SecurityExtensions
{
    public static IServiceCollection AddApiSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(AuthSettings.SectionName);
        services.Configure<AuthSettings>(section);
        var settings = section.Get<AuthSettings>() ?? new AuthSettings();

        services.AddHttpContextAccessor();
        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.Authority = settings.Authority;
                o.RequireHttpsMetadata = settings.Authority.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
                o.MapInboundClaims = false; // zachowujemy "sub" i "groups"
                o.TokenValidationParameters.NameClaimType = "name";
                if (string.IsNullOrWhiteSpace(settings.ClientId))
                {
                    o.TokenValidationParameters.ValidateAudience = false;
                }
                else
                {
                    o.Audience = settings.ClientId;
                }
            })
            .AddScheme<AuthenticationSchemeOptions, ApiTokenAuthenticationHandler>(ApiTokenDefaults.Scheme, null);

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthPolicies.UiUser, p => p
                .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser())
            .AddPolicy(AuthPolicies.ServiceRead, p => p
                .AddAuthenticationSchemes(ApiTokenDefaults.Scheme)
                .RequireClaim(ApiTokenDefaults.TokenIdClaim));

        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod()));

        return services;
    }

    internal static Guid ApiTokenId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ApiTokenDefaults.TokenIdClaim), out var id) ? id : Guid.Empty;
}
