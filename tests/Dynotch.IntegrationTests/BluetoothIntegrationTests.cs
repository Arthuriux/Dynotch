using Dynotch.App.Platform.Bluetooth;
using Dynotch.Core.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.IntegrationTests;

/// <summary>
/// Spec §17 against the real Windows. Read-only: lists paired devices and reads battery properties; never connects to
/// a device, pairs, or touches the Bluetooth radio.
/// </summary>
public class BluetoothIntegrationTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public async Task Lists_paired_devices()
    {
        using var provider = new WindowsBluetoothProvider(NullLogger<WindowsBluetoothProvider>.Instance);
        var ready = new TaskCompletionSource();
        provider.Ready += (_, _) => ready.TrySetResult();
        provider.Start();

        var finished = await Task.WhenAny(ready.Task, Task.Delay(TimeSpan.FromSeconds(15)));
        Assert.Same(ready.Task, finished);

        foreach (var device in provider.Devices)
        {
            output.WriteLine($"{device.Name} · {device.Kind} · connected={device.IsConnected} · battery={device.BatteryPercent}");
            Assert.False(string.IsNullOrWhiteSpace(device.Name));
            Assert.True(device.BatteryPercent is null or >= 0 and <= 100);
            if (Guid.TryParse(device.Id, out var container))
            {
                var battery = await WindowsBluetoothProvider.ReadBatteryAsync(container);
                Assert.True(battery is null or >= 0 and <= 100);
            }
        }

        provider.Stop();
        Assert.Empty(provider.Devices);
    }

    [Theory]
    [InlineData("HONOR CHOICE Earbuds X7i", BluetoothDeviceKind.Headphones)]
    [InlineData("Joy-Con (L)", BluetoothDeviceKind.Gamepad)]
    [InlineData("Logitech MX Keys teclado", BluetoothDeviceKind.Keyboard)]
    [InlineData("Unknown thing", BluetoothDeviceKind.Other)]
    public void Kind_from_name(string name, BluetoothDeviceKind kind) =>
        Assert.Equal(kind, WindowsBluetoothProvider.KindFromName(name));

    [Fact]
    public void Kind_from_class_of_device_and_appearance()
    {
        Assert.Equal(BluetoothDeviceKind.Headphones, WindowsBluetoothProvider.KindOf(Props(("System.Devices.Aep.Bluetooth.Cod.Major", (byte)4), ("System.Devices.Aep.Bluetooth.Cod.Minor", (byte)6)), le: false));
        Assert.Equal(BluetoothDeviceKind.Mouse, WindowsBluetoothProvider.KindOf(Props(("System.Devices.Aep.Bluetooth.Cod.Major", (byte)5), ("System.Devices.Aep.Bluetooth.Cod.Minor", (byte)0x20)), le: false));
        Assert.Equal(BluetoothDeviceKind.Gamepad, WindowsBluetoothProvider.KindOf(Props(("System.Devices.Aep.Bluetooth.Cod.Major", (byte)5), ("System.Devices.Aep.Bluetooth.Cod.Minor", (byte)2)), le: false));
        Assert.Equal(BluetoothDeviceKind.Keyboard, WindowsBluetoothProvider.KindOf(Props(("System.Devices.Aep.Bluetooth.Le.Appearance.Category", (ushort)15), ("System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory", (ushort)1)), le: true));
        Assert.Equal(BluetoothDeviceKind.Other, WindowsBluetoothProvider.KindOf(Props(), le: true));
        Assert.Equal(85, WindowsBluetoothProvider.ToPercent((byte)85));
        Assert.Null(WindowsBluetoothProvider.ToPercent((byte)200));
    }

    private static IReadOnlyDictionary<string, object> Props(params (string Key, object Value)[] values) =>
        values.ToDictionary(v => v.Key, v => v.Value);
}
