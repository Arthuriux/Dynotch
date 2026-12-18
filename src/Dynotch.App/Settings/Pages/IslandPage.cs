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
        // The margin only separates a floating island from the edge; a notch is fused to it.
        var margin = SliderFor(0, 64, 1, i.Margin, v => UpdateIsland(s => s with { Margin = v }, null));
        margin.IsEnabled = i.Style == IslandStyle.Floating;
        Card("Island_Style", Combo(Enum.GetValues<IslandStyle>().Select(a => (a, Loc.Get($"Style_{a}"))), i.Style, v =>
        {
            margin.IsEnabled = v == IslandStyle.Floating;
            UpdateIsland(s => s with { Style = v }, null);
        }));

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
        Card("Island_Preview", PreviewButtons(), "Island_Preview_Desc");
        Card("Island_CompactWidth", SliderFor(120, 400, 2, i.CompactWidth, v => UpdateIsland(s => s with { CompactWidth = v }, IslandPresentation.Compact)));
        Card("Island_CompactHeight", SliderFor(26, 60, 1, i.CompactHeight, v => UpdateIsland(s => s with { CompactHeight = v }, IslandPresentation.Compact)));
        Card("Island_ExpandedWidth", SliderFor(240, 700, 2, i.ExpandedWidth, v => UpdateIsland(s => s with { ExpandedWidth = v }, IslandPresentation.Expanded)));
        Card("Island_ExpandedHeight", SliderFor(60, 220, 1, i.ExpandedHeight, v => UpdateIsland(s => s with { ExpandedHeight = v }, IslandPresentation.Expanded)));
        Card("Island_PanelWidth", SliderFor(400, 1000, 4, i.PanelWidth, v => UpdateIsland(s => s with { PanelWidth = v }, IslandPresentation.Panel)));
        Card("Island_PanelHeight", SliderFor(200, 640, 4, i.PanelHeight, v => UpdateIsland(s => s with { PanelHeight = v }, IslandPresentation.Panel)));
        Card("Island_CornerRadius", SliderFor(0, 48, 1, i.CornerRadius, v => UpdateIsland(s => s with { CornerRadius = v }, null)), "Island_CornerRadius_Desc");
        Card("Island_Margin", margin, "Island_Margin_Desc");
        Card("Island_Scale", SliderFor(0.75, 1.5, 0.05, i.Scale, v => UpdateIsland(s => s with { Scale = v }, null), "0.00"));
        Card("Island_Opacity", SliderFor(0.4, 1, 0.01, i.Opacity, v => UpdateIsland(s => s with { Opacity = v }, null), "0.00"), "Island_Opacity_Desc");
        Card("Island_ResetSizes", ActionButton("Island_ResetSizes_Button", () =>
        {
            // Sizes and shape only: position, style, monitor and behaviour stay as they are.
            var d = new IslandSettings();
            UpdateIsland(s => s with
            {
                CompactWidth = d.CompactWidth, CompactHeight = d.CompactHeight,
                ExpandedWidth = d.ExpandedWidth, ExpandedHeight = d.ExpandedHeight,
                PanelWidth = d.PanelWidth, PanelHeight = d.PanelHeight,
                CornerRadius = d.CornerRadius, Margin = d.Margin, Scale = d.Scale, Opacity = d.Opacity,
            }, IslandPresentation.Panel);
            RequestReload(); // the sliders show the restored values
        }), "Island_ResetSizes_Desc");

        var n = Current.Interaction;
        Header("Interaction_Header");
        Card("Interaction_Mode", Combo(Enum.GetValues<InteractionMode>().Select(m => (m, Loc.Get($"Mode_{m}"))), n.Mode,
            v => Update(s => s with { Interaction = s.Interaction with { Mode = v } })));
        Card("Interaction_HoverDelay", Number(0, 5000, 50, n.HoverDelayMs,
            v => Update(s => s with { Interaction = s.Interaction with { HoverDelayMs = (int)v } })));
        Card("Interaction_Dwell", Number(0, 10000, 100, n.DwellMs,
            v => Update(s => s with { Interaction = s.Interaction with { DwellMs = (int)v } })));

        Card("Island_YieldToMaximized", Toggle(i.YieldToMaximized, v => UpdateIsland(s => s with { YieldToMaximized = v })), "Island_YieldToMaximized_Desc");
        BuildLineColor(i);
        BuildYieldApps(i);
        Card("Island_AltClickThrough", Toggle(i.AltClickThrough, v => UpdateIsland(s => s with { AltClickThrough = v })), "Island_AltClickThrough_Desc");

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
                Foreground = SettingsWindow.ThemeBrush("TextFillColorSecondaryBrush"),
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

    // ------------------------------------------------------------ apps the island steps aside for

    private readonly StackPanel _yieldList = new() { Spacing = 4 };

    /// <summary>Only these apps / all / all except these, and the list itself (add an open app, remove one).</summary>
    private void BuildYieldApps(IslandSettings i)
    {
        Card("Island_YieldApps", Combo(Enum.GetValues<YieldApps>().Select(m => (m, Loc.Get($"YieldApps_{m}"))), i.YieldApps,
            v =>
            {
                UpdateIsland(s => s with { YieldApps = v });
                FillYieldList(); // the empty-list warning depends on the mode
            }), "Island_YieldApps_Desc");

        var picker = new ComboBox { Width = 280, PlaceholderText = Loc.Get("Island_YieldApps_Pick") };
        picker.DropDownOpened += (_, _) =>
        {
            picker.Items.Clear();
            foreach (var app in OpenApps(YieldRules.Parse(Current.Island.YieldAppList)))
            {
                picker.Items.Add(new ComboBoxItem { Content = AppRow(app), Tag = app });
            }
        };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is ComboBoxItem { Tag: YieldApp app })
            {
                UpdateIsland(s => s with { YieldAppList = YieldRules.Format(YieldRules.Entries(s.YieldAppList).Append(app)) });
                picker.SelectedItem = null;
                FillYieldList();
            }
        };
        Card("Island_YieldApps_Add", picker);
        Add(_yieldList);
        FillYieldList();
    }

    /// <summary>Windows' own helper processes that own a window but are not apps the user would pick.</summary>
    private static readonly HashSet<string> SystemProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "applicationframehost", "textinputhost", "opacitywnd", "shellexperiencehost", "startmenuexperiencehost",
        "searchhost", "searchapp", "lockapp", "systemsettingsbroker", "widgets", "widgetservice", "gamebar",
        "gamebarftserver", "crossdeviceresume", "shellhost",
    };

    /// <summary>The apps with a window open right now (what the user can see), with their exe when it can be read.</summary>
    private static List<YieldApp> OpenApps(IReadOnlyList<string> listed)
    {
        var apps = new Dictionary<string, YieldApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in System.Diagnostics.Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    var name = YieldRules.Normalize(p.ProcessName);
                    if (p.MainWindowHandle == 0 || name.Length == 0 || name == "dynotch" || SystemProcesses.Contains(name) || listed.Contains(name, StringComparer.OrdinalIgnoreCase) || apps.ContainsKey(name))
                    {
                        continue;
                    }

                    var path = ShellIcons.ExePath(p.Id); // null only for protected system processes
                    apps[name] = new YieldApp(name, path);
                }
                catch (InvalidOperationException)
                {
                    // exited meanwhile
                }
            }
        }

        return apps.Values.OrderBy(DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The app's own name ("Google Chrome") from its exe, or the process name with a capital ("Chrome").</summary>
    private static string DisplayName(YieldApp app)
    {
        try
        {
            if (app.Path is { } path && File.Exists(path)
                && System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileDescription is { Length: > 0 } description)
            {
                return description.Trim();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }

        return YieldRules.DisplayName(app.Name);
    }

    /// <summary>Icon + name, for the picker and the list.</summary>
    private static StackPanel AppRow(YieldApp app)
    {
        if (app.Path is null && ShellIcons.FindExe(app.Name) is { } found)
        {
            app = app with { Path = found }; // saved without its exe (the default browsers): look it up for the icon
        }

        var icon = new Image { Width = 20, Height = 20 };
        var fallback = new FontIcon { Glyph = "\uECAA", FontSize = 16 };
        var iconHost = new Grid { Width = 20, Height = 20, Children = { fallback, icon } };
        LoadIcon(app.Path, icon, fallback);
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Children = { iconHost, new TextBlock { Text = DisplayName(app), VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center } },
        };
    }

    private static void LoadIcon(string? path, Image target, FontIcon fallback)
    {
        if (path is null || !File.Exists(path) || ShellIcons.FromFile(path) is not { } icon)
        {
            return; // keeps the generic app glyph (e.g. apps whose exe cannot be read)
        }

        target.Source = icon;
        fallback.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
    }

    private void FillYieldList()
    {
        _yieldList.Children.Clear();
        var island = Current.Island;
        if (island.YieldApps != YieldApps.All && YieldRules.Entries(island.YieldAppList).Count == 0)
        {
            _yieldList.Children.Add(new TextBlock
            {
                Text = Loc.Get(island.YieldApps == YieldApps.Listed ? "Island_YieldApps_EmptyListed" : "Island_YieldApps_EmptyExcept"),
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                Foreground = SettingsWindow.ThemeBrush(island.YieldApps == YieldApps.Listed ? "SystemFillColorCautionBrush" : "TextFillColorSecondaryBrush"),
                Margin = new Microsoft.UI.Xaml.Thickness(24, 2, 0, 4),
            });
        }

        foreach (var app in YieldRules.Entries(Current.Island.YieldAppList))
        {
            var remove = new Button { Content = new FontIcon { Glyph = "\uE711", FontSize = 12 }, Padding = new Microsoft.UI.Xaml.Thickness(8, 4, 8, 4) };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, Loc.Format("Island_YieldApps_Remove", DisplayName(app)));
            remove.Click += (_, _) =>
            {
                UpdateIsland(s => s with { YieldAppList = YieldRules.Format(YieldRules.Entries(s.YieldAppList).Where(a => !a.Name.Equals(app.Name, StringComparison.OrdinalIgnoreCase))) });
                FillYieldList();
            };
            var row = new Grid { ColumnSpacing = 12, Padding = new Microsoft.UI.Xaml.Thickness(16, 4, 12, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new Microsoft.UI.Xaml.GridLength(1, Microsoft.UI.Xaml.GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = Microsoft.UI.Xaml.GridLength.Auto });
            var label = AppRow(app);
            label.VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center;
            row.Children.Add(label);
            Grid.SetColumn(remove, 1);
            row.Children.Add(remove);
            _yieldList.Children.Add(new Border
            {
                Child = row,
                CornerRadius = new Microsoft.UI.Xaml.CornerRadius(6),
                BorderThickness = new Microsoft.UI.Xaml.Thickness(1),
                Background = SettingsWindow.ThemeBrush("CardBackgroundFillColorDefaultBrush"),
                BorderBrush = SettingsWindow.ThemeBrush("CardStrokeColorDefaultBrush"),
                Margin = new Microsoft.UI.Xaml.Thickness(24, 0, 0, 0),
            });
        }
    }

    /// <summary>The thin line's color: the theme accent, or one the user picks.</summary>
    private void BuildLineColor(IslandSettings i)
    {
        var accent = App.Services.GetRequiredService<Dynotch.Core.Themes.ThemeService>().Effective.AccentColor.ToString();
        var host = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var useAccent = new Button { Content = Loc.Get("Island_LineColor_Accent"), IsEnabled = !string.IsNullOrWhiteSpace(i.LineColor) };
        void Fill(string value)
        {
            host.Children.Clear();
            host.Children.Add(AppearancePage.ColorButton(value, alpha: false, c =>
            {
                UpdateIsland(s => s with { LineColor = c });
                useAccent.IsEnabled = true;
            }));
            host.Children.Add(useAccent);
        }

        useAccent.Click += (_, _) =>
        {
            UpdateIsland(s => s with { LineColor = string.Empty });
            useAccent.IsEnabled = false;
            Fill(accent);
        };
        Fill(string.IsNullOrWhiteSpace(i.LineColor) ? accent : i.LineColor);
        Card("Island_LineColor", host, "Island_LineColor_Desc");
        Card("Island_LineDelay", Number(0, 3000, 50, i.LineDelayMs, v => UpdateIsland(s => s with { LineDelayMs = (int)v })), "Island_LineDelay_Desc");
    }

    /// <summary>
    /// A size or shape change, shown live in <paramref name="show"/> while the slider moves. Null (shape options that
    /// apply to every size) keeps whatever is being previewed, e.g. the panel, and otherwise shows the expanded island.
    /// </summary>
    private void UpdateIsland(Func<IslandSettings, IslandSettings> change, IslandPresentation? show)
    {
        UpdateIsland(change);
        PreviewIsland(show ?? CurrentPreview);
    }

    private void UpdateIsland(Func<IslandSettings, IslandSettings> change) =>
        Update(s => s with { Island = change(s.Island) });

    private static string DisplayName(DisplayInfo d) =>
        Loc.Format("Monitor_Item", d.Index, d.Bounds.Width, d.Bounds.Height, (int)Math.Round(d.Scale * 100))
        + (d.IsPrimary ? Loc.Get("Monitor_PrimarySuffix") : string.Empty);
}
