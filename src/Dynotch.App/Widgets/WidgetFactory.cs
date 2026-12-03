using Dynotch.Core.Widgets;

namespace Dynotch.App.Widgets;

/// <summary>
/// Creates widget views by type id. Built-in widgets are registered here; future widgets (later phases or plugins)
/// call <see cref="Register"/> with their descriptor and view factory.
/// </summary>
internal sealed class WidgetFactory
{
    private readonly Dictionary<string, Func<WidgetInstance, WidgetView>> _creators = new(StringComparer.Ordinal);
    private readonly WidgetContext _context;

    public WidgetFactory(WidgetContext context, Dynotch.Core.SystemMonitor.SystemMonitorService monitor, Func<Dynotch.Core.Settings.SystemMonitorSettings> monitorSettings)
    {
        _context = context;
        _creators[WidgetTypes.Cpu] = _ => new MetricWidgetView(context, monitor, Dynotch.Core.SystemMonitor.MetricKind.Cpu, "Widget_Cpu", "\uE9D9");
        _creators[WidgetTypes.Ram] = _ => new MetricWidgetView(context, monitor, Dynotch.Core.SystemMonitor.MetricKind.Ram, "Widget_Ram", "\uE950");
        _creators[WidgetTypes.Gpu] = _ => new MetricWidgetView(context, monitor, Dynotch.Core.SystemMonitor.MetricKind.Gpu, "Widget_Gpu", "\uE7F4");
        _creators[WidgetTypes.Disk] = _ => new MetricWidgetView(context, monitor, Dynotch.Core.SystemMonitor.MetricKind.Disk, "Widget_Disk", "\uEDA2");
        _creators[WidgetTypes.Network] = _ => new MetricWidgetView(context, monitor, Dynotch.Core.SystemMonitor.MetricKind.Network, "Widget_Network", "\uE839");
        _creators[WidgetTypes.System] = _ => new SystemWidgetView(context, monitor, monitorSettings());
        _creators[WidgetTypes.Clock] = _ => new ClockWidgetView(context);
        _creators[WidgetTypes.Calendar] = _ => new CalendarWidgetView(context);
        _creators[WidgetTypes.WorldClock] = w => new WorldClockWidgetView(context, w);
        _creators[WidgetTypes.Battery] = _ => new BatteryWidgetView(context);
    }

    public void Register(string typeId, Func<WidgetInstance, WidgetContext, WidgetView> creator) =>
        _creators[typeId] = w => creator(w, _context);

    /// <summary>Never throws: a failing widget becomes an <see cref="ErrorWidgetView"/>.</summary>
    public WidgetView Create(WidgetInstance instance)
    {
        try
        {
            return _creators.TryGetValue(instance.TypeId, out var create) ? create(instance) : new ErrorWidgetView(_context);
        }
        catch (Exception ex)
        {
            App.LogUnexpected(ex, $"Widget {instance.TypeId}");
            return new ErrorWidgetView(_context);
        }
    }
}
