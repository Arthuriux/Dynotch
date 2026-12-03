using System.Globalization;
using Dynotch.Core.Localization;
using Dynotch.Core.Widgets;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Widgets;

/// <summary>Up to four cities with their time, day shift and offset from here. Once a minute while visible.</summary>
public sealed class WorldClockWidgetView : WidgetView
{
    private const int VisibleRows = 4;
    private readonly IReadOnlyList<string> _zones;
    private readonly StackPanel _rows = new() { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0) };
    private readonly DispatcherQueueTimer _timer;

    public WorldClockWidgetView(WidgetContext context, WidgetInstance instance) : base(context)
    {
        _zones = WorldClock.ParseZones(instance.Get(WorldClock.ZonesSettingKey));
        Content.Children.Add(_rows);
        _timer = CreateTimer(() =>
        {
            Refresh();
            Arm();
        });
    }

    public override void Refresh()
    {
        _rows.Children.Clear();
        var culture = CultureInfo.CurrentCulture;
        var rows = WorldClock.Compute(Context.Time.GetUtcNow(), _zones, TimeZoneInfo.Local).Take(VisibleRows);
        foreach (var row in rows)
        {
            var line = new Grid { ColumnSpacing = 6 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel();
            var city = Text(12, Primary, semibold: true);
            city.Text = row.City;
            var detail = Text(9.5, Secondary);
            var day = row.DayOffset switch { > 0 => Loc.Get("Widget_Tomorrow"), < 0 => Loc.Get("Widget_Yesterday"), _ => string.Empty };
            detail.Text = string.Join(" · ", new[] { day, WorldClock.FormatOffset(row.HoursFromLocal) }.Where(s => s.Length > 0));
            left.Children.Add(city);
            if (detail.Text.Length > 0)
            {
                left.Children.Add(detail);
            }

            var time = Text(17, Primary);
            time.FontWeight = Microsoft.UI.Text.FontWeights.SemiLight;
            time.Text = row.LocalTime.ToString("t", culture);
            time.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(time, 1);

            line.Children.Add(left);
            line.Children.Add(time);
            _rows.Children.Add(line);
        }
    }

    protected override void OnActivated() => Arm();

    protected override void OnDeactivated() => _timer.Stop();

    private void Arm()
    {
        _timer.Interval = UntilNextMinute();
        _timer.Start();
    }
}
