using AppDictionaries.Api.Security;
using AppDictionaries.Application.Abstractions;
using AppDictionaries.Application.Dictionaries;
using AppDictionaries.Application.Imports;
using HotChocolate.Authorization;

namespace AppDictionaries.Api.GraphQL;

/// <summary>Mutacje GraphQL – cienka warstwa nad komendami CQRS.</summary>
[Authorize(Policy = AuthPolicies.UiUser)]
public sealed class Mutation
{
    /// <summary>
    /// Tworzy słownik; bieżący użytkownik zostaje jego właścicielem. Dla słownika aplikacji tworzony jest (jeśli brak)
    /// token API tej aplikacji – jego jawna wartość jest w <c>generatedApiToken</c> tylko ten jeden raz.
    /// </summary>
    public async Task<CreateDictionaryResult> CreateDictionary(CreateDictionaryInput input, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(
            new CreateDictionaryCommand(input.Code, input.Name, input.Description, input.ParentModuleId, input.ModuleId, input.ParentDictionaryId, input.SourceType),
            cancellationToken)).GetOrThrow();

    public async Task<bool> UpdateDictionaryMetadata(UpdateDictionaryMetadataInput input, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new UpdateDictionaryMetadataCommand(input.DictionaryId, input.Name, input.Description), cancellationToken)).Succeeded();

    public async Task<bool> SetParentDictionary(Guid dictionaryId, Guid? parentDictionaryId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new SetParentDictionaryCommand(dictionaryId, parentDictionaryId), cancellationToken)).Succeeded();

    public async Task<bool> ArchiveDictionary(Guid dictionaryId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new ArchiveDictionaryCommand(dictionaryId), cancellationToken)).Succeeded();

    public async Task<Guid> CreateDraft(Guid dictionaryId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new CreateDraftCommand(dictionaryId), cancellationToken)).GetOrThrow();

    public async Task<Guid> UpsertEntry(UpsertEntryInput input, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new UpsertEntryCommand(input.DictionaryId, input.EntryKey, input.ToEntryData()), cancellationToken)).GetOrThrow();

    public async Task<bool> RemoveEntry(Guid dictionaryId, Guid entryKey, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new RemoveEntryCommand(dictionaryId, entryKey), cancellationToken)).Succeeded();

    public async Task<bool> DiscardDraft(Guid dictionaryId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new DiscardDraftCommand(dictionaryId), cancellationToken)).Succeeded();

    /// <summary>Publikuje draft; zwraca nowy numer wersji SemVer.</summary>
    public async Task<string> PublishDraft(PublishDraftInput input, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new PublishDraftCommand(input.DictionaryId, input.Bump, input.ChangeNote), cancellationToken)).GetOrThrow();

    public async Task<bool> GrantPermission(GrantPermissionInput input, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new GrantPermissionCommand(input.DictionaryId, input.PrincipalType, input.PrincipalId, input.Rights), cancellationToken)).Succeeded();

    public async Task<bool> RevokePermission(RevokePermissionInput input, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new RevokePermissionCommand(input.DictionaryId, input.PrincipalType, input.PrincipalId), cancellationToken)).Succeeded();

    /// <summary>Przekazuje własność słownika (tylko obecny właściciel).</summary>
    public async Task<bool> TransferOwnership(TransferOwnershipInput input, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new TransferOwnershipCommand(input.DictionaryId, input.NewOwnerUserId), cancellationToken)).Succeeded();

    public async Task<bool> GrantTokenAccess(GrantTokenAccessInput input, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new GrantTokenAccessCommand(input.DictionaryId, input.ParentModuleId, input.Rights), cancellationToken)).Succeeded();

    public async Task<bool> RevokeTokenAccess(RevokeTokenAccessInput input, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new RevokeTokenAccessCommand(input.DictionaryId, input.ApiTokenId), cancellationToken)).Succeeded();

    /// <summary>Generuje nową wartość tokenu API aplikacji (tworzy token, jeśli go nie ma). Jawna wartość zwracana tylko raz.</summary>
    public async Task<CreatedApiToken> RegenerateApiToken(Guid parentModuleId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new RegenerateApiTokenCommand(parentModuleId), cancellationToken)).GetOrThrow();

    public async Task<bool> RevokeApiToken(Guid parentModuleId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new RevokeApiTokenCommand(parentModuleId), cancellationToken)).Succeeded();

    public async Task<Guid> ConfigureImportSource(ConfigureImportSourceInput input, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(
            new ConfigureImportSourceCommand(
                input.DictionaryId, input.ProviderType, input.ConfigurationJson, input.MappingJson, input.CronExpression, input.PublishMode, input.IsEnabled),
            cancellationToken)).GetOrThrow();

    public async Task<bool> RunImportNow(Guid importSourceId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.SendAsync(new RunImportNowCommand(importSourceId), cancellationToken)).Succeeded();
}
