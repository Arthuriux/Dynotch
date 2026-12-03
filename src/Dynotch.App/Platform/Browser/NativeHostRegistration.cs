using System.Text.Json;
using Dynotch.Core.Browser;
using Dynotch.Core.Installation;
using Microsoft.Win32;

namespace Dynotch.App.Platform.Browser;

/// <summary>
/// Registers the native messaging host for the current user only (HKCU), as documented by each browser:
/// a JSON manifest naming the host executable and the only extension allowed to start it.
/// </summary>
internal sealed class NativeHostRegistration(string dataFolder)
{
    /// <summary>ID of the Chromium extension (derived from the public key in its manifest).</summary>
    public const string ChromiumExtensionId = "kbhhmgmaniogibfkbkneaekmhpglkoem";

    private static IReadOnlyList<(string Browser, string Key, bool Firefox)> Targets => ProductInfo.BrowserHostKeys;

    public static string HostPath => Path.Combine(AppContext.BaseDirectory, "Dynotch.BrowserHost.exe");

    public static string ExtensionFolder => Path.Combine(AppContext.BaseDirectory, "Extension");

    private string Folder => Path.Combine(dataFolder, "browser");

    private string ChromiumManifest => Path.Combine(Folder, BrowserBridge.HostName + ".json");

    private string FirefoxManifest => Path.Combine(Folder, BrowserBridge.HostName + ".firefox.json");

    /// <summary>True when every browser key points to our manifests and the manifests point to this build's host.</summary>
    public bool IsRegistered
    {
        get
        {
            try
            {
                return Targets.All(t => Registry.CurrentUser.OpenSubKey(t.Key)?.GetValue(null) is string path
                                        && string.Equals(path, t.Firefox ? FirefoxManifest : ChromiumManifest, StringComparison.OrdinalIgnoreCase))
                       && File.Exists(ChromiumManifest)
                       && File.ReadAllText(ChromiumManifest).Contains(JsonEncodedText.Encode(HostPath).ToString(), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public bool HostExists => File.Exists(HostPath);

    public void Register()
    {
        Directory.CreateDirectory(Folder);
        var options = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(ChromiumManifest, JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["name"] = BrowserBridge.HostName,
            ["description"] = "Dynotch downloads bridge",
            ["path"] = HostPath,
            ["type"] = "stdio",
            ["allowed_origins"] = new[] { $"chrome-extension://{ChromiumExtensionId}/" },
        }, options));
        File.WriteAllText(FirefoxManifest, JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["name"] = BrowserBridge.HostName,
            ["description"] = "Dynotch downloads bridge",
            ["path"] = HostPath,
            ["type"] = "stdio",
            ["allowed_extensions"] = new[] { BrowserBridge.FirefoxExtensionId },
        }, options));

        foreach (var (_, key, firefox) in Targets)
        {
            using var k = Registry.CurrentUser.CreateSubKey(key);
            k.SetValue(null, firefox ? FirefoxManifest : ChromiumManifest);
        }
    }

    public void Unregister()
    {
        foreach (var (_, key, _) in Targets)
        {
            Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        }

        foreach (var file in new[] { ChromiumManifest, FirefoxManifest })
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    /// <summary>After an update the app may live elsewhere: refresh the manifests if the user had registered.</summary>
    public void RefreshIfRegistered()
    {
        try
        {
            if (Targets.Any(t => Registry.CurrentUser.OpenSubKey(t.Key) is not null) && !IsRegistered && HostExists)
            {
                Register();
            }
        }
        catch (Exception ex)
        {
            App.LogWarning($"Browser host registration could not be refreshed: {ex.Message}");
        }
    }
}
