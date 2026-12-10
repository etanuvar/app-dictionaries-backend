using System.Net;
using AppDictionaries.Application.Imports;
using AppDictionaries.Infrastructure.Imports;
using AppDictionaries.IntegrationTests.Infrastructure;

namespace AppDictionaries.IntegrationTests;

/// <summary>Podgląd źródła w kreatorze importu: HTTP na podstawionym handlerze, SQL tylko do walidacji konfiguracji.</summary>
public sealed class ImportSourcePreviewTests
{
    private const string HttpConfig = """{"url":"https://source.test/projects","itemsPath":"data.items","headers":{"X-Key":"abc"}}""";
    private const string HttpMapping = """{"code":"id","label":"name"}""";
    private const string ThreeItems = """{"data":{"items":[{"id":"P1","name":"Projekt 1"},{"id":"P2","name":"Projekt 2"},{"id":"P3","name":"Projekt 3"}]}}""";

    private static async Task<ImportPreviewResult> PreviewAsync(
        StubHttpMessageHandler http, string provider = "http-json", string config = HttpConfig, string mapping = HttpMapping, int maxRows = 10)
    {
        var result = await new ImportSourcePreview(http).PreviewAsync(
            new PreviewImportSourceQuery(provider, config, mapping, null, maxRows), TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess); // błędy źródła wracają w polu Error, nie jako błąd operacji
        return result.Value;
    }

    private static void AssertFailed(ImportPreviewResult result, string? expectedMessage = null)
    {
        Assert.Empty(result.Rows);
        Assert.Equal(0, result.RowCount);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        if (expectedMessage is not null)
        {
            Assert.Contains(expectedMessage, result.Error);
        }
    }

    [Fact]
    public async Task Http_preview_maps_rows_and_limits_them_to_max_rows()
    {
        var http = StubHttpMessageHandler.Json(ThreeItems);

        var result = await PreviewAsync(http, maxRows: 2);

        Assert.Null(result.Error);
        Assert.Equal(2, result.RowCount);
        Assert.Equal([("P1", "Projekt 1"), ("P2", "Projekt 2")], result.Rows.Select(r => (r.Code, r.Label)));
        var request = Assert.Single(http.Requests);
        Assert.Equal("https://source.test/projects", request.RequestUri!.AbsoluteUri);
        Assert.Equal("abc", Assert.Single(request.Headers.GetValues("X-Key")));
    }

    [Fact]
    public async Task Items_path_not_pointing_to_array_is_reported() =>
        AssertFailed(
            await PreviewAsync(StubHttpMessageHandler.Json(ThreeItems), config: """{"url":"https://source.test/projects","itemsPath":"data"}"""),
            "nie wskazuje tablicy");

    [Fact]
    public async Task Http_404_is_reported() =>
        AssertFailed(await PreviewAsync(StubHttpMessageHandler.Json("{}", HttpStatusCode.NotFound)), "404");

    [Fact]
    public async Task Invalid_json_from_source_is_reported() =>
        AssertFailed(await PreviewAsync(StubHttpMessageHandler.Json("<html>")));

    [Fact]
    public async Task Unknown_provider_is_reported() =>
        AssertFailed(await PreviewAsync(StubHttpMessageHandler.Unavailable(), provider: "nope"), "nope");

    [Fact]
    public async Task Sql_without_connection_string_is_reported() =>
        AssertFailed(
            await PreviewAsync(StubHttpMessageHandler.Unavailable(), provider: "sql-server", config: """{"connectionString":"","query":"SELECT 1"}""", mapping: "{}"),
            "Connection string");
}
