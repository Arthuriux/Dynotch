namespace Dynotch.Core.Abstractions;

/// <summary>What a Bluetooth device is, for its icon and its default name in lists.</summary>
public enum BluetoothDeviceKind
{
    Other,
    Headphones,
    Speaker,
    Mouse,
    Keyboard,
    Gamepad,
    Phone,
    Computer,
    Watch,
}

/// <summary>A paired Bluetooth device. <paramref name="BatteryPercent"/> is null when Windows does not report it.</summary>
public sealed record BluetoothDeviceState(string Id, string Name, BluetoothDeviceKind Kind, bool IsConnected, int? BatteryPercent);

/// <summary>Paired Bluetooth (classic and LE) devices, their connection and battery (Windows.Devices.Enumeration).</summary>
public interface IBluetoothProvider
{
    /// <summary>
    /// A device was found, changed (connection, battery, name) or removed (then <c>IsConnected</c> is false).
    /// Raised on a background thread.
    /// </summary>
    event EventHandler<BluetoothDeviceState>? DeviceChanged;

    /// <summary>The first list of paired devices is complete: changes after this are real connections.</summary>
    event EventHandler? Ready;

    void Start();

    void Stop();

    /// <summary>Paired devices known right now.</summary>
    IReadOnlyList<BluetoothDeviceState> Devices { get; }
}
