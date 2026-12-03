using Dynotch.Core.Abstractions;
using Dynotch.Core.ControlCenter;
using Dynotch.Core.Islands;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Dynotch.Tests.ControlCenter;

public class ControlCenterModuleTests
{
    private sealed class NullSettingsStore : ISettingsStore
    {
        public Task<string?> LoadAsync(CancellationToken c = default) => Task.FromResult<string?>(null);
        public Task SaveAsync(string json, CancellationToken c = default) => Task.CompletedTask;
    }

    private sealed class FakeAudio : IAudioProvider
    {
        public AudioLevel? Output { get; set; } = new("spk", "Speakers", 0.5f, false);
        public AudioLevel? Input { get; set; } = new("mic", "Mic", 0.8f, false);
        public bool AllowDefault { get; set; } = true;
        public List<string> Defaults { get; } = [];

        public event EventHandler? DevicesChanged;
        public event EventHandler<AudioFlow>? LevelChanged;

        public IReadOnlyList<AudioEndpoint> GetDevices(AudioFlow flow) =>
            [new("spk", "Speakers", Output?.DeviceId == "spk"), new("hp", "Headphones", Output?.DeviceId == "hp")];

        public AudioLevel? GetLevel(AudioFlow flow) => flow == AudioFlow.Output ? Output : Input;

        public void SetVolume(AudioFlow flow, float volume)
        {
            Output = Output! with { Volume = volume };
            LevelChanged?.Invoke(this, flow);
        }

        public void SetMuted(AudioFlow flow, bool muted)
        {
            if (flow == AudioFlow.Output)
            {
                Output = Output! with { Muted = muted };
            }
            else
            {
                Input = Input! with { Muted = muted };
            }

            LevelChanged?.Invoke(this, flow);
        }

        public bool TrySetDefault(string endpointId)
        {
            Defaults.Add(endpointId);
            return AllowDefault;
        }

        /// <summary>A change made outside Dynotch (volume keys, another app).</summary>
        public void External(AudioLevel level)
        {
            Output = level;
            LevelChanged?.Invoke(this, AudioFlow.Output);
        }

        public void SwitchDevice(AudioLevel level)
        {
            Output = level;
            DevicesChanged?.Invoke(this, EventArgs.Empty);
            LevelChanged?.Invoke(this, AudioFlow.Output);
        }
    }

    private sealed class FakeSystem : ISystemControls
    {
        public List<SystemAction> Executed { get; } = [];
        public Task<int?> GetBrightnessAsync(CancellationToken c = default) => Task.FromResult<int?>(50);
        public Task<bool> SetBrightnessAsync(int percent, CancellationToken c = default) => Task.FromResult(true);
        public bool? IsDarkMode() => true;
        public bool SetDarkMode(bool dark) => true;
        public Task<bool?> GetRadioAsync(RadioKind kind, CancellationToken c = default) => Task.FromResult<bool?>(true);
        public Task<bool> SetRadioAsync(RadioKind kind, bool on, CancellationToken c = default) => Task.FromResult(true);

        public bool Execute(SystemAction action)
        {
            Executed.Add(action);
            return true;
        }
    }

    private static (ControlCenterModule Module, FakeAudio Audio, FakeSystem System, IslandStateMachine States, SettingsService Settings, FakeTimeProvider Time) Rig()
    {
        var time = new FakeTimeProvider();
        var states = new IslandStateMachine(time);
        var settings = new SettingsService(new NullSettingsStore(), time);
        var audio = new FakeAudio();
        var system = new FakeSystem();
        return (new ControlCenterModule(audio, system, states, settings, time), audio, system, states, settings, time);
    }

    [Fact]
    public async Task External_volume_change_shows_in_the_island()
    {
        var (module, audio, _, states, _, _) = Rig();
        await module.StartAsync(default);

        audio.External(new AudioLevel("spk", "Speakers", 0.3f, false));

        var activity = states.Current!;
        Assert.Equal(ControlCenterModule.VolumeActivityId, activity.Id);
        Assert.Equal(0.3f, ((VolumePayload)activity.Payload!).Level.Volume);
        Assert.Equal("Speakers", activity.Title);
        Assert.False(activity.RequestsPeek);
    }

    [Fact]
    public async Task Own_changes_and_device_switches_do_not_pop_up()
    {
        var (module, audio, _, states, _, time) = Rig();
        await module.StartAsync(default);

        module.SetVolume(0.9f);
        module.ToggleMute(AudioFlow.Output);
        Assert.Null(states.Current);

        time.Advance(TimeSpan.FromSeconds(2));
        audio.SwitchDevice(new AudioLevel("hp", "Headphones", 0.2f, false));
        Assert.Null(states.Current);

        // After the device switch, a real change on the new device shows again.
        audio.External(new AudioLevel("hp", "Headphones", 0.25f, false));
        Assert.Equal("Headphones", states.Current?.Title);
    }

    [Fact]
    public async Task Volume_popup_can_be_turned_off()
    {
        var (module, audio, _, states, settings, _) = Rig();
        settings.Update(s => s with { ControlCenter = s.ControlCenter with { ShowVolumeInIsland = false } });
        await module.StartAsync(default);
        audio.External(new AudioLevel("spk", "Speakers", 0.1f, true));
        Assert.Null(states.Current);
    }

    [Fact]
    public void Dangerous_actions_need_confirmation_when_enabled()
    {
        var (module, _, system, _, settings, _) = Rig();

        Assert.False(module.Execute(SystemAction.Shutdown));
        Assert.Empty(system.Executed);
        Assert.True(module.Execute(SystemAction.Shutdown, confirmed: true));
        Assert.True(module.Execute(SystemAction.Lock));
        Assert.Equal([SystemAction.Shutdown, SystemAction.Lock], system.Executed);

        settings.Update(s => s with { ControlCenter = s.ControlCenter with { ConfirmDangerousActions = false } });
        Assert.False(module.NeedsConfirmation(SystemAction.Restart));
        Assert.True(module.Execute(SystemAction.Restart));
    }

    [Theory]
    [InlineData(SystemAction.Shutdown, true)]
    [InlineData(SystemAction.Restart, true)]
    [InlineData(SystemAction.SignOut, true)]
    [InlineData(SystemAction.Lock, false)]
    [InlineData(SystemAction.Sleep, false)]
    [InlineData(SystemAction.Screenshot, false)]
    public void Classifies_dangerous_actions(SystemAction action, bool dangerous) =>
        Assert.Equal(dangerous, SystemActions.IsDangerous(action));

    [Fact]
    public void Refused_output_change_opens_sound_settings()
    {
        var (module, audio, system, _, _, _) = Rig();
        Assert.True(module.SelectOutput("hp"));
        audio.AllowDefault = false;
        Assert.False(module.SelectOutput("spk"));
        Assert.Equal(["hp", "spk"], audio.Defaults);
        Assert.Equal([SystemAction.OpenSoundSettings], system.Executed);
    }

    [Fact]
    public async Task Microphone_mute_toggles_the_input()
    {
        var (module, audio, _, states, _, _) = Rig();
        await module.StartAsync(default);
        module.ToggleMute(AudioFlow.Input);
        Assert.True(audio.Input!.Muted);
        Assert.Null(states.Current); // the microphone never pops the volume capsule
    }
}
