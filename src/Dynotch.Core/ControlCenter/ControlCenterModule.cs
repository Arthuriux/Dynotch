using Dynotch.Core.Abstractions;
using Dynotch.Core.Islands;
using Dynotch.Core.Modules;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.ControlCenter;

/// <summary>Island payload of a volume change: the compact capsule shows the level ("45%").</summary>
public sealed record VolumePayload(AudioLevel Level);

/// <summary>
/// Control center (spec §18, §19, §30): audio output and volume, quick toggles and system actions. Shows volume
/// changes made anywhere (keys, other apps) in the island; changes made from Dynotch itself do not pop up.
/// </summary>
public sealed class ControlCenterModule : IIslandModule
{
    public const string VolumeActivityId = "control.volume";

    /// <summary>How long the volume capsule stays after the last change.</summary>
    public static readonly TimeSpan VolumeVisibleFor = TimeSpan.FromSeconds(2);

    /// <summary>Changes reported this soon after Dynotch set the volume are its own (no pop-up).</summary>
    private static readonly TimeSpan OwnChangeWindow = TimeSpan.FromMilliseconds(700);

    private readonly IAudioProvider _audio;
    private readonly ISystemControls _system;
    private readonly IslandStateMachine _states;
    private readonly SettingsService _settings;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private long _ownChangeAt = long.MinValue;
    private AudioLevel? _lastOutput;
    private bool _started;

    public ControlCenterModule(IAudioProvider audio, ISystemControls system, IslandStateMachine states, SettingsService settings,
        TimeProvider? time = null, ILogger<ControlCenterModule>? logger = null)
    {
        _audio = audio;
        _system = system;
        _states = states;
        _settings = settings;
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Id => "dynotch.control";

    public IAudioProvider Audio => _audio;

    public ISystemControls System => _system;

    /// <summary>Volume, mute or devices changed (any source). Raised on a background thread.</summary>
    public event EventHandler? AudioChanged;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _lastOutput = SafeLevel();
        _audio.LevelChanged += OnLevelChanged;
        _audio.DevicesChanged += OnDevicesChanged;
        _started = true;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (_started)
        {
            _audio.LevelChanged -= OnLevelChanged;
            _audio.DevicesChanged -= OnDevicesChanged;
            _started = false;
        }

        return Task.CompletedTask;
    }

    // ------------------------------------------------------------ audio commands (from Dynotch's own UI)

    public void SetVolume(float volume)
    {
        MarkOwnChange();
        _audio.SetVolume(AudioFlow.Output, Math.Clamp(volume, 0f, 1f));
    }

    public void ToggleMute(AudioFlow flow)
    {
        if (_audio.GetLevel(flow) is { } level)
        {
            MarkOwnChange();
            _audio.SetMuted(flow, !level.Muted);
        }
    }

    /// <summary>Switches the output; when Windows refuses, the sound settings open instead.</summary>
    public bool SelectOutput(string endpointId)
    {
        MarkOwnChange();
        if (_audio.TrySetDefault(endpointId))
        {
            return true;
        }

        _logger.LogWarning("The default audio output could not be changed; opening sound settings.");
        _system.Execute(SystemAction.OpenSoundSettings);
        return false;
    }

    // ------------------------------------------------------------ actions

    /// <summary>Whether <paramref name="action"/> must be confirmed first (spec §30: optional confirmation).</summary>
    public bool NeedsConfirmation(SystemAction action) =>
        SystemActions.IsDangerous(action) && _settings.Current.ControlCenter.ConfirmDangerousActions;

    /// <summary>Runs an action. A dangerous one only runs with <paramref name="confirmed"/> when confirmation is on.</summary>
    public bool Execute(SystemAction action, bool confirmed = false)
    {
        if (NeedsConfirmation(action) && !confirmed)
        {
            return false;
        }

        _logger.LogInformation("System action {Action}.", action);
        try
        {
            return _system.Execute(action);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "System action {Action} failed.", action);
            return false;
        }
    }

    // ------------------------------------------------------------ island

    private void OnLevelChanged(object? sender, AudioFlow flow)
    {
        try
        {
            AudioChanged?.Invoke(this, EventArgs.Empty);
            if (flow != AudioFlow.Output || SafeLevel() is not { } level)
            {
                return;
            }

            var previous = _lastOutput;
            _lastOutput = level;
            // Only real changes from outside Dynotch, and only between readings of the same device.
            var changed = previous is null || previous.DeviceId != level.DeviceId
                          || Math.Abs(previous.Volume - level.Volume) >= 0.005f || previous.Muted != level.Muted;
            if (!changed || IsOwnChange() || !_settings.Current.ControlCenter.ShowVolumeInIsland || previous?.DeviceId != level.DeviceId)
            {
                return;
            }

            _states.Post(new IslandActivity
            {
                Id = VolumeActivityId,
                Kind = IslandActivityKind.SystemEvent,
                Priority = IslandPriority.High,
                Duration = VolumeVisibleFor,
                RequestsPeek = false,
                Title = level.DeviceName,
                Payload = new VolumePayload(level),
            });
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Volume change could not be shown.");
        }
    }

    private void OnDevicesChanged(object? sender, EventArgs e)
    {
        _lastOutput = SafeLevel();
        AudioChanged?.Invoke(this, EventArgs.Empty);
    }

    private AudioLevel? SafeLevel()
    {
        try
        {
            return _audio.GetLevel(AudioFlow.Output);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Volume could not be read.");
            return null;
        }
    }

    private void MarkOwnChange() => Interlocked.Exchange(ref _ownChangeAt, _time.GetTimestamp());

    private bool IsOwnChange()
    {
        var at = Interlocked.Read(ref _ownChangeAt);
        return at != long.MinValue && _time.GetElapsedTime(at) < OwnChangeWindow;
    }
}
