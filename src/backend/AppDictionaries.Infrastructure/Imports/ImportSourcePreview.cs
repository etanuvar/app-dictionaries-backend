using System.Text.Json;
using System.Text.Json.Nodes;
using AppDictionaries.Application.Abstractions;
using AppDictionaries.Application.Imports;

namespace AppDictionaries.Infrastructure.Imports;

/// <summary>
/// Testowe pobranie danych dla kreatora: wykonuje jedno zapytanie (HTTP lub SQL), zwraca pierwsze N rekordów
/// po zastosowaniu mapowania. Nie dotyka bazy, nie szyfruje – konfiguracja jest przychodzącym tekstem z UI.
/// </summary>
internal sealed class ImportSourcePreview(IHttpClientFactory httpClientFactory) : IImportSourcePreview
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<Result<ImportPreviewResult>> PreviewAsync(PreviewImportSourceQuery query, CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<ImportedEntry> entries = query.ProviderType.ToLowerInvariant() switch
            {
                HttpJsonImportProvider.Type => await PreviewHttpAsync(query.ConfigurationJson, query.MappingJson, query.MaxRows, cancellationToken),
                SqlImportProvider.Type => await PreviewSqlAsync(query.ConfigurationJson, query.MappingJson, query.MaxRows, cancellationToken),
                _ => throw new InvalidOperationException($"Nieznany provider '{query.ProviderType}'."),
            };

            var rows = entries
                .Select(e => new ImportPreviewRow(e.Code, e.Label, e.Description, e.SortOrder, e.IsActive, e.ParentCode, e.AttributesJson))
                .ToList();
            return new ImportPreviewResult(rows, rows.Count, Error: null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or JsonException or Microsoft.Data.SqlClient.SqlException)
        {
            // Błąd konfiguracji / sieci / SQL zwracamy jako komunikat (nie wyjątek) – kreator pokazuje go użytkownikowi.
            return new ImportPreviewResult(Rows: [], RowCount: 0, Error: ex.Message);
        }
    }

    private async Task<IReadOnlyList<ImportedEntry>> PreviewHttpAsync(string configJson, string mappingJson, int maxRows, CancellationToken ct)
    {
        var config = JsonSerializer.Deserialize<HttpJsonImportConfiguration>(configJson, JsonOptions)
            ?? throw new InvalidOperationException("Brak konfiguracji HTTP.");
        var mapping = JsonSerializer.Deserialize<ImportMapping>(mappingJson, JsonOptions) ?? new ImportMapping();

        using var request = new HttpRequestMessage(HttpMethod.Get, config.Url);
        foreach (var (name, value) in config.Headers ?? new Dictionary<string, string>())
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        var client = httpClientFactory.CreateClient(HttpJsonImportProvider.HttpClientName);
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var json = await JsonNode.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return HttpJsonImportProvider.Map(json, config.ItemsPath, mapping).Take(maxRows).ToList();
    }

    private static async Task<IReadOnlyList<ImportedEntry>> PreviewSqlAsync(string configJson, string mappingJson, int maxRows, CancellationToken ct)
    {
        var config = JsonSerializer.Deserialize<SqlImportConfiguration>(configJson, JsonOptions)
            ?? throw new InvalidOperationException("Brak konfiguracji SQL.");
        var mapping = JsonSerializer.Deserialize<SqlImportMapping>(mappingJson, JsonOptions) ?? new SqlImportMapping();
        return await SqlImportProvider.FetchAsync(config, mapping, ct, maxRows);
    }
}
