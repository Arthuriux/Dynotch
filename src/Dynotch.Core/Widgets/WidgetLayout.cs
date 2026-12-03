namespace Dynotch.Core.Widgets;

/// <summary>A placed widget. <see cref="Settings"/> holds per-instance options (e.g. world clock zones).</summary>
public sealed record WidgetInstance(string Id, string TypeId, bool Hidden, IReadOnlyDictionary<string, string> Settings)
{
    public static WidgetInstance Create(string typeId) =>
        new(NewId(), typeId, false, new Dictionary<string, string>());

    public string? Get(string key) => Settings.GetValueOrDefault(key);

    internal static string NewId() => Guid.NewGuid().ToString("N")[..12];
}

/// <summary>A cell of the layout. A cell with several widgets is shown as a carousel.</summary>
/// <param name="Span">Columns the cell occupies (resize).</param>
public sealed record WidgetCell(string Id, int Span, IReadOnlyList<WidgetInstance> Widgets)
{
    public static WidgetCell Create(params string[] typeIds) =>
        new(WidgetInstance.NewId(), 1, typeIds.Select(WidgetInstance.Create).ToArray());

    public IReadOnlyList<WidgetInstance> VisibleWidgets => Widgets.Where(w => !w.Hidden).ToArray();
}

public enum WidgetLayoutMode
{
    /// <summary>One cell: every widget in a single carousel.</summary>
    Carousel,

    /// <summary>Several cells in columns; each cell is its own carousel ("grid + carousel").</summary>
    Grid,
}

/// <summary>
/// Immutable widget arrangement. Every operation returns a new layout, which keeps the editor simple and makes the
/// model easy to test and to persist.
/// </summary>
public sealed record WidgetLayout(int Columns, IReadOnlyList<WidgetCell> Cells)
{
    public const int MaxColumns = 3;
    public const int MaxCells = 12;
    public const int MaxWidgetsPerCell = 12;

    public WidgetLayoutMode Mode => Cells.Count <= 1 ? WidgetLayoutMode.Carousel : WidgetLayoutMode.Grid;

    /// <summary>Default: two columns — clock + calendar, system + world clock + battery.</summary>
    public static WidgetLayout Default { get; } = new(2,
    [
        WidgetCell.Create(WidgetTypes.Clock, WidgetTypes.Calendar),
        WidgetCell.Create(WidgetTypes.System, WidgetTypes.WorldClock, WidgetTypes.Battery),
    ]);

    public IEnumerable<WidgetInstance> AllWidgets => Cells.SelectMany(c => c.Widgets);

    public WidgetInstance? FindWidget(string id) => AllWidgets.FirstOrDefault(w => w.Id == id);

    public int CellIndexOf(string widgetId) => Cells.ToList().FindIndex(c => c.Widgets.Any(w => w.Id == widgetId));

    // ------------------------------------------------------------------ layout-level

    /// <summary>Switches between one carousel (all widgets in one cell) and a grid (one cell per widget).</summary>
    public WidgetLayout WithMode(WidgetLayoutMode mode)
    {
        if (mode == Mode)
        {
            return this;
        }

        if (mode == WidgetLayoutMode.Carousel)
        {
            return new WidgetLayout(1, [new WidgetCell(Cells.FirstOrDefault()?.Id ?? WidgetInstance.NewId(), 1, AllWidgets.Take(MaxWidgetsPerCell).ToArray())]);
        }

        var cells = AllWidgets.Take(MaxCells).Select(w => new WidgetCell(WidgetInstance.NewId(), 1, [w])).ToArray();
        return new WidgetLayout(Math.Max(2, Columns), cells.Length > 0 ? cells : [WidgetCell.Create()]).Normalize();
    }

    public WidgetLayout WithColumns(int columns) => (this with { Columns = columns }).Normalize();

    public WidgetLayout AddCell() =>
        Cells.Count >= MaxCells ? this : this with { Cells = [.. Cells, WidgetCell.Create()] };

    /// <summary>Removes a cell; its widgets move to the previous (or next) cell so nothing is lost silently.</summary>
    public WidgetLayout RemoveCell(string cellId)
    {
        var index = IndexOfCell(cellId);
        if (index < 0 || Cells.Count <= 1)
        {
            return this;
        }

        var cells = Cells.ToList();
        var orphaned = cells[index].Widgets;
        cells.RemoveAt(index);
        var target = Math.Max(0, index - 1);
        cells[target] = cells[target] with { Widgets = [.. cells[target].Widgets, .. orphaned] };
        return (this with { Cells = cells }).Normalize();
    }

    /// <summary>Resize: how many columns a cell spans.</summary>
    public WidgetLayout WithCellSpan(string cellId, int span) =>
        Replace(cellId, c => c with { Span = Math.Clamp(span, 1, Columns) });

    // ------------------------------------------------------------------ widget-level

    public WidgetLayout AddWidget(string typeId, string? cellId = null)
    {
        var index = cellId is null ? 0 : IndexOfCell(cellId);
        if (index < 0 || Cells.Count == 0 || Cells[index].Widgets.Count >= MaxWidgetsPerCell)
        {
            return this;
        }

        var cell = Cells[index];
        return Replace(cell.Id, c => c with { Widgets = [.. c.Widgets, WidgetInstance.Create(typeId)] });
    }

    public WidgetLayout RemoveWidget(string widgetId) =>
        MapCells(c => c with { Widgets = c.Widgets.Where(w => w.Id != widgetId).ToArray() });

    /// <summary>Copies a widget (with its settings) right after the original.</summary>
    public WidgetLayout DuplicateWidget(string widgetId)
    {
        var index = CellIndexOf(widgetId);
        if (index < 0 || Cells[index].Widgets.Count >= MaxWidgetsPerCell)
        {
            return this;
        }

        return Replace(Cells[index].Id, c =>
        {
            var list = c.Widgets.ToList();
            var at = list.FindIndex(w => w.Id == widgetId);
            list.Insert(at + 1, list[at] with { Id = WidgetInstance.NewId(), Settings = new Dictionary<string, string>(list[at].Settings) });
            return c with { Widgets = list };
        });
    }

    public WidgetLayout SetHidden(string widgetId, bool hidden) =>
        MapWidget(widgetId, w => w with { Hidden = hidden });

    public WidgetLayout Configure(string widgetId, string key, string? value) =>
        MapWidget(widgetId, w =>
        {
            var settings = new Dictionary<string, string>(w.Settings);
            if (value is null)
            {
                settings.Remove(key);
            }
            else
            {
                settings[key] = value;
            }

            return w with { Settings = settings };
        });

    /// <summary>Drag &amp; drop: moves a widget to a cell at a position (clamped), across cells or within one.</summary>
    public WidgetLayout MoveWidget(string widgetId, string targetCellId, int targetIndex)
    {
        var widget = FindWidget(widgetId);
        var targetCell = IndexOfCell(targetCellId);
        if (widget is null || targetCell < 0)
        {
            return this;
        }

        var cells = Cells.Select(c => c with { Widgets = c.Widgets.Where(w => w.Id != widgetId).ToArray() }).ToList();
        var list = cells[targetCell].Widgets.ToList();
        if (list.Count >= MaxWidgetsPerCell)
        {
            return this;
        }

        list.Insert(Math.Clamp(targetIndex, 0, list.Count), widget);
        cells[targetCell] = cells[targetCell] with { Widgets = list };
        return this with { Cells = cells };
    }

    // ------------------------------------------------------------------ validation

    /// <summary>Repairs anything invalid: column count, spans, unknown types, duplicate ids, empty layout.</summary>
    public WidgetLayout Normalize(WidgetRegistry? registry = null)
    {
        var columns = Math.Clamp(Columns, 1, MaxColumns);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var cells = (Cells ?? [])
            .Where(c => c is not null)
            .Take(MaxCells)
            .Select(c => new WidgetCell(
                string.IsNullOrWhiteSpace(c.Id) || !seen.Add("c:" + c.Id) ? WidgetInstance.NewId() : c.Id,
                Math.Clamp(c.Span, 1, columns),
                (c.Widgets ?? [])
                    .Where(w => w is not null && !string.IsNullOrWhiteSpace(w.TypeId) && (registry?.IsKnown(w.TypeId) ?? true))
                    .Take(MaxWidgetsPerCell)
                    .Select(w => w with
                    {
                        Id = string.IsNullOrWhiteSpace(w.Id) || !seen.Add("w:" + w.Id) ? WidgetInstance.NewId() : w.Id,
                        Settings = w.Settings ?? new Dictionary<string, string>(),
                    })
                    .ToArray()))
            .ToArray();

        return new WidgetLayout(columns, cells.Length == 0 ? [WidgetCell.Create()] : cells);
    }

    private int IndexOfCell(string cellId) => Cells.ToList().FindIndex(c => c.Id == cellId);

    private WidgetLayout Replace(string cellId, Func<WidgetCell, WidgetCell> change) =>
        MapCells(c => c.Id == cellId ? change(c) : c);

    private WidgetLayout MapCells(Func<WidgetCell, WidgetCell> change) =>
        this with { Cells = Cells.Select(change).ToArray() };

    private WidgetLayout MapWidget(string widgetId, Func<WidgetInstance, WidgetInstance> change) =>
        MapCells(c => c.Widgets.Any(w => w.Id == widgetId)
            ? c with { Widgets = c.Widgets.Select(w => w.Id == widgetId ? change(w) : w).ToArray() }
            : c);
}
