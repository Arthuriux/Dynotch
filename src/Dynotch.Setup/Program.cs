using System.Diagnostics;
using System.Reflection;
using Dynotch.Core.Installation;
using Dynotch.Setup;

// Dynotch-Setup.exe                 install or update (interactive)
//   --silent                        no dialogs (closes Dynotch if open)
//   --dir <folder>                  install folder (default %LOCALAPPDATA%\Programs\Dynotch)
//   --autostart / --no-autostart    start with Windows (default: keep the current choice; off on a first install)
//   --no-launch                     do not open Dynotch afterwards
//   --dry-run                       show the dialogs only; change nothing (UI and translation review)
// Uninstall.exe --uninstall [--silent] [--remove-data]

var options = Options.Parse(args);

// Started from Dynotch (Buscar actualizaciones), the setup inherits its working folder: the install folder itself,
// which then could not be replaced.
try
{
    Environment.CurrentDirectory = Path.GetTempPath();
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
{
}

var logPath = Path.Combine(Path.GetTempPath(), "Dynotch-Setup.log");
void Log(string message)
{
    try
    {
        File.AppendAllText(logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
    }
    catch (IOException)
    {
    }
}

Log($"Setup {SetupVersion()} started: {string.Join(' ', args)}");
try
{
    if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
    {
        return Fail(Text.Get("UnsupportedOS"), install: true);
    }

    return options.Uninstall ? Uninstall() : Install();
}
catch (FilesInUseException ex)
{
    Log($"In use: {ex.Path} ({string.Join(", ", ex.Programs)})");
    return Fail(ex.Programs.Count > 0 ? Text.Format("FilesInUse", string.Join(", ", ex.Programs)) : Text.Get("FilesInUseUnknown"), install: !options.Uninstall);
}
catch (Exception ex)
{
    Log($"Unexpected: {ex.GetType().FullName} 0x{ex.HResult:X8} {ex}");
    return Fail(Describe(ex), install: !options.Uninstall);
}

// The setup is trimmed to resource keys (UseSystemResourceKeys), so system messages read like
// "IO_SharingViolation_NoFileName": say it in words for the common cases.
static string Describe(Exception ex) => ex switch
{
    UnauthorizedAccessException => Text.Get("FilesInUseUnknown"),
    IOException io when (io.HResult & 0xFFFF) is 0x20 or 0x21 => Text.Get("FilesInUseUnknown"), // sharing / lock violation
    IOException io when (io.HResult & 0xFFFF) is 0x70 or 0x27 => Text.Get("DiskFull"),
    _ => Text.Format("UnexpectedError", ex.GetType().Name, ex.HResult.ToString("X8", System.Globalization.CultureInfo.InvariantCulture)),
};

int Install()
{
    var self = Environment.ProcessPath!;
    var payload = Payload.Find(self);
    if (payload is null)
    {
        return Fail(Text.Get("NoPayload"), install: true);
    }

    var probe = new SetupEngine(SetupLayout.Default(), Log);
    var installed = probe.FindInstalled();
    var layout = SetupLayout.Default(options.Folder ?? installed?.Folder);
    var engine = new SetupEngine(layout, Log);
    var version = SetupVersion();
    var autostart = options.Autostart;

    if (!options.Silent)
    {
        string heading, body, button;
        var warning = false;
        if (installed is null)
        {
            (heading, body, button) = (Text.Format("InstallHeading", version.ToString(3)), Text.Format("InstallBody", layout.InstallFolder), Text.Get("InstallButton"));
        }
        else if (installed.Version is { } current && current > version)
        {
            (heading, body, button) = (Text.Format("InstallHeading", version.ToString(3)), Text.Format("DowngradeBody", current.ToString(3)), Text.Get("InstallButton"));
            warning = true;
        }
        else
        {
            (heading, body, button) = (Text.Format("UpdateHeading", version.ToString(3)),
                Text.Format("UpdateBody", installed.Version?.ToString(3) ?? "?"), Text.Get("UpdateButton"));
        }

        if (RunningApp.IsRunning())
        {
            // Said up front, so accepting is the only confirmation (no second question).
            body += "\n\n" + Text.Get(options.NoLaunch ? "AppWillClose" : "AppWillReopen");
        }

        var answer = Dialogs.Ask(heading, body, button, Text.Get("Autostart"), autostart ?? (installed is not null && engine.AutostartEnabled()), warning);
        if (!answer.Accepted)
        {
            Log("Cancelled");
            return 1;
        }

        autostart = answer.Checked;
        if (options.DryRun)
        {
            Log($"Dry run: would install into {layout.InstallFolder} (autostart: {autostart})");
            return 0;
        }

        if (!CloseApp())
        {
            return 1;
        }

        Dialogs.Progress(Text.Get("Installing"), () => RunInstall(engine, self, payload.Value, version, autostart));
    }
    else
    {
        if (options.DryRun)
        {
            // --dry-run must never change anything, with or without dialogs.
            Log($"Dry run: would install silently into {layout.InstallFolder} (autostart: {autostart?.ToString() ?? "unchanged"})");
            return 0;
        }

        if (!CloseApp())
        {
            return 3;
        }

        RunInstall(engine, self, payload.Value, version, autostart ?? (installed is null ? false : (bool?)null));
    }

    if (!options.NoLaunch)
    {
        // Spec §57: open the island right away; the app shows its own one-line hint on first run.
        Process.Start(new ProcessStartInfo(layout.AppExe) { UseShellExecute = false, WorkingDirectory = layout.InstallFolder })?.Dispose();
    }

    return 0;
}

static bool RunInstall(SetupEngine engine, string self, Payload.Info payload, Version version, bool? autostart)
{
    using var zip = Payload.OpenZip(self, payload);
    engine.Install(zip, version, path => Payload.CopyExe(self, path, payload), autostart);
    return true;
}

int Uninstall()
{
    var installed = new SetupEngine(SetupLayout.Default(), Log).FindInstalled();
    var folder = options.Folder ?? installed?.Folder ?? Path.GetDirectoryName(Environment.ProcessPath!)!;
    if (installed is null && options.Folder is null && !File.Exists(Path.Combine(folder, ProductInfo.AppExe)))
    {
        if (!options.Silent)
        {
            Dialogs.Info(Text.Get("NotInstalled"));
        }

        return 2;
    }

    var self = Environment.ProcessPath!;
    var removeData = options.RemoveData;
    if (!options.Silent && options.WaitPid is null)
    {
        var body = Text.Get("UninstallBody") + (RunningApp.IsRunning() ? "\n\n" + Text.Get("AppWillClose") : string.Empty);
        var answer = Dialogs.Ask(Text.Get("UninstallHeading"), body, Text.Get("UninstallButton"), Text.Get("RemoveData"), false, warning: true, cancelByDefault: true);
        if (!answer.Accepted)
        {
            Log("Cancelled");
            return 1;
        }

        removeData = answer.Checked;
        if (options.DryRun)
        {
            Log($"Dry run: would uninstall {folder} (remove data: {removeData})");
            return 0;
        }
    }

    if (options.DryRun)
    {
        Log($"Dry run: would uninstall {folder} (remove data: {removeData})");
        return 0;
    }

    // The uninstaller lives inside the folder it deletes: continue from a temporary copy.
    if (options.WaitPid is null && Path.GetDirectoryName(self)!.Equals(folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
    {
        var copy = Path.Combine(Path.GetTempPath(), $"Dynotch-Uninstall-{Guid.NewGuid():N}.exe");
        File.Copy(self, copy);
        var relaunch = new ProcessStartInfo(copy) { UseShellExecute = false };
        foreach (var a in new[] { "--uninstall", "--dir", folder, "--wait-pid", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) })
        {
            relaunch.ArgumentList.Add(a);
        }

        if (options.Silent)
        {
            relaunch.ArgumentList.Add("--silent");
        }

        if (removeData)
        {
            relaunch.ArgumentList.Add("--remove-data");
        }

        Process.Start(relaunch)?.Dispose();
        return 0;
    }

    if (options.WaitPid is { } pid)
    {
        try
        {
            using var parent = Process.GetProcessById(pid);
            parent.WaitForExit(10000);
        }
        catch (ArgumentException)
        {
            // already gone
        }
    }

    if (!CloseApp())
    {
        return 3;
    }

    var engine = new SetupEngine(SetupLayout.Default(folder), Log);
    if (options.Silent)
    {
        engine.Uninstall(removeData);
    }
    else
    {
        Dialogs.Progress(Text.Get("Uninstalling"), () =>
        {
            engine.Uninstall(removeData);
            return true;
        });
        Dialogs.Info(Text.Get("Uninstalled"), removeData ? null : Text.Format("DataKept", ProductInfo.DataFolder));
    }

    if (options.WaitPid is not null)
    {
        ScheduleSelfDelete(self);
    }

    return 0;
}

bool CloseApp()
{
    if (!RunningApp.IsRunning())
    {
        return true;
    }

    // The user already accepted a dialog that said Dynotch would be closed (or chose --silent).
    if (RunningApp.Close(TimeSpan.FromSeconds(15), Log))
    {
        return true;
    }

    if (!options.Silent)
    {
        Dialogs.Error(Text.Get("ErrorHeading"), Text.Get("CloseFailed"));
    }

    Log("Dynotch could not be closed");
    return false;
}

int Fail(string message, bool install)
{
    Log("Failed: " + message);
    if (!options.Silent)
    {
        Dialogs.Error(Text.Get("ErrorHeading"), Text.Format(install ? "ErrorInstallBody" : "ErrorUninstallBody", message, logPath));
    }

    return 4;
}

// The temporary uninstaller cannot delete itself while running: a hidden cmd removes it once it has exited.
static void ScheduleSelfDelete(string path)
{
    // Passed verbatim (not through ArgumentList): cmd.exe has its own quoting rules for /c.
    var start = new ProcessStartInfo("cmd.exe", $"/d /c ping -n 3 127.0.0.1 >nul & del /f /q \"{path}\"")
    {
        UseShellExecute = false,
        CreateNoWindow = true,
    };
    Process.Start(start)?.Dispose();
}

static Version SetupVersion()
{
    var text = typeof(Options).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
    return System.Version.TryParse(text.Split('+', '-')[0], out var v) ? v : new Version(0, 0, 0);
}

internal sealed record Options(bool Uninstall, bool Silent, string? Folder, bool? Autostart, bool NoLaunch, bool RemoveData, int? WaitPid, bool DryRun = false)
{
    public static Options Parse(string[] args)
    {
        bool Has(string name) => args.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase) || a.Equals("/" + name.TrimStart('-'), StringComparison.OrdinalIgnoreCase));
        string? Value(string name)
        {
            var i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        var folder = Value("--dir");
        return new Options(
            Has("--uninstall"),
            Has("--silent") || Has("/S"),
            string.IsNullOrWhiteSpace(folder) ? null : Path.GetFullPath(folder),
            Has("--autostart") ? true : Has("--no-autostart") ? false : null,
            Has("--no-launch"),
            Has("--remove-data"),
            int.TryParse(Value("--wait-pid"), out var pid) ? pid : null,
            Has("--dry-run"));
    }
}
