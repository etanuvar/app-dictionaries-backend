using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Dictionaries;

namespace AppDictionaries.Application.Dictionaries;

// ---------------- CreateDictionary ----------------

public sealed record CreateDictionaryCommand(
    string Code,
    string Name,
    string? Description,
    Guid? ParentModuleId,
    Guid? ModuleId,
    Guid? ParentDictionaryId = null,
    DictionarySourceType SourceType = DictionarySourceType.Manual) : ICommand<CreateDictionaryResult>;

/// <summary>
/// Wynik utworzenia słownika. Jeśli dla aplikacji (ParentModuleId) nie było jeszcze tokenu API,
/// zostaje utworzony, a jego jawna wartość jest zwracana tylko ten jeden raz.
/// </summary>
public sealed record CreateDictionaryResult(Guid Id, CreatedApiToken? GeneratedApiToken);

public sealed class CreateDictionaryValidator : IValidator<CreateDictionaryCommand>
{
    public IEnumerable<Error> Validate(CreateDictionaryCommand c)
    {
        if (string.IsNullOrWhiteSpace(c.Code))
        {
            yield return Error.Validation("dictionary.code_required", "Kod słownika jest wymagany.");
        }

        if (string.IsNullOrWhiteSpace(c.Name))
        {
            yield return Error.Validation("dictionary.name_required", "Nazwa słownika jest wymagana.");
        }

        if (c.ModuleId is not null && c.ParentModuleId is null)
        {
            yield return Error.Validation("scope.module_without_parent", "Słownik procesu wymaga ParentModuleId.");
        }
    }
}

public sealed class CreateDictionaryHandler(
    IDictionaryRepository repository,
    IApiTokenRepository tokens,
    IPermissionServiceClient permissionService,
    ICurrentUser user,
    TimeProvider clock) : ICommandHandler<CreateDictionaryCommand, CreateDictionaryResult>
{
    public async Task<Result<CreateDictionaryResult>> HandleAsync(CreateDictionaryCommand command, CancellationToken cancellationToken)
    {
        var scope = DictionaryScope.Create(command.ParentModuleId, command.ModuleId);

        if (!await permissionService.CanCreateDictionaryAsync(scope, cancellationToken))
        {
            return Error.Forbidden("Nie masz uprawnień do tworzenia słowników w tym zakresie.");
        }

        if (await repository.CodeExistsAsync(command.Code.Trim(), scope, cancellationToken))
        {
            return Error.Conflict("dictionary.code_duplicate", $"Słownik o kodzie '{command.Code}' już istnieje w tym zakresie.");
        }

        var now = clock.GetUtcNow();
        var dictionary = Dictionary.Create(command.Code, command.Name, command.Description, scope, command.SourceType, user.UserId, now);

        if (command.ParentDictionaryId is { } parentId)
        {
            var parent = await repository.GetAsync(parentId, cancellationToken);
            if (parent is null)
            {
                return Error.NotFound("dictionary.parent_not_found", "Słownik-rodzic nie istnieje.");
            }

            dictionary.SetParent(parent, user.UserId, now);
        }

        // Słownik aplikacji/procesu: token API aplikacji dostaje domyślnie odczyt opublikowanej wersji.
        CreatedApiToken? generated = null;
        if (scope.ParentModuleId is { } parentModuleId)
        {
            var token = await tokens.GetByParentModuleAsync(parentModuleId, cancellationToken);
            if (token is null)
            {
                (token, var plain) = ApiToken.Generate(parentModuleId, $"Aplikacja {parentModuleId}", user.UserId, now);
                tokens.Add(token);
                generated = new CreatedApiToken(token.Id, parentModuleId, token.Name, token.Prefix, plain);
            }

            dictionary.GrantTokenAccess(token.Id, ApiTokenRights.ReadPublished, user.UserId, now);
        }

        repository.Add(dictionary);
        return new CreateDictionaryResult(dictionary.Id, generated);
    }
}

// ---------------- UpdateDictionaryMetadata ----------------

public sealed record UpdateDictionaryMetadataCommand(Guid DictionaryId, string Name, string? Description) : ICommand<Unit>;

public sealed class UpdateDictionaryMetadataHandler(IDictionaryRepository repository, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<UpdateDictionaryMetadataCommand, Unit>
{
    public async Task<Result<Unit>> HandleAsync(UpdateDictionaryMetadataCommand command, CancellationToken cancellationToken)
    {
        var loaded = await repository.LoadAuthorizedAsync(command.DictionaryId, user, DictionaryRights.EditMetadata, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        loaded.Value.UpdateMetadata(command.Name, command.Description, user.UserId, clock.GetUtcNow());
        return Unit.Value;
    }
}

// ---------------- SetParentDictionary ----------------

public sealed record SetParentDictionaryCommand(Guid DictionaryId, Guid? ParentDictionaryId) : ICommand<Unit>;

public sealed class SetParentDictionaryHandler(IDictionaryRepository repository, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<SetParentDictionaryCommand, Unit>
{
    private const int MaxDepth = 32;

    public async Task<Result<Unit>> HandleAsync(SetParentDictionaryCommand command, CancellationToken cancellationToken)
    {
        var loaded = await repository.LoadAuthorizedAsync(command.DictionaryId, user, DictionaryRights.EditMetadata, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        Dictionary? parent = null;
        if (command.ParentDictionaryId is { } parentId)
        {
            parent = await repository.GetAsync(parentId, cancellationToken);
            if (parent is null)
            {
                return Error.NotFound("dictionary.parent_not_found", "Słownik-rodzic nie istnieje.");
            }

            // Wykrywanie cyklu: idziemy w górę od nowego rodzica.
            Guid? current = parentId;
            for (var depth = 0; current is not null && depth < MaxDepth; depth++)
            {
                if (current == command.DictionaryId)
                {
                    return Error.Validation("relation.cycle", "Relacja utworzyłaby cykl.");
                }

                current = await repository.GetParentIdAsync(current.Value, cancellationToken);
            }
        }

        loaded.Value.SetParent(parent, user.UserId, clock.GetUtcNow());
        return Unit.Value;
    }
}

// ---------------- ArchiveDictionary ----------------

public sealed record ArchiveDictionaryCommand(Guid DictionaryId) : ICommand<Unit>;

public sealed class ArchiveDictionaryHandler(IDictionaryRepository repository, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<ArchiveDictionaryCommand, Unit>
{
    public async Task<Result<Unit>> HandleAsync(ArchiveDictionaryCommand command, CancellationToken cancellationToken)
    {
        var loaded = await repository.LoadAuthorizedAsync(command.DictionaryId, user, DictionaryRights.EditMetadata, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        loaded.Value.Archive(user.UserId, clock.GetUtcNow());
        return Unit.Value;
    }
}
