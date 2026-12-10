namespace AppDictionaries.Api.Security;

public static class AuthPolicies
{
    /// <summary>Użytkownik UI zalogowany przez OpenID Connect (JWT).</summary>
    public const string UiUser = "UiUser";

    /// <summary>Inna usługa uwierzytelniona tokenem API aplikacji (nagłówek X-Api-Key).</summary>
    public const string ServiceRead = "ServiceRead";
}

public static class ApiTokenDefaults
{
    public const string Scheme = "ApiToken";
    public const string HeaderName = "X-Api-Key";
    public const string TokenIdClaim = "api_token_id";
    public const string ParentModuleIdClaim = "parent_module_id";
}

/// <summary>
/// Konfiguracja OIDC – wystarczą dwie wartości:
/// <c>Authority</c> (adres serwera OpenID Connect) i <c>ClientId</c> (identyfikator klienta, sprawdzany jako audience tokenu;
/// puste = audience nie jest sprawdzane, weryfikowany jest tylko wystawca i podpis).
/// </summary>
public sealed class AuthSettings
{
    public const string SectionName = "Auth";

    public string Authority { get; set; } = string.Empty;

    public string? ClientId { get; set; }

    /// <summary>Claim z GUID-ami grup użytkownika (opcjonalnie, domyślnie "groups").</summary>
    public string GroupsClaim { get; set; } = "groups";
}
