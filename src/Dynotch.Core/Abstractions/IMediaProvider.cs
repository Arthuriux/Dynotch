using Dynotch.Core.Media;

namespace Dynotch.Core.Abstractions;

/// <summary>
/// Source of the system's current media session (Windows: GlobalSystemMediaTransportControlsSessionManager).
/// Event driven: <see cref="Changed"/> fires on track, playback or timeline changes, possibly on a background thread.
/// </summary>
public interface IMediaProvider : IAsyncDisposable
{
    /// <summary>The current session, or null when nothing is playing.</summary>
    MediaSnapshot? Current { get; }

    event EventHandler<MediaSnapshot?>? Changed;

    /// <summary>Connects to the platform. Throws when media sessions are unavailable.</summary>
    Task StartAsync(CancellationToken cancellationToken = default);

    Task<bool> PlayPauseAsync(CancellationToken cancellationToken = default);
    Task<bool> NextAsync(CancellationToken cancellationToken = default);
    Task<bool> PreviousAsync(CancellationToken cancellationToken = default);
    Task<bool> SeekAsync(TimeSpan position, CancellationToken cancellationToken = default);
    Task<bool> SetShuffleAsync(bool enabled, CancellationToken cancellationToken = default);
    Task<bool> SetRepeatAsync(MediaRepeatMode mode, CancellationToken cancellationToken = default);
}
