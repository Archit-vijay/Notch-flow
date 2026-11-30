using System.IO;
using System.Security.Cryptography;
using System.Security;
using System.Text.Json;

namespace NotchFlow.Services.Storage;

/// <summary>
/// Persists sensitive tokens and API keys to %APPDATA%\NotchFlow\ encrypted with
/// Windows DPAPI (DataProtectionScope.CurrentUser).  Only the current Windows user
/// can decrypt the data — no cloud, no plaintext.
/// </summary>
public sealed class SecureTokenStore
{
    private readonly string _directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NotchFlow");

    private string FilePath(string key) => Path.Combine(_directory, $"{key}.enc");

    public void Save(string key, string value)
    {
        Directory.CreateDirectory(_directory);
        var plainBytes = System.Text.Encoding.UTF8.GetBytes(value);
        var cipher = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(FilePath(key), cipher);
    }

    public string? Load(string key)
    {
        var path = FilePath(key);
        if (!File.Exists(path)) return null;
        try
        {
            var cipher = File.ReadAllBytes(path);
            var plain  = ProtectedData.Unprotect(cipher, null, DataProtectionScope.CurrentUser);
            return System.Text.Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return null;   // Key rotated / different user
        }
    }

    public void Delete(string key)
    {
        var path = FilePath(key);
        if (File.Exists(path)) File.Delete(path);
    }
}
