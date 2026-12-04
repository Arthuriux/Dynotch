using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Dynotch.Core.Installation;
using Dynotch.Shared;
using Microsoft.Win32;

namespace Dynotch.Setup;

/// <summary>Where an install lives. Tests point every location (and the registry root) at a sandbox.</summary>
internal sealed record SetupLayout(string InstallFolder, string ShortcutFolder, string DataFolder, string StartupFolder, string RegistryRoot = "")
{
    public static SetupLayout Default(string? installFolder = null) => new(
        installFolder ?? ProductInfo.DefaultInstallFolder,
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        ProductInfo.DataFolder,
        Environment.GetFolderPath(Environment.SpecialFolder.Startup));

    public string AppExe => Path.Combine(InstallFolder, ProductInfo.AppExe);

    public string Uninstaller => Path.Combine(InstallFolder, ProductInfo.UninstallerExe);

    public string ShortcutPath => Path.Combine(ShortcutFolder, ProductInfo.Name + ".lnk");

    /// <summary>"Start with Windows": a shortcut in the Startup folder (the Run key was skipped by some Windows builds).</summary>
    public string StartupShortcutPath => Path.Combine(StartupFolder, ProductInfo.StartupShortcutName);

    public string Key(string path) => RegistryRoot + path;

    /// <summary>The Run key command written before 0.22.2.</summary>
    public string StartupCommand => $"\"{AppExe}\" {ProductInfo.StartupArgument}";
}

/// <summary>An existing install, read from its "installed apps" entry.</summary>
internal sealed record InstalledInfo(string Folder, Version? Version);

/// <summary>
/// Install, update and uninstall (spec §56), all per user. Updates are swapped in whole: the new files are unpacked
/// next to the old ones and only replace them once complete, so a failure leaves the previous install untouched.
/// </summary>
internal sealed class SetupEngine(SetupLayout layout, Action<string> log)
{
    private const string NewSuffix = ".new";
    private const string OldSuffix = ".old";

    public SetupLayout Layout => layout;

    public InstalledInfo? FindInstalled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(layout.Key(ProductInfo.UninstallKey));
        if (key?.GetValue("InstallLocation") is not string folder || string.IsNullOrWhiteSpace(folder))
        {
            return null;
        }

        return new InstalledInfo(folder, Version.TryParse(key.GetValue("DisplayVersion") as string, out var v) ? v : null);
    }

    /// <summary>True when "start with Windows" points to this install.</summary>
    public bool AutostartEnabled() =>
        string.Equals(StartupTarget(), layout.AppExe, StringComparison.OrdinalIgnoreCase)
        || string.Equals(RunValue(), layout.StartupCommand, StringComparison.OrdinalIgnoreCase);

    /// <summary>What the Startup folder shortcut launches, if there is one.</summary>
    public string? StartupTarget() => ShellShortcut.ReadTarget(layout.StartupShortcutPath);

    /// <param name="zip">The app (self-contained publish) as a zip.</param>
    /// <param name="setupExe">This setup, copied (without the payload) as the uninstaller.</param>
    /// <param name="autostart">true/false to set "start with Windows"; null keeps the current choice.</param>
    public void Install(Stream zip, Version version, Action<string> writeUninstaller, bool? autostart)
    {
        var folder = layout.InstallFolder;
        var staging = folder + NewSuffix;
        var old = folder + OldSuffix;
        log($"Install {version} into {folder}");

        DeleteFolder(staging);
        DeleteFolder(old); // leftovers of an interrupted update
        Directory.CreateDirectory(staging);
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Read))
        {
            archive.ExtractToDirectory(staging);
        }

        if (!File.Exists(Path.Combine(staging, ProductInfo.AppExe)))
        {
            DeleteFolder(staging);
            throw new InvalidDataException("The package does not contain " + ProductInfo.AppExe + ".");
        }

        writeUninstaller(Path.Combine(staging, ProductInfo.UninstallerExe));

        // Swap: current → .old, staging → current. A browser may keep the bridge process open from this folder.
        StopBrowserHosts(folder);
        var hadPrevious = Directory.Exists(folder);
        try
        {
            if (hadPrevious)
            {
                Retry(() => Directory.Move(folder, old));
            }

            Retry(() => Directory.Move(staging, folder));
        }
        catch
        {
            if (hadPrevious && !Directory.Exists(folder) && Directory.Exists(old))
            {
                Directory.Move(old, folder); // roll back
            }

            DeleteFolder(staging);
            throw;
        }

        DeleteFolder(old);

        WriteUninstallEntry(version);
        ShellShortcut.Create(layout.ShortcutPath, layout.AppExe, null, ProductInfo.Name);
        if (autostart is { } on)
        {
            SetAutostart(on);
        }
        else if (StartupTarget() is not null || RunValue() is not null)
        {
            SetAutostart(true); // keep the choice, pointing at this install (and move an old Run entry to the shortcut)
        }

        log("Install finished");
    }

    public void Uninstall(bool removeData)
    {
        var folder = layout.InstallFolder;
        log($"Uninstall from {folder} (remove data: {removeData})");
        StopBrowserHosts(folder);

        SetAutostart(false); // only this install's entries

        RemoveBrowserRegistration(removeAll: removeData);
        TryDelete(layout.ShortcutPath);
        Registry.CurrentUser.DeleteSubKeyTree(layout.Key(ProductInfo.UninstallKey), throwOnMissingSubKey: false);
        Retry(() => DeleteFolder(folder));

        if (removeData)
        {
            // Settings, history, clipboard, logs and encrypted secrets. Recordings are in the user's Videos folder.
            Retry(() => DeleteFolder(layout.DataFolder));
        }

        log("Uninstall finished");
    }

    // ------------------------------------------------------------ pieces

    private string? RunValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(layout.Key(ProductInfo.RunKey));
        return key?.GetValue(ProductInfo.RunValue) as string;
    }

    public void SetAutostart(bool enabled)
    {
        if (enabled)
        {
            ShellShortcut.Create(layout.StartupShortcutPath, layout.AppExe, ProductInfo.StartupArgument, ProductInfo.Name);
            RemoveRunValue(onlyThisInstall: false); // the shortcut replaces the old Run entry, as that entry was replaced before
        }
        else
        {
            // Only this install's entries: a development build elsewhere keeps its own "start with Windows".
            if (StartupTarget() is { } target && target.StartsWith(layout.InstallFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(layout.StartupShortcutPath);
            }

            RemoveRunValue(onlyThisInstall: true);
        }
    }

    private void RemoveRunValue(bool onlyThisInstall)
    {
        using var key = Registry.CurrentUser.OpenSubKey(layout.Key(ProductInfo.RunKey), writable: true);
        if (key?.GetValue(ProductInfo.RunValue) is string current
            && (!onlyThisInstall || current.Contains(layout.InstallFolder, StringComparison.OrdinalIgnoreCase)))
        {
            key.DeleteValue(ProductInfo.RunValue, throwOnMissingValue: false);
        }
    }

    private void WriteUninstallEntry(Version version)
    {
        using var key = Registry.CurrentUser.CreateSubKey(layout.Key(ProductInfo.UninstallKey), writable: true);
        key.SetValue("DisplayName", ProductInfo.Name);
        key.SetValue("DisplayVersion", version.ToString(3));
        key.SetValue("Publisher", ProductInfo.Publisher);
        key.SetValue("DisplayIcon", layout.AppExe + ",0");
        key.SetValue("InstallLocation", layout.InstallFolder);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        key.SetValue("UninstallString", $"\"{layout.Uninstaller}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{layout.Uninstaller}\" --uninstall --silent");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, FolderSize(layout.InstallFolder) / 1024), RegistryValueKind.DWord);
    }

    /// <summary>
    /// The browser keys point to manifests in the data folder, which name the host exe. They belong to this install
    /// when that exe is inside it (a development build elsewhere keeps its own registration).
    /// </summary>
    private void RemoveBrowserRegistration(bool removeAll)
    {
        // Decide for every key first: Chrome, Edge and Brave share one manifest, so deleting it early would hide the
        // others' ownership and leave their keys behind.
        var remove = new List<(string KeyPath, string Manifest)>();
        foreach (var (_, keyPath, _) in ProductInfo.BrowserHostKeys)
        {
            using var key = Registry.CurrentUser.OpenSubKey(layout.Key(keyPath));
            if (key?.GetValue(null) is not string manifest)
            {
                continue;
            }

            // A key whose manifest is gone is useless to every browser.
            if (removeAll || !File.Exists(manifest) || ManifestPointsInto(manifest, layout.InstallFolder))
            {
                remove.Add((keyPath, manifest));
            }
        }

        foreach (var (keyPath, manifest) in remove)
        {
            Registry.CurrentUser.DeleteSubKeyTree(layout.Key(keyPath), throwOnMissingSubKey: false);
            if (manifest.StartsWith(layout.DataFolder, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(manifest);
            }

            log($"Browser registration removed: {keyPath}");
        }
    }

    private static bool ManifestPointsInto(string manifest, string folder)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
            return doc.RootElement.TryGetProperty("path", out var p) && p.GetString() is { } exe
                   && Path.GetFullPath(exe).StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            return false; // an unreadable manifest: only removed together with the user's data
        }
    }

    /// <summary>The browser bridge is a stateless relay; the extension reconnects to the new one by itself.</summary>
    private void StopBrowserHosts(string folder)
    {
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension("Dynotch.BrowserHost.exe")))
        {
            using (p)
            {
                try
                {
                    if (p.MainModule?.FileName is { } exe && exe.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    {
                        log($"Stopping browser bridge {p.Id}");
                        p.Kill();
                        p.WaitForExit(3000);
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                }
            }
        }
    }

    private static void Retry(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 10)
            {
                Thread.Sleep(300); // antivirus scans or a process that is still exiting
            }
        }
    }

    private static void DeleteFolder(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static long FolderSize(string folder) =>
        Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
}
