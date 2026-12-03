using Dynotch.Core.Abstractions;
using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Modules;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Bluetooth;

/// <summary>Island payload of a Bluetooth event: the device as it is now.</summary>
public sealed record BluetoothPayload(BluetoothDeviceState Device);

/// <summary>Segoe Fluent Icons glyphs for Bluetooth devices and battery levels.</summary>
public static class BluetoothGlyphs
{
    public const string Bluetooth = "";

    public static string For(BluetoothDeviceKind kind) => kind switch
    {
        BluetoothDeviceKind.Headphones => "",
        BluetoothDeviceKind.Speaker => "",
        BluetoothDeviceKind.Mouse => "",
        BluetoothDeviceKind.Keyboard => "",
        BluetoothDeviceKind.Gamepad => "",
        BluetoothDeviceKind.Phone => "",
        BluetoothDeviceKind.Computer => "",
        _ => Bluetooth,
    };

    /// <summary>Battery0 (U+E850) … Battery9 (U+E859), Battery10 (U+E83F).</summary>
    public static string Battery(int percent) => percent >= 95 ? "" : ((char)(0xE850 + Math.Clamp(percent / 10, 0, 9))).ToString();
}

/// <summary>
/// Bluetooth (spec §17): "ROG Cetra connected" / "… disconnected" in the island, a one-time warning when a device's
/// battery runs low, and the list of connected devices with their battery for the control center.
/// </summary>
public sealed class BluetoothModule : IIslandModule
{
    public const string ActivityId = "bluetooth";
    public const string BatteryActivityId = "bluetooth.battery";

    public static readonly TimeSpan ConnectedFor = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan DisconnectedFor = TimeSpan.FromSeconds(2.5);
    public static readonly TimeSpan LowBatteryFor = TimeSpan.FromSeconds(5);

    /// <summary>The battery level often arrives a moment after the connection: still worth adding to the notice.</summary>
    private static readonly TimeSpan BatteryLateBy = TimeSpan.FromSeconds(3);

    /// <summary>The low-battery warning comes back only after charging this much above the threshold.</summary>
    private const int Hysteresis = 5;

    private readonly IBluetoothProvider _provider;
    private readonly IslandStateMachine _states;
    private readonly SettingsService _settings;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly Dictionary<string, BluetoothDeviceState> _known = [];
    private readonly HashSet<string> _warned = [];
    private (string Id, long At)? _lastConnect;
    private bool _ready;
    private bool _started;

    public BluetoothModule(IBluetoothProvider provider, IslandStateMachine states, SettingsService settings, TimeProvider? time = null,
        ILogger<BluetoothModule>? logger = null)
    {
        _provider = provider;
        _states = states;
        _settings = settings;
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Id => "dynotch.bluetooth";

    /// <summary>Connected devices, by name (empty while the feature is off).</summary>
    public IReadOnlyList<BluetoothDeviceState> Connected
    {
        get
        {
            lock (_gate)
            {
                return _known.Values.Where(d => d.IsConnected)
                    .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
        }
    }

    /// <summary>A device connected, disconnected or changed battery. Raised on a background thread.</summary>
    public event EventHandler? Changed;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _provider.DeviceChanged += OnDeviceChanged;
        _provider.Ready += OnReady;
        _settings.Changed += OnSettingsChanged;
        _started = true;
        if (_settings.Current.Bluetooth.Enabled)
        {
            _provider.Start();
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (_started)
        {
            _provider.DeviceChanged -= OnDeviceChanged;
            _provider.Ready -= OnReady;
            _settings.Changed -= OnSettingsChanged;
            _provider.Stop();
            _started = false;
        }

        return Task.CompletedTask;
    }

    private void OnReady(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            // What was already connected when Dynotch started is just listed, never announced.
            foreach (var d in _provider.Devices)
            {
                _known[d.Id] = d;
            }

            _ready = true;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnDeviceChanged(object? sender, BluetoothDeviceState device)
    {
        BluetoothDeviceState? before;
        bool ready;
        lock (_gate)
        {
            _known.TryGetValue(device.Id, out before);
            if (before == device)
            {
                return;
            }

            _known[device.Id] = device;
            ready = _ready;
        }

        try
        {
            if (ready)
            {
                Announce(before, device);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Bluetooth notice failed.");
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Announce(BluetoothDeviceState? before, BluetoothDeviceState now)
    {
        var settings = _settings.Current.Bluetooth;
        var wasConnected = before?.IsConnected == true;
        var timestamp = _time.GetTimestamp();

        if (!wasConnected && now.IsConnected)
        {
            _logger.LogInformation("Bluetooth device connected: {Name} ({Battery}%).", now.Name, now.BatteryPercent);
            _lastConnect = (now.Id, timestamp);
            if (settings.NotifyConnections)
            {
                PostConnection(now, connected: true);
            }
        }
        else if (wasConnected && !now.IsConnected)
        {
            _logger.LogInformation("Bluetooth device disconnected: {Name}.", now.Name);
            lock (_gate)
            {
                _warned.Remove(now.Id);
            }

            if (settings.NotifyConnections)
            {
                PostConnection(now, connected: false);
            }
        }
        else if (now.IsConnected && now.BatteryPercent is not null && before?.BatteryPercent != now.BatteryPercent
                 && settings.NotifyConnections && _lastConnect is { } last && last.Id == now.Id
                 && _time.GetElapsedTime(last.At, timestamp) < BatteryLateBy)
        {
            PostConnection(now, connected: true); // the battery arrived just after the connection
        }

        CheckBattery(now, settings);
    }

    private void PostConnection(BluetoothDeviceState device, bool connected) => _states.Post(new IslandActivity
    {
        Id = ActivityId,
        Kind = IslandActivityKind.SystemEvent,
        Priority = IslandPriority.Normal,
        Duration = connected ? ConnectedFor : DisconnectedFor,
        RequestsPeek = connected,
        Glyph = BluetoothGlyphs.For(device.Kind),
        Title = Loc.Format(connected ? "Bt_Connected" : "Bt_Disconnected", device.Name),
        Subtitle = connected && device.BatteryPercent is { } b ? Loc.Format("Bt_Battery", b) : null,
        Payload = new BluetoothPayload(device),
    });

    private void CheckBattery(BluetoothDeviceState device, BluetoothSettings settings)
    {
        if (!device.IsConnected || device.BatteryPercent is not { } battery)
        {
            return;
        }

        bool warn;
        lock (_gate)
        {
            if (battery > settings.LowBatteryPercent + Hysteresis)
            {
                _warned.Remove(device.Id);
            }

            warn = settings.LowBatteryAlert && battery <= settings.LowBatteryPercent && _warned.Add(device.Id);
        }

        if (warn)
        {
            _logger.LogInformation("Low battery on {Name}: {Battery}%.", device.Name, battery);
            _states.Post(new IslandActivity
            {
                Id = BatteryActivityId,
                Kind = IslandActivityKind.SystemEvent,
                Priority = IslandPriority.High,
                Duration = LowBatteryFor,
                RequestsPeek = true,
                Glyph = BluetoothGlyphs.Battery(battery),
                Title = device.Name,
                Subtitle = Loc.Format("Bt_LowBattery", battery),
                Payload = new BluetoothPayload(device),
            });
        }
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Bluetooth.Enabled == e.Current.Bluetooth.Enabled)
        {
            return;
        }

        if (e.Current.Bluetooth.Enabled)
        {
            _provider.Start(); // raises Ready again with the current list
        }
        else
        {
            _provider.Stop();
            lock (_gate)
            {
                _known.Clear();
                _warned.Clear();
                _ready = false;
            }

            _states.Dismiss(ActivityId);
            _states.Dismiss(BatteryActivityId);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
