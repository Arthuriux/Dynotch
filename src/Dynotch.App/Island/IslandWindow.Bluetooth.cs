using Dynotch.Core.Abstractions;
using Dynotch.Core.Bluetooth;
using Dynotch.Core.ControlCenter;
using Dynotch.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Dynotch.App.Island;

/// <summary>
/// Bluetooth devices in the control center (spec §17): one chip per connected device with its icon, name and
/// battery ("Auriculares 85%"). Clicking a chip opens Windows' Bluetooth settings. Connection notices are island
/// activities posted by <see cref="BluetoothModule"/>.
/// </summary>
public sealed partial class IslandWindow
{
    private BluetoothModule? _bluetooth;
    private StackPanel _bluetoothRow = null!;

    private void InitializeBluetooth(BluetoothModule bluetooth)
    {
        _bluetooth = bluetooth;
        bluetooth.Changed += (_, _) => _dispatcher.TryEnqueue(RefreshBluetoothRow);
        RefreshBluetoothRow();
    }

    private void RefreshBluetoothRow()
    {
        if (_bluetooth is null || _bluetoothRow is null)
        {
            return;
        }

        var devices = _bluetooth.Connected;
        _bluetoothRow.Children.Clear();
        foreach (var device in devices.Take(4))
        {
            _bluetoothRow.Children.Add(DeviceChip(device, narrow: devices.Count > 2));
        }

        _bluetoothRow.Visibility = devices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Two devices share the row comfortably; with more, names get shorter.</summary>
    private Button DeviceChip(BluetoothDeviceState device, bool narrow)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(Icon(BluetoothGlyphs.For(device.Kind), 13, "IslandPrimaryText"));
        content.Children.Add(new TextBlock
        {
            Text = device.Name,
            FontSize = 12,
            MaxWidth = narrow ? 70 : 130,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Root.Resources["IslandPrimaryText"],
        });
        if (device.BatteryPercent is { } battery)
        {
            content.Children.Add(Icon(BluetoothGlyphs.Battery(battery), 12, "IslandSecondaryText"));
            content.Children.Add(new TextBlock
            {
                Text = $"{battery}%",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)Root.Resources[battery <= 20 ? "IslandPrimaryText" : "IslandSecondaryText"],
            });
        }

        var chip = new Button
        {
            Content = content,
            Height = 28,
            Padding = new Thickness(10, 0, 10, 0),
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(0),
            Background = (Brush)Root.Resources["IslandCardBrush"],
        };
        var label = device.BatteryPercent is { } b ? $"{device.Name}, {Loc.Format("Bt_Battery", b)}" : device.Name;
        AutomationProperties.SetName(chip, label);
        ToolTipService.SetToolTip(chip, label);
        chip.Click += (_, _) => RunAction(SystemAction.OpenBluetoothSettings);
        return chip;
    }

    private TextBlock Icon(string glyph, double size, string brush) => new()
    {
        Text = glyph,
        FontFamily = (FontFamily)Root.Resources["IconFont"],
        FontSize = size,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = (Brush)Root.Resources[brush],
    };
}
