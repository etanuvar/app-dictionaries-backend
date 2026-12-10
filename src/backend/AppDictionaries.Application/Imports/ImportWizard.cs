using AppDictionaries.Application.Abstractions;

namespace AppDictionaries.Application.Imports;

/// <summary>Lista modułów (aplikacji) i procesów do wyboru w kreatorze importu.</summary>
public sealed record GetImportModulesQuery : IQuery<IReadOnlyList<PermissionModule>>;

public sealed class GetImportModulesHandler(IPermissionServiceClient permissionService) : IQueryHandler<GetImportModulesQuery, IReadOnlyList<PermissionModule>>
{
    public Task<IReadOnlyList<PermissionModule>> HandleAsync(GetImportModulesQuery query, CancellationToken cancellationToken) =>
        permissionService.GetModulesAsync(cancellationToken);
}

/// <summary>Jeden wiersz podglądu w kreatorze (pierwsze N rekordów ze źródła po mapowaniu).</summary>
public sealed record ImportPreviewRow(string Code, string Label, string? Description, int SortOrder, bool IsActive, string? ParentCode, string? AttributesJson);

public sealed record ImportPreviewResult(IReadOnlyList<ImportPreviewRow> Rows, int RowCount, string? Error);

/// <summary>
/// Pobiera testowo kilka rekordów ze źródła (API/SQL) i zwraca je już po mapowaniu – żeby w UI było widać,
/// czy mapowanie działa. Nic nie zapisuje do bazy. Wymaga uprawnień administratora modułu (parentModuleId).
/// </summary>
public sealed record PreviewImportSourceQuery(
    string ProviderType,
    string ConfigurationJson,
    string MappingJson,
    Guid? ParentModuleId,
    int MaxRows = 10) : IQuery<Result<ImportPreviewResult>>;

/// <summary>
/// Wykonuje podgląd dla danego providera. Implementacja żyje w Infrastructure, bo zna detale klienta HTTP/SQL;
/// Application tylko sprawdza uprawnienia i woła ten port.
/// </summary>
public interface IImportSourcePreview
{
    Task<Result<ImportPreviewResult>> PreviewAsync(PreviewImportSourceQuery query, CancellationToken cancellationToken);
}

public sealed class PreviewImportSourceHandler(IImportSourcePreview preview, IPermissionServiceClient permissionService)
    : IQueryHandler<PreviewImportSourceQuery, Result<ImportPreviewResult>>
{
    public async Task<Result<ImportPreviewResult>> HandleAsync(PreviewImportSourceQuery query, CancellationToken cancellationToken)
    {
        if (!await permissionService.IsAdministratorAsync(query.ParentModuleId, cancellationToken))
        {
            return Error.Forbidden("Podgląd importu wymaga uprawnień administratora modułu.");
        }

        return await preview.PreviewAsync(query, cancellationToken);
    }
}
