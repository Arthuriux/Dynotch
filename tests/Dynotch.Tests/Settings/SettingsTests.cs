using Dynotch.Core.Islands;
using Dynotch.Core.Layout;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Settings;

public class SettingsNormalizerTests
{
    [Fact]
    public void Defaults_are_already_normal()
    {
        var d = new AppSettings();
        Assert.Equal(d, SettingsNormalizer.Normalize(d));
    }

    [Fact]
    public void Clamps_out_of_range_and_non_finite_values()
    {
        var s = new AppSettings
        {
            Island = new IslandSettings { CompactWidth = 5, Opacity = 7, Scale = double.NaN, CornerRadius = -3, Margin = double.PositiveInfinity },
            Interaction = new InteractionSettings { HoverDelayMs = -50, DwellMs = 999999 },
            Animation = new AnimationSettings { Speed = 0 },
        };
        var n = SettingsNormalizer.Normalize(s);
        Assert.Equal(SettingsNormalizer.MinWidth, n.Island.CompactWidth);
        Assert.Equal(1.0, n.Island.Opacity);
        Assert.Equal(1.0, n.Island.Scale);
        Assert.Equal(0, n.Island.CornerRadius);
        Assert.Equal(8, n.Island.Margin);
        Assert.Equal(0, n.Interaction.HoverDelayMs);
        Assert.Equal(10000, n.Interaction.DwellMs);
        Assert.Equal(0.25, n.Animation.Speed);
    }

    [Fact]
    public void States_grow_monotonically()
    {
        var s = new AppSettings { Island = new IslandSettings { CompactWidth = 500, ExpandedWidth = 300, PanelWidth = 200, CompactHeight = 60, ExpandedHeight = 30 } };
        var n = SettingsNormalizer.Normalize(s);
        Assert.True(n.Island.ExpandedWidth >= n.Island.CompactWidth);
        Assert.True(n.Island.PanelWidth >= n.Island.ExpandedWidth);
        Assert.True(n.Island.ExpandedHeight >= n.Island.CompactHeight);
    }

    [Fact]
    public void Undefined_enums_fall_back()
    {
        var s = new AppSettings { Island = new IslandSettings { Anchor = (IslandAnchor)99 }, Interaction = new InteractionSettings { Mode = (InteractionMode)42 } };
        var n = SettingsNormalizer.Normalize(s);
        Assert.Equal(IslandAnchor.TopCenter, n.Island.Anchor);
        Assert.Equal(InteractionMode.Hover, n.Interaction.Mode);
    }

    [Theory]
    [InlineData("es", "es")]
    [InlineData(" pt-BR ", "pt-BR")]
    [InlineData("../../etc", "")]
    [InlineData("<script>", "")]
    public void Sanitizes_language(string input, string expected)
    {
        var n = SettingsNormalizer.Normalize(new AppSettings { General = new GeneralSettings { Language = input } });
        Assert.Equal(expected, n.General.Language);
    }
}

public class SettingsSerializerTests
{
    [Fact]
    public void Roundtrips()
    {
        var s = new AppSettings
        {
            Island = new IslandSettings { Anchor = IslandAnchor.BottomLeft, Style = IslandStyle.Notch, CompactWidth = 222 },
            Interaction = new InteractionSettings { Mode = InteractionMode.Smart },
        };
        var json = SettingsSerializer.Serialize(s);
        Assert.Contains("\"bottomLeft\"", json, StringComparison.OrdinalIgnoreCase);
        var back = SettingsSerializer.Deserialize(json, out var valid);
        Assert.True(valid);
        Assert.Equal(SettingsNormalizer.Normalize(s), back);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("[1,2,3]")]
    public void Invalid_input_yields_defaults(string? json)
    {
        var s = SettingsSerializer.Deserialize(json, out var valid);
        Assert.False(valid);
        Assert.Equal(new AppSettings(), s);
    }

    [Fact]
    public void Missing_sections_use_defaults()
    {
        var s = SettingsSerializer.Deserialize("""{ "island": { "margin": 20 } }""", out var valid);
        Assert.True(valid);
        Assert.Equal(20, s.Island.Margin);
        Assert.Equal(new InteractionSettings(), s.Interaction);
    }
}

public class SettingsServiceTests
{
    private sealed class MemoryStore : ISettingsStore
    {
        public string? Json;
        public int Saves;
        public bool Fail;

        public Task<string?> LoadAsync(CancellationToken cancellationToken = default) =>
            Fail ? throw new IOException("disk") : Task.FromResult(Json);

        public Task SaveAsync(string json, CancellationToken cancellationToken = default)
        {
            if (Fail)
            {
                throw new IOException("disk");
            }

            Json = json;
            Saves++;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Debounces_saves()
    {
        var store = new MemoryStore();
        var time = new FakeTimeProvider();
        await using var svc = new SettingsService(store, time, saveDelay: TimeSpan.FromMilliseconds(500));
        await svc.LoadAsync();

        for (var i = 0; i < 10; i++)
        {
            svc.Update(s => s with { Island = s.Island with { Margin = 10 + i } });
            time.Advance(TimeSpan.FromMilliseconds(100));
        }

        Assert.Equal(0, store.Saves);
        time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => store.Saves == 1);
        Assert.Contains("\"margin\": 19", store.Json);
    }

    [Fact]
    public async Task Raises_changed_with_normalized_value_and_skips_noop()
    {
        var store = new MemoryStore();
        await using var svc = new SettingsService(store, new FakeTimeProvider());
        var events = new List<SettingsChangedEventArgs>();
        svc.Changed += (_, e) => events.Add(e);

        svc.Update(s => s with { Island = s.Island with { Opacity = 0.1 } });  // clamps to 0.4
        svc.Update(s => s with { Island = s.Island with { Opacity = 0.2 } });  // also 0.4 -> no-op
        svc.Update(s => s with { Island = s.Island with { Opacity = 99 } });   // clamps to 1.0 (the default)
        Assert.Equal(2, events.Count);
        Assert.Equal(0.4, events[0].Current.Island.Opacity);
        Assert.Equal(1.0, events[1].Current.Island.Opacity);
    }

    [Fact]
    public async Task Load_failure_falls_back_to_defaults()
    {
        var store = new MemoryStore { Fail = true };
        await using var svc = new SettingsService(store, new FakeTimeProvider());
        await svc.LoadAsync();
        Assert.Equal(new AppSettings(), svc.Current);
        store.Fail = false;
    }

    [Fact]
    public async Task Flush_writes_pending_and_import_validates()
    {
        var store = new MemoryStore();
        await using var svc = new SettingsService(store, new FakeTimeProvider());
        Assert.False(svc.Import("garbage"));
        Assert.True(svc.Import("""{ "island": { "anchor": "BottomCenter" } }"""));
        await svc.FlushAsync();
        Assert.Equal(1, store.Saves);
        Assert.Equal(IslandAnchor.BottomCenter, svc.Current.Island.Anchor);
    }

    [Fact]
    public async Task Reset_keeps_first_run_flag()
    {
        var store = new MemoryStore();
        await using var svc = new SettingsService(store, new FakeTimeProvider());
        svc.Update(s => s with { General = s.General with { FirstRunCompleted = true }, Island = s.Island with { Margin = 50 } });
        svc.ResetToDefaults();
        Assert.True(svc.Current.General.FirstRunCompleted);
        Assert.Equal(8, svc.Current.Island.Margin);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }
}
