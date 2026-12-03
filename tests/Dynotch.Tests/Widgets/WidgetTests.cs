using Dynotch.Core.Widgets;
using Dynotch.Infrastructure.Persistence;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Widgets;

public class WidgetLayoutTests
{
    private static readonly WidgetRegistry Registry = WidgetRegistry.CreateDefault();

    private static WidgetLayout Two() => WidgetLayout.Default.Normalize(Registry);

    [Fact]
    public void Default_is_a_two_column_grid_of_carousels()
    {
        var l = Two();
        Assert.Equal(WidgetLayoutMode.Grid, l.Mode);
        Assert.Equal(2, l.Columns);
        Assert.Equal([WidgetTypes.Clock, WidgetTypes.Calendar], l.Cells[0].Widgets.Select(w => w.TypeId));
    }

    [Fact]
    public void Carousel_mode_merges_everything_and_grid_splits_it()
    {
        var carousel = Two().WithMode(WidgetLayoutMode.Carousel);
        Assert.Single(carousel.Cells);
        Assert.Equal(5, carousel.Cells[0].Widgets.Count);
        var grid = carousel.WithMode(WidgetLayoutMode.Grid);
        Assert.Equal(5, grid.Cells.Count);
        Assert.All(grid.Cells, c => Assert.Single(c.Widgets));
    }

    [Fact]
    public void Add_duplicate_hide_configure_remove()
    {
        var l = Two();
        var cell = l.Cells[0].Id;
        l = l.AddWidget(WidgetTypes.Battery, cell);
        Assert.Equal(3, l.Cells[0].Widgets.Count);

        var world = l.Cells[1].Widgets.Single(w => w.TypeId == WidgetTypes.WorldClock);
        l = l.Configure(world.Id, WorldClock.ZonesSettingKey, "Europe/Madrid");
        l = l.DuplicateWidget(world.Id);
        var copy = l.Cells[1].Widgets[l.Cells[1].Widgets.ToList().FindIndex(w => w.Id == world.Id) + 1];
        Assert.NotEqual(world.Id, copy.Id);
        Assert.Equal("Europe/Madrid", copy.Get(WorldClock.ZonesSettingKey));

        l = l.SetHidden(copy.Id, true);
        Assert.DoesNotContain(l.Cells[1].VisibleWidgets, w => w.Id == copy.Id);

        l = l.RemoveWidget(copy.Id);
        Assert.Null(l.FindWidget(copy.Id));
    }

    [Fact]
    public void Move_between_cells_and_reorder()
    {
        var l = Two();
        var calendar = l.Cells[0].Widgets[1];
        l = l.MoveWidget(calendar.Id, l.Cells[1].Id, 0);
        Assert.Equal(calendar.Id, l.Cells[1].Widgets[0].Id);
        Assert.Single(l.Cells[0].Widgets);

        l = l.MoveWidget(calendar.Id, l.Cells[1].Id, 99); // clamped to the end
        Assert.Equal(calendar.Id, l.Cells[1].Widgets[^1].Id);
        Assert.Equal(5, l.AllWidgets.Count());
    }

    [Fact]
    public void Removing_a_cell_keeps_its_widgets()
    {
        var l = Two();
        l = l.RemoveCell(l.Cells[1].Id);
        Assert.Single(l.Cells);
        Assert.Equal(5, l.Cells[0].Widgets.Count);
        Assert.Same(l, l.RemoveCell(l.Cells[0].Id)); // the last cell stays
    }

    [Fact]
    public void Span_and_columns_are_clamped()
    {
        var l = Two().WithCellSpan(Two().Cells[0].Id, 9);
        Assert.True(l.Cells.All(c => c.Span <= l.Columns));
        l = l.WithColumns(1);
        Assert.Equal(1, l.Columns);
        Assert.All(l.Cells, c => Assert.Equal(1, c.Span));
        Assert.Equal(WidgetLayout.MaxColumns, l.WithColumns(50).Columns);
    }

    [Fact]
    public void Normalize_drops_unknown_types_and_fixes_duplicates()
    {
        var w = new WidgetInstance("same", WidgetTypes.Clock, false, new Dictionary<string, string>());
        var bad = new WidgetLayout(0,
        [
            new WidgetCell("c", 5, [w, w with { TypeId = "plugin.unknown" }, w]),
        ]).Normalize(Registry);
        Assert.Equal(1, bad.Columns);
        Assert.Equal(2, bad.Cells[0].Widgets.Count);
        Assert.Equal(2, bad.Cells[0].Widgets.Select(x => x.Id).Distinct().Count());
        Assert.Single(new WidgetLayout(2, []).Normalize(Registry).Cells);
    }

    [Fact]
    public void Serialization_roundtrips_and_rejects_garbage()
    {
        var two = Two();
        var l = two.Configure(two.Cells[1].Widgets[0].Id, "zones", "Asia/Tokyo");
        var back = WidgetLayoutService.Deserialize(WidgetLayoutService.Serialize(l))!.Normalize(Registry);
        Assert.Equal(l.AllWidgets.Select(w => w.Id), back.AllWidgets.Select(w => w.Id));
        Assert.Equal("Asia/Tokyo", back.Cells[1].Widgets[0].Get("zones"));
        Assert.Null(WidgetLayoutService.Deserialize("{nope"));
    }

    [Fact]
    public void Registry_rejects_duplicates()
    {
        var r = WidgetRegistry.CreateDefault();
        Assert.Throws<InvalidOperationException>(() => r.Register(new WidgetDescriptor(WidgetTypes.Clock, "x", "x")));
        Assert.True(r.IsKnown(WidgetTypes.Battery));
    }
}

public class WidgetLayoutServiceTests
{
    private sealed class MemoryStore : IWidgetLayoutStore
    {
        public string? Json;
        public int Saves;
        public Task<string?> LoadAsync(string name, CancellationToken c = default) => Task.FromResult(Json);
        public Task SaveAsync(string name, string json, CancellationToken c = default) { Json = json; Saves++; return Task.CompletedTask; }
    }

    [Fact]
    public async Task Loads_saved_layout_or_default_and_saves_with_debounce()
    {
        var store = new MemoryStore();
        var time = new FakeTimeProvider();
        await using var svc = new WidgetLayoutService(store, WidgetRegistry.CreateDefault(), time);
        await svc.LoadAsync();
        Assert.Equal(2, svc.Current.Cells.Count);

        var changes = 0;
        svc.Changed += (_, _) => changes++;
        svc.Update(l => l.WithMode(WidgetLayoutMode.Carousel));
        svc.Update(l => l.AddWidget(WidgetTypes.Clock));
        Assert.Equal(2, changes);
        Assert.Equal(0, store.Saves);
        await svc.FlushAsync();
        Assert.Equal(1, store.Saves);

        await using var again = new WidgetLayoutService(store, WidgetRegistry.CreateDefault(), time);
        await again.LoadAsync();
        Assert.Single(again.Current.Cells);
        Assert.Equal(6, again.Current.Cells[0].Widgets.Count);
    }

    [Fact]
    public async Task Corrupt_store_falls_back_to_default()
    {
        var store = new MemoryStore { Json = "garbage" };
        await using var svc = new WidgetLayoutService(store, WidgetRegistry.CreateDefault(), new FakeTimeProvider());
        await svc.LoadAsync();
        Assert.Equal(2, svc.Current.Cells.Count);
    }

    [Fact]
    public async Task Sqlite_store_roundtrips()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dynotch-w-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new SqliteWidgetLayoutStore(new SqliteDatabase(Path.Combine(dir, "w.db")));
            Assert.Null(await store.LoadAsync("panel"));
            await store.SaveAsync("panel", "{\"a\":1}");
            await store.SaveAsync("panel", "{\"a\":2}");
            Assert.Equal("{\"a\":2}", await store.LoadAsync("panel"));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}

public class WorldClockTests
{
    private static readonly DateTimeOffset Utc = new(2026, 11, 30, 5, 30, 0, TimeSpan.Zero); // 23:30 in Mexico City (UTC-6)

    [Fact]
    public void Computes_times_day_offsets_and_differences()
    {
        var local = TimeZoneInfo.FindSystemTimeZoneById("America/Mexico_City");
        var rows = WorldClock.Compute(Utc, ["America/New_York", "Asia/Tokyo", "Invalid/Zone"], local);
        Assert.Equal(2, rows.Count);

        var ny = rows[0];
        Assert.Equal("New York", ny.City);
        Assert.Equal(new DateTime(2026, 11, 30, 0, 30, 0), ny.LocalTime);
        Assert.Equal(1, ny.DayOffset);   // already Monday there
        Assert.Equal(1, ny.HoursFromLocal);

        var tokyo = rows[1];
        Assert.Equal(15, tokyo.HoursFromLocal);
        Assert.Equal(1, tokyo.DayOffset);
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "+1 h")]
    [InlineData(-6, "-6 h")]
    [InlineData(5.5, "+5:30 h")]
    public void Formats_offsets(double hours, string expected) => Assert.Equal(expected, WorldClock.FormatOffset(hours));

    [Fact]
    public void Parses_zone_settings()
    {
        Assert.Equal(WorldClock.DefaultZones, WorldClock.ParseZones(null));
        Assert.Equal(["Europe/Madrid", "Asia/Tokyo"], WorldClock.ParseZones(" Europe/Madrid ; Asia/Tokyo;europe/madrid "));
        Assert.Equal("Buenos Aires", WorldClock.CityName("America/Argentina/Buenos_Aires"));
        Assert.NotEmpty(WorldClock.AvailableZones());
    }
}
