using Dynotch.Core.Bluetooth;
using Dynotch.Core.ControlCenter;
using Dynotch.Core.Localization;
using Dynotch.Core.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace Dynotch.App.Settings.Pages;

/// <summary>Bluetooth devices and battery (spec §17).</summary>
public sealed class BluetoothPage : SettingsPageBase
{
    public BluetoothPage() : base("Section_Bluetooth")
    {
        var bluetooth = App.Services.GetRequiredService<BluetoothModule>();
        var b = Current.Bluetooth;

        Header("Bt_Devices");
        Card("Bt_Enabled", Toggle(b.Enabled, on => UpdateBluetooth(x => x with { Enabled = on })), "Bt_Enabled_Desc");
        var connected = bluetooth.Connected;
        Paragraph(connected.Count == 0
            ? Loc.Get("Bt_NoneConnected")
            : string.Join("\n", connected.Select(d => d.BatteryPercent is { } p ? $"{d.Name} · {p}%" : d.Name)));

        Header("Bt_Notices");
        Card("Bt_NotifyConnections", Toggle(b.NotifyConnections, on => UpdateBluetooth(x => x with { NotifyConnections = on })), "Bt_NotifyConnections_Desc");
        Card("Bt_LowBattery_Toggle", Toggle(b.LowBatteryAlert, on => UpdateBluetooth(x => x with { LowBatteryAlert = on })), "Bt_LowBattery_Toggle_Desc");
        Card("Bt_LowBatteryPercent", Number(5, 50, 5, b.LowBatteryPercent, v => UpdateBluetooth(x => x with { LowBatteryPercent = (int)v })));

        Add(ActionButton("Control_BluetoothSettings", () =>
            App.Services.GetRequiredService<ControlCenterModule>().Execute(SystemAction.OpenBluetoothSettings, confirmed: true)));
    }

    private void UpdateBluetooth(Func<BluetoothSettings, BluetoothSettings> change) =>
        Update(s => s with { Bluetooth = change(s.Bluetooth) });
}
