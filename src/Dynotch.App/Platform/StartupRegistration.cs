using Dynotch.Core.Installation;
using Microsoft.Win32;

namespace Dynotch.App.Platform;

/// <summary>"Start with Windows" for the unpackaged build via the per-user Run key (no admin rights needed).
/// The installer (Phase 22) writes the same value, so the setting and the installer always agree.</summary>
internal sealed class StartupRegistration
{
    private const string RunKey = ProductInfo.RunKey;
    private const string ValueName = ProductInfo.RunValue;

    private static string Command => $"\"{Environment.ProcessPath}\" {ProductInfo.StartupArgument}";

    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string value && string.Equals(value, Command, StringComparison.OrdinalIgnoreCase);
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled)
        {
            key.SetValue(ValueName, Command, RegistryValueKind.String);
        }
        else if (key.GetValue(ValueName) is not null)
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
