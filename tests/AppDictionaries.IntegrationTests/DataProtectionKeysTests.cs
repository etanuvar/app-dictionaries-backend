using AppDictionaries.Infrastructure;
using AppDictionaries.Infrastructure.Imports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AppDictionaries.IntegrationTests;

public sealed class DataProtectionKeysTests
{
    private static ServiceProvider Services(string keysPath)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:Provider"] = "InMemory",
            ["Hangfire:ServerEnabled"] = "false",
            ["DataProtection:KeysPath"] = keysPath,
        }).Build();
        return new ServiceCollection().AddLogging().AddInfrastructure(configuration).BuildServiceProvider();
    }

    [Fact]
    public void Keys_in_configured_directory_allow_decryption_after_restart()
    {
        var directory = Directory.CreateTempSubdirectory("dictionaries-keys-");
        try
        {
            string encrypted;
            using (var first = Services(directory.FullName))
            {
                encrypted = first.GetRequiredService<ImportConfigurationProtector>().Protect("sekret");
            }

            Assert.NotEmpty(directory.GetFiles("key-*.xml"));

            using var second = Services(directory.FullName);
            Assert.Equal("sekret", second.GetRequiredService<ImportConfigurationProtector>().Unprotect(encrypted));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
