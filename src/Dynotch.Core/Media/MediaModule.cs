using Dynotch.Core.Abstractions;
using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Modules;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Media;

/// <summary>
/// Bridges the system media session to the island: posts a <see cref="IslandActivityKind.Media"/> activity,
/// peeks on song changes and exposes the playback commands used by the UI.
/// </summary>
/// <remarks>
/// Timeline updates are filtered: the UI extrapolates the position itself, so the activity is only re-posted
/// when something visible changes (track, status, capabilities, art) or the position jumps (a seek).
/// </remarks>
public sealed class MediaModule : IIslandModule, IDisposable
{
    public const string ActivityId = "dynotch.media";
    public const string ModuleId = "dynotch.media";

    /// <summary>Position drift tolerated before a timeline update is treated as a seek.</summary>
    internal static readonly TimeSpan SeekTolerance = TimeSpan.FromSeconds(1.5);

    public static readonly TimeSpan SkipInterval = TimeSpan.FromSeconds(10);

    private readonly IMediaProvider _provider;
    private readonly IslandStateMachine _states;
    private readonly SettingsService _settings;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly object _gate = new();

    private MediaSnapshot? _posted;
    private bool _started;

    public MediaModule(IMediaProvider provider, IslandStateMachine states, SettingsService settings, TimeProvider? time = null, ILogger<MediaModule>? logger = null)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _states = states ?? throw new ArgumentNullException(nameof(states));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Id => ModuleId;

    /// <summary>Latest snapshot from the provider (may be newer than the posted one).</summary>
    public MediaSnapshot? Current => _provider.Current;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _provider.Changed += OnProviderChanged;
        _settings.Changed += OnSettingsChanged;
        await _provider.StartAsync(cancellationToken).ConfigureAwait(false);
        _started = true;
        Evaluate(_provider.Current);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Detach();
        _states.Dismiss(ActivityId);
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ commands

    public Task<bool> PlayPauseAsync() => Run(p => p.PlayPauseAsync());

    public Task<bool> NextAsync() => Run(p => p.NextAsync());

    public Task<bool> PreviousAsync() => Run(p => p.PreviousAsync());

    public Task<bool> SeekAsync(TimeSpan position) => Run(p => p.SeekAsync(position < TimeSpan.Zero ? TimeSpan.Zero : position));

    /// <summary>Jumps forward/backward relative to the estimated current position.</summary>
    public Task<bool> SkipAsync(TimeSpan delta)
    {
        var snapshot = _provider.Current;
        if (snapshot is null || !snapshot.Can(MediaCapabilities.Seek))
        {
            return Task.FromResult(false);
        }

        var target = snapshot.EstimatePosition(_time.GetUtcNow()) + delta;
        if (snapshot.HasTimeline && target > snapshot.Duration)
        {
            target = snapshot.Duration;
        }

        return SeekAsync(target);
    }

    public Task<bool> ToggleShuffleAsync()
    {
        var snapshot = _provider.Current;
        return snapshot is null ? Task.FromResult(false) : Run(p => p.SetShuffleAsync(!(snapshot.Shuffle ?? false)));
    }

    /// <summary>None → List → Track → None.</summary>
    public Task<bool> CycleRepeatAsync()
    {
        var snapshot = _provider.Current;
        if (snapshot is null)
        {
            return Task.FromResult(false);
        }

        return Run(p => p.SetRepeatAsync(NextRepeat(snapshot.Repeat ?? MediaRepeatMode.None)));
    }

    public static MediaRepeatMode NextRepeat(MediaRepeatMode mode) => mode switch
    {
        MediaRepeatMode.None => MediaRepeatMode.List,
        MediaRepeatMode.List => MediaRepeatMode.Track,
        _ => MediaRepeatMode.None,
    };

    private async Task<bool> Run(Func<IMediaProvider, Task<bool>> command)
    {
        try
        {
            return await command(_provider).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Media command failed.");
            return false;
        }
    }

    // ------------------------------------------------------------------ state

    private void OnProviderChanged(object? sender, MediaSnapshot? snapshot)
    {
        try
        {
            Evaluate(snapshot);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process media update.");
        }
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Media != e.Current.Media && _started)
        {
            lock (_gate)
            {
                _posted = null; // force a fresh post (or dismissal)
            }

            Evaluate(_provider.Current);
        }
    }

    internal void Evaluate(MediaSnapshot? snapshot)
    {
        var settings = _settings.Current.Media;
        IslandActivity? toPost = null;
        var dismiss = false;

        lock (_gate)
        {
            if (!settings.Enabled || snapshot is null || !IsPresentable(snapshot))
            {
                dismiss = _posted is not null || _states.IsActive(ActivityId);
                _posted = null;
            }
            else
            {
                var trackChanged = _posted is null || _posted.TrackKey != snapshot.TrackKey;
                if (trackChanged || IsSignificant(_posted!, snapshot))
                {
                    var peek = trackChanged && settings.PeekOnTrackChange && snapshot.IsPlaying;
                    toPost = new IslandActivity
                    {
                        Id = ActivityId,
                        Kind = IslandActivityKind.Media,
                        Priority = IslandPriority.Normal,
                        RequestsPeek = peek,
                        Title = string.IsNullOrWhiteSpace(snapshot.Title) ? Loc.Get("Media_UnknownTitle") : snapshot.Title,
                        Subtitle = string.IsNullOrWhiteSpace(snapshot.Artist) ? snapshot.AppDisplayName : snapshot.Artist,
                        Payload = settings.ShowAlbumArt ? snapshot : snapshot with { Thumbnail = null },
                    };
                    _posted = snapshot;
                }
            }
        }

        if (dismiss)
        {
            _states.Dismiss(ActivityId);
        }
        else if (toPost is not null)
        {
            _states.Post(toPost);
        }
    }

    /// <summary>A session worth showing: playing/paused/changing with something to display.</summary>
    internal static bool IsPresentable(MediaSnapshot s) =>
        s.Status is MediaPlaybackStatus.Playing or MediaPlaybackStatus.Paused or MediaPlaybackStatus.Changing
        && (!string.IsNullOrWhiteSpace(s.Title) || !string.IsNullOrWhiteSpace(s.Artist));

    internal bool IsSignificant(MediaSnapshot posted, MediaSnapshot next)
    {
        if (posted.Status != next.Status
            || posted.Capabilities != next.Capabilities
            || posted.Shuffle != next.Shuffle
            || posted.Repeat != next.Repeat
            || posted.Duration != next.Duration
            || !ReferenceEquals(posted.Thumbnail, next.Thumbnail)) // providers keep the same instance when art is unchanged
        {
            return true;
        }

        // Compare where the posted snapshot thinks we are with where the player says we are.
        var now = _time.GetUtcNow();
        var drift = posted.EstimatePosition(now) - next.EstimatePosition(now);
        return drift.Duration() > SeekTolerance;
    }

    private void Detach()
    {
        _provider.Changed -= OnProviderChanged;
        _settings.Changed -= OnSettingsChanged;
        _started = false;
    }

    public void Dispose() => Detach();
}
