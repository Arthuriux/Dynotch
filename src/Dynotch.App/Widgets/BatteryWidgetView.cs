using System.Globalization;
using Dynotch.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System.Power;

namespace Dynotch.App.Widgets;

/// <summary>Battery level and state from <see cref="PowerManager"/> events (no polling); subscribed only while visible.</summary>
public sealed class BatteryWidgetView : WidgetView
{
    private readonly TextBlock _glyph;
    private readonly TextBlock _percent;
    private readonly TextBlock _status;
    private readonly TextBlock _detail;

    public BatteryWidgetView(WidgetContext context) : base(context)
    {
        _glyph = new TextBlock { FontFamily = context.IconFont, FontSize = 30, Foreground = Primary, HorizontalAlignment = HorizontalAlignment.Center };
        _percent = Text(30, Primary);
        _percent.FontWeight = Microsoft.UI.Text.FontWeights.SemiLight;
        _percent.HorizontalAlignment = HorizontalAlignment.Center;
        _status = Text(12, Primary, semibold: true);
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        _detail = Text(10.5, Secondary);
        _detail.HorizontalAlignment = HorizontalAlignment.Center;

        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
        _glyph.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(_glyph);
        top.Children.Add(_percent);
        stack.Children.Add(top);
        stack.Children.Add(_status);
        stack.Children.Add(_detail);
        Content.Children.Add(stack);
    }

    public override void Refresh()
    {
        var status = PowerManager.BatteryStatus;
        if (status == BatteryStatus.NotPresent)
        {
            _glyph.Text = "\uE945"; // lightning bolt: mains power
            _percent.Text = string.Empty;
            _status.Text = Loc.Get("Battery_NotPresent");
            _detail.Text = Loc.Get("Battery_PluggedIn");
            return;
        }

        var percent = Math.Clamp(PowerManager.RemainingChargePercent, 0, 100);
        _percent.Text = percent.ToString(CultureInfo.CurrentCulture) + " %";
        var pluggedIn = PowerManager.PowerSupplyStatus != PowerSupplyStatus.NotPresent;

        // Segoe Fluent: Battery0..Battery10 (E850..E85A), charging variants EBAB..EBB5.
        var level = (int)Math.Round(percent / 10.0);
        _glyph.Text = ((char)((status == BatteryStatus.Charging ? 0xEBAB : 0xE850) + level)).ToString();

        _status.Text = status switch
        {
            BatteryStatus.Charging => Loc.Get("Battery_Charging"),
            BatteryStatus.Idle when pluggedIn => Loc.Get("Battery_Full"),
            _ => Loc.Get("Battery_OnBattery"),
        };

        var remaining = PowerManager.RemainingDischargeTime;
        _detail.Text = status == BatteryStatus.Discharging && remaining > TimeSpan.Zero && remaining < TimeSpan.FromDays(2)
            ? Loc.Format("Battery_Remaining", remaining.TotalHours >= 1 ? $"{(int)remaining.TotalHours} h {remaining.Minutes:00} min" : $"{remaining.Minutes} min")
            : pluggedIn ? Loc.Get("Battery_PluggedIn") : string.Empty;
    }

    protected override void OnActivated()
    {
        PowerManager.RemainingChargePercentChanged += OnPowerChanged;
        PowerManager.BatteryStatusChanged += OnPowerChanged;
        PowerManager.PowerSupplyStatusChanged += OnPowerChanged;
        PowerManager.RemainingDischargeTimeChanged += OnPowerChanged;
    }

    protected override void OnDeactivated()
    {
        PowerManager.RemainingChargePercentChanged -= OnPowerChanged;
        PowerManager.BatteryStatusChanged -= OnPowerChanged;
        PowerManager.PowerSupplyStatusChanged -= OnPowerChanged;
        PowerManager.RemainingDischargeTimeChanged -= OnPowerChanged;
    }

    // Raised on a background thread.
    private void OnPowerChanged(object? sender, object e) => Context.Dispatcher.TryEnqueue(() =>
    {
        if (IsActive)
        {
            Refresh();
        }
    });
}
