using AppDictionaries.Application.Abstractions;
using AppDictionaries.IntegrationTests.Infrastructure;

namespace AppDictionaries.IntegrationTests;

/// <summary>Zapytania GraphQL kreatora importu (mikroserwis uprawnień = <see cref="StubPermissionService"/>).</summary>
public sealed class ImportWizardTests(ApiFactory factory)
{
    private const string PreviewQuery = "query($input: PreviewImportSourceInput!) { previewImportSource(input: $input) { rowCount error rows { code } } }";

    private static readonly object PreviewVariables = new
    {
        input = new { providerType = "sql-server", configurationJson = """{"connectionString":"","query":"SELECT 1"}""", mappingJson = "{}", maxRows = 5 },
    };

    [Fact]
    public async Task Import_modules_come_from_permission_service()
    {
        var module = new PermissionModule(Guid.NewGuid(), "Aplikacja", [new PermissionSubModule(Guid.NewGuid(), "Proces")]);
        factory.Permissions.Modules.Add(module);
        try
        {
            var modules = (await factory.UserClient("wizard").GraphQL("{ importModules { id name subModules { id name } } }")).Data("importModules");

            var item = Assert.Single(modules.EnumerateArray());
            Assert.Equal(module.Id, item.GetProperty("id").GetGuid());
            Assert.Equal("Proces", Assert.Single(item.GetProperty("subModules").EnumerateArray()).GetProperty("name").GetString());
        }
        finally
        {
            factory.Permissions.Modules.Remove(module);
        }
    }

    [Fact]
    public async Task Preview_returns_source_error_to_administrator()
    {
        var preview = (await factory.UserClient("wizard").GraphQL(PreviewQuery, PreviewVariables)).Data("previewImportSource");

        Assert.Equal(0, preview.GetProperty("rowCount").GetInt32());
        Assert.Contains("Connection string", preview.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Preview_is_forbidden_for_non_administrator()
    {
        factory.Permissions.IsAdministrator = false;
        try
        {
            Assert.Equal("forbidden", (await factory.UserClient("wizard").GraphQL(PreviewQuery, PreviewVariables)).ErrorCode());
        }
        finally
        {
            factory.Permissions.IsAdministrator = true;
        }
    }
}
