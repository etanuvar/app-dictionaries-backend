using AppDictionaries.Api.Security;
using AppDictionaries.Application.Abstractions;
using AppDictionaries.Application.Dictionaries;
using AppDictionaries.Application.Imports;
using HotChocolate.Authorization;

namespace AppDictionaries.Api.GraphQL;

/// <summary>Zapytania GraphQL dla aplikacji zarządzającej słownikami.</summary>
[Authorize(Policy = AuthPolicies.UiUser)]
public sealed class Query
{
    public Task<IReadOnlyList<DictionarySummaryDto>> GetDictionaries(
        IDispatcher dispatcher,
        string? search = null,
        Guid? parentModuleId = null,
        Guid? moduleId = null,
        bool includeArchived = false,
        CancellationToken cancellationToken = default) =>
        dispatcher.QueryAsync(new GetDictionariesQuery(search, parentModuleId, moduleId, includeArchived), cancellationToken);

    public Task<DictionaryDetailsDto?> GetDictionary(Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        dispatcher.QueryAsync(new GetDictionaryDetailsQuery(id), cancellationToken);

    public Task<HistoryPage?> GetDictionaryHistory(
        Guid dictionaryId, IDispatcher dispatcher, int first = 50, long? after = null, CancellationToken cancellationToken = default) =>
        dispatcher.QueryAsync(new GetDictionaryHistoryQuery(dictionaryId, first, after), cancellationToken);

    /// <summary>Tokeny API aplikacji (bez wartości – te są widoczne tylko przy wygenerowaniu).</summary>
    public Task<IReadOnlyList<ApiTokenDto>> GetApiTokens(IDispatcher dispatcher, Guid? parentModuleId = null, CancellationToken cancellationToken = default) =>
        dispatcher.QueryAsync(new GetApiTokensQuery(parentModuleId), cancellationToken);

    /// <summary>Lista aplikacji (module) i procesów (subModule) do wyboru w kreatorze importu.</summary>
    public Task<IReadOnlyList<PermissionModule>> GetImportModules(IDispatcher dispatcher, CancellationToken cancellationToken) =>
        dispatcher.QueryAsync(new GetImportModulesQuery(), cancellationToken);

    /// <summary>
    /// Pobiera testowo pierwsze N rekordów ze źródła (HTTP/SQL) i zwraca je już po mapowaniu.
    /// Wymaga uprawnień administratora danego modułu (lub globalnego, gdy <c>parentModuleId</c> jest puste).
    /// </summary>
    public async Task<ImportPreviewResult> PreviewImportSource(PreviewImportSourceInput input, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.QueryAsync(
            new PreviewImportSourceQuery(input.ProviderType, input.ConfigurationJson, input.MappingJson, input.ParentModuleId, input.MaxRows),
            cancellationToken)).GetOrThrow();
}
