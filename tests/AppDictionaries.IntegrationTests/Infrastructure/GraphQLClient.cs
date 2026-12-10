using System.Net.Http.Json;
using System.Text.Json;

namespace AppDictionaries.IntegrationTests.Infrastructure;

internal static class GraphQLClient
{
    public static async Task<JsonElement> GraphQL(this HttpClient client, string query, object? variables = null)
    {
        var response = await client.PostAsJsonAsync("/graphql", new { query, variables });
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return json;
    }

    public static JsonElement Data(this JsonElement response, string field)
    {
        if (response.TryGetProperty("errors", out var errors))
        {
            throw new InvalidOperationException($"GraphQL errors: {errors}");
        }

        return response.GetProperty("data").GetProperty(field);
    }

    public static string? ErrorCode(this JsonElement response) =>
        response.TryGetProperty("errors", out var errors) && errors[0].TryGetProperty("extensions", out var ext) && ext.TryGetProperty("code", out var code)
            ? code.GetString()
            : null;

    public static string UniqueCode(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..30];
}
