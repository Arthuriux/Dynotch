using System.Diagnostics;

namespace Dynotch.App.Platform;

/// <summary>Opens an installed app by its AppUserModelID through the shell's Apps folder.</summary>
internal static class AppLauncher
{
    /// <summary>
    /// Launches the app. The id comes from Windows (notification sender), is validated and passed as a single
    /// argument (no shell command line is built), so it cannot inject commands.
    /// </summary>
    public static bool TryOpen(string? appUserModelId)
    {
        if (string.IsNullOrWhiteSpace(appUserModelId) || appUserModelId.Length > 512
            || appUserModelId.Any(c => char.IsControl(c) || c is '"' or '<' or '>' or '|' or '&' or '^'))
        {
            return false;
        }

        try
        {
            var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            start.ArgumentList.Add($"shell:AppsFolder\\{appUserModelId}");
            Process.Start(start);
            return true;
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Open app");
            return false;
        }
    }
}
