using AppDictionaries.Domain.Common;

namespace AppDictionaries.Domain.Dictionaries;

/// <summary>Uprawnienie użytkownika (UserId) lub grupy (GUID) do zarządzania słownikiem.</summary>
public sealed class DictionaryPermission : Entity
{
    private DictionaryPermission()
    {
    }

    public Guid DictionaryId { get; private set; }
    public PrincipalType PrincipalType { get; private set; }
    public string PrincipalId { get; private set; } = default!;
    public DictionaryRights Rights { get; private set; }
    public DateTimeOffset GrantedAt { get; private set; }
    public string GrantedBy { get; private set; } = default!;

    internal static DictionaryPermission Create(
        Guid dictionaryId, PrincipalType principalType, string principalId, DictionaryRights rights, string grantedBy, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(principalId))
        {
            throw new DomainException("permission.principal_required", "Identyfikator użytkownika lub grupy jest wymagany.");
        }

        if (principalType == PrincipalType.Group && !Guid.TryParse(principalId, out _))
        {
            throw new DomainException("permission.group_not_guid", "Identyfikator grupy musi być GUID-em.");
        }

        return new DictionaryPermission
        {
            Id = Guid.CreateVersion7(),
            DictionaryId = dictionaryId,
            PrincipalType = principalType,
            PrincipalId = principalType == PrincipalType.Group ? Guid.Parse(principalId).ToString() : principalId.Trim(),
            Rights = rights,
            GrantedAt = now,
            GrantedBy = grantedBy,
        };
    }

    internal void Change(DictionaryRights rights, string grantedBy, DateTimeOffset now)
    {
        Rights = rights;
        GrantedBy = grantedBy;
        GrantedAt = now;
    }

    internal bool Matches(string userId, IReadOnlyCollection<Guid> groupIds) => PrincipalType switch
    {
        PrincipalType.User => string.Equals(PrincipalId, userId, StringComparison.Ordinal),
        PrincipalType.Group => Guid.TryParse(PrincipalId, out var g) && groupIds.Contains(g),
        _ => false,
    };
}
