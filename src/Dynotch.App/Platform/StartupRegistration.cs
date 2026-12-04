using Dynotch.Core.Installation;
using Dynotch.Shared;
using Microsoft.Win32;

namespace Dynotch.App.Platform;

/// <summary>
/// "Start with Windows" for the unpackaged build: a shortcut in the user's Startup folder (no admin rights needed).
/// The installer writes the same shortcut, so the setting and the installer always agree.
/// Earlier versions used the per-user Run key, which some Windows builds skipped at sign-in without any trace; an entry
/// of this build found there is moved to the shortcut.
/// </summary>
internal sealed class StartupRegistration
{
    private static string ExePath => Environment.ProcessPath!;

    private static string Command => $"\"{ExePath}\" {ProductInfo.StartupArgument}";

    public static string LinkPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), ProductInfo.StartupShortcutName);

    public bool IsEnabled() =>
        string.Equals(ShellShortcut.ReadTarget(LinkPath), ExePath, StringComparison.OrdinalIgnoreCase) || LegacyRunValueIsOurs();

    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            ShellShortcut.Create(LinkPath, ExePath, ProductInfo.StartupArgument, ProductInfo.Name);
            RemoveLegacyRunValue();
        }
        else
        {
            // Only this build's shortcut: another install keeps its own "start with Windows".
            if (string.Equals(ShellShortcut.ReadTarget(LinkPath), ExePath, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(LinkPath);
            }

            RemoveLegacyRunValue();
        }
    }

    /// <summary>At startup: a Run entry left by an earlier version becomes the shortcut.</summary>
    public void MigrateLegacy()
    {
        if (LegacyRunValueIsOurs())
        {
            SetEnabled(true);
        }
    }

    private static bool LegacyRunValueIsOurs()
    {
        using var key = Registry.CurrentUser.OpenSubKey(ProductInfo.RunKey);
        return key?.GetValue(ProductInfo.RunValue) is string value && string.Equals(value, Command, StringComparison.OrdinalIgnoreCase);
    }

    private static void RemoveLegacyRunValue()
    {
        if (!LegacyRunValueIsOurs())
        {
            return;
        }

        using var key = Registry.CurrentUser.OpenSubKey(ProductInfo.RunKey, writable: true);
        key?.DeleteValue(ProductInfo.RunValue, throwOnMissingValue: false);
    }
}
