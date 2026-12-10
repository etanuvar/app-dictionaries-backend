using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.Imports;

namespace AppDictionaries.Infrastructure.Imports;

/// <summary>Konfiguracja providera HTTP (kolumna ImportSource.Configuration).</summary>
public sealed record HttpJsonImportConfiguration(string Url, string? ItemsPath = null, Dictionary<string, string>? Headers = null);

/// <summary>Mapowanie pól źródła na pola wpisu (kolumna ImportSource.Mapping).</summary>
public sealed record ImportMapping(
    string Code = "code",
    string Label = "label",
    string? Description = null,
    string? SortOrder = null,
    string? IsActive = null,
    string? ParentCode = null,
    string[]? Attributes = null);

/// <summary>
/// Pobiera wpisy z endpointu HTTP zwracającego JSON. Przykład konfiguracji:
/// <c>{"url":"https://projects/api/projects","itemsPath":"data.items"}</c>,
/// mapowanie: <c>{"code":"id","label":"name","parentCode":"programId","attributes":["owner"]}</c>.
/// </summary>
internal sealed class HttpJsonImportProvider(IHttpClientFactory httpClientFactory) : IDictionaryImportProvider
{
    public const string Type = "http-json";
    internal const string HttpClientName = "dictionary-imports";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string ProviderType => Type;

    public async Task<IReadOnlyList<ImportedEntry>> FetchAsync(ImportSource source, CancellationToken cancellationToken)
    {
        var config = JsonSerializer.Deserialize<HttpJsonImportConfiguration>(source.ConfigurationJson, JsonOptions)
            ?? throw new InvalidOperationException("Brak konfiguracji źródła HTTP.");
        var mapping = JsonSerializer.Deserialize<ImportMapping>(source.MappingJson, JsonOptions) ?? new ImportMapping();

        using var request = new HttpRequestMessage(HttpMethod.Get, config.Url);
        foreach (var (name, value) in config.Headers ?? new Dictionary<string, string>())
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var json = await JsonNode.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);

        return Map(json, config.ItemsPath, mapping);
    }

    internal static IReadOnlyList<ImportedEntry> Map(JsonNode? root, string? itemsPath, ImportMapping mapping)
    {
        var items = Navigate(root, itemsPath) as JsonArray
            ?? throw new InvalidOperationException($"Ścieżka '{itemsPath}' nie wskazuje tablicy.");

        return items
            .OfType<JsonObject>()
            .Select((item, index) => new ImportedEntry(
                Code: Read(item, mapping.Code) ?? throw new InvalidOperationException($"Element {index} nie ma pola '{mapping.Code}'."),
                Label: Read(item, mapping.Label) ?? Read(item, mapping.Code)!,
                Description: mapping.Description is null ? null : Read(item, mapping.Description),
                SortOrder: mapping.SortOrder is not null && int.TryParse(Read(item, mapping.SortOrder), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : index,
                IsActive: mapping.IsActive is null || !bool.TryParse(Read(item, mapping.IsActive), out var active) || active,
                ParentCode: mapping.ParentCode is null ? null : Read(item, mapping.ParentCode),
                AttributesJson: BuildAttributes(item, mapping.Attributes)))
            .ToList();
    }

    private static JsonNode? Navigate(JsonNode? node, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return node;
        }

        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            node = node?[segment];
        }

        return node;
    }

    private static string? Read(JsonObject item, string path) =>
        Navigate(item, path) switch
        {
            null => null,
            JsonValue v => v.ToString(),
            var other => other.ToJsonString(),
        };

    private static string? BuildAttributes(JsonObject item, string[]? attributes)
    {
        if (attributes is not { Length: > 0 })
        {
            return null;
        }

        var result = new JsonObject();
        foreach (var name in attributes)
        {
            result[name] = Navigate(item, name)?.DeepClone();
        }

        return result.ToJsonString();
    }
}
