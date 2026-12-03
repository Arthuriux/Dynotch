using System.Diagnostics;

namespace Dynotch.App.Platform;

/// <summary>Opens or reveals files from the tray. Programs and scripts are revealed, never executed.</summary>
internal static class FileOpener
{
    private static readonly HashSet<string> ExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".msi", ".msp",
        ".scr", ".pif", ".lnk", ".url", ".hta", ".cpl", ".reg", ".jar", ".appref-ms", ".application",
    };

    public static void Open(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Start("explorer.exe", path);
            }
            else if (File.Exists(path))
            {
                if (ExecutableExtensions.Contains(Path.GetExtension(path)))
                {
                    Reveal(path); // never run programs from a click in the island
                }
                else
                {
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                }
            }
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Open tray file");
        }
    }

    public static void Reveal(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                Start("explorer.exe", "/select,", path);
            }
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, "Reveal tray file");
        }
    }

    private static void Start(string exe, params string[] args)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in args)
        {
            start.ArgumentList.Add(a);
        }

        Process.Start(start);
    }
}
