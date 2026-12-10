using Microsoft.AspNetCore.DataProtection;

namespace AppDictionaries.Infrastructure.Imports;

/// <summary>
/// Szyfruje/odszyfrowuje treść konfiguracji źródła importu (connection string, nagłówki HTTP)
/// za pomocą ASP.NET Core Data Protection – klucze są w kluczyku aplikacji, nie w bazie.
/// W bazie konfiguracja jest przechowywana z prefiksem <see cref="EncryptedPrefix"/>.
/// </summary>
public sealed class ImportConfigurationProtector
{
    private const string EncryptedPrefix = "enc:v1:";
    private readonly IDataProtector _protector;

    public ImportConfigurationProtector(IDataProtectionProvider provider) =>
        _protector = provider.CreateProtector("AppDictionaries.ImportSource.Configuration.v1");

    /// <summary>Zwraca gotową do zapisu wartość (zawsze zaszyfrowaną).</summary>
    public string Protect(string plainJson) =>
        string.IsNullOrEmpty(plainJson) ? plainJson : EncryptedPrefix + _protector.Protect(plainJson);

    /// <summary>Odszyfrowuje wartość z bazy (akceptuje też starą, nieszyfrowaną postać – tolerancja).</summary>
    public string Unprotect(string stored) =>
        stored.StartsWith(EncryptedPrefix, StringComparison.Ordinal)
            ? _protector.Unprotect(stored[EncryptedPrefix.Length..])
            : stored;
}
