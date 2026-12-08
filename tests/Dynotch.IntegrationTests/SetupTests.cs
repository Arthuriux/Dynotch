extern alias setup;

using System.IO.Compression;
using System.Text.Json;
using Dynotch.Core.Installation;
using Microsoft.Win32;
using setup::Dynotch.Setup;

namespace Dynotch.IntegrationTests;

/// <summary>
/// Spec §56 installer engine against the real file system, registry and shell, inside a sandbox: temporary folders and
/// a private registry root (HKCU\Software\Dynotch.Tests\{guid}\…). Nothing of the real installation is touched.
/// </summary>
public sealed class SetupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dynotch-setup-" + Guid.NewGuid().ToString("N"));
    private readonly string _registryRoot = @"Software\Dynotch.Tests\" + Guid.NewGuid().ToString("N") + @"\";
    private readonly List<string> _log = [];
    private readonly SetupLayout _layout;
    private readonly SetupEngine _engine;

    public SetupTests()
    {
        _layout = new SetupLayout(Path.Combine(_root, "Programs", "Dynotch"), Path.Combine(_root, "StartMenu"), Path.Combine(_root, "Data"), Path.Combine(_root, "Startup"), _registryRoot);
        _engine = new SetupEngine(_layout, _log.Add);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_registryRoot.TrimEnd('\\'), throwOnMissingSubKey: false);
        using (var tests = Registry.CurrentUser.OpenSubKey(@"Software\Dynotch.Tests"))
        {
            if (tests is { SubKeyCount: 0, ValueCount: 0 })
            {
                Registry.CurrentUser.DeleteSubKey(@"Software\Dynotch.Tests", throwOnMissingSubKey: false);
            }
        }

        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static MemoryStream Zip(params (string Path, string Content)[] files)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open());
                writer.Write(content);
            }
        }

        stream.Position = 0;
        return stream;
    }

    private static MemoryStream App(string version) =>
        Zip((ProductInfo.AppExe, "exe " + version), ("Dynotch.BrowserHost.exe", "host"), (@"Extension\chromium\manifest.json", "{}"), ($"v{version}.txt", version));

    private void Install(string version, bool? autostart = null) =>
        _engine.Install(App(version), Version.Parse(version), path => File.WriteAllText(path, "uninstaller"), autostart);

    private RegistryKey? Key(string path) => Registry.CurrentUser.OpenSubKey(_registryRoot + path);

    [Fact]
    public void Fresh_install_creates_files_entry_shortcut_and_autostart()
    {
        Install("1.2.3", autostart: true);

        Assert.Equal("exe 1.2.3", File.ReadAllText(_layout.AppExe));
        Assert.True(File.Exists(Path.Combine(_layout.InstallFolder, @"Extension\chromium\manifest.json")));
        Assert.True(File.Exists(_layout.Uninstaller));
        Assert.False(Directory.Exists(_layout.InstallFolder + ".new"));

        using (var entry = Key(ProductInfo.UninstallKey)!)
        {
            Assert.Equal("Dynotch", entry.GetValue("DisplayName"));
            Assert.Equal("1.2.3", entry.GetValue("DisplayVersion"));
            Assert.Equal(_layout.InstallFolder, entry.GetValue("InstallLocation"));
            Assert.Equal($"\"{_layout.Uninstaller}\" --uninstall", entry.GetValue("UninstallString"));
            Assert.Equal($"\"{_layout.Uninstaller}\" --uninstall --silent", entry.GetValue("QuietUninstallString"));
            Assert.Equal(1, entry.GetValue("NoModify"));
        }

        Assert.Equal(new InstalledInfo(_layout.InstallFolder, new Version(1, 2, 3)), _engine.FindInstalled());
        Assert.True(File.Exists(_layout.ShortcutPath));
        Assert.True(new FileInfo(_layout.ShortcutPath).Length > 100);
        Assert.Equal(_layout.AppExe, _engine.StartupTarget(), ignoreCase: true);
        Assert.Null(Key(ProductInfo.RunKey)?.GetValue(ProductInfo.RunValue));
        Assert.True(_engine.AutostartEnabled());
    }

    [Fact]
    public void Update_replaces_files_keeps_data_and_the_autostart_choice()
    {
        Install("1.0.0", autostart: true);
        Directory.CreateDirectory(_layout.DataFolder);
        File.WriteAllText(Path.Combine(_layout.DataFolder, "dynotch.db"), "user data");

        Install("1.1.0"); // no explicit choice

        Assert.Equal("exe 1.1.0", File.ReadAllText(_layout.AppExe));
        Assert.False(File.Exists(Path.Combine(_layout.InstallFolder, "v1.0.0.txt"))); // old files do not linger
        Assert.False(Directory.Exists(_layout.InstallFolder + ".old"));
        Assert.Equal("user data", File.ReadAllText(Path.Combine(_layout.DataFolder, "dynotch.db")));
        Assert.Equal(new Version(1, 1, 0), _engine.FindInstalled()!.Version);
        Assert.True(_engine.AutostartEnabled());

        Install("1.2.0", autostart: false);
        Assert.False(_engine.AutostartEnabled());
    }

    [Fact]
    public void A_broken_package_leaves_the_previous_install_untouched()
    {
        Install("1.0.0");
        var bad = Zip(("readme.txt", "no app here"));
        Assert.Throws<InvalidDataException>(() => _engine.Install(bad, new Version(2, 0, 0), path => File.WriteAllText(path, "u"), null));

        Assert.Equal("exe 1.0.0", File.ReadAllText(_layout.AppExe));
        Assert.Equal(new Version(1, 0, 0), _engine.FindInstalled()!.Version);
        Assert.False(Directory.Exists(_layout.InstallFolder + ".new"));
    }

    [Fact]
    public void A_locked_install_rolls_back()
    {
        Install("1.0.0");
        // A process holding a file open (e.g. a running exe) keeps the folder from being swapped.
        using (File.Open(Path.Combine(_layout.InstallFolder, "v1.0.0.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => Install("2.0.0"));
        }

        Assert.Equal("exe 1.0.0", File.ReadAllText(_layout.AppExe));
        Assert.False(Directory.Exists(_layout.InstallFolder + ".new"));
        Assert.Equal(new Version(1, 0, 0), _engine.FindInstalled()!.Version);

        Install("2.0.0"); // works once the file is released
        Assert.Equal("exe 2.0.0", File.ReadAllText(_layout.AppExe));
    }

    [Fact]
    public void An_install_folder_held_open_is_updated_in_place()
    {
        Install("1.0.0");
        // Programs opened from Dynotch inherited its working folder, the install folder, which keeps it from being
        // renamed (the setup failed with a sharing violation). The files inside can still be swapped.
        using (var handle = OpenFolder(_layout.InstallFolder))
        {
            Install("2.0.0");
        }

        Assert.Equal("exe 2.0.0", File.ReadAllText(_layout.AppExe));
        Assert.False(File.Exists(Path.Combine(_layout.InstallFolder, "v1.0.0.txt")));
        Assert.True(File.Exists(Path.Combine(_layout.InstallFolder, @"Extension\chromium\manifest.json")));
        Assert.False(Directory.Exists(_layout.InstallFolder + ".new"));
        Assert.False(Directory.Exists(_layout.InstallFolder + ".old"));
        Assert.Equal(new Version(2, 0, 0), _engine.FindInstalled()!.Version);
    }

    [Fact]
    public void A_locked_file_in_a_held_folder_rolls_back_and_names_the_file()
    {
        Install("1.0.0");
        var locked = Path.Combine(_layout.InstallFolder, "v1.0.0.txt");
        using (OpenFolder(_layout.InstallFolder))
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var ex = Assert.Throws<FilesInUseException>(() => Install("2.0.0"));
            Assert.Equal(locked, ex.Path, ignoreCase: true);
            Assert.Contains(ex.Programs, p => p.Length > 0); // this test process, as Windows names it
        }

        Assert.Equal("exe 1.0.0", File.ReadAllText(_layout.AppExe));
        Assert.True(File.Exists(locked));
        Assert.Equal(["Dynotch"], Directory.EnumerateDirectories(Path.GetDirectoryName(_layout.InstallFolder)!).Select(Path.GetFileName)); // no .new / .old left

        Install("2.0.0");
        Assert.Equal("exe 2.0.0", File.ReadAllText(_layout.AppExe));
    }

    /// <summary>A directory handle without delete sharing, like a process's working folder.</summary>
    private static Microsoft.Win32.SafeHandles.SafeFileHandle OpenFolder(string path)
    {
        const uint fileListDirectory = 0x1, shareReadWrite = 0x3, openExisting = 3, backupSemantics = 0x02000000;
        var handle = CreateFileW(path, fileListDirectory, shareReadWrite, 0, openExisting, backupSemantics, 0);
        Assert.False(handle.IsInvalid);
        return handle;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    private void RegisterBrowser(string browserKey, string manifestName, string hostExe)
    {
        Directory.CreateDirectory(Path.Combine(_layout.DataFolder, "browser"));
        var manifest = Path.Combine(_layout.DataFolder, "browser", manifestName);
        File.WriteAllText(manifest, JsonSerializer.Serialize(new { name = "x", path = hostExe }));
        using var key = Registry.CurrentUser.CreateSubKey(_registryRoot + browserKey);
        key.SetValue(null, manifest);
    }

    [Fact]
    public void Uninstall_removes_what_belongs_to_this_install_and_keeps_user_data()
    {
        Install("1.0.0", autostart: true);
        var keys = ProductInfo.BrowserHostKeys;
        // Chrome and Brave share one manifest (as the app writes it); Edge belongs to a development build elsewhere.
        RegisterBrowser(keys[0].Key, "ours.json", Path.Combine(_layout.InstallFolder, "Dynotch.BrowserHost.exe"));
        RegisterBrowser(keys[2].Key, "ours.json", Path.Combine(_layout.InstallFolder, "Dynotch.BrowserHost.exe"));
        RegisterBrowser(keys[1].Key, "dev.json", @"D:\dev\Dynotch.BrowserHost.exe");
        using (var orphan = Registry.CurrentUser.CreateSubKey(_registryRoot + keys[3].Key))
        {
            orphan.SetValue(null, Path.Combine(_layout.DataFolder, "browser", "missing.json")); // manifest already gone
        }
        File.WriteAllText(Path.Combine(_layout.DataFolder, "dynotch.db"), "user data");

        _engine.Uninstall(removeData: false);

        Assert.False(Directory.Exists(_layout.InstallFolder));
        Assert.False(File.Exists(_layout.ShortcutPath));
        Assert.Null(Key(ProductInfo.UninstallKey));
        Assert.Null(_engine.FindInstalled());
        Assert.False(File.Exists(_layout.StartupShortcutPath));

        Assert.Null(Key(keys[0].Key));
        Assert.Null(Key(keys[2].Key));
        Assert.Null(Key(keys[3].Key));
        Assert.False(File.Exists(Path.Combine(_layout.DataFolder, "browser", "ours.json")));
        Assert.NotNull(Key(keys[1].Key));
        Assert.True(File.Exists(Path.Combine(_layout.DataFolder, "browser", "dev.json")));
        Assert.Equal("user data", File.ReadAllText(Path.Combine(_layout.DataFolder, "dynotch.db")));
    }

    [Fact]
    public void Uninstall_keeps_a_start_entry_that_is_not_this_install()
    {
        Install("1.0.0", autostart: false);
        var dev = DevBuild();
        dev.SetAutostart(true);

        _engine.Uninstall(removeData: false);
        Assert.Equal(dev.Layout.AppExe, _engine.StartupTarget(), ignoreCase: true);
    }

    [Fact]
    public void Declining_autostart_does_not_remove_another_builds_entry()
    {
        var dev = DevBuild();
        dev.SetAutostart(true);

        Install("1.0.0", autostart: false);
        Assert.Equal(dev.Layout.AppExe, _engine.StartupTarget(), ignoreCase: true);
        Assert.False(_engine.AutostartEnabled());
    }

    [Fact]
    public void An_old_run_entry_becomes_the_startup_shortcut()
    {
        using (var run = Registry.CurrentUser.CreateSubKey(_registryRoot + ProductInfo.RunKey))
        {
            run.SetValue(ProductInfo.RunValue, @"""D:\dev\Dynotch.exe"" --startup");
        }

        Install("1.0.0"); // no explicit choice: keep "start with Windows", now as a shortcut to this install
        Assert.Equal(_layout.AppExe, _engine.StartupTarget(), ignoreCase: true);
        Assert.Null(Key(ProductInfo.RunKey)?.GetValue(ProductInfo.RunValue));
    }

    /// <summary>A development build elsewhere sharing the same Startup folder.</summary>
    private SetupEngine DevBuild() => new(_layout with { InstallFolder = Path.Combine(_root, "dev") }, _ => { });

    [Fact]
    public void Uninstall_with_data_removes_the_data_folder_and_every_browser_key()
    {
        Install("1.0.0");
        RegisterBrowser(ProductInfo.BrowserHostKeys[1].Key, "dev.json", @"D:\dev\Dynotch.BrowserHost.exe");
        File.WriteAllText(Path.Combine(_layout.DataFolder, "dynotch.db"), "user data");

        _engine.Uninstall(removeData: true);

        Assert.False(Directory.Exists(_layout.DataFolder));
        Assert.All(ProductInfo.BrowserHostKeys, k => Assert.Null(Key(k.Key)));
    }

    [Fact]
    public void Payload_round_trip()
    {
        Directory.CreateDirectory(_root);
        var exe = Path.Combine(_root, "setup.exe");
        var zip = Path.Combine(_root, "app.zip");
        var exeBytes = Enumerable.Range(0, 5000).Select(i => (byte)i).ToArray();
        File.WriteAllBytes(exe, exeBytes);
        using (var z = App("3.0.0"))
        {
            File.WriteAllBytes(zip, z.ToArray());
        }

        Assert.Null(Payload.Find(exe));
        Payload.Append(exe, zip);
        var info = Payload.Find(exe)!.Value;
        Assert.Equal(5000, info.ExeLength);
        Assert.Equal(new FileInfo(zip).Length, info.ZipLength);

        using (var stream = Payload.OpenZip(exe, info))
        using (var archive = new ZipArchive(stream))
        {
            Assert.Contains(archive.Entries, e => e.FullName == ProductInfo.AppExe);
        }

        var copy = Path.Combine(_root, "uninstall.exe");
        Payload.CopyExe(exe, copy, info);
        Assert.Equal(exeBytes, File.ReadAllBytes(copy));
    }

    [Fact]
    public void Command_line_options()
    {
        var o = setup::Options.Parse(["--uninstall", "--silent", "--remove-data", "--dir", @"C:\X\..\Y", "--wait-pid", "42"]);
        Assert.True(o.Uninstall && o.Silent && o.RemoveData);
        Assert.Equal(@"C:\Y", o.Folder);
        Assert.Equal(42, o.WaitPid);
        Assert.Null(o.Autostart);

        Assert.True(setup::Options.Parse(["/S", "--autostart"]) is { Silent: true, Autostart: true, Uninstall: false });
        Assert.False(setup::Options.Parse(["--no-autostart"]).Autostart);
    }
}
