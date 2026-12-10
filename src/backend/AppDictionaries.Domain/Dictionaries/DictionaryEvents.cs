using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Common;

namespace AppDictionaries.Domain.Dictionaries;

public sealed record DictionaryCreated(
    Guid AggregateId, DateTimeOffset OccurredAt, string Code, string Name, Guid? ParentModuleId, Guid? ModuleId, DictionarySourceType SourceType, string OwnerUserId)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record DictionaryMetadataUpdated(
    Guid AggregateId, DateTimeOffset OccurredAt, string OldName, string NewName, string? OldDescription, string? NewDescription)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record DictionaryParentChanged(Guid AggregateId, DateTimeOffset OccurredAt, Guid? OldParentId, Guid? NewParentId)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record DictionaryArchived(Guid AggregateId, DateTimeOffset OccurredAt) : DomainEvent(AggregateId, OccurredAt);

public sealed record DraftCreated(Guid AggregateId, DateTimeOffset OccurredAt, Guid VersionId, string? BasedOnVersion)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record DraftDiscarded(Guid AggregateId, DateTimeOffset OccurredAt, Guid VersionId) : DomainEvent(AggregateId, OccurredAt);

public sealed record DictionaryEntryAdded(Guid AggregateId, DateTimeOffset OccurredAt, Guid EntryKey, EntryData Entry)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record DictionaryEntryUpdated(Guid AggregateId, DateTimeOffset OccurredAt, Guid EntryKey, EntryData Before, EntryData After)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record DictionaryEntryRemoved(Guid AggregateId, DateTimeOffset OccurredAt, Guid EntryKey, EntryData Entry)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record DictionaryVersionPublished(
    Guid AggregateId, DateTimeOffset OccurredAt, Guid VersionId, string Version, string? PreviousVersion, VersionBump Bump, string? ChangeNote)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record PermissionGranted(
    Guid AggregateId, DateTimeOffset OccurredAt, PrincipalType PrincipalType, string PrincipalId, DictionaryRights Rights)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record PermissionRevoked(Guid AggregateId, DateTimeOffset OccurredAt, PrincipalType PrincipalType, string PrincipalId)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record OwnershipTransferred(Guid AggregateId, DateTimeOffset OccurredAt, string OldOwnerUserId, string NewOwnerUserId)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record TokenAccessGranted(Guid AggregateId, DateTimeOffset OccurredAt, Guid ApiTokenId, ApiTokenRights Rights)
    : DomainEvent(AggregateId, OccurredAt);

public sealed record TokenAccessRevoked(Guid AggregateId, DateTimeOffset OccurredAt, Guid ApiTokenId) : DomainEvent(AggregateId, OccurredAt);
