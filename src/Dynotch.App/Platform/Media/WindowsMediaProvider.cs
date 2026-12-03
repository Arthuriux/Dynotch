using System.Runtime.InteropServices.WindowsRuntime;
using Dynotch.Core.Abstractions;
using Dynotch.Core.Media;
using Microsoft.Extensions.Logging;
using Windows.Media;
using Windows.Media.Control;
using CoreStatus = Dynotch.Core.Media.MediaPlaybackStatus;
using WinStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Dynotch.App.Platform.Media;

/// <summary>
/// <see cref="IMediaProvider"/> over the Windows global media transport controls (available since Windows 10 1809).
/// Fully event driven: no polling. Follows the session Windows considers "current".
/// </summary>
internal sealed class WindowsMediaProvider : IMediaProvider
{
    /// <summary>Cover art larger than this is ignored (protects memory against odd sources).</summary>
    private const int MaxThumbnailBytes = 4 * 1024 * 1024;

    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private MediaSnapshot? _current;

    // Cover art is re-read on every metadata change; the tracker drops art left over from the previous item.
    private readonly MediaArtTracker _art = new();
    private byte[]? _thumbnail;

    public WindowsMediaProvider(ILogger<WindowsMediaProvider> logger, TimeProvider time)
    {
        _logger = logger;
        _time = time;
    }

    public MediaSnapshot? Current => Volatile.Read(ref _current);

    public event EventHandler<MediaSnapshot?>? Changed;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Requesting media session manager.");
        _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(cancellationToken).ConfigureAwait(false);
        _logger.LogDebug("Media session manager ready.");
        _manager.CurrentSessionChanged += (_, _) => _ = SwitchSessionAsync();
        await SwitchSessionAsync().ConfigureAwait(false);
    }

    private async Task SwitchSessionAsync()
    {
        try
        {
            var next = _manager?.GetCurrentSession();
            if (!ReferenceEquals(next, _session))
            {
                if (_session is not null)
                {
                    _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                    _session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
                    _session.TimelinePropertiesChanged -= OnTimelineChanged;
                }

                _session = next;
                _art.Reset();
                _thumbnail = null;
                if (_session is not null)
                {
                    _session.MediaPropertiesChanged += OnMediaPropertiesChanged;
                    _session.PlaybackInfoChanged += OnPlaybackInfoChanged;
                    _session.TimelinePropertiesChanged += OnTimelineChanged;
                }

                _logger.LogDebug("Media session changed to {App}.", _session?.SourceAppUserModelId ?? "(none)");
            }

            await RefreshAsync(includeMediaProperties: true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to switch media session.");
        }
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) =>
        _ = RefreshAsync(includeMediaProperties: true);

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) =>
        _ = RefreshAsync(includeMediaProperties: false);

    private void OnTimelineChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args) =>
        _ = RefreshAsync(includeMediaProperties: false);

    private async Task RefreshAsync(bool includeMediaProperties)
    {
        await _refreshLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var session = _session;
            MediaSnapshot? snapshot = null;
            if (session is not null)
            {
                snapshot = await ReadAsync(session, includeMediaProperties ? null : Current).ConfigureAwait(false);
            }

            _logger.LogTrace("Media snapshot: {App} {Status}.", snapshot?.SourceAppId ?? "(none)", snapshot?.Status);
            Volatile.Write(ref _current, snapshot);
            Changed?.Invoke(this, snapshot);
        }
        catch (Exception ex)
        {
            // Sessions can disappear at any time (player closed); treat as transient.
            _logger.LogDebug(ex, "Media refresh failed.");
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task<MediaSnapshot> ReadAsync(GlobalSystemMediaTransportControlsSession session, MediaSnapshot? previous)
    {
        string? title = previous?.Title, artist = previous?.Artist, album = previous?.Album;
        var appId = session.SourceAppUserModelId ?? string.Empty;
        var reuseMetadata = previous is not null && previous.SourceAppId == appId;

        if (!reuseMetadata)
        {
            var props = await session.TryGetMediaPropertiesAsync().AsTask().ConfigureAwait(false);
            title = props?.Title;
            artist = string.IsNullOrWhiteSpace(props?.Artist) ? props?.AlbumArtist : props?.Artist;
            album = props?.AlbumTitle;

            var key = string.Join('\u001F', appId, title, artist, album);
            var candidate = await ReadThumbnailAsync(props?.Thumbnail).ConfigureAwait(false);
            _thumbnail = _art.Resolve(key, album, candidate);
        }

        var playback = session.GetPlaybackInfo();
        var timeline = session.GetTimelineProperties();
        var controls = playback?.Controls;

        var caps = MediaCapabilities.None;
        if (controls is not null)
        {
            if (controls.IsPlayPauseToggleEnabled || controls.IsPlayEnabled || controls.IsPauseEnabled) caps |= MediaCapabilities.PlayPause;
            if (controls.IsNextEnabled) caps |= MediaCapabilities.Next;
            if (controls.IsPreviousEnabled) caps |= MediaCapabilities.Previous;
            if (controls.IsPlaybackPositionEnabled) caps |= MediaCapabilities.Seek;
            if (controls.IsShuffleEnabled) caps |= MediaCapabilities.Shuffle;
            if (controls.IsRepeatEnabled) caps |= MediaCapabilities.Repeat;
        }

        var start = timeline?.StartTime ?? TimeSpan.Zero;
        var duration = (timeline?.EndTime ?? TimeSpan.Zero) - start;
        var position = (timeline?.Position ?? TimeSpan.Zero) - start;

        // Some players never fill LastUpdatedTime; fall back to "now".
        var updatedAt = timeline?.LastUpdatedTime ?? default;
        if (updatedAt.Year < 2000)
        {
            updatedAt = _time.GetUtcNow();
        }

        return new MediaSnapshot(
            appId,
            title,
            artist,
            album,
            Map(playback?.PlaybackStatus),
            position < TimeSpan.Zero ? TimeSpan.Zero : position,
            duration < TimeSpan.Zero ? TimeSpan.Zero : duration,
            updatedAt,
            playback?.PlaybackRate ?? 1.0,
            playback?.IsShuffleActive,
            playback?.AutoRepeatMode switch
            {
                MediaPlaybackAutoRepeatMode.Track => MediaRepeatMode.Track,
                MediaPlaybackAutoRepeatMode.List => MediaRepeatMode.List,
                MediaPlaybackAutoRepeatMode.None => MediaRepeatMode.None,
                _ => null,
            },
            caps,
            _thumbnail);
    }

    private async Task<byte[]?> ReadThumbnailAsync(Windows.Storage.Streams.IRandomAccessStreamReference? reference)
    {
        if (reference is null)
        {
            return null;
        }

        try
        {
            using var stream = await reference.OpenReadAsync().AsTask().ConfigureAwait(false);
            if (stream.Size == 0 || stream.Size > MaxThumbnailBytes)
            {
                return null;
            }

            var buffer = new Windows.Storage.Streams.Buffer((uint)stream.Size);
            var result = await stream.ReadAsync(buffer, (uint)stream.Size, Windows.Storage.Streams.InputStreamOptions.None).AsTask().ConfigureAwait(false);
            return result.ToArray();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read media thumbnail.");
            return null;
        }
    }

    private static CoreStatus Map(WinStatus? status) => status switch
    {
        WinStatus.Playing => CoreStatus.Playing,
        WinStatus.Paused => CoreStatus.Paused,
        WinStatus.Stopped => CoreStatus.Stopped,
        WinStatus.Changing => CoreStatus.Changing,
        WinStatus.Opened => CoreStatus.Paused,
        _ => CoreStatus.Closed,
    };

    // ------------------------------------------------------------------ commands

    public Task<bool> PlayPauseAsync(CancellationToken cancellationToken = default) =>
        Command(s => s.TryTogglePlayPauseAsync().AsTask(cancellationToken));

    public Task<bool> NextAsync(CancellationToken cancellationToken = default) =>
        Command(s => s.TrySkipNextAsync().AsTask(cancellationToken));

    public Task<bool> PreviousAsync(CancellationToken cancellationToken = default) =>
        Command(s => s.TrySkipPreviousAsync().AsTask(cancellationToken));

    public Task<bool> SeekAsync(TimeSpan position, CancellationToken cancellationToken = default) =>
        Command(s =>
        {
            // The API expects ticks on the session's own timeline (which may not start at zero).
            var start = s.GetTimelineProperties()?.StartTime ?? TimeSpan.Zero;
            return s.TryChangePlaybackPositionAsync((start + position).Ticks).AsTask(cancellationToken);
        });

    public Task<bool> SetShuffleAsync(bool enabled, CancellationToken cancellationToken = default) =>
        Command(s => s.TryChangeShuffleActiveAsync(enabled).AsTask(cancellationToken));

    public Task<bool> SetRepeatAsync(MediaRepeatMode mode, CancellationToken cancellationToken = default) =>
        Command(s => s.TryChangeAutoRepeatModeAsync(mode switch
        {
            MediaRepeatMode.Track => MediaPlaybackAutoRepeatMode.Track,
            MediaRepeatMode.List => MediaPlaybackAutoRepeatMode.List,
            _ => MediaPlaybackAutoRepeatMode.None,
        }).AsTask(cancellationToken));

    private async Task<bool> Command(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> action)
    {
        var session = _session;
        if (session is null)
        {
            return false;
        }

        try
        {
            return await action(session).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Media command rejected by the session.");
            return false;
        }
    }

    public ValueTask DisposeAsync()
    {
        if (_session is not null)
        {
            _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            _session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            _session.TimelinePropertiesChanged -= OnTimelineChanged;
            _session = null;
        }

        _manager = null;
        _refreshLock.Dispose();
        return ValueTask.CompletedTask;
    }
}
