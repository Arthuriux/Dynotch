using System.Security.Cryptography;
using System.Text;
using Dynotch.Core.Music;

namespace Dynotch.App.Platform.Music;

/// <summary>
/// Secrets encrypted with DPAPI for the current Windows user (one file per secret under %LOCALAPPDATA%\Dynotch\secrets).
/// They never go into the settings JSON, exports or diagnostics.
/// </summary>
internal sealed class DpapiSecretStore(string folder) : ISecretStore
{
    private static readonly byte[] Entropy = "Dynotch.Secrets.v1"u8.ToArray();
    private readonly object _gate = new();

    public string? Get(string name)
    {
        lock (_gate)
        {
            try
            {
                var path = PathFor(name);
                if (!File.Exists(path))
                {
                    return null;
                }

                var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plain);
            }
            catch (Exception ex) when (ex is IOException or CryptographicException or UnauthorizedAccessException)
            {
                App.LogWarning($"Secret {name} could not be read: {ex.GetType().Name}");
                return null;
            }
        }
    }

    public void Set(string name, string? value)
    {
        lock (_gate)
        {
            var path = PathFor(name);
            if (string.IsNullOrWhiteSpace(value))
            {
                File.Delete(path);
                return;
            }

            Directory.CreateDirectory(folder);
            var cipher = ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), Entropy, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(path, cipher);
        }
    }

    private string PathFor(string name)
    {
        var safe = string.Concat(name.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'));
        return Path.Combine(folder, safe + ".bin");
    }
}
