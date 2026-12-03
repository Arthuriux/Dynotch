namespace Dynotch.Core.Abstractions;

public enum AudioFlow
{
    /// <summary>Playback (speakers, headphones…).</summary>
    Output,

    /// <summary>Recording (microphones).</summary>
    Input,
}

public sealed record AudioEndpoint(string Id, string Name, bool IsDefault);

/// <summary>Volume (0..1) and mute of the default device of one direction.</summary>
public sealed record AudioLevel(string DeviceId, string DeviceName, float Volume, bool Muted);

/// <summary>Audio devices, default device and volume (Windows Core Audio). Every member is safe to call from any thread.</summary>
public interface IAudioProvider
{
    /// <summary>A device was added, removed, enabled/disabled or became the default.</summary>
    event EventHandler? DevicesChanged;

    /// <summary>The volume or mute of the default device of that direction changed (from any app or key).</summary>
    event EventHandler<AudioFlow>? LevelChanged;

    IReadOnlyList<AudioEndpoint> GetDevices(AudioFlow flow);

    /// <summary>Null when there is no default device (or audio is unavailable).</summary>
    AudioLevel? GetLevel(AudioFlow flow);

    void SetVolume(AudioFlow flow, float volume);

    void SetMuted(AudioFlow flow, bool muted);

    /// <summary>Makes a device the default for every role. False when Windows refused it.</summary>
    bool TrySetDefault(string endpointId);
}
