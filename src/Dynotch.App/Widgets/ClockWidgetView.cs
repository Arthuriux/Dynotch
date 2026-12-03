using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Widgets;

/// <summary>Large local time with weekday and date. Wakes once a minute, only while visible.</summary>
public sealed class ClockWidgetView : WidgetView
{
    private readonly TextBlock _time;
    private readonly TextBlock _date;
    private readonly DispatcherQueueTimer _timer;

    public ClockWidgetView(WidgetContext context) : base(context)
    {
        _time = Text(36, Primary);
        _time.FontWeight = Microsoft.UI.Text.FontWeights.SemiLight;
        _date = Text(13, Secondary);
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _time.HorizontalAlignment = HorizontalAlignment.Center;
        _date.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(_time);
        stack.Children.Add(_date);
        Content.Children.Add(stack);
        _timer = CreateTimer(() =>
        {
            Refresh();
            Arm();
        });
    }

    public override void Refresh()
    {
        var now = Context.Time.GetLocalNow().DateTime;
        var culture = CultureInfo.CurrentCulture;
        _time.Text = now.ToString("t", culture);
        var weekday = now.ToString("dddd", culture);
        _date.Text = (weekday.Length > 0 ? char.ToUpper(weekday[0], culture) + weekday[1..] : weekday)
                     + ", " + now.ToString(culture.DateTimeFormat.MonthDayPattern, culture);
    }

    protected override void OnActivated() => Arm();

    protected override void OnDeactivated() => _timer.Stop();

    private void Arm()
    {
        _timer.Interval = UntilNextMinute();
        _timer.Start();
    }
}
