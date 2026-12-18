using Dynotch.Core.Abstractions;
using Dynotch.Core.ControlCenter;
using Dynotch.Core.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Dynotch.App.Island;

/// <summary>
/// Control center page of the panel (spec §18, §19, §30): volume and output device, brightness, quick toggles
/// (dark mode, Wi‑Fi, Bluetooth, microphone, camera, screenshot) and system actions / shortcuts.
/// </summary>
public sealed partial class IslandWindow
{
    private ControlCenterModule? _control;
    private Slider _volumeSlider = null!;
    private TextBlock _volumeText = null!;
    private Button _muteButton = null!;
    private Button _outputButton = null!;
    private TextBlock _outputName = null!;
    private Grid _brightnessRow = null!;
    private Slider _brightnessSlider = null!;
    private TextBlock _brightnessText = null!;
    private readonly Dictionary<string, (Button Button, TextBlock Glyph)> _controlTiles = [];
    private bool _settingControlValues;
    private int _controlRefresh;
    private readonly List<TextBlock> _controlTileLabels = [];
    private readonly List<Grid> _controlSliderRows = [];
    private bool? _controlCompact;

    private void InitializeControlCenter(ControlCenterModule control)
    {
        _control = control;
        SetButtonLabel(ControlButton, "Control_Title");
        BuildControlPage();
        control.AudioChanged += (_, _) => _dispatcher.TryEnqueue(() =>
        {
            if (_panelView == PanelPage.Control)
            {
                RefreshAudioRow();
            }
        });
    }

    private void OnControlViewClick(object sender, RoutedEventArgs e) =>
        ShowPanelView(_panelView == PanelPage.Control ? PanelPage.Home : PanelPage.Control);

    internal static string VolumeGlyph(AudioLevel level) => level.Muted || level.Volume <= 0.001f
        ? ""
        : level.Volume < 0.34f ? "" : level.Volume < 0.67f ? "" : "";

    // ------------------------------------------------------------ building

    private void BuildControlPage()
    {
        PanelControl.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        PanelControl.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        PanelControl.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        PanelControl.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        PanelControl.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Row 0: mute · volume · % · output device.
        var audio = SliderRow(out _muteButton, out _volumeSlider, out _volumeText, "", "Control_Mute");
        _muteButton.Click += (_, _) => _control?.ToggleMute(AudioFlow.Output);
        _volumeSlider.ValueChanged += (_, e) =>
        {
            if (!_settingControlValues)
            {
                _control?.SetVolume((float)(e.NewValue / 100));
                _volumeText.Text = $"{e.NewValue:0}%";
            }
        };
        AutomationProperties.SetName(_volumeSlider, Loc.Get("Control_Volume"));

        _outputName = new TextBlock
        {
            FontSize = 12,
            MaxWidth = 150,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        };
        var outputContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        outputContent.Children.Add(_outputName);
        outputContent.Children.Add(new TextBlock
        {
            Text = "",
            FontFamily = (FontFamily)Root.Resources["IconFont"],
            FontSize = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Root.Resources["IslandSecondaryText"],
        });
        _outputButton = new Button
        {
            Content = outputContent,
            Height = 30,
            Padding = new Thickness(10, 0, 10, 0),
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = (Brush)Root.Resources["IslandCardBrush"],
        };
        AutomationProperties.SetName(_outputButton, Loc.Get("Control_Output"));
        ToolTipService.SetToolTip(_outputButton, Loc.Get("Control_Output"));
        _outputButton.Click += (_, _) => ShowOutputMenu();
        audio.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_outputButton, 3);
        audio.Children.Add(_outputButton);
        PanelControl.Children.Add(audio);

        // Row 1: brightness (hidden when no display lets Windows change it).
        _brightnessRow = SliderRow(out var sun, out _brightnessSlider, out _brightnessText, "", "Control_DisplaySettings");
        sun.Click += (_, _) => RunAction(SystemAction.OpenDisplaySettings);
        _brightnessSlider.ValueChanged += (_, e) =>
        {
            if (!_settingControlValues && _control is not null)
            {
                _brightnessText.Text = $"{e.NewValue:0}%";
                _ = _control.System.SetBrightnessAsync((int)e.NewValue);
            }
        };
        AutomationProperties.SetName(_brightnessSlider, Loc.Get("Control_Brightness"));
        _brightnessRow.Visibility = Visibility.Collapsed;
        Grid.SetRow(_brightnessRow, 1);
        PanelControl.Children.Add(_brightnessRow);

        // Row 2: toggles.
        var tiles = new Grid { ColumnSpacing = 6 };
        Grid.SetRow(tiles, 2);
        var toggles = new (string Id, string Glyph, string Key, Action Click)[]
        {
            ("dark", "", "Control_DarkMode", ToggleDarkMode),
            ("wifi", "", "Control_WiFi", () => ToggleRadio(RadioKind.WiFi, "wifi", SystemAction.OpenNetworkSettings)),
            ("bluetooth", "", "Control_Bluetooth", () => ToggleRadio(RadioKind.Bluetooth, "bluetooth", SystemAction.OpenBluetoothSettings)),
            ("mic", "", "Control_Microphone", () => { _control?.ToggleMute(AudioFlow.Input); RefreshAudioRow(); }),
            ("camera", "", "Control_Camera", () => RunAction(SystemAction.OpenCameraSettings)),
            ("screenshot", "", "Control_Screenshot", () => RunAction(SystemAction.Screenshot)),
        };
        for (var i = 0; i < toggles.Length; i++)
        {
            tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var (id, glyph, key, click) = toggles[i];
            var tile = ControlTile(id, glyph, key);
            tile.Click += (_, _) => click();
            Grid.SetColumn(tile, i);
            tiles.Children.Add(tile);
        }

        PanelControl.Children.Add(tiles);

        // Row 3: connected Bluetooth devices and their battery (spec §17), hidden when none.
        _bluetoothRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Visibility = Visibility.Collapsed };
        Grid.SetRow(_bluetoothRow, 3);
        PanelControl.Children.Add(_bluetoothRow);

        // Row 4: system actions (left) and shortcuts (right).
        var actions = new Grid();
        Grid.SetRow(actions, 4);
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var power = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var (action, glyph, key) in new[]
        {
            (SystemAction.Lock, "", "Control_Lock"),
            (SystemAction.Sleep, "", "Control_Sleep"),
            (SystemAction.SignOut, "", "Control_SignOut"),
            (SystemAction.Restart, "", "Control_Restart"),
            (SystemAction.Shutdown, "", "Control_Shutdown"),
        })
        {
            power.Children.Add(ActionIcon(action, glyph, key));
        }

        actions.Children.Add(power);
        var shortcuts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var (action, glyph, key) in new[]
        {
            (SystemAction.OpenSettings, "", "Control_Settings"),
            (SystemAction.OpenTaskManager, "", "Control_TaskManager"),
            (SystemAction.OpenExplorer, "", "Control_Explorer"),
            (SystemAction.OpenSoundSettings, "", "Control_SoundSettings"),
        })
        {
            shortcuts.Children.Add(ActionIcon(action, glyph, key));
        }

        Grid.SetColumn(shortcuts, 2);
        actions.Children.Add(shortcuts);
        PanelControl.Children.Add(actions);
    }

    /// <summary>Below this height (DIP) the page switches to its compact form.</summary>
    private const double ControlCompactBelow = 200;

    /// <summary>
    /// A low panel cut the toggles and hid the power/shortcut row. The page sits in a vertical scroller, and when
    /// short it goes compact: icon-only toggles (their name stays in the tooltip), thinner slider rows, tighter rows.
    /// </summary>
    private void OnPanelControlSizeChanged(object sender, SizeChangedEventArgs e) =>
        SetControlCompact(e.NewSize.Height < ControlCompactBelow);

    private void SetControlCompact(bool compact)
    {
        if (_controlCompact == compact)
        {
            return;
        }

        _controlCompact = compact;
        _log.LogDebug("Control center {Layout} layout.", compact ? "compact" : "full");
        PanelControl.RowSpacing = compact ? 4 : 8;
        foreach (var label in _controlTileLabels)
        {
            label.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        }

        foreach (var (tile, _) in _controlTiles.Values)
        {
            tile.Height = compact ? 38 : 58;
        }

        foreach (var row in _controlSliderRows)
        {
            row.Height = compact ? 30 : 34;
        }
    }

    private Grid SliderRow(out Button icon, out Slider slider, out TextBlock value, string glyph, string iconKey)
    {
        var row = new Grid { ColumnSpacing = 10, Height = 34 };
        _controlSliderRows.Add(row);
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        icon = new Button { Style = (Style)Root.Resources["IslandMediaButton"], Content = glyph, VerticalAlignment = VerticalAlignment.Center };
        SetButton(icon, iconKey);
        row.Children.Add(icon);
        slider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            StepFrequency = 1,
            SmallChange = 2,
            LargeChange = 10,
            VerticalAlignment = VerticalAlignment.Center,
            IsThumbToolTipEnabled = false,
        };
        Grid.SetColumn(slider, 1);
        row.Children.Add(slider);
        value = new TextBlock
        {
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = (Brush)Root.Resources["IslandSecondaryText"],
        };
        Grid.SetColumn(value, 2);
        row.Children.Add(value);
        return row;
    }

    private Button ControlTile(string id, string glyph, string key)
    {
        var icon = new TextBlock
        {
            Text = glyph,
            FontFamily = (FontFamily)Root.Resources["IconFont"],
            FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        };
        var content = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(icon);
        var label = new TextBlock
        {
            Text = Loc.Get(key),
            FontSize = 10.5,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        };
        content.Children.Add(label);
        _controlTileLabels.Add(label);
        var tile = new Button
        {
            Content = content,
            Height = 58,
            Padding = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(0),
            Background = (Brush)Root.Resources["IslandCardBrush"],
        };
        AutomationProperties.SetName(tile, Loc.Get(key));
        ToolTipService.SetToolTip(tile, Loc.Get(key));
        _controlTiles[id] = (tile, icon);
        return tile;
    }

    private Button ActionIcon(SystemAction action, string glyph, string key)
    {
        var button = new Button { Style = (Style)Root.Resources["IslandMediaButton"], Content = glyph };
        SetButton(button, key);
        button.Click += (_, _) => RunAction(action, button);
        return button;
    }

    // ------------------------------------------------------------ state

    private void RefreshControlPage()
    {
        if (_control is null)
        {
            return;
        }

        RefreshAudioRow();
        SetTile("dark", _control.System.IsDarkMode());
        SetTile("camera", null);
        SetTile("screenshot", null);

        // Slow reads (DDC/CI ~50 ms per monitor, radios) run in the background; a newer refresh wins.
        var token = Interlocked.Increment(ref _controlRefresh);
        var system = _control.System;
        _ = Task.Run(async () =>
        {
            var brightness = await system.GetBrightnessAsync().ConfigureAwait(false);
            var wifi = await system.GetRadioAsync(RadioKind.WiFi).ConfigureAwait(false);
            var bluetooth = await system.GetRadioAsync(RadioKind.Bluetooth).ConfigureAwait(false);
            _dispatcher.TryEnqueue(() =>
            {
                if (token != _controlRefresh)
                {
                    return;
                }

                _brightnessRow.Visibility = brightness is null ? Visibility.Collapsed : Visibility.Visible;
                if (brightness is { } b)
                {
                    _settingControlValues = true;
                    _brightnessSlider.Value = b;
                    _settingControlValues = false;
                    _brightnessText.Text = $"{b}%";
                }

                SetTile("wifi", wifi);
                SetTile("bluetooth", bluetooth);
            });
        });
    }

    private void RefreshAudioRow()
    {
        if (_control is null)
        {
            return;
        }

        var output = _control.Audio.GetLevel(AudioFlow.Output);
        _settingControlValues = true;
        _volumeSlider.IsEnabled = output is not null;
        _volumeSlider.Value = Math.Round((output?.Volume ?? 0) * 100);
        _settingControlValues = false;
        _volumeText.Text = output is null ? "—" : output.Muted ? Loc.Get("Control_Muted") : $"{_volumeSlider.Value:0}%";
        _muteButton.Content = output is null ? "" : VolumeGlyph(output);
        SetButton(_muteButton, output?.Muted == true ? "Control_Unmute" : "Control_Mute");
        _outputName.Text = output?.DeviceName ?? Loc.Get("Control_NoOutput");

        var input = _control.Audio.GetLevel(AudioFlow.Input);
        SetTile("mic", input is null ? null : !input.Muted);
        if (_controlTiles.TryGetValue("mic", out var mic))
        {
            mic.Glyph.Text = input?.Muted == true ? "" : "";
            mic.Button.IsEnabled = input is not null;
        }
    }

    /// <summary>On = accent background; null = an action tile (no state).</summary>
    private void SetTile(string id, bool? on)
    {
        if (_controlTiles.TryGetValue(id, out var tile))
        {
            tile.Button.Background = (Brush)Root.Resources[on == true ? "IslandAccentSoftBrush" : "IslandCardBrush"];
        }
    }

    // ------------------------------------------------------------ commands

    private void ShowOutputMenu()
    {
        if (_control is null)
        {
            return;
        }

        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.Bottom };
        var devices = _control.Audio.GetDevices(AudioFlow.Output);
        foreach (var device in devices)
        {
            var item = new RadioMenuFlyoutItem { Text = device.Name, IsChecked = device.IsDefault, GroupName = "output" };
            var id = device.Id;
            item.Click += (_, _) =>
            {
                _control.SelectOutput(id);
                RefreshAudioRow();
            };
            menu.Items.Add(item);
        }

        if (devices.Count > 0)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
        }

        var settings = new MenuFlyoutItem { Text = Loc.Get("Control_SoundSettings") };
        settings.Click += (_, _) => RunAction(SystemAction.OpenSoundSettings);
        menu.Items.Add(settings);
        menu.ShowAt(_outputButton);
    }

    private void ToggleDarkMode()
    {
        if (_control?.System.IsDarkMode() is { } dark && _control.System.SetDarkMode(!dark))
        {
            SetTile("dark", !dark);
        }
    }

    /// <summary>Toggles a radio; when Windows does not let apps change it, its settings page opens instead.</summary>
    private void ToggleRadio(RadioKind kind, string tileId, SystemAction fallback)
    {
        if (_control is null)
        {
            return;
        }

        var system = _control.System;
        _ = Task.Run(async () =>
        {
            var current = await system.GetRadioAsync(kind).ConfigureAwait(false);
            var ok = current is { } on && await system.SetRadioAsync(kind, !on).ConfigureAwait(false);
            _dispatcher.TryEnqueue(() =>
            {
                if (ok)
                {
                    SetTile(tileId, !current);
                }
                else
                {
                    RunAction(fallback);
                }
            });
        });
    }

    /// <summary>Runs an action; a dangerous one asks first in a small flyout when the user wants confirmation.</summary>
    private void RunAction(SystemAction action, FrameworkElement? anchor = null)
    {
        if (_control is null)
        {
            return;
        }

        if (_control.NeedsConfirmation(action) && anchor is not null)
        {
            var text = new TextBlock
            {
                Text = Loc.Get($"Control_Confirm_{action}"),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 220,
            };
            var confirm = new Button { Content = Loc.Get($"Control_{action}"), Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(text);
            panel.Children.Add(confirm);
            var flyout = new Flyout { Content = panel, Placement = FlyoutPlacementMode.Top };
            confirm.Click += (_, _) =>
            {
                flyout.Hide();
                _interaction.Collapse();
                _control.Execute(action, confirmed: true);
            };
            flyout.ShowAt(anchor);
            return;
        }

        // Anything that opens a window or covers the screen: the panel steps aside first.
        _interaction.Collapse();
        _control.Execute(action, confirmed: true);
    }
}
