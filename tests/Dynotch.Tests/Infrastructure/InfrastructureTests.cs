using Dynotch.Core.Localization;
using Dynotch.Core.Modules;
using Dynotch.Infrastructure.Persistence;
using System.Globalization;

namespace Dynotch.Tests.Infrastructure;

public sealed class SqliteSettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dynotch-tests-" + Guid.NewGuid().ToString("N"));

    public SqliteSettingsStoreTests() => Directory.CreateDirectory(_dir);

    [Fact]
    public async Task Load_returns_null_then_roundtrips_and_upserts()
    {
        var db = new SqliteDatabase(Path.Combine(_dir, "t.db"));
        var store = new SqliteSettingsStore(db);
        Assert.Null(await store.LoadAsync());

        await store.SaveAsync("""{"a":1}""");
        await store.SaveAsync("""{"a":2}""");
        Assert.Equal("""{"a":2}""", await store.LoadAsync());

        // A fresh instance (new process) migrates idempotently and sees the data.
        var again = new SqliteSettingsStore(new SqliteDatabase(Path.Combine(_dir, "t.db")));
        Assert.Equal("""{"a":2}""", await again.LoadAsync());
    }

    [Fact]
    public async Task Sets_user_version_to_schema_version()
    {
        var db = new SqliteDatabase(Path.Combine(_dir, "v.db"));
        await using var c = await db.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        Assert.Equal((long)SqliteDatabase.SchemaVersion, (long)(await cmd.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Timer_store_roundtrips_and_replaces_the_list()
    {
        var store = new SqliteTimerStore(new SqliteDatabase(Path.Combine(_dir, "timers.db")));
        Assert.Empty(await store.LoadAsync());

        var at = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(1));
        var pomodoro = new Dynotch.Core.Timers.TimerItem
        {
            Id = "pomodoro", Kind = Dynotch.Core.Timers.TimerKind.Pomodoro, Phase = Dynotch.Core.Timers.PomodoroPhase.LongBreak,
            Duration = TimeSpan.FromMinutes(15), Accumulated = TimeSpan.FromSeconds(42), RunningSince = at, CompletedFocus = 4, CreatedAt = at,
        };
        var alarm = new Dynotch.Core.Timers.TimerItem
        {
            Id = "a1", Kind = Dynotch.Core.Timers.TimerKind.Alarm, Label = "Té", AlarmAt = at.AddHours(1), CreatedAt = at.AddSeconds(1),
        };
        await store.SaveAsync([pomodoro, alarm]);
        Assert.Equal([pomodoro, alarm], await store.LoadAsync());

        await store.SaveAsync([alarm]);
        Assert.Equal([alarm], await store.LoadAsync());
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}

public class LocalizationTests
{
    [Fact]
    public void Spanish_and_english_resolve()
    {
        Assert.Equal("Exit", Loc.Get("Tray_Exit", CultureInfo.GetCultureInfo("en")));
        Assert.Equal("Salir", Loc.Get("Tray_Exit", CultureInfo.GetCultureInfo("es-MX")));
    }

    [Fact]
    public void Untranslated_language_falls_back_to_english() =>
        Assert.Equal("Exit", Loc.Get("Tray_Exit", CultureInfo.GetCultureInfo("ja")));

    [Fact]
    public void Missing_key_is_visible_not_fatal() =>
        Assert.Equal("[Nope]", Loc.Get("Nope"));
}

public class ModuleHostTests
{
    private sealed class Module(string id, bool fail) : IIslandModule
    {
        public string Id { get; } = id;
        public bool Started;
        public Task StartAsync(CancellationToken cancellationToken) =>
            fail ? throw new InvalidOperationException("boom") : Task.FromResult(Started = true);
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    [Fact]
    public async Task Failing_module_is_isolated()
    {
        var weather = new Module("weather", fail: true);
        var media = new Module("media", fail: false);
        var host = new ModuleHost([weather, media]);
        await host.StartAllAsync();
        Assert.Equal(ModuleStatus.Faulted, host.GetStatus("weather"));
        Assert.Equal(ModuleStatus.Running, host.GetStatus("media"));
        Assert.True(media.Started);
        await host.StopAllAsync();
        Assert.Equal(ModuleStatus.Stopped, host.GetStatus("media"));
    }
}

public sealed class ClipboardPersistenceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dynotch-clip-" + Guid.NewGuid().ToString("N"));

    public ClipboardPersistenceTests() => Directory.CreateDirectory(_dir);

    [Fact]
    public async Task Sqlite_store_roundtrips_all_kinds()
    {
        var store = new SqliteClipboardStore(new SqliteDatabase(Path.Combine(_dir, "c.db")));
        var now = new DateTimeOffset(2026, 11, 29, 23, 0, 0, TimeSpan.FromHours(-6));
        var items = new[]
        {
            new Dynotch.Core.Clipboard.ClipboardEntry("a", Dynotch.Core.Clipboard.ClipboardItemKind.Text, now, "h1", "hola", null, null, 0, 0, true),
            new Dynotch.Core.Clipboard.ClipboardEntry("b", Dynotch.Core.Clipboard.ClipboardItemKind.Files, now, "h2", null, [@"C:\x.txt"], null, 0, 0, false),
            new Dynotch.Core.Clipboard.ClipboardEntry("c", Dynotch.Core.Clipboard.ClipboardItemKind.Image, now, "h3", null, null, @"C:\i.png", 10, 20, false),
        };
        await store.ReplaceAllAsync(items);
        await store.ReplaceAllAsync(items); // idempotent replace
        var loaded = await store.LoadAsync();
        Assert.Equal(3, loaded.Count);
        var files = loaded.Single(e => e.Id == "b");
        Assert.Equal(@"C:\x.txt", files.FilePaths![0]);
        Assert.True(loaded.Single(e => e.Id == "a").IsPinned);
        Assert.Equal(now, loaded.Single(e => e.Id == "c").CapturedAt);
    }

    [Fact]
    public async Task Image_store_only_touches_its_own_folder()
    {
        var folder = Path.Combine(_dir, "img");
        var images = new FileClipboardImageStore(folder);
        var keep = await images.SaveAsync("keep1", [1]);
        var drop = await images.SaveAsync("drop1", [2]);
        var outside = Path.Combine(_dir, "outside.png");
        await File.WriteAllBytesAsync(outside, [3]);

        images.Delete(outside);
        Assert.True(File.Exists(outside));

        images.DeleteAllExcept(new HashSet<string>([keep], StringComparer.OrdinalIgnoreCase));
        Assert.True(File.Exists(keep));
        Assert.False(File.Exists(drop));
        await Assert.ThrowsAsync<ArgumentException>(() => images.SaveAsync(@"..\evil", [1]));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}

public sealed class FileTrayPersistenceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dynotch-tray-" + Guid.NewGuid().ToString("N"));

    public FileTrayPersistenceTests() => Directory.CreateDirectory(_dir);

    [Fact]
    public async Task Store_roundtrips_and_probe_reads_disk()
    {
        var file = Path.Combine(_dir, "a.txt");
        await File.WriteAllTextAsync(file, "hola");
        var probe = new Dynotch.Infrastructure.DiskFileProbe();
        Assert.True(probe.TryGetInfo(file, out var isFolder, out var size));
        Assert.False(isFolder);
        Assert.Equal(4, size);
        Assert.True(probe.TryGetInfo(_dir, out isFolder, out _));
        Assert.True(isFolder);
        Assert.False(probe.TryGetInfo(Path.Combine(_dir, "nope"), out _, out _));

        var store = new SqliteFileTrayStore(new SqliteDatabase(Path.Combine(_dir, "t.db")));
        var at = new DateTimeOffset(2026, 11, 30, 1, 0, 0, TimeSpan.Zero);
        await store.ReplaceAllAsync([new Dynotch.Core.FileTray.TrayItem(file, "a.txt", false, 4, at)]);
        var loaded = await store.LoadAsync();
        Assert.Equal(file, loaded.Single().Path);
        Assert.Equal(at, loaded.Single().AddedAt);
        await store.ReplaceAllAsync([]);
        Assert.Empty(await store.LoadAsync());
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}

public sealed class DiagnosticsExporterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dynotch-diag-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Zip_contains_sanitized_logs_system_and_settings()
    {
        var paths = new Dynotch.Infrastructure.AppPaths(_dir);
        paths.EnsureCreated();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        await File.WriteAllTextAsync(Path.Combine(paths.Logs, "dynotch-20261130.log"), $"opened {profile}\\Documents\\x.txt mail a@b.com");

        var zipPath = Path.Combine(_dir, "diag.zip");
        var exporter = new Dynotch.Infrastructure.DiagnosticsExporter(paths);
        await exporter.ExportAsync(zipPath, "OS: test", "{\"a\":1}");

        using var zip = System.IO.Compression.ZipFile.OpenRead(zipPath);
        Assert.Equal(["logs/dynotch-20261130.log", "settings.json", "system.txt"], zip.Entries.Select(e => e.FullName).Order());
        using var reader = new StreamReader(zip.GetEntry("logs/dynotch-20261130.log")!.Open());
        var log = await reader.ReadToEndAsync();
        Assert.DoesNotContain(profile, log, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("a@b.com", log);
        Assert.Contains("%USERPROFILE%", log);

        Assert.Equal(1, exporter.DeleteLogs());
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
