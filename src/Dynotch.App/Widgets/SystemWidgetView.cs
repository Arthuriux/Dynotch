using Dynotch.Core.Localization;
using Dynotch.Core.Settings;
using Dynotch.Core.SystemMonitor;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Widgets;

/// <summary>Compact overview of the metrics chosen in Settings › System monitor, one bar per metric.</summary>
public sealed class SystemWidgetView : WidgetView
{
    private readonly SystemMonitorService _monitor;
    private readonly SystemMonitorSettings _settings;
    private readonly StackPanel _rows = new() { Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0) };
    private readonly Dictionary<MetricKind, (TextBlock Value, ProgressBar Bar)> _cells = [];
    private IDisposable? _lease;

    public SystemWidgetView(WidgetContext context, SystemMonitorService monitor, SystemMonitorSettings settings) : base(context)
    {
        _monitor = monitor;
        _settings = settings;
        Add(MetricKind.Cpu, "Widget_Cpu", settings.ShowCpu);
        Add(MetricKind.Ram, "Widget_Ram", settings.ShowRam);
        Add(MetricKind.Gpu, "Widget_Gpu", settings.ShowGpu);
        Add(MetricKind.Disk, "Widget_Disk", settings.ShowDisk);
        Add(MetricKind.Network, "Widget_Network", settings.ShowNetwork);
        Content.Children.Add(_rows);
    }

    private void Add(MetricKind kind, string titleKey, bool show)
    {
        if (!show)
        {
            return;
        }

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) }); // fits "Almacenamiento" at this size
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = Text(9.5, Secondary, semibold: true);
        label.Text = Loc.Get(titleKey);
        var bar = new ProgressBar { Maximum = 100, VerticalAlignment = VerticalAlignment.Center, Foreground = Accent, MinHeight = 4 };
        var value = Text(10.5, Primary);
        value.MinWidth = 46;
        value.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(bar, 1);
        Grid.SetColumn(value, 2);
        row.Children.Add(label);
        row.Children.Add(bar);
        row.Children.Add(value);
        _rows.Children.Add(row);
        _cells[kind] = (value, bar);
    }

    public override void Refresh()
    {
        if (_monitor.Latest is not { } m)
        {
            return;
        }

        Set(MetricKind.Cpu, m.CpuPercent, MetricFormat.Percent(m.CpuPercent));
        Set(MetricKind.Ram, m.RamPercent, MetricFormat.Percent(m.RamPercent));
        Set(MetricKind.Gpu, m.GpuPercent ?? 0, m.GpuPercent is { } g ? MetricFormat.Percent(g) : "—");
        Set(MetricKind.Disk, m.DiskPercent ?? 0, m.DiskPercent is { } d ? MetricFormat.Percent(d) : "—");

        // Network has no natural maximum: scale the bar to the recent peak.
        var peak = Math.Max(1, _monitor.History(SystemMonitorService.Series.NetDown).DefaultIfEmpty(0).Max());
        Set(MetricKind.Network, 100 * m.NetDownBytesPerSec / peak, "↓ " + MetricFormat.Rate(m.NetDownBytesPerSec));
    }

    private void Set(MetricKind kind, double percent, string text)
    {
        if (_cells.TryGetValue(kind, out var cell))
        {
            cell.Bar.Value = Math.Clamp(percent, 0, 100);
            cell.Value.Text = text;
        }
    }

    protected override void OnActivated()
    {
        _monitor.Updated += OnUpdated;
        _lease = _monitor.Acquire();
    }

    protected override void OnDeactivated()
    {
        _monitor.Updated -= OnUpdated;
        _lease?.Dispose();
        _lease = null;
    }

    private void OnUpdated(object? sender, SystemMetrics e) => Context.Dispatcher.TryEnqueue(() =>
    {
        if (IsActive)
        {
            Refresh();
        }
    });
}
