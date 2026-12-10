using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.Imports;
using Microsoft.Data.SqlClient;

namespace AppDictionaries.Infrastructure.Imports;

/// <summary>
/// Konfiguracja providera MS SQL. Connection string trzymamy w kolumnie zaszyfrowanej
/// (patrz <see cref="ImportConfigurationProtector"/>) – nie jest widoczny w logach ani w UI po zapisie.
/// </summary>
public sealed record SqlImportConfiguration(string ConnectionString, string Query, int CommandTimeoutSeconds = 30);

/// <summary>Mapowanie kolumn zapytania SQL na pola wpisu słownika.</summary>
public sealed record SqlImportMapping(
    string Code = "code",
    string Label = "label",
    string? Description = null,
    string? SortOrder = null,
    string? IsActive = null,
    string? ParentCode = null,
    string[]? Attributes = null);

/// <summary>Pobiera wpisy z MS SQL (ADO.NET). Zapytanie powinno zwracać kolumny wskazane w mapowaniu.</summary>
internal sealed class SqlImportProvider : IDictionaryImportProvider
{
    public const string Type = "sql-server";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string ProviderType => Type;

    public async Task<IReadOnlyList<ImportedEntry>> FetchAsync(ImportSource source, CancellationToken cancellationToken)
    {
        var config = JsonSerializer.Deserialize<SqlImportConfiguration>(source.ConfigurationJson, JsonOptions)
            ?? throw new InvalidOperationException("Brak konfiguracji źródła SQL.");
        var mapping = JsonSerializer.Deserialize<SqlImportMapping>(source.MappingJson, JsonOptions) ?? new SqlImportMapping();

        return await FetchAsync(config, mapping, cancellationToken);
    }

    /// <summary>Pobranie bez zapisu – używane przez kreator do podglądu (pierwsze <paramref name="maxRows"/> wierszy).</summary>
    public static async Task<IReadOnlyList<ImportedEntry>> FetchAsync(
        SqlImportConfiguration config, SqlImportMapping mapping, CancellationToken cancellationToken, int? maxRows = null)
    {
        if (string.IsNullOrWhiteSpace(config.ConnectionString))
        {
            throw new InvalidOperationException("Connection string jest wymagany.");
        }

        if (string.IsNullOrWhiteSpace(config.Query))
        {
            throw new InvalidOperationException("Zapytanie SQL jest wymagane.");
        }

        await using var connection = new SqlConnection(config.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(config.Query, connection) { CommandTimeout = config.CommandTimeoutSeconds };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < reader.FieldCount; i++)
        {
            columns.Add(reader.GetName(i));
        }

        string? Read(string name) =>
            columns.Contains(name) && !reader.IsDBNull(reader.GetOrdinal(name))
                ? reader.GetValue(reader.GetOrdinal(name))?.ToString()
                : null;

        var entries = new List<ImportedEntry>();
        var index = 0;
        while (await reader.ReadAsync(cancellationToken))
        {
            var code = Read(mapping.Code) ?? throw new InvalidOperationException($"Wiersz {index} nie ma kolumny '{mapping.Code}'.");
            entries.Add(new ImportedEntry(
                Code: code,
                Label: Read(mapping.Label) ?? code,
                Description: mapping.Description is null ? null : Read(mapping.Description),
                SortOrder: mapping.SortOrder is not null && int.TryParse(Read(mapping.SortOrder), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : index,
                IsActive: mapping.IsActive is null || !bool.TryParse(Read(mapping.IsActive), out var active) || active,
                ParentCode: mapping.ParentCode is null ? null : Read(mapping.ParentCode),
                AttributesJson: BuildAttributes(reader, columns, mapping.Attributes)));
            index++;
            if (maxRows is not null && entries.Count >= maxRows)
            {
                break;
            }
        }

        return entries;
    }

    private static string? BuildAttributes(SqlDataReader reader, HashSet<string> columns, string[]? attributes)
    {
        if (attributes is not { Length: > 0 })
        {
            return null;
        }

        var result = new JsonObject();
        foreach (var name in attributes)
        {
            if (!columns.Contains(name))
            {
                continue;
            }

            var value = reader.GetValue(reader.GetOrdinal(name));
            result[name] = value is null or DBNull ? null : JsonValue.Create(value.ToString());
        }

        return result.ToJsonString();
    }
}
