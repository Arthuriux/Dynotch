using Dynotch.Core.Settings;
using Dynotch.Core.Themes;
using Dynotch.Infrastructure.Persistence;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Themes;

public class ThemeColorTests
{
    [Theory]
    [InlineData("#FF0E0E12", 255, 14, 14, 18)]
    [InlineData("#64B5F6", 255, 0x64, 0xB5, 0xF6)]
    [InlineData("22ffffff", 0x22, 255, 255, 255)]
    public void Parses(string text, byte a, byte r, byte g, byte b) =>
        Assert.Equal(new ThemeColor(a, r, g, b), ThemeColor.Parse(text, default));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#XYZ")]
    [InlineData("#12345")]
    public void Rejects_invalid(string? text) => Assert.False(ThemeColor.TryParse(text, out _));

    [Fact]
    public void Formats_and_derives()
    {
        var c = new ThemeColor(255, 255, 255, 255);
        Assert.Equal("#FFFFFFFF", c.ToString());
        Assert.Equal(128, c.WithOpacity(0.5).A);
        Assert.True(c.Luminance > 0.99);
    }
}

public class BuiltInThemesTests
{
    [Fact]
    public void Has_the_fourteen_presets_of_the_spec()
    {
        string[] expected = ["Midnight", "Carbon", "Glass", "Frost", "Emerald", "Crimson", "Ocean", "Violet", "Mono", "Light", "Aurora", "Minimal", "Cyber", "Custom"];
        Assert.Equal(expected, BuiltInThemes.All.Select(t => t.Name));
        Assert.Equal(14, BuiltInThemes.All.Select(t => t.Id).Distinct().Count());
    }

    [Fact]
    public void Presets_are_already_normalized_and_readable()
    {
        foreach (var t in BuiltInThemes.All)
        {
            Assert.Equal(t, t.Normalize());
            // Text must contrast with the background (light themes use dark text and vice versa).
            Assert.True(Math.Abs(t.TextColor.Luminance - t.BackgroundColor.Luminance) > 0.5, t.Name);
        }

        Assert.True(BuiltInThemes.Find("light")!.IsLight);
        Assert.False(BuiltInThemes.Default.IsLight);
    }

    [Fact]
    public void Normalize_clamps_and_repairs()
    {
        var t = new IslandTheme
        {
            Id = " ",
            Name = new string('x', 80),
            Background = "nope",
            BackgroundOpacity = 0,
            BorderThickness = 50,
            ShadowSize = double.NaN,
            Bounce = 9,
            FontFamily = "Comic Sans",
        }.Normalize();

        Assert.StartsWith("custom-", t.Id);
        Assert.Equal(IslandTheme.MaxNameLength, t.Name.Length);
        Assert.Equal("#FF0E0E12", t.Background);
        Assert.Equal(0.4, t.BackgroundOpacity);
        Assert.Equal(4, t.BorderThickness);
        Assert.Equal(6, t.ShadowSize);
        Assert.Equal(1, t.Bounce);
        Assert.Equal("Segoe UI Variable", t.FontFamily);
    }
}

public class ThemeServiceTests
{
    private sealed class MemoryThemes : IThemeStore
    {
        public Dictionary<string, string> Saved { get; } = [];
        public Task<IReadOnlyList<string>> LoadAllAsync(CancellationToken c = default) => Task.FromResult<IReadOnlyList<string>>(Saved.Values.ToArray());
        public Task SaveAsync(string id, string json, CancellationToken c = default) { Saved[id] = json; return Task.CompletedTask; }
        public Task DeleteAsync(string id, CancellationToken c = default) { Saved.Remove(id); return Task.CompletedTask; }
    }

    private sealed class NullSettingsStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private static (ThemeService Service, MemoryThemes Store, SettingsService Settings) Create()
    {
        var store = new MemoryThemes();
        var settings = new SettingsService(new NullSettingsStore(), new FakeTimeProvider());
        return (new ThemeService(store, settings), store, settings);
    }

    [Fact]
    public void Activates_presets_and_falls_back_for_unknown_ids()
    {
        var (svc, _, settings) = Create();
        Assert.Equal("midnight", svc.Active.Id);
        svc.Activate("cyber");
        Assert.Equal("Cyber", svc.Active.Name);
        settings.Update(s => s with { Appearance = s.Appearance with { ThemeId = "deleted-theme" } });
        Assert.Equal("midnight", svc.Active.Id);
    }

    [Fact]
    public void Preview_overrides_until_ended_and_raises_changes()
    {
        var (svc, _, _) = Create();
        var changes = 0;
        svc.Changed += (_, _) => changes++;
        svc.Preview(BuiltInThemes.Find("light")! with { Accent = "#FFFF0000" });
        Assert.Equal("#FFFF0000", svc.Effective.Accent);
        Assert.Equal("midnight", svc.Active.Id);
        svc.EndPreview();
        Assert.Equal("midnight", svc.Effective.Id);
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task Saving_a_preset_creates_a_custom_copy_and_activates_it()
    {
        var (svc, store, _) = Create();
        var saved = await svc.SaveAsync(BuiltInThemes.Find("ocean")! with { Name = "Mi océano", Accent = "#FF00FF00" });
        Assert.StartsWith("custom-", saved.Id);
        Assert.False(saved.BuiltIn);
        Assert.Equal(saved.Id, svc.Active.Id);
        Assert.Single(store.Saved);

        var (reloaded, _, _) = (new ThemeService(store, new SettingsService(new NullSettingsStore(), new FakeTimeProvider())), 0, 0);
        await reloaded.LoadAsync();
        Assert.Equal("Mi océano", reloaded.Custom.Single().Name);
    }

    [Fact]
    public async Task Export_import_roundtrip_never_overwrites()
    {
        var (svc, store, _) = Create();
        var json = ThemeService.Serialize(BuiltInThemes.Find("aurora")!);
        var first = await svc.ImportAsync(json);
        var second = await svc.ImportAsync(json);
        Assert.NotNull(first);
        Assert.NotEqual(first!.Id, second!.Id);
        Assert.Equal(2, store.Saved.Count);
        Assert.Null(await svc.ImportAsync("{ not a theme"));
    }

    [Fact]
    public async Task Deleting_the_active_theme_restores_the_default()
    {
        var (svc, store, _) = Create();
        var saved = await svc.SaveAsync(BuiltInThemes.Default with { Name = "Temp" });
        await svc.DeleteAsync(saved.Id);
        Assert.Empty(store.Saved);
        Assert.Equal("midnight", svc.Active.Id);
    }

    [Fact]
    public async Task Sqlite_store_roundtrips()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dynotch-th-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new SqliteThemeStore(new SqliteDatabase(Path.Combine(dir, "t.db")));
            await store.SaveAsync("a", "{1}");
            await store.SaveAsync("a", "{2}");
            await store.SaveAsync("b", "{3}");
            Assert.Equal(["{2}", "{3}"], (await store.LoadAllAsync()).Order());
            await store.DeleteAsync("a");
            Assert.Single(await store.LoadAllAsync());
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
