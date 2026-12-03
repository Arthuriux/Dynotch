using Dynotch.Core.Localization;
using Dynotch.Core.SystemMonitor;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Series = Dynotch.Core.SystemMonitor.SystemMonitorService.Series;

namespace Dynotch.App.Widgets;

/// <summary>
/// One metric (CPU, RAM, GPU, storage or network): big value, detail line and a 60-sample graph.
/// Holds a sampling lease only while visible, so nothing is measured otherwise.
/// </summary>
public sealed class MetricWidgetView : WidgetView
{
    private readonly SystemMonitorService _monitor;
    private readonly MetricKind _kind;
    private readonly TextBlock _value;
    private readonly TextBlock _detail;
    private readonly Sparkline _graph;
    private IDisposable? _lease;

    public MetricWidgetView(WidgetContext context, SystemMonitorService monitor, MetricKind kind, string titleKey, string glyph) : base(context)
    {
        _monitor = monitor;
        _kind = kind;

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        header.Children.Add(new TextBlock { Text = glyph, FontFamily = context.IconFont, FontSize = 12, Foreground = Secondary, VerticalAlignment = VerticalAlignment.Center });
        var title = Text(11, Secondary, semibold: true);
        title.Text = Loc.Get(titleKey);
        header.Children.Add(title);

        _value = Text(26, Primary);
        _value.FontWeight = Microsoft.UI.Text.FontWeights.SemiLight;
        _detail = Text(10, Secondary);
        _graph = new Sparkline(Accent, NominalWidth - 12, 40) { HorizontalAlignment = HorizontalAlignment.Center };

        var root = new Grid { Padding = new Thickness(6, 2, 6, 0), RowSpacing = 0 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(header);
        Grid.SetRow(_value, 1);
        root.Children.Add(_value);
        Grid.SetRow(_detail, 2);
        root.Children.Add(_detail);
        _graph.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetRow(_graph, 3);
        root.Children.Add(_graph);
        Content.Children.Add(root);
    }

    public override void Refresh()
    {
        if (_monitor.Latest is not { } m)
        {
            return;
        }

        var na = Loc.Get("Mon_NotAvailable");
        switch (_kind)
        {
            case MetricKind.Cpu:
                _value.Text = MetricFormat.Percent(m.CpuPercent);
                _detail.Text = string.Join(" · ", new[]
                {
                    m.CpuMhz is { } mhz ? MetricFormat.Ghz(mhz) : null,
                    m.TemperatureC is { } t ? MetricFormat.Celsius(t) : null,
                }.OfType<string>());
                _graph.Draw(_monitor.History(Series.Cpu), 100);
                break;
            case MetricKind.Ram:
                _value.Text = MetricFormat.Percent(m.RamPercent);
                _detail.Text = Loc.Format("Mon_RamDetail", MetricFormat.Bytes(m.RamUsedBytes), MetricFormat.Bytes(m.RamTotalBytes), MetricFormat.Bytes(m.RamAvailableBytes));
                _graph.Draw(_monitor.History(Series.Ram), 100);
                break;
            case MetricKind.Gpu:
                _value.Text = m.GpuPercent is { } g ? MetricFormat.Percent(g) : na;
                _detail.Text = m.GpuMemoryUsedBytes is { } v ? Loc.Format("Mon_Vram", MetricFormat.Bytes(v)) : string.Empty;
                _graph.Draw(_monitor.History(Series.Gpu), 100);
                break;
            case MetricKind.Disk:
                _value.Text = m.DiskPercent is { } d ? MetricFormat.Percent(d) : na;
                _detail.Text = Loc.Format("Mon_DiskDetail", MetricFormat.Rate(m.DiskReadBytesPerSec ?? 0), MetricFormat.Rate(m.DiskWriteBytesPerSec ?? 0));
                _graph.Draw(_monitor.History(Series.Disk), 100);
                break;
            case MetricKind.Network:
                _value.Text = "↓ " + MetricFormat.Rate(m.NetDownBytesPerSec);
                _detail.Text = string.Join(" · ", new[]
                {
                    Loc.Format("Mon_Up", MetricFormat.Rate(m.NetUpBytesPerSec)),
                    m.LatencyMs is { } ms ? Loc.Format("Mon_Latency", ms.ToString("0", System.Globalization.CultureInfo.CurrentCulture)) : null,
                }.OfType<string>());
                _graph.Draw(_monitor.History(Series.NetDown));
                break;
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
