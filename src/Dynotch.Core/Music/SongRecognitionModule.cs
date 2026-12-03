using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Media;
using Dynotch.Core.Modules;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Music;

/// <summary>Payload of the "song identified" activity (tapping it opens the songs window).</summary>
public sealed record SongPayload(RecognizedSong Song);

/// <summary>
/// "Identify song" (spec §10). With an online provider enabled by the user, a few seconds of the PC's audio are sent
/// to it. Without one, Dynotch can still name what a media app reports through Windows (no audio leaves the PC).
/// Recognized songs go to a local history that the user can clear.
/// </summary>
public sealed class SongRecognitionModule : IIslandModule
{
    public const string ModuleId = "dynotch.music";
    public const string ActivityId = "dynotch.music";
    public static readonly TimeSpan ResultDuration = TimeSpan.FromSeconds(8);
    public const int MaxHistory = 200;

    private readonly IReadOnlyList<IMusicRecognitionProvider> _providers;
    private readonly ILoopbackSampler _sampler;
    private readonly ISongHistoryStore _store;
    private readonly Func<MediaSnapshot?> _media;
    private readonly IslandStateMachine _states;
    private readonly SettingsService _settings;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private List<RecognizedSong> _history = [];
    private int _busy;

    public SongRecognitionModule(IEnumerable<IMusicRecognitionProvider> providers, ILoopbackSampler sampler, ISongHistoryStore store,
        Func<MediaSnapshot?> media, IslandStateMachine states, SettingsService settings, TimeProvider? time = null,
        ILogger<SongRecognitionModule>? logger = null)
    {
        _providers = (providers ?? throw new ArgumentNullException(nameof(providers))).ToArray();
        _sampler = sampler ?? throw new ArgumentNullException(nameof(sampler));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _media = media ?? throw new ArgumentNullException(nameof(media));
        _states = states ?? throw new ArgumentNullException(nameof(states));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Id => ModuleId;

    public IReadOnlyList<IMusicRecognitionProvider> Providers => _providers;

    public bool IsBusy => Volatile.Read(ref _busy) == 1;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<RecognizedSong> History
    {
        get { lock (_gate) { return _history.ToArray(); } }
    }

    /// <summary>The last identified song (also when history is off).</summary>
    public RecognizedSong? Last { get; private set; }

    public event EventHandler? HistoryChanged;

    public event EventHandler<RecognizedSong>? Recognized;

    /// <summary>The online provider the user enabled and configured, if any.</summary>
    public IMusicRecognitionProvider? ActiveProvider
    {
        get
        {
            var id = _settings.Current.Music.OnlineProvider;
            return string.IsNullOrEmpty(id) ? null : _providers.FirstOrDefault(p => p.Id == id && p.IsConfigured);
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var stored = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _history = stored.OrderByDescending(s => s.RecognizedAt).Take(MaxHistory).ToList();
        }

        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Identifies what is playing. Returns null when nothing was identified (the island says why).</summary>
    public async Task<RecognizedSong?> IdentifyAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1)
        {
            return null;
        }

        try
        {
            var settings = _settings.Current.Music;
            var provider = ActiveProvider;
            RecognitionOutcome outcome;

            if (provider is not null)
            {
                var seconds = Math.Clamp(settings.ListenSeconds, 5, 20);
                Show(Loc.Get("Music_Listening"), Loc.Format("Music_ListeningDetail", provider.ServiceName), "",
                    IslandPriority.High, TimeSpan.FromSeconds(seconds + 15), new CountdownPayload(_time.GetUtcNow().AddSeconds(seconds)));
                var clip = await _sampler.CaptureAsync(TimeSpan.FromSeconds(seconds), cancellationToken).ConfigureAwait(false);
                if (clip.IsSilent)
                {
                    Show(Loc.Get("Music_NotFound"), Loc.Get("Music_Silence"), "");
                    return null;
                }

                Show(Loc.Get("Music_Searching"), provider.ServiceName, "", IslandPriority.High, TimeSpan.FromSeconds(30));
                outcome = await provider.IdentifyAsync(clip, cancellationToken).ConfigureAwait(false);
            }
            else if (settings.UseMediaSession && FromMediaSession() is { } local)
            {
                outcome = new RecognitionOutcome(RecognitionStatus.Found, local);
            }
            else
            {
                Show(Loc.Get("Music_NotFound"), Loc.Get(settings.UseMediaSession ? "Music_NoSource" : "Music_NoProvider"), "");
                return null;
            }

            switch (outcome.Status)
            {
                case RecognitionStatus.Found when outcome.Song is { } song:
                    await RememberAsync(song).ConfigureAwait(false);
                    _states.Post(new IslandActivity
                    {
                        Id = ActivityId,
                        Kind = IslandActivityKind.Media,
                        Priority = IslandPriority.Normal,
                        Duration = ResultDuration,
                        RequestsPeek = true,
                        Glyph = "",
                        Title = song.Title,
                        Subtitle = $"{song.Artist} · {Loc.Get("Music_Identified")}",
                        Payload = new SongPayload(song),
                    });
                    Recognized?.Invoke(this, song);
                    return song;
                case RecognitionStatus.Failed:
                    _logger.LogWarning("Song recognition failed: {Error}", outcome.Error);
                    Show(Loc.Get("Music_NotFound"), Loc.Get("Music_ServiceError"), "");
                    return null;
                default:
                    Show(Loc.Get("Music_NotFound"), Loc.Get("Music_NoMatch"), "");
                    return null;
            }
        }
        catch (OperationCanceledException)
        {
            _states.Dismiss(ActivityId);
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Song recognition failed.");
            Show(Loc.Get("Music_NotFound"), Loc.Get("Music_ServiceError"), "");
            return null;
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    public async Task DeleteAsync(string id)
    {
        lock (_gate)
        {
            _history.RemoveAll(s => s.Id == id);
        }

        await SafeAsync(() => _store.DeleteAsync(id)).ConfigureAwait(false);
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task ClearAsync()
    {
        lock (_gate)
        {
            _history.Clear();
        }

        await SafeAsync(() => _store.ClearAsync()).ConfigureAwait(false);
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>What a media app reports through Windows (no audio analysis, works offline).</summary>
    private RecognizedSong? FromMediaSession()
    {
        var media = _media();
        // Playing or paused in a player (what the island is showing); not closed or stopped sessions.
        if (media is not { Status: MediaPlaybackStatus.Playing or MediaPlaybackStatus.Paused or MediaPlaybackStatus.Changing }
            || string.IsNullOrWhiteSpace(media.Title))
        {
            return null;
        }

        return new RecognizedSong
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = media.Title.Trim(),
            Artist = string.IsNullOrWhiteSpace(media.Artist) ? "—" : media.Artist.Trim(),
            Album = string.IsNullOrWhiteSpace(media.Album) ? null : media.Album.Trim(),
            Service = Loc.Format("Music_FromApp", MediaAppNames.Friendly(media.SourceAppId)),
            RecognizedAt = _time.GetUtcNow(),
        };
    }

    private async Task RememberAsync(RecognizedSong song)
    {
        Last = song;
        if (!_settings.Current.Music.KeepHistory)
        {
            HistoryChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        lock (_gate)
        {
            _history.Insert(0, song);
            if (_history.Count > MaxHistory)
            {
                _history.RemoveRange(MaxHistory, _history.Count - MaxHistory);
            }
        }

        await SafeAsync(() => _store.AddAsync(song)).ConfigureAwait(false);
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Show(string title, string subtitle, string glyph, IslandPriority priority = IslandPriority.Normal,
        TimeSpan? duration = null, object? payload = null) =>
        _states.Post(new IslandActivity
        {
            Id = ActivityId,
            Kind = IslandActivityKind.Media,
            Priority = priority,
            Duration = duration ?? TimeSpan.FromSeconds(5),
            RequestsPeek = true,
            Glyph = glyph,
            Title = title,
            Subtitle = subtitle,
            Payload = payload,
        });

    private async Task SafeAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Song history could not be saved.");
        }
    }
}
