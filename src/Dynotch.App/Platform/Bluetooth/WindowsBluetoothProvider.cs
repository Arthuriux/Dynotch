using Dynotch.Core.Abstractions;
using Microsoft.Extensions.Logging;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Enumeration.Pnp;

namespace Dynotch.App.Platform.Bluetooth;

/// <summary>
/// Paired Bluetooth devices through <see cref="DeviceWatcher"/> on association endpoints (classic and LE), grouped
/// by device container so a dual-mode device (earbuds that pair over both) is one entry. Battery comes from the
/// PnP property Windows' own Bluetooth settings show (<c>{104EA319-…} 2</c>, set for hands-free devices and the LE
/// Battery Service); it is watched only while the device is connected. All push-based, no polling, and nothing is
/// ever connected to (reading GATT would wake devices and drain them).
/// </summary>
internal sealed class WindowsBluetoothProvider : IBluetoothProvider, IDisposable
{
    internal const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string IsConnectedKey = "System.Devices.Aep.IsConnected";
    private const string ContainerKey = "System.Devices.Aep.ContainerId";
    private const string CodMajorKey = "System.Devices.Aep.Bluetooth.Cod.Major";
    private const string CodMinorKey = "System.Devices.Aep.Bluetooth.Cod.Minor";
    private const string LeCategoryKey = "System.Devices.Aep.Bluetooth.Le.Appearance.Category";
    private const string LeSubcategoryKey = "System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory";

    private static readonly string[] EndpointProperties = [IsConnectedKey, ContainerKey, CodMajorKey, CodMinorKey, LeCategoryKey, LeSubcategoryKey];

    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly Dictionary<string, Endpoint> _endpoints = [];
    private readonly Dictionary<string, BatteryWatch> _batteries = [];
    private readonly Dictionary<string, BluetoothDeviceState> _published = [];
    private readonly List<DeviceWatcher> _watchers = [];
    private int _pendingEnumerations;
    private int _generation;

    public WindowsBluetoothProvider(ILogger<WindowsBluetoothProvider> logger) => _logger = logger;

    public event EventHandler<BluetoothDeviceState>? DeviceChanged;

    public event EventHandler? Ready;

    public IReadOnlyList<BluetoothDeviceState> Devices
    {
        get
        {
            lock (_gate)
            {
                return _published.Values.ToList();
            }
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_watchers.Count > 0)
            {
                return;
            }

            var generation = ++_generation;
            try
            {
                foreach (var (selector, le) in new[]
                {
                    (BluetoothDevice.GetDeviceSelectorFromPairingState(true), false),
                    (BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), true),
                })
                {
                    var watcher = DeviceInformation.CreateWatcher(selector, EndpointProperties, DeviceInformationKind.AssociationEndpoint);
                    watcher.Added += (_, info) => OnAdded(generation, info, le);
                    watcher.Updated += (_, update) => OnUpdated(generation, update);
                    watcher.Removed += (_, update) => OnRemoved(generation, update.Id);
                    watcher.EnumerationCompleted += (_, _) => OnEnumerated(generation);
                    watcher.Stopped += (w, _) =>
                    {
                        if (w.Status == DeviceWatcherStatus.Aborted)
                        {
                            _logger.LogWarning("The Bluetooth device watcher stopped unexpectedly.");
                        }
                    };
                    _watchers.Add(watcher);
                }

                _pendingEnumerations = _watchers.Count;
                foreach (var watcher in _watchers)
                {
                    watcher.Start();
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Bluetooth devices cannot be watched on this PC.");
                StopLocked();
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            StopLocked();
        }
    }

    private void StopLocked()
    {
        _generation++;
        foreach (var watcher in _watchers)
        {
            try
            {
                if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                {
                    watcher.Stop();
                }
            }
            catch (Exception)
            {
                // already stopping
            }
        }

        _watchers.Clear();
        foreach (var battery in _batteries.Values)
        {
            battery.Stop();
        }

        _batteries.Clear();
        _endpoints.Clear();
        _published.Clear();
    }

    public void Dispose() => Stop();

    // ------------------------------------------------------------ endpoints

    private sealed class Endpoint(DeviceInformation info, bool le)
    {
        public DeviceInformation Info { get; } = info;
        public bool Le { get; } = le;

        public string Group => Info.Properties.TryGetValue(ContainerKey, out var c) && c is Guid g && g != Guid.Empty
            ? g.ToString("D")
            : Info.Id;

        public bool Connected => Info.Properties.TryGetValue(IsConnectedKey, out var v) && v is true;
    }

    private void OnAdded(int generation, DeviceInformation info, bool le) =>
        Mutate(generation, () =>
        {
            var endpoint = new Endpoint(info, le);
            _endpoints[info.Id] = endpoint;
            return [endpoint.Group];
        });

    private void OnUpdated(int generation, DeviceInformationUpdate update) =>
        Mutate(generation, () =>
        {
            if (!_endpoints.TryGetValue(update.Id, out var endpoint))
            {
                return [];
            }

            var before = endpoint.Group;
            endpoint.Info.Update(update);
            return before == endpoint.Group ? [before] : [before, endpoint.Group];
        });

    private void OnRemoved(int generation, string id) =>
        Mutate(generation, () => _endpoints.Remove(id, out var endpoint) ? [endpoint.Group] : []);

    private void OnEnumerated(int generation)
    {
        lock (_gate)
        {
            if (generation != _generation || --_pendingEnumerations > 0)
            {
                return;
            }
        }

        Raise(() => Ready?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>Applies a change and publishes the groups it touched.</summary>
    private void Mutate(int generation, Func<string[]> change)
    {
        var changed = new List<BluetoothDeviceState>();
        lock (_gate)
        {
            if (generation != _generation)
            {
                return;
            }

            foreach (var group in change().Distinct())
            {
                if (Publish(group, generation) is { } state)
                {
                    changed.Add(state);
                }
            }
        }

        foreach (var state in changed)
        {
            Raise(() => DeviceChanged?.Invoke(this, state));
        }
    }

    /// <summary>Recomputes one device from its endpoints and battery; returns it when it changed.</summary>
    private BluetoothDeviceState? Publish(string group, int generation)
    {
        var members = _endpoints.Values.Where(e => e.Group == group).ToList();
        if (members.Count == 0)
        {
            StopBattery(group);
            if (_published.Remove(group, out var gone))
            {
                return gone with { IsConnected = false, BatteryPercent = null };
            }

            return null;
        }

        var connected = members.Any(e => e.Connected);
        if (connected)
        {
            EnsureBattery(group, generation);
        }
        else
        {
            StopBattery(group);
        }

        // The classic endpoint usually has the user-facing name; LE names can be shortened.
        var main = members.OrderBy(e => e.Le).ThenBy(e => string.IsNullOrWhiteSpace(e.Info.Name)).First();
        var name = string.IsNullOrWhiteSpace(main.Info.Name) ? "Bluetooth" : main.Info.Name.Trim();
        var kind = members.Select(e => KindOf(e.Info.Properties, e.Le)).FirstOrDefault(k => k != BluetoothDeviceKind.Other);
        if (kind == BluetoothDeviceKind.Other)
        {
            kind = KindFromName(name);
        }

        var battery = connected && _batteries.TryGetValue(group, out var watch) ? watch.Percent : null;
        var state = new BluetoothDeviceState(group, name, kind, connected, battery);
        if (_published.TryGetValue(group, out var previous) && previous == state)
        {
            return null;
        }

        _published[group] = state;
        return state;
    }

    // ------------------------------------------------------------ battery

    private void EnsureBattery(string group, int generation)
    {
        if (_batteries.ContainsKey(group) || !Guid.TryParse(group, out var container))
        {
            return;
        }

        var watch = new BatteryWatch(container, _logger, () => Mutate(generation, () => [group]));
        _batteries[group] = watch;
        watch.Start();
    }

    private void StopBattery(string group)
    {
        if (_batteries.Remove(group, out var watch))
        {
            watch.Stop();
        }
    }

    /// <summary>Watches the battery property on the device nodes of one container (only while connected).</summary>
    private sealed class BatteryWatch(Guid container, ILogger logger, Action changed)
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, int?> _levels = [];
        private PnpObjectWatcher? _watcher;

        public int? Percent
        {
            get
            {
                lock (_gate)
                {
                    return _levels.Values.Max();
                }
            }
        }

        public void Start()
        {
            try
            {
                _watcher = PnpObject.CreateWatcher(PnpObjectType.Device, [BatteryKey], ContainerFilter(container));
                _watcher.Added += (_, o) => Set(o.Id, o.Properties);
                _watcher.Updated += (_, u) => Set(u.Id, u.Properties);
                _watcher.Removed += (_, u) =>
                {
                    lock (_gate)
                    {
                        _levels.Remove(u.Id);
                    }

                    changed();
                };
                _watcher.Start();
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "No battery watch for {Container}.", container);
            }
        }

        private void Set(string id, IReadOnlyDictionary<string, object> properties)
        {
            if (!properties.TryGetValue(BatteryKey, out var value))
            {
                return;
            }

            lock (_gate)
            {
                _levels[id] = ToPercent(value);
            }

            changed();
        }

        public void Stop()
        {
            try
            {
                if (_watcher?.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                {
                    _watcher.Stop();
                }
            }
            catch (Exception)
            {
                // already stopping
            }

            _watcher = null;
        }
    }

    internal static string ContainerFilter(Guid container) => $"System.Devices.ContainerId:=\"{{{container}}}\"";

    internal static int? ToPercent(object? value)
    {
        try
        {
            return value is null ? null : Convert.ToInt32(value) is var p and >= 0 and <= 100 ? p : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Battery of every device node in a container, read once (tests and diagnostics).</summary>
    internal static async Task<int?> ReadBatteryAsync(Guid container)
    {
        var nodes = await PnpObject.FindAllAsync(PnpObjectType.Device, [BatteryKey], ContainerFilter(container));
        return nodes.Select(n => n.Properties.TryGetValue(BatteryKey, out var v) ? ToPercent(v) : null).Max();
    }

    // ------------------------------------------------------------ kind

    private static int? Int(IReadOnlyDictionary<string, object> properties, string key)
    {
        try
        {
            return properties.TryGetValue(key, out var v) && v is not null ? Convert.ToInt32(v) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>From the classic Class of Device or the LE appearance (Bluetooth assigned numbers).</summary>
    internal static BluetoothDeviceKind KindOf(IReadOnlyDictionary<string, object> properties, bool le)
    {
        if (le)
        {
            return (Int(properties, LeCategoryKey), Int(properties, LeSubcategoryKey)) switch
            {
                (1, _) => BluetoothDeviceKind.Phone,
                (2, _) => BluetoothDeviceKind.Computer,
                (3, _) => BluetoothDeviceKind.Watch,
                (15, 1) => BluetoothDeviceKind.Keyboard,
                (15, 2) => BluetoothDeviceKind.Mouse,
                (15, 3 or 4) => BluetoothDeviceKind.Gamepad,
                (33, _) => BluetoothDeviceKind.Speaker,
                (37, _) => BluetoothDeviceKind.Headphones,
                _ => BluetoothDeviceKind.Other,
            };
        }

        var minor = Int(properties, CodMinorKey) ?? 0;
        return Int(properties, CodMajorKey) switch
        {
            1 => BluetoothDeviceKind.Computer,
            2 => BluetoothDeviceKind.Phone,
            4 => minor is 5 ? BluetoothDeviceKind.Speaker : BluetoothDeviceKind.Headphones,
            5 when (minor & 0x30) == 0x20 => BluetoothDeviceKind.Mouse,
            5 when (minor & 0x30) != 0 => BluetoothDeviceKind.Keyboard,
            5 when (minor & 0x0F) is 1 or 2 => BluetoothDeviceKind.Gamepad,
            7 when minor is 1 => BluetoothDeviceKind.Watch,
            _ => BluetoothDeviceKind.Other,
        };
    }

    /// <summary>When the device does not say what it is.</summary>
    internal static BluetoothDeviceKind KindFromName(string name)
    {
        var n = name.ToLowerInvariant();
        bool Has(params string[] words) => words.Any(n.Contains);
        return true switch
        {
            _ when Has("buds", "pods", "headphone", "headset", "auricular", "cascos", "earphone", "wh-", "wf-") => BluetoothDeviceKind.Headphones,
            _ when Has("speaker", "altavoz", "soundbar") => BluetoothDeviceKind.Speaker,
            _ when Has("mouse", "ratón", "raton", "mx master", "trackpad") => BluetoothDeviceKind.Mouse,
            _ when Has("keyboard", "teclado") => BluetoothDeviceKind.Keyboard,
            _ when Has("controller", "gamepad", "joy-con", "dualsense", "dualshock", "xbox", "mando", "pro controller") => BluetoothDeviceKind.Gamepad,
            _ when Has("watch", "reloj", "band") => BluetoothDeviceKind.Watch,
            _ => BluetoothDeviceKind.Other,
        };
    }

    private void Raise(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "A Bluetooth listener failed.");
        }
    }
}
