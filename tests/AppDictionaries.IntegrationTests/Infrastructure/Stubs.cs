using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Domain.Imports;

namespace AppDictionaries.IntegrationTests.Infrastructure;

public sealed class StubPermissionService : IPermissionServiceClient
{
    public bool Allowed { get; set; } = true;
    public bool IsAdministrator { get; set; } = true;
    public List<PermissionModule> Modules { get; } = [];

    public Task<bool> CanCreateDictionaryAsync(DictionaryScope scope, CancellationToken cancellationToken) => Task.FromResult(Allowed);

    public Task<bool> IsAdministratorAsync(Guid? moduleId, CancellationToken cancellationToken) => Task.FromResult(IsAdministrator);

    public Task<IReadOnlyList<PermissionModule>> GetModulesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PermissionModule>>(Modules);
}

public sealed class StubImportSourcePreview : AppDictionaries.Application.Imports.IImportSourcePreview
{
    public AppDictionaries.Application.Imports.ImportPreviewResult Result { get; set; } = new([], 0, null);

    public Task<Result<AppDictionaries.Application.Imports.ImportPreviewResult>> PreviewAsync(
        AppDictionaries.Application.Imports.PreviewImportSourceQuery query, CancellationToken cancellationToken) =>
        Task.FromResult<Result<AppDictionaries.Application.Imports.ImportPreviewResult>>(Result);
}

public sealed class StubImportProvider : IDictionaryImportProvider
{
    public string ProviderType => "stub";

    /// <summary>Wpisy zwracane per słownik (klucz: Id słownika).</summary>
    public Dictionary<Guid, IReadOnlyList<ImportedEntry>> Data { get; } = [];

    public Task<IReadOnlyList<ImportedEntry>> FetchAsync(ImportSource source, CancellationToken cancellationToken) =>
        Data.TryGetValue(source.DictionaryId, out var entries)
            ? Task.FromResult(entries)
            : throw new InvalidOperationException("Źródło niedostępne.");
}
