using Dynotch.App.Platform;
using Dynotch.Core.Displays;
using Dynotch.Core.Islands;
using Dynotch.Core.Layout;
using Dynotch.Core.Localization;
using Dynotch.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Settings.Pages;

public sealed class IslandPage : SettingsPageBase
{
    public IslandPage() : base("Section_Island")
    {
        var i = Current.Island;

        Header("Island_Position");
        Card("Island_Anchor", Combo(Enum.GetValues<IslandAnchor>().Select(a => (a, Loc.Get($"Anchor_{a}"))), i.Anchor,
            v => UpdateIsland(s => s with { Anchor = v })));
        Card("Island_Style", Combo(Enum.GetValues<IslandStyle>().Select(a => (a, Loc.Get($"Style_{a}"))), i.Style,
            v => UpdateIsland(s => s with { Style = v })));

        var displays = App.Services.GetRequiredService<Win32DisplayService>().GetDisplays();
        var specific = Combo(displays.Select(d => (d.DeviceName, DisplayName(d))),
            displays.FirstOrDefault(d => d.DeviceName == i.MonitorDeviceName)?.DeviceName ?? displays.FirstOrDefault(d => d.IsPrimary)?.DeviceName ?? string.Empty,
            v => UpdateIsland(s => s with { MonitorDeviceName = v }));
        specific.IsEnabled = i.MonitorMode == MonitorMode.Specific;

        Card("Island_Monitor", Combo(Enum.GetValues<MonitorMode>().Select(m => (m, Loc.Get($"Monitor_{m}"))), i.MonitorMode, v =>
        {
            specific.IsEnabled = v == MonitorMode.Specific;
            UpdateIsland(s => s with
            {
                MonitorMode = v,
                MonitorDeviceName = v == MonitorMode.Specific && string.IsNullOrEmpty(s.MonitorDeviceName) && specific.SelectedIndex >= 0
                    ? displays[specific.SelectedIndex].DeviceName
                    : s.MonitorDeviceName,
            });
        }));
        Card("Island_SpecificMonitor", specific);

        Header("Island_Size");
        Card("Island_CompactWidth", SliderFor(120, 400, 2, i.CompactWidth, v => UpdateIsland(s => s with { CompactWidth = v })));
        Card("Island_CompactHeight", SliderFor(26, 60, 1, i.CompactHeight, v => UpdateIsland(s => s with { CompactHeight = v })));
        Card("Island_ExpandedWidth", SliderFor(240, 700, 2, i.ExpandedWidth, v => UpdateIsland(s => s with { ExpandedWidth = v })));
        Card("Island_ExpandedHeight", SliderFor(60, 220, 1, i.ExpandedHeight, v => UpdateIsland(s => s with { ExpandedHeight = v })));
        Card("Island_PanelWidth", SliderFor(400, 1000, 4, i.PanelWidth, v => UpdateIsland(s => s with { PanelWidth = v })));
        Card("Island_PanelHeight", SliderFor(200, 640, 4, i.PanelHeight, v => UpdateIsland(s => s with { PanelHeight = v })));
        Card("Island_CornerRadius", SliderFor(0, 48, 1, i.CornerRadius, v => UpdateIsland(s => s with { CornerRadius = v })));
        Card("Island_Margin", SliderFor(0, 64, 1, i.Margin, v => UpdateIsland(s => s with { Margin = v })));
        Card("Island_Scale", SliderFor(0.75, 1.5, 0.05, i.Scale, v => UpdateIsland(s => s with { Scale = v }), "0.00"));
        Card("Island_Opacity", SliderFor(0.4, 1, 0.01, i.Opacity, v => UpdateIsland(s => s with { Opacity = v }), "0.00"));

        var n = Current.Interaction;
        Header("Interaction_Header");
        Card("Interaction_Mode", Combo(Enum.GetValues<InteractionMode>().Select(m => (m, Loc.Get($"Mode_{m}"))), n.Mode,
            v => Update(s => s with { Interaction = s.Interaction with { Mode = v } })));
        Card("Interaction_HoverDelay", Number(0, 5000, 50, n.HoverDelayMs,
            v => Update(s => s with { Interaction = s.Interaction with { HoverDelayMs = (int)v } })));
        Card("Interaction_Dwell", Number(0, 10000, 100, n.DwellMs,
            v => Update(s => s with { Interaction = s.Interaction with { DwellMs = (int)v } })));
    }

    private void UpdateIsland(Func<IslandSettings, IslandSettings> change) =>
        Update(s => s with { Island = change(s.Island) });

    private static string DisplayName(DisplayInfo d) =>
        Loc.Format("Monitor_Item", d.Index, d.Bounds.Width, d.Bounds.Height, (int)Math.Round(d.Scale * 100))
        + (d.IsPrimary ? Loc.Get("Monitor_PrimarySuffix") : string.Empty);
}
