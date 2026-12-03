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

        BuildPanelButtons();
    }

    // ------------------------------------------------------------ panel header buttons

    private readonly System.Collections.ObjectModel.ObservableCollection<Microsoft.UI.Xaml.FrameworkElement> _buttonRows = [];

    /// <summary>Which panel header buttons show, and in what order (drag). Hidden ones go to the "More" menu.</summary>
    private void BuildPanelButtons()
    {
        Header("Island_PanelButtons");
        Paragraph(Loc.Get("Island_PanelButtons_Desc"));
        var list = new ListView
        {
            ItemsSource = _buttonRows,
            SelectionMode = ListViewSelectionMode.None,
            CanDragItems = true,
            CanReorderItems = true,
            AllowDrop = true,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(list, Loc.Get("Island_PanelButtons"));
        list.DragItemsCompleted += (_, _) => SaveButtons();
        Add(list);

        var reset = ActionButton("Island_PanelButtons_Reset", () =>
        {
            UpdateIsland(s => s with { PanelButtons = PanelButtons.Default });
            FillButtonRows();
        });
        Add(reset);
        FillButtonRows();
    }

    private void FillButtonRows()
    {
        _buttonRows.Clear();
        foreach (var button in PanelButtons.Parse(Current.Island.PanelButtons))
        {
            var (labelKey, glyph) = Dynotch.App.Island.IslandWindow.HeaderButtonInfo[button.Id];
            var grid = new Grid { ColumnSpacing = 12, Padding = new Microsoft.UI.Xaml.Thickness(4, 2, 4, 2), Tag = button.Id };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = Microsoft.UI.Xaml.GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = Microsoft.UI.Xaml.GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new Microsoft.UI.Xaml.GridLength(1, Microsoft.UI.Xaml.GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = Microsoft.UI.Xaml.GridLength.Auto });
            grid.Children.Add(new FontIcon
            {
                Glyph = "",
                FontSize = 14,
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources["TextFillColorSecondaryBrush"],
            });
            var icon = new FontIcon { Glyph = glyph, FontSize = 16 };
            Grid.SetColumn(icon, 1);
            grid.Children.Add(icon);
            var name = new TextBlock { Text = Loc.Get(labelKey), VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center };
            Grid.SetColumn(name, 2);
            grid.Children.Add(name);
            var toggle = Toggle(button.Visible, _ => SaveButtons());
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, Loc.Format("Island_PanelButtons_Show", Loc.Get(labelKey)));
            Grid.SetColumn(toggle, 3);
            grid.Children.Add(toggle);
            _buttonRows.Add(grid);
        }
    }

    private void SaveButtons()
    {
        var buttons = _buttonRows.OfType<Grid>().Select(g => new PanelButton(
            (string)g.Tag,
            g.Children.OfType<ToggleSwitch>().FirstOrDefault()?.IsOn ?? true));
        UpdateIsland(s => s with { PanelButtons = PanelButtons.Format(buttons) });
    }

    private void UpdateIsland(Func<IslandSettings, IslandSettings> change) =>
        Update(s => s with { Island = change(s.Island) });

    private static string DisplayName(DisplayInfo d) =>
        Loc.Format("Monitor_Item", d.Index, d.Bounds.Width, d.Bounds.Height, (int)Math.Round(d.Scale * 100))
        + (d.IsPrimary ? Loc.Get("Monitor_PrimarySuffix") : string.Empty);
}
