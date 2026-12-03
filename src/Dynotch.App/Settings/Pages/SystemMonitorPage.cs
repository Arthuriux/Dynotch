using System.Globalization;
using Dynotch.Core.Localization;
using Dynotch.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Settings.Pages;

/// <summary>System monitor (spec §20): sampling interval, metrics of the System widget, opt-in latency.</summary>
public sealed class SystemMonitorPage : SettingsPageBase
{
    public SystemMonitorPage() : base("Section_SystemMonitor")
    {
        var m = Current.SystemMonitor;

        Header("Mon_Header");
        Paragraph(Loc.Get("Mon_AddHint"));
        Card("Mon_Interval", Combo(new[] { 1, 2, 5 }.Select(s => (s, Loc.Format("Mon_Seconds", s))), m.IntervalSeconds,
            s => UpdateMonitor(x => x with { IntervalSeconds = s })), "Mon_Interval_Desc");

        Header("Mon_Show");
        Card("Widget_Cpu", Toggle(m.ShowCpu, on => UpdateMonitor(x => x with { ShowCpu = on })));
        Card("Widget_Ram", Toggle(m.ShowRam, on => UpdateMonitor(x => x with { ShowRam = on })));
        Card("Widget_Gpu", Toggle(m.ShowGpu, on => UpdateMonitor(x => x with { ShowGpu = on })));
        Card("Widget_Disk", Toggle(m.ShowDisk, on => UpdateMonitor(x => x with { ShowDisk = on })));
        Card("Widget_Network", Toggle(m.ShowNetwork, on => UpdateMonitor(x => x with { ShowNetwork = on })));
        Paragraph(Loc.Get("Mon_Temperature_Note"));

        Header("Mon_Latency_Header");
        Add(new InfoBar
        {
            IsOpen = true,
            IsClosable = false,
            Severity = InfoBarSeverity.Warning,
            Message = Loc.Get("Mon_LatencyEnabled_Desc"),
        });
        Card("Mon_LatencyEnabled", Toggle(m.LatencyEnabled, on => UpdateMonitor(x => x with { LatencyEnabled = on })));
        var host = new TextBox { Text = m.LatencyHost, Width = 220 };
        host.LostFocus += (_, _) => UpdateMonitor(x => x with { LatencyHost = host.Text });
        Card("Mon_LatencyHost", host);
    }

    private void UpdateMonitor(Func<SystemMonitorSettings, SystemMonitorSettings> change) =>
        Update(s => s with { SystemMonitor = change(s.SystemMonitor) });
}
