using Dynotch.Core.Browser;

namespace Dynotch.Core.Installation;

/// <summary>
/// Names shared by the app and its installer (spec §56). One place, so an uninstall removes exactly what the app
/// created: everything is per user (HKCU, %LOCALAPPDATA%), no administrator rights.
/// </summary>
public static class ProductInfo
{
    public const string Name = "Dynotch";

    public const string Publisher = "Dynotch";

    /// <summary>
    /// Song recognition (spec §10) is hidden from the app: the only provider that identifies any audio, AudD, is a
    /// paid service, and no free service recognizes a song from a clip taken mid-track on Windows. The code stays;
    /// with this off nothing shows it and nothing calls the online provider.
    /// </summary>
    public static readonly bool SongRecognition = false;

    /// <summary>Held by the running app; the installer uses it to know whether Dynotch is open.</summary>
    public const string SingleInstanceMutex = @"Local\Dynotch.SingleInstance.8C6E2F1A";

    /// <summary>Named event the app waits on: signalled by the installer to ask for a clean exit before updating.</summary>
    public const string ExitEvent = @"Local\Dynotch.Exit.8C6E2F1A";

    /// <summary>Named event signalled by a second launch of Dynotch: the running instance opens the island panel.</summary>
    public const string ActivateEvent = @"Local\Dynotch.Activate.8C6E2F1A";

    public const string AppExe = "Dynotch.exe";

    /// <summary>"Start with Windows": shortcut name in the user's Startup folder.</summary>
    public const string StartupShortcutName = Name + ".lnk";

    /// <summary>Per-user Run key value used for "start with Windows" before 0.22.2 (migrated to the shortcut).</summary>
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public const string RunValue = Name;

    public const string StartupArgument = "--startup";

    /// <summary>"Installed apps" entry (per user).</summary>
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Name;

    public const string UninstallerExe = "Uninstall.exe";

    /// <summary>Default install folder: %LOCALAPPDATA%\Programs\Dynotch (the per-user convention).</summary>
    public static string DefaultInstallFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name);

    /// <summary>User data (settings, history, logs, encrypted secrets). Recordings live in the user's Videos folder.</summary>
    public static string DataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);

    /// <summary>Native messaging host registrations, one per supported browser (documented per-user keys).</summary>
    public static IReadOnlyList<(string Browser, string Key, bool Firefox)> BrowserHostKeys { get; } =
    [
        ("Chrome", @"Software\Google\Chrome\NativeMessagingHosts\" + BrowserBridge.HostName, false),
        ("Edge", @"Software\Microsoft\Edge\NativeMessagingHosts\" + BrowserBridge.HostName, false),
        ("Brave", @"Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\" + BrowserBridge.HostName, false),
        ("Firefox", @"Software\Mozilla\NativeMessagingHosts\" + BrowserBridge.HostName, true),
    ];
}
