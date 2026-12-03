using Dynotch.Core.FileTray;
using Dynotch.Core.Islands;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.FileTray;

internal sealed class FakeProbe : IFileProbe
{
    public Dictionary<string, (bool Folder, long Size)> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool TryGetInfo(string path, out bool isFolder, out long size)
    {
        if (Files.TryGetValue(path, out var f))
        {
            isFolder = f.Folder;
            size = f.Size;
            return true;
        }

        isFolder = false;
        size = 0;
        return false;
    }
}

public class TrayCollectionTests
{
    private static TrayItem I(string path, int minute = 0) => new(path, Path.GetFileName(path), false, 1, DateTimeOffset.UnixEpoch.AddMinutes(minute));

    [Fact]
    public void Newest_first_unique_by_path_case_insensitive()
    {
        var t = new TrayCollection();
        t.Add([I(@"C:\a.txt", 1), I(@"C:\b.txt", 2)]);
        t.Add([I(@"c:\A.TXT", 3)]);
        Assert.Equal([@"c:\A.TXT", @"C:\b.txt"], t.Items.Select(i => i.Path));
    }

    [Fact]
    public void Capacity_and_removal()
    {
        var t = new TrayCollection(capacity: 2);
        t.Add([I(@"C:\1"), I(@"C:\2"), I(@"C:\3")]);
        Assert.Equal(2, t.Count);
        Assert.True(t.Remove(@"C:\3"));
        Assert.False(t.Remove(@"C:\nope"));
        Assert.Equal(1, t.RemoveWhere(_ => true));
    }
}

public class FileTrayModuleTests
{
    private sealed class MemoryStore : IFileTrayStore
    {
        public List<TrayItem> Saved = [];
        public List<(string, DateTimeOffset)> Initial = [];
        public Task<IReadOnlyList<(string Path, DateTimeOffset AddedAt)>> LoadAsync(CancellationToken c = default) =>
            Task.FromResult<IReadOnlyList<(string, DateTimeOffset)>>(Initial);
        public Task ReplaceAllAsync(IReadOnlyList<TrayItem> items, CancellationToken c = default) { Saved = items.ToList(); return Task.CompletedTask; }
    }

    private sealed class NullSettingsStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private sealed class Rig
    {
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero));
        public FakeProbe Probe { get; } = new();
        public MemoryStore Store { get; } = new();
        public IslandStateMachine States { get; }
        public SettingsService Settings { get; }
        public FileTrayModule Module { get; }

        public Rig(bool keep = false)
        {
            States = new IslandStateMachine(Time);
            Settings = new SettingsService(new NullSettingsStore(), Time);
            Settings.Update(s => s with { FileTray = s.FileTray with { KeepBetweenSessions = keep } });
            Module = new FileTrayModule(Store, Probe, States, Settings, Time);
            Probe.Files[@"C:\docs\informe.pdf"] = (false, 1234);
            Probe.Files[@"C:\docs\fotos"] = (true, 0);
        }
    }

    [Fact]
    public async Task Drop_adds_existing_items_and_shows_activity()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        var added = r.Module.AddPaths([@"C:\docs\informe.pdf", @"C:\docs\fotos", @"C:\no\existe.txt", "relativo.txt"]);
        Assert.Equal(2, added.Count);
        Assert.True(added.Single(a => a.Name == "fotos").IsFolder);
        var a = r.States.Current!;
        Assert.Equal(IslandActivityKind.FileDrop, a.Kind);
        Assert.True(a.RequestsPeek);
        Assert.Contains("informe.pdf", a.Subtitle);
    }

    [Fact]
    public async Task Single_drop_names_the_file()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Module.AddPaths([@"C:\docs\informe.pdf"]);
        Assert.Equal("informe.pdf", r.States.Current!.Subtitle);
    }

    [Fact]
    public async Task Nothing_added_when_disabled_or_nothing_valid()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        Assert.Empty(r.Module.AddPaths([@"C:\no\existe.txt"]));
        Assert.Null(r.States.Current);

        r.Settings.Update(s => s with { FileTray = s.FileTray with { Enabled = false } });
        Assert.Empty(r.Module.AddPaths([@"C:\docs\informe.pdf"]));
    }

    [Fact]
    public async Task Not_persisted_by_default_and_store_is_wiped()
    {
        var r = new Rig();
        r.Store.Saved = [new TrayItem(@"C:\old", "old", false, 0, default)];
        await r.Module.StartAsync(default);
        Assert.Empty(r.Store.Saved);
        r.Module.AddPaths([@"C:\docs\informe.pdf"]);
        await r.Module.SaveAsync();
        Assert.Empty(r.Store.Saved);
        Assert.Equal(1, r.Module.Tray.Count);
    }

    [Fact]
    public async Task Keep_between_sessions_restores_existing_and_persists()
    {
        var r = new Rig(keep: true);
        r.Store.Initial = [(@"C:\docs\informe.pdf", DateTimeOffset.UnixEpoch), (@"C:\borrado.txt", DateTimeOffset.UnixEpoch)];
        await r.Module.StartAsync(default);
        Assert.Equal(["informe.pdf"], r.Module.Tray.Items.Select(i => i.Name));

        r.Module.AddPaths([@"C:\docs\fotos"]);
        await r.Module.SaveAsync();
        Assert.Equal(2, r.Store.Saved.Count);
    }

    [Fact]
    public async Task RemoveMissing_and_Clear()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        r.Module.AddPaths([@"C:\docs\informe.pdf", @"C:\docs\fotos"]);
        r.Probe.Files.Remove(@"C:\docs\fotos");
        Assert.Equal(1, r.Module.RemoveMissing());
        r.Module.Clear();
        Assert.Equal(0, r.Module.Tray.Count);
        Assert.Null(r.States.Current);
    }
}
