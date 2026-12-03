using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Dynotch.App.Widgets;

/// <summary>Month grid with today highlighted. Redraws at midnight while visible.</summary>
public sealed class CalendarWidgetView : WidgetView
{
    private readonly TextBlock _header;
    private readonly Grid _days = new();
    private readonly DispatcherQueueTimer _midnight;
    private DateOnly _shown;

    public CalendarWidgetView(WidgetContext context) : base(context)
    {
        _header = Text(11.5, Primary, semibold: true);
        for (var c = 0; c < 7; c++)
        {
            _days.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        for (var r = 0; r < 7; r++)
        {
            _days.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        }

        var root = new Grid { Padding = new Thickness(4, 2, 4, 0), RowSpacing = 2 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(_header);
        Grid.SetRow(_days, 1);
        root.Children.Add(_days);
        Content.Children.Add(root);

        _midnight = CreateTimer(() =>
        {
            Refresh();
            Arm();
        });
    }

    public override void Refresh()
    {
        var today = DateOnly.FromDateTime(Context.Time.GetLocalNow().DateTime);
        if (today == _shown && _days.Children.Count > 0)
        {
            return;
        }

        _shown = today;
        _days.Children.Clear();
        var culture = CultureInfo.CurrentCulture;
        var info = culture.DateTimeFormat;
        var month = today.ToDateTime(TimeOnly.MinValue).ToString("Y", culture);
        _header.Text = month.Length > 0 ? char.ToUpper(month[0], culture) + month[1..] : month; // "Noviembre de 2026"

        var first = (int)info.FirstDayOfWeek;
        for (var c = 0; c < 7; c++)
        {
            var label = Text(8.5, Secondary);
            label.Text = info.ShortestDayNames[(first + c) % 7].ToUpper(culture);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(label, c);
            _days.Children.Add(label);
        }

        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var offset = ((int)monthStart.DayOfWeek - first + 7) % 7;
        var cursor = monthStart.AddDays(-offset);
        for (var r = 1; r < 7; r++)
        {
            for (var c = 0; c < 7; c++, cursor = cursor.AddDays(1))
            {
                var isToday = cursor == today;
                var day = Text(9, cursor.Month == today.Month ? (isToday ? Context.Surface : Primary) : Secondary);
                day.Text = cursor.Day.ToString(culture);
                day.HorizontalAlignment = HorizontalAlignment.Center;
                day.VerticalAlignment = VerticalAlignment.Center;
                day.Opacity = cursor.Month == today.Month ? 1 : 0.45;
                FrameworkElement cell = day;
                if (isToday)
                {
                    day.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                    cell = new Border { Width = 15, Height = 15, CornerRadius = new CornerRadius(7.5), Background = Accent, Child = day };
                }

                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                _days.Children.Add(cell);
            }
        }
    }

    protected override void OnActivated() => Arm();

    protected override void OnDeactivated() => _midnight.Stop();

    private void Arm()
    {
        var now = Context.Time.GetLocalNow();
        _midnight.Interval = now.Date.AddDays(1) - now.DateTime + TimeSpan.FromSeconds(1);
        _midnight.Start();
    }
}
