namespace Dynotch.Core.Media;

public enum MediaPlaybackStatus { Closed, Stopped, Changing, Playing, Paused }

public enum MediaRepeatMode { None, Track, List }

/// <summary>Commands the current session accepts.</summary>
[Flags]
public enum MediaCapabilities
{
    None = 0,
    PlayPause = 1,
    Next = 2,
    Previous = 4,
    Seek = 8,
    Shuffle = 16,
    Repeat = 32,
}

/// <summary>Immutable view of the current media session.</summary>
/// <param name="SourceAppId">App user model id or executable of the player (e.g. "Spotify.exe").</param>
/// <param name="Position">Playback position at <paramref name="PositionUpdatedAt"/>.</param>
/// <param name="PositionUpdatedAt">When <paramref name="Position"/> was sampled; used to extrapolate.</param>
/// <param name="Thumbnail">Encoded cover art (PNG/JPEG) or null. Never logged nor persisted.</param>
public sealed record MediaSnapshot(
    string SourceAppId,
    string? Title,
    string? Artist,
    string? Album,
    MediaPlaybackStatus Status,
    TimeSpan Position,
    TimeSpan Duration,
    DateTimeOffset PositionUpdatedAt,
    double PlaybackRate,
    bool? Shuffle,
    MediaRepeatMode? Repeat,
    MediaCapabilities Capabilities,
    byte[]? Thumbnail)
{
    /// <summary>Identity of the track (changes when the song changes).</summary>
    public string TrackKey => string.Join('\u001F', SourceAppId, Title, Artist, Album);

    public bool IsPlaying => Status == MediaPlaybackStatus.Playing;

    public bool HasTimeline => Duration > TimeSpan.Zero;

    public bool Can(MediaCapabilities capability) => (Capabilities & capability) == capability;

    public string AppDisplayName => MediaAppNames.Friendly(SourceAppId);

    /// <summary>Position now, extrapolated while playing and clamped to the duration.</summary>
    public TimeSpan EstimatePosition(DateTimeOffset now)
    {
        var position = Position;
        if (IsPlaying && now > PositionUpdatedAt)
        {
            var rate = PlaybackRate > 0 && double.IsFinite(PlaybackRate) ? PlaybackRate : 1.0;
            position += TimeSpan.FromTicks((long)((now - PositionUpdatedAt).Ticks * rate));
        }

        if (position < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        return HasTimeline && position > Duration ? Duration : position;
    }

    /// <summary>0..1 progress (0 when the timeline is unknown).</summary>
    public double Progress(DateTimeOffset now) =>
        HasTimeline ? Math.Clamp(EstimatePosition(now).TotalMilliseconds / Duration.TotalMilliseconds, 0, 1) : 0;
}
