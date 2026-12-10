using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Dictionaries;

namespace AppDictionaries.Application.Dictionaries;

// ---------------- Uprawnienia użytkowników i grup ----------------

public sealed record GrantPermissionCommand(
    Guid DictionaryId, PrincipalType PrincipalType, string PrincipalId, IReadOnlyCollection<DictionaryRightName> Rights) : ICommand<Unit>;

public sealed class GrantPermissionHandler(IDictionaryRepository repository, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<GrantPermissionCommand, Unit>
{
    public async Task<Result<Unit>> HandleAsync(GrantPermissionCommand command, CancellationToken cancellationToken)
    {
        var loaded = await repository.LoadAuthorizedAsync(command.DictionaryId, user, DictionaryRights.ManagePermissions, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        var dictionary = loaded.Value;
        dictionary.GrantPermission(
            command.PrincipalType,
            command.PrincipalId,
            DictionaryRightsMapper.ToFlags(command.Rights),
            dictionary.GetEffectiveRights(user.UserId, user.GroupIds),
            user.UserId,
            clock.GetUtcNow());
        return Unit.Value;
    }
}

public sealed record RevokePermissionCommand(Guid DictionaryId, PrincipalType PrincipalType, string PrincipalId) : ICommand<Unit>;

public sealed class RevokePermissionHandler(IDictionaryRepository repository, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<RevokePermissionCommand, Unit>
{
    public async Task<Result<Unit>> HandleAsync(RevokePermissionCommand command, CancellationToken cancellationToken)
    {
        var loaded = await repository.LoadAuthorizedAsync(command.DictionaryId, user, DictionaryRights.ManagePermissions, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        loaded.Value.RevokePermission(command.PrincipalType, command.PrincipalId, user.UserId, clock.GetUtcNow());
        return Unit.Value;
    }
}

// ---------------- Właściciel ----------------

public sealed record TransferOwnershipCommand(Guid DictionaryId, string NewOwnerUserId) : ICommand<Unit>;

public sealed class TransferOwnershipHandler(IDictionaryRepository repository, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<TransferOwnershipCommand, Unit>
{
    public async Task<Result<Unit>> HandleAsync(TransferOwnershipCommand command, CancellationToken cancellationToken)
    {
        var dictionary = await repository.GetAsync(command.DictionaryId, cancellationToken);
        if (dictionary is null)
        {
            return Error.NotFound("dictionary.not_found", $"Słownik {command.DictionaryId} nie istnieje.");
        }

        dictionary.TransferOwnership(command.NewOwnerUserId, user.UserId, clock.GetUtcNow());
        return Unit.Value;
    }
}

// ---------------- Dostęp tokenów API do słownika ----------------

/// <summary>Nadaje/zmienia uprawnienia tokenu aplikacji (ParentModuleId) do słownika.</summary>
public sealed record GrantTokenAccessCommand(Guid DictionaryId, Guid ParentModuleId, IReadOnlyCollection<ApiTokenRightName> Rights) : ICommand<Unit>;

public sealed class GrantTokenAccessHandler(IDictionaryRepository repository, IApiTokenRepository tokens, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<GrantTokenAccessCommand, Unit>
{
    public async Task<Result<Unit>> HandleAsync(GrantTokenAccessCommand command, CancellationToken cancellationToken)
    {
        var loaded = await repository.LoadAuthorizedAsync(command.DictionaryId, user, DictionaryRights.ManageApiTokens, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        var token = await tokens.GetByParentModuleAsync(command.ParentModuleId, cancellationToken);
        if (token is null)
        {
            return Error.NotFound("apitoken.not_found", "Aplikacja nie ma jeszcze tokenu API – wygeneruj go najpierw.");
        }

        loaded.Value.GrantTokenAccess(token.Id, DictionaryRightsMapper.ToFlags(command.Rights), user.UserId, clock.GetUtcNow());
        return Unit.Value;
    }
}

public sealed record RevokeTokenAccessCommand(Guid DictionaryId, Guid ApiTokenId) : ICommand<Unit>;

public sealed class RevokeTokenAccessHandler(IDictionaryRepository repository, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<RevokeTokenAccessCommand, Unit>
{
    public async Task<Result<Unit>> HandleAsync(RevokeTokenAccessCommand command, CancellationToken cancellationToken)
    {
        var loaded = await repository.LoadAuthorizedAsync(command.DictionaryId, user, DictionaryRights.ManageApiTokens, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        loaded.Value.RevokeTokenAccess(command.ApiTokenId, user.UserId, clock.GetUtcNow());
        return Unit.Value;
    }
}

// ---------------- Tokeny API aplikacji ----------------

public sealed record CreatedApiToken(Guid Id, Guid ParentModuleId, string Name, string Prefix, string PlainTextToken);

/// <summary>Generuje token aplikacji (jeśli brak) albo nowy sekret istniejącego. Jawna wartość jest zwracana tylko raz.</summary>
public sealed record RegenerateApiTokenCommand(Guid ParentModuleId) : ICommand<CreatedApiToken>;

public sealed class RegenerateApiTokenHandler(IDictionaryRepository dictionaries, IApiTokenRepository tokens, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<RegenerateApiTokenCommand, CreatedApiToken>
{
    public async Task<Result<CreatedApiToken>> HandleAsync(RegenerateApiTokenCommand command, CancellationToken cancellationToken)
    {
        var token = await tokens.GetByParentModuleAsync(command.ParentModuleId, cancellationToken);
        if (!await ApiTokenAccess.CanManageAsync(dictionaries, token, command.ParentModuleId, user, cancellationToken))
        {
            return Error.Forbidden("Zarządzanie tokenem wymaga uprawnienia ManageApiTokens na słowniku tej aplikacji.");
        }

        var now = clock.GetUtcNow();
        string plain;
        if (token is null)
        {
            (token, plain) = ApiToken.Generate(command.ParentModuleId, $"Aplikacja {command.ParentModuleId}", user.UserId, now);
            tokens.Add(token);
        }
        else
        {
            plain = token.Regenerate(now);
        }

        return new CreatedApiToken(token.Id, token.ParentModuleId, token.Name, token.Prefix, plain);
    }
}

public sealed record RevokeApiTokenCommand(Guid ParentModuleId) : ICommand<Unit>;

public sealed class RevokeApiTokenHandler(IDictionaryRepository dictionaries, IApiTokenRepository tokens, ICurrentUser user, TimeProvider clock)
    : ICommandHandler<RevokeApiTokenCommand, Unit>
{
    public async Task<Result<Unit>> HandleAsync(RevokeApiTokenCommand command, CancellationToken cancellationToken)
    {
        var token = await tokens.GetByParentModuleAsync(command.ParentModuleId, cancellationToken);
        if (token is null)
        {
            return Error.NotFound("apitoken.not_found", "Aplikacja nie ma tokenu API.");
        }

        if (!await ApiTokenAccess.CanManageAsync(dictionaries, token, command.ParentModuleId, user, cancellationToken))
        {
            return Error.Forbidden();
        }

        token.Revoke(clock.GetUtcNow());
        return Unit.Value;
    }
}

internal static class ApiTokenAccess
{
    /// <summary>Tokenem aplikacji zarządza jego twórca lub osoba z ManageApiTokens na dowolnym słowniku tej aplikacji.</summary>
    public static async Task<bool> CanManageAsync(
        IDictionaryRepository dictionaries, ApiToken? token, Guid parentModuleId, ICurrentUser user, CancellationToken cancellationToken)
    {
        if (token is not null && token.CreatedBy == user.UserId)
        {
            return true;
        }

        var appDictionaries = await dictionaries.GetByParentModuleAsync(parentModuleId, cancellationToken);
        return appDictionaries.Any(d => d.HasRights(user.UserId, user.GroupIds, DictionaryRights.ManageApiTokens));
    }
}
