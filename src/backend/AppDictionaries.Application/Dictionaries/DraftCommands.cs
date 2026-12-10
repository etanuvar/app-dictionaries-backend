using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.Dictionaries;

namespace AppDictionaries.Application.Dictionaries;

public sealed record CreateDraftCommand(Guid DictionaryId) : ICommand<Guid>;

public sealed class CreateDraftHandler(IDictionaryRepository repository, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<CreateDraftCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateDraftCommand command, CancellationToken cancellationToken)
    {
        var loaded = await repository.LoadAuthorizedAsync(command.DictionaryId, user, DictionaryRights.EditEntries, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        return loaded.Value.CreateDraft(user.UserId, clock.GetUtcNow()).Id;
    }
}

public sealed record UpsertEntryCommand(Guid DictionaryId, Guid? EntryKey, EntryData Entry) : ICommand<Guid>;

public sealed class UpsertEntryValidator : IValidator<UpsertEntryCommand>
{
    public IEnumerable<Error> Validate(UpsertEntryCommand c)
    {
        if (c.Entry is null)
        {
            yield return Error.Validation("entry.required", "Dane wpisu są wymagane.");
        }
    }
}

public sealed class UpsertEntryHandler(IDictionaryRepository repository, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<UpsertEntryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(UpsertEntryCommand command, CancellationToken cancellationToken)
    {
        var loaded = await repository.LoadAuthorizedAsync(command.DictionaryId, user, DictionaryRights.EditEntries, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        return loaded.Value.UpsertEntry(command.EntryKey, command.Entry, user.UserId, clock.GetUtcNow());
    }
}

public sealed record RemoveEntryCommand(Guid DictionaryId, Guid EntryKey) : ICommand<Unit>;

public sealed class RemoveEntryHandler(IDictionaryRepository repository, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<RemoveEntryCommand, Unit>
{
    public async Task<Result<Unit>> HandleAsync(RemoveEntryCommand command, CancellationToken cancellationToken)
    {
        var loaded = await repository.LoadAuthorizedAsync(command.DictionaryId, user, DictionaryRights.EditEntries, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        loaded.Value.RemoveEntry(command.EntryKey, user.UserId, clock.GetUtcNow());
        return Unit.Value;
    }
}

public sealed record DiscardDraftCommand(Guid DictionaryId) : ICommand<Unit>;

public sealed class DiscardDraftHandler(IDictionaryRepository repository, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<DiscardDraftCommand, Unit>
{
    public async Task<Result<Unit>> HandleAsync(DiscardDraftCommand command, CancellationToken cancellationToken)
    {
        var loaded = await repository.LoadAuthorizedAsync(command.DictionaryId, user, DictionaryRights.Publish, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        loaded.Value.DiscardDraft(user.UserId, clock.GetUtcNow());
        return Unit.Value;
    }
}

public sealed record PublishDraftCommand(Guid DictionaryId, VersionBump? RequestedBump, string? ChangeNote) : ICommand<string>;

public sealed class PublishDraftHandler(IDictionaryRepository repository, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<PublishDraftCommand, string>
{
    public async Task<Result<string>> HandleAsync(PublishDraftCommand command, CancellationToken cancellationToken)
    {
        var loaded = await repository.LoadAuthorizedAsync(command.DictionaryId, user, DictionaryRights.Publish, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        var dictionary = loaded.Value;
        IReadOnlySet<Guid>? parentKeys = null;
        if (dictionary.ParentDictionaryId is { } parentId)
        {
            var keys = await repository.GetPublishedEntryKeysAsync(parentId, cancellationToken);
            parentKeys = keys?.Values.ToHashSet();
        }

        var version = dictionary.Publish(command.RequestedBump, command.ChangeNote, parentKeys, user.UserId, clock.GetUtcNow());
        return version.ToString();
    }
}
