using Dynotch.Core.Abstractions;
using Dynotch.Core.Bluetooth;
using Dynotch.Core.Islands;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.Bluetooth;

public class BluetoothTests
{
    private sealed class NullSettingsStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private sealed class FakeProvider : IBluetoothProvider
    {
        private readonly Dictionary<string, BluetoothDeviceState> _devices = [];
        public bool Started { get; private set; }

        public event EventHandler<BluetoothDeviceState>? DeviceChanged;
        public event EventHandler? Ready;

        public IReadOnlyList<BluetoothDeviceState> Devices => _devices.Values.ToList();

        public void Start()
        {
            Started = true;
            Ready?.Invoke(this, EventArgs.Empty);
        }

        public void Stop() => Started = false;

        public void Set(BluetoothDeviceState d)
        {
            _devices[d.Id] = d;
            DeviceChanged?.Invoke(this, d);
        }

        public void Seed(BluetoothDeviceState d) => _devices[d.Id] = d;
    }

    private static readonly BluetoothDeviceState Cetra = new("c1", "ROG Cetra", BluetoothDeviceKind.Headphones, false, null);
    private static readonly BluetoothDeviceState Mouse = new("m1", "MX Anywhere", BluetoothDeviceKind.Mouse, true, 62);

    private static (BluetoothModule Module, FakeProvider Provider, IslandStateMachine States, SettingsService Settings, FakeTimeProvider Time) Create()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var states = new IslandStateMachine(time);
        var settings = new SettingsService(new NullSettingsStore(), time);
        var provider = new FakeProvider();
        return (new BluetoothModule(provider, states, settings, time), provider, states, settings, time);
    }

    private static IslandActivity? Activity(IslandStateMachine states, string id) => states.Active.FirstOrDefault(a => a.Id == id);

    [Fact]
    public async Task Devices_already_connected_at_start_are_listed_not_announced()
    {
        var (module, provider, states, _, _) = Create();
        provider.Seed(Mouse);
        provider.Seed(Cetra);

        await module.StartAsync(default);

        Assert.True(provider.Started);
        Assert.Equal(["MX Anywhere"], module.Connected.Select(d => d.Name));
        Assert.Null(Activity(states, BluetoothModule.ActivityId));
    }

    [Fact]
    public async Task Connecting_announces_with_battery_and_disconnecting_too()
    {
        var (module, provider, states, _, time) = Create();
        provider.Seed(Cetra);
        await module.StartAsync(default);

        provider.Set(Cetra with { IsConnected = true });
        var connected = Activity(states, BluetoothModule.ActivityId);
        Assert.NotNull(connected);
        Assert.True(connected!.RequestsPeek);
        Assert.Contains("ROG Cetra", connected.Title);
        Assert.Null(connected.Subtitle);

        // The battery arrives a moment later: the notice gains it.
        time.Advance(TimeSpan.FromSeconds(1));
        provider.Set(Cetra with { IsConnected = true, BatteryPercent = 85 });
        Assert.Contains("85", Activity(states, BluetoothModule.ActivityId)!.Subtitle);
        Assert.Equal(85, Assert.Single(module.Connected).BatteryPercent);

        provider.Set(Cetra);
        var gone = Activity(states, BluetoothModule.ActivityId);
        Assert.NotNull(gone);
        Assert.False(gone!.RequestsPeek);
        Assert.Empty(module.Connected);
    }

    [Fact]
    public async Task Later_battery_changes_do_not_reannounce()
    {
        var (module, provider, states, _, time) = Create();
        provider.Seed(Mouse);
        await module.StartAsync(default);

        time.Advance(TimeSpan.FromMinutes(10));
        provider.Set(Mouse with { BatteryPercent = 61 });
        Assert.Null(Activity(states, BluetoothModule.ActivityId));
        Assert.Equal(61, module.Connected[0].BatteryPercent);
    }

    [Fact]
    public async Task Low_battery_warns_once_until_charged()
    {
        var (module, provider, states, settings, _) = Create();
        provider.Seed(Mouse);
        await module.StartAsync(default);
        Assert.Equal(15, settings.Current.Bluetooth.LowBatteryPercent);

        provider.Set(Mouse with { BatteryPercent = 15 });
        var warning = Activity(states, BluetoothModule.BatteryActivityId);
        Assert.NotNull(warning);
        Assert.Contains("15", warning!.Subtitle);
        states.Dismiss(BluetoothModule.BatteryActivityId);

        provider.Set(Mouse with { BatteryPercent = 12 });
        Assert.Null(Activity(states, BluetoothModule.BatteryActivityId)); // already warned

        provider.Set(Mouse with { BatteryPercent = 80 }); // charged
        provider.Set(Mouse with { BatteryPercent = 14 });
        Assert.NotNull(Activity(states, BluetoothModule.BatteryActivityId));
    }

    [Fact]
    public async Task Notices_can_be_turned_off_and_feature_disabled()
    {
        var (module, provider, states, settings, _) = Create();
        provider.Seed(Cetra);
        await module.StartAsync(default);
        settings.Update(s => s with { Bluetooth = s.Bluetooth with { NotifyConnections = false, LowBatteryAlert = false } });

        provider.Set(Cetra with { IsConnected = true, BatteryPercent = 5 });
        Assert.Null(Activity(states, BluetoothModule.ActivityId));
        Assert.Null(Activity(states, BluetoothModule.BatteryActivityId));
        Assert.Single(module.Connected);

        settings.Update(s => s with { Bluetooth = s.Bluetooth with { Enabled = false } });
        Assert.False(provider.Started);
        Assert.Empty(module.Connected);

        settings.Update(s => s with { Bluetooth = s.Bluetooth with { Enabled = true } });
        Assert.True(provider.Started);
        Assert.Single(module.Connected); // re-listed, not announced
    }

    [Fact]
    public void Settings_clamp_the_low_battery_level()
    {
        var normalized = SettingsNormalizer.Normalize(new AppSettings { Bluetooth = new BluetoothSettings { LowBatteryPercent = 90 } });
        Assert.Equal(50, normalized.Bluetooth.LowBatteryPercent);
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(47, "")]
    [InlineData(94, "")]
    [InlineData(100, "")]
    public void Battery_glyph_follows_the_level(int percent, string glyph) => Assert.Equal(glyph, BluetoothGlyphs.Battery(percent));
}
