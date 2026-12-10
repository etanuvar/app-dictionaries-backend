using System.Security.Cryptography;
using System.Text;
using AppDictionaries.Domain.Common;

namespace AppDictionaries.Domain.ApiTokens;

/// <summary>Co token API może zrobić z danym słownikiem (konfigurowane per słownik).</summary>
[Flags]
public enum ApiTokenRights
{
    None = 0,

    /// <summary>Odczyt opublikowanej wersji.</summary>
    ReadPublished = 1 << 0,

    /// <summary>Odczyt wersji archiwalnych.</summary>
    ReadVersions = 1 << 1,

    /// <summary>Odczyt wersji roboczej (draft).</summary>
    ReadDraft = 1 << 2,

    All = ReadPublished | ReadVersions | ReadDraft,
}

public sealed record ApiTokenCreated(Guid AggregateId, DateTimeOffset OccurredAt, Guid ParentModuleId, string Name, string Prefix)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record ApiTokenRegenerated(Guid AggregateId, DateTimeOffset OccurredAt, string Prefix) : DomainEvent(AggregateId, OccurredAt);

public sealed record ApiTokenRevoked(Guid AggregateId, DateTimeOffset OccurredAt) : DomainEvent(AggregateId, OccurredAt);

/// <summary>
/// Token API aplikacji (jeden na ParentModuleId). Każdy aktywny token może czytać słowniki globalne;
/// dostęp do słowników aplikacji/procesu daje wpis <c>DictionaryTokenGrant</c> na słowniku.
/// W bazie przechowywany jest wyłącznie hash SHA-256. Format: <c>{prefix}.{secret}</c>.
/// </summary>
public sealed class ApiToken : AggregateRoot
{
    private ApiToken()
    {
    }

    public Guid ParentModuleId { get; private set; }
    public string Name { get; private set; } = default!;
    public string Prefix { get; private set; } = default!;
    public string KeyHash { get; private set; } = default!;
    public DateTimeOffset CreatedAt { get; private set; }
    public string CreatedBy { get; private set; } = default!;
    public DateTimeOffset? RegeneratedAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsActive => RevokedAt is null;

    public static (ApiToken Token, string PlainText) Generate(Guid parentModuleId, string name, string userId, DateTimeOffset now)
    {
        if (parentModuleId == Guid.Empty)
        {
            throw new DomainException("apitoken.module_required", "Token API musi być przypisany do aplikacji (ParentModuleId).");
        }

        if (string.IsNullOrWhiteSpace(name) || name.Length > 200)
        {
            throw new DomainException("apitoken.name_invalid", "Nazwa tokenu jest wymagana (maks. 200 znaków).");
        }

        var token = new ApiToken
        {
            Id = Guid.CreateVersion7(),
            ParentModuleId = parentModuleId,
            Name = name.Trim(),
            CreatedAt = now,
            CreatedBy = userId,
        };
        var plain = token.SetNewSecret();
        token.Raise(new ApiTokenCreated(token.Id, now, parentModuleId, token.Name, token.Prefix));
        return (token, plain);
    }

    /// <summary>Generuje nowy sekret (stary przestaje działać) i przywraca token, jeśli był unieważniony.</summary>
    public string Regenerate(DateTimeOffset now)
    {
        var plain = SetNewSecret();
        RegeneratedAt = now;
        RevokedAt = null;
        Raise(new ApiTokenRegenerated(Id, now, Prefix));
        return plain;
    }

    public void Revoke(DateTimeOffset now)
    {
        if (RevokedAt is not null)
        {
            return;
        }

        RevokedAt = now;
        Raise(new ApiTokenRevoked(Id, now));
    }

    public bool Verify(string secret) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(secret)), Encoding.ASCII.GetBytes(KeyHash));

    public static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    private string SetNewSecret()
    {
        Prefix = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        KeyHash = Hash(secret);
        return $"{Prefix}.{secret}";
    }
}
