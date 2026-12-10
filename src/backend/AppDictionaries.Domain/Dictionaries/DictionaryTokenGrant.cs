using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Common;

namespace AppDictionaries.Domain.Dictionaries;

/// <summary>Co dany token API (aplikacja) może zrobić z tym słownikiem.</summary>
public sealed class DictionaryTokenGrant : Entity
{
    private DictionaryTokenGrant()
    {
    }

    public Guid DictionaryId { get; private set; }
    public Guid ApiTokenId { get; private set; }
    public ApiTokenRights Rights { get; private set; }
    public DateTimeOffset GrantedAt { get; private set; }
    public string GrantedBy { get; private set; } = default!;

    internal static DictionaryTokenGrant Create(Guid dictionaryId, Guid apiTokenId, ApiTokenRights rights, string userId, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            DictionaryId = dictionaryId,
            ApiTokenId = apiTokenId,
            Rights = rights,
            GrantedAt = now,
            GrantedBy = userId,
        };

    internal void Change(ApiTokenRights rights, string userId, DateTimeOffset now)
    {
        Rights = rights;
        GrantedAt = now;
        GrantedBy = userId;
    }
}
