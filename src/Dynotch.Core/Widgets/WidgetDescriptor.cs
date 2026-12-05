namespace Dynotch.Core.Widgets;

/// <summary>Static description of a widget type (used by the picker, the layout validator and the UI factory).</summary>
/// <param name="TypeId">Stable id, e.g. "dynotch.clock". Persisted in layouts: never rename.</param>
/// <param name="TitleKey">Localization key of the display name.</param>
/// <param name="Glyph">Segoe Fluent Icons glyph.</param>
/// <param name="Configurable">True when the widget has per-instance settings.</param>
public sealed record WidgetDescriptor(string TypeId, string TitleKey, string Glyph, bool Configurable = false);

/// <summary>Catalog of available widget types. New widgets (plugins, later phases) register here.</summary>
public sealed class WidgetRegistry
{
    private readonly Dictionary<string, WidgetDescriptor> _types = new(StringComparer.Ordinal);

    public IReadOnlyCollection<WidgetDescriptor> All => _types.Values;

    public void Register(WidgetDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentException.ThrowIfNullOrWhiteSpace(descriptor.TypeId);
        if (!_types.TryAdd(descriptor.TypeId, descriptor))
        {
            throw new InvalidOperationException($"Widget type '{descriptor.TypeId}' is already registered.");
        }
    }

    public bool IsKnown(string typeId) => _types.ContainsKey(typeId);

    public WidgetDescriptor? Find(string typeId) => _types.GetValueOrDefault(typeId);

    /// <summary>Registry with the built-in widgets of this version.</summary>
    public static WidgetRegistry CreateDefault()
    {
        var r = new WidgetRegistry();
        r.Register(new WidgetDescriptor(WidgetTypes.Clock, "Widget_Clock", ""));
        r.Register(new WidgetDescriptor(WidgetTypes.Calendar, "Widget_Calendar", ""));
        r.Register(new WidgetDescriptor(WidgetTypes.WorldClock, "Widget_WorldClock", "", Configurable: true));
        r.Register(new WidgetDescriptor(WidgetTypes.Cpu, "Widget_Cpu", ""));
        r.Register(new WidgetDescriptor(WidgetTypes.Ram, "Widget_Ram", ""));
        r.Register(new WidgetDescriptor(WidgetTypes.Gpu, "Widget_Gpu", ""));
        r.Register(new WidgetDescriptor(WidgetTypes.Disk, "Widget_Disk", ""));
        r.Register(new WidgetDescriptor(WidgetTypes.Network, "Widget_Network", ""));
        r.Register(new WidgetDescriptor(WidgetTypes.System, "Widget_System", ""));
        r.Register(new WidgetDescriptor(WidgetTypes.Battery, "Widget_Battery", "\uE85A"));
        r.Register(new WidgetDescriptor(WidgetTypes.Tasks, "Widget_Tasks", ""));
        r.Register(new WidgetDescriptor(WidgetTypes.Notes, "Widget_Notes", ""));
        r.Register(new WidgetDescriptor(WidgetTypes.QuickLaunch, "Widget_QuickLaunch", ""));
        r.Register(new WidgetDescriptor(WidgetTypes.Lyrics, "Widget_Lyrics", ""));
        return r;
    }
}

/// <summary>Type ids of the built-in widgets.</summary>
public static class WidgetTypes
{
    public const string Clock = "dynotch.clock";
    public const string Calendar = "dynotch.calendar";
    public const string WorldClock = "dynotch.worldclock";
    public const string Battery = "dynotch.battery";
    public const string Cpu = "dynotch.cpu";
    public const string Ram = "dynotch.ram";
    public const string Gpu = "dynotch.gpu";
    public const string Disk = "dynotch.disk";
    public const string Network = "dynotch.network";
    public const string System = "dynotch.system";
    public const string Tasks = "dynotch.tasks";
    public const string Notes = "dynotch.notes";
    public const string QuickLaunch = "dynotch.quicklaunch";
    public const string Lyrics = "dynotch.lyrics";
}
