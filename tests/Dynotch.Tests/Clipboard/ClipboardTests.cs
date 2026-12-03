using Dynotch.Core.Abstractions;
using Dynotch.Core.Clipboard;
using Dynotch.Core.Islands;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Clipboard;

internal static class C
{
    public static readonly DateTimeOffset T0 = new(2026, 11, 29, 23, 0, 0, TimeSpan.Zero);

    public static ClipboardCapture Text(string t) => new(ClipboardItemKind.Text, t, null, null, 0, 0);
    public static ClipboardCapture Files(params string[] f) => new(ClipboardItemKind.Files, null, f, null, 0, 0);
    public static ClipboardCapture Image(byte[] png) => new(ClipboardItemKind.Image, null, null, png, 10, 20);

    public static ClipboardEntry Entry(string text, int minute = 0, bool pinned = false) =>
        ClipboardClassifier.Create(Text(text), "id-" + text, T0.AddMinutes(minute))! with { IsPinned = pinned };
}

public class ClipboardClassifierTests
{
    [Theory]
    [InlineData("https://example.com/a?b=1", true)]
    [InlineData("  http://example.com  ", true)]
    [InlineData("example.com", false)]
    [InlineData("mira https://example.com", false)]
    [InlineData("ftp://example.com", false)]
    [InlineData("javascript:alert(1)", false)]
    public void Detects_links(string text, bool isLink) => Assert.Equal(isLink, ClipboardClassifier.IsLink(text));

    [Fact]
    public void Ignores_empty_and_oversized_text()
    {
        Assert.Null(ClipboardClassifier.Create(C.Text("   "), "1", C.T0));
        Assert.Null(ClipboardClassifier.Create(C.Text(new string('x', ClipboardClassifier.MaxTextLength + 1)), "1", C.T0));
        Assert.Null(ClipboardClassifier.Create(C.Files(), "1", C.T0));
        Assert.Null(ClipboardClassifier.Create(C.Image([]), "1", C.T0));
    }

    [Fact]
    public void Same_content_same_hash()
    {
        var a = ClipboardClassifier.Create(C.Text("hola"), "1", C.T0)!;
        var b = ClipboardClassifier.Create(C.Text("hola"), "2", C.T0)!;
        var c = ClipboardClassifier.Create(C.Text("adiós"), "3", C.T0)!;
        Assert.Equal(a.Hash, b.Hash);
        Assert.NotEqual(a.Hash, c.Hash);
    }

    [Fact]
    public void Preview_is_one_line_and_bounded()
    {
        var e = C.Entry("línea 1\r\nlínea 2\tfin");
        Assert.Equal("línea 1 línea 2 fin", e.Preview());
        Assert.Equal(10, C.Entry(new string('a', 50)).Preview(10).Length);
        var files = ClipboardClassifier.Create(C.Files(@"C:\a\uno.txt", @"C:\b\dos.png"), "f", C.T0)!;
        Assert.Equal("uno.txt, dos.png", files.Preview());
    }
}

public class ClipboardHistoryTests
{
    [Fact]
    public void Duplicate_moves_to_top_keeping_id_and_pin()
    {
        var h = new ClipboardHistory();
        h.Add(C.Entry("a", 1));
        h.SetPinned("id-a", true);
        h.Add(C.Entry("b", 2));
        var (stored, dup, _) = h.Add(C.Entry("a", 3) with { Id = "new" });
        Assert.True(dup);
        Assert.Equal("id-a", stored.Id);
        Assert.True(stored.IsPinned);
        Assert.Equal(2, h.Count);
    }

    [Fact]
    public void Limit_evicts_oldest_unpinned_only()
    {
        var h = new ClipboardHistory(limit: 2);
        h.Add(C.Entry("old", 1));
        h.SetPinned("id-old", true);
        h.Add(C.Entry("a", 2));
        h.Add(C.Entry("b", 3));
        var (_, _, evicted) = h.Add(C.Entry("c", 4));
        Assert.Equal(["id-a"], evicted.Select(e => e.Id));
        Assert.Equal(["id-old", "id-c", "id-b"], h.Items.Select(e => e.Id));
    }

    [Fact]
    public void Query_filters_and_searches()
    {
        var h = new ClipboardHistory();
        h.Add(C.Entry("Receta de tacos", 1));
        h.Add(ClipboardClassifier.Create(C.Text("https://tacos.example"), "l", C.T0.AddMinutes(2))!);
        h.Add(ClipboardClassifier.Create(C.Files(@"C:\docs\tacos.pdf"), "f", C.T0.AddMinutes(3))!);
        Assert.Equal(3, h.Query(ClipboardFilter.All, "TACOS").Count);
        Assert.Single(h.Query(ClipboardFilter.Links, null));
        Assert.Single(h.Query(ClipboardFilter.Files, "tacos"));
        Assert.Empty(h.Query(ClipboardFilter.Images, null));
    }

    [Fact]
    public void Clear_keeps_pinned_and_SetLimit_trims()
    {
        var h = new ClipboardHistory();
        for (var i = 0; i < 5; i++) h.Add(C.Entry($"t{i}", i));
        h.SetPinned("id-t0", true);
        Assert.Equal(2, h.SetLimit(2).Count);
        Assert.Equal(2, h.Clear(keepPinned: true).Count);
        Assert.Equal(["id-t0"], h.Items.Select(e => e.Id));
    }
}

public class ClipboardModuleTests
{
    private sealed class FakeProvider : IClipboardProvider
    {
        public event EventHandler<ClipboardCapture>? Captured;
        public List<ClipboardEntry> Set { get; } = [];
        public int Starts, Stops;
        public Task StartAsync(CancellationToken c = default) { Starts++; return Task.CompletedTask; }
        public Task StopAsync(CancellationToken c = default) { Stops++; return Task.CompletedTask; }
        public Task<bool> SetAsync(ClipboardEntry e, CancellationToken c = default) { Set.Add(e); return Task.FromResult(true); }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public void Raise(ClipboardCapture c) => Captured?.Invoke(this, c);
    }

    private sealed class MemoryStore : IClipboardStore
    {
        public List<ClipboardEntry> Saved = [];
        public Task<IReadOnlyList<ClipboardEntry>> LoadAsync(CancellationToken c = default) => Task.FromResult<IReadOnlyList<ClipboardEntry>>(Saved.ToArray());
        public Task ReplaceAllAsync(IReadOnlyList<ClipboardEntry> entries, CancellationToken c = default) { Saved = entries.ToList(); return Task.CompletedTask; }
    }

    private sealed class MemoryImages : IClipboardImageStore
    {
        public HashSet<string> Files = new(StringComparer.OrdinalIgnoreCase);
        public int Saves;
        public Task<string> SaveAsync(string id, byte[] png, CancellationToken c = default) { Saves++; var p = $@"C:\img\{id}.png"; Files.Add(p); return Task.FromResult(p); }
        public void Delete(string? path) { if (path is not null) Files.Remove(path); }
        public void DeleteAllExcept(IReadOnlySet<string> keep) => Files.RemoveWhere(f => !keep.Contains(f));
    }

    private sealed class NullSettingsStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private sealed class Rig
    {
        public FakeTimeProvider Time { get; } = new(C.T0);
        public FakeProvider Provider { get; } = new();
        public MemoryStore Store { get; } = new();
        public MemoryImages Images { get; } = new();
        public IslandStateMachine States { get; }
        public SettingsService Settings { get; }
        public ClipboardModule Module { get; }

        public Rig(Func<ClipboardSettings, ClipboardSettings>? configure = null)
        {
            States = new IslandStateMachine(Time);
            Settings = new SettingsService(new NullSettingsStore(), Time);
            if (configure is not null)
            {
                Settings.Update(s => s with { Clipboard = configure(s.Clipboard) });
            }

            Module = new ClipboardModule(Provider, Store, Images, States, Settings, Time);
        }

        public async Task Capture(ClipboardCapture c) => await Module.ProcessAsync(c);
    }

    [Fact]
    public async Task Copy_is_recorded_and_shown_in_the_island()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        await r.Capture(C.Text("hola mundo"));
        Assert.Equal(1, r.Module.History.Count);
        var a = r.States.Current!;
        Assert.Equal(IslandActivityKind.Clipboard, a.Kind);
        Assert.Equal("hola mundo", a.Subtitle);
        Assert.True(a.RequestsPeek);
    }

    [Fact]
    public async Task Copy_again_is_silent_and_moves_to_top()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        await r.Capture(C.Text("uno"));
        await r.Capture(C.Text("dos"));
        r.States.Clear();

        var uno = r.Module.History.Items.Single(e => e.Text == "uno");
        Assert.True(await r.Module.CopyAsync(uno.Id));
        await r.Capture(C.Text("uno")); // echo from the system listener
        Assert.Null(r.States.Current);
        Assert.Equal("uno", r.Module.History.Items[0].Text);
        Assert.Single(r.Provider.Set);
    }

    [Fact]
    public async Task Duplicate_images_are_saved_once_and_evicted_images_deleted()
    {
        var r = new Rig(c => c with { Limit = ClipboardSettings.MinLimit });
        await r.Module.StartAsync(default);
        await r.Capture(C.Image([1, 2, 3]));
        await r.Capture(C.Image([1, 2, 3]));
        Assert.Equal(1, r.Images.Saves);

        for (var i = 0; i < ClipboardSettings.MinLimit; i++)
        {
            await r.Capture(C.Text($"t{i}"));
        }

        Assert.Empty(r.Images.Files); // the image was evicted with its file
    }

    [Fact]
    public async Task Only_pinned_items_persist_by_default()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        await r.Capture(C.Text("efímero"));
        await r.Capture(C.Text("importante"));
        r.Module.SetPinned(r.Module.History.Items.Single(e => e.Text == "importante").Id, true);
        await r.Module.FlushAsync();
        Assert.Equal(["importante"], r.Store.Saved.Select(e => e.Text));
    }

    [Fact]
    public async Task Keep_history_persists_everything()
    {
        var r = new Rig(c => c with { KeepHistory = true });
        await r.Module.StartAsync(default);
        await r.Capture(C.Text("a"));
        await r.Capture(C.Text("b"));
        await r.Module.FlushAsync();
        Assert.Equal(2, r.Store.Saved.Count);
    }

    [Fact]
    public async Task Startup_restores_pinned_only_and_removes_orphan_images()
    {
        var r = new Rig();
        r.Store.Saved = [C.Entry("pin", 1, pinned: true), C.Entry("loose", 2) with { ImagePath = @"C:\img\loose.png" }];
        r.Images.Files.Add(@"C:\img\loose.png");
        r.Images.Files.Add(@"C:\img\orphan.png");
        await r.Module.StartAsync(default);
        Assert.Equal(["pin"], r.Module.History.Items.Select(e => e.Text));
        Assert.Empty(r.Images.Files);
    }

    [Fact]
    public async Task Disabled_or_filtered_kinds_are_ignored()
    {
        var r = new Rig(c => c with { CaptureImages = false, CaptureFiles = false });
        await r.Module.StartAsync(default);
        await r.Capture(C.Image([9]));
        await r.Capture(C.Files(@"C:\x.txt"));
        Assert.Equal(0, r.Module.History.Count);

        r.Settings.Update(s => s with { Clipboard = s.Clipboard with { Enabled = false } });
        await r.Capture(C.Text("nada"));
        Assert.Equal(0, r.Module.History.Count);
    }

    [Fact]
    public async Task Delete_and_clear_remove_image_files_and_keep_pinned()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        await r.Capture(C.Image([1]));
        await r.Capture(C.Image([2]));
        await r.Capture(C.Text("fijo"));
        r.Module.SetPinned(r.Module.History.Items.Single(e => e.Text == "fijo").Id, true);

        r.Module.Delete(r.Module.History.Items.First(e => e.Kind == ClipboardItemKind.Image).Id);
        Assert.Single(r.Images.Files);
        r.Module.Clear();
        Assert.Empty(r.Images.Files);
        Assert.Equal(["fijo"], r.Module.History.Items.Select(e => e.Text));
    }

    [Fact]
    public async Task Open_is_requested_for_links_files_and_images_but_not_text()
    {
        var r = new Rig();
        await r.Module.StartAsync(default);
        var opened = new List<ClipboardItemKind>();
        r.Module.OpenRequested += (_, e) => opened.Add(e.Kind);
        await r.Capture(C.Text("solo texto"));
        await r.Capture(C.Text("https://example.com"));
        foreach (var e in r.Module.History.Items) r.Module.Open(e.Id);
        Assert.Equal([ClipboardItemKind.Link], opened);
    }
}
