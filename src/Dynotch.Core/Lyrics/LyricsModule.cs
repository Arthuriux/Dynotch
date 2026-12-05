using Dynotch.Core.Abstractions;
using Dynotch.Core.Media;
using Dynotch.Core.Modules;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;

namespace Dynotch.Core.Lyrics;

public enum LyricsState { Off, Idle, Loading, Found, NotFound }

/// <summary>
/// Finds the lyrics of what is playing (spec §9). Runs only on track changes (no polling): providers are tried in
/// order (local files first, then the online provider if the user enabled it) and the result is cached per track.
/// A failing provider is logged and skipped; the player keeps working (spec §50).
/// </summary>
public sealed class LyricsModule : IIslandModule, IDisposable
{
    public const string ModuleId = "dynotch.lyrics";
    private const int CacheSize = 30;

    private readonly IMediaProvider _media;
    private readonly IReadOnlyList<ILyricsProvider> _providers;
    private readonly SettingsService _settings;
    private readonly ILogger<LyricsModule>? _log;
    private readonly Dictionary<string, LyricsDocument?> _cache = [];
    private readonly Queue<string> _cacheOrder = new();
    private readonly Lock _gate = new();
    private CancellationTokenSource? _lookup;
    private string? _trackKey;

    public LyricsModule(IMediaProvider media, IEnumerable<ILyricsProvider> providers, SettingsService settings, ILogger<LyricsModule>? log = null)
    {
        _media = media;
        _providers = providers.ToList();
        _settings = settings;
        _log = log;
    }

    public string Id => ModuleId;

    public LyricsState State { get; private set; } = LyricsState.Idle;

    public LyricsDocument? Current { get; private set; }

    /// <summary>Raised (on a background thread) when <see cref="State"/> or <see cref="Current"/> change.</summary>
    public event EventHandler? Changed;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _media.Changed += OnMediaChanged;
        _settings.Changed += OnSettingsChanged;
        OnMediaChanged(this, _media.Current);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Dispose();
        return Task.CompletedTask;
    }

    /// <summary>Looks the current track up again, skipping the cache (after adding an .lrc file, for example).</summary>
    public void Reload()
    {
        lock (_gate)
        {
            _cache.Clear();
            _cacheOrder.Clear();
            _trackKey = null;
        }

        OnMediaChanged(this, _media.Current);
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        var before = e.Previous.Lyrics;
        var after = e.Current.Lyrics;
        if (before.Enabled != after.Enabled || before.OnlineProvider != after.OnlineProvider || before.LocalFolder != after.LocalFolder)
        {
            Reload();
        }
    }

    private void OnMediaChanged(object? sender, MediaSnapshot? snapshot)
    {
        var settings = _settings.Current.Lyrics;
        CancellationTokenSource lookup;
        LyricsQuery query;
        string key;
        lock (_gate)
        {
            if (!settings.Enabled)
            {
                _trackKey = null;
                CancelLookup();
                Publish(LyricsState.Off, null);
                return;
            }

            if (snapshot is null || string.IsNullOrWhiteSpace(snapshot.Title))
            {
                _trackKey = null;
                CancelLookup();
                Publish(LyricsState.Idle, null);
                return;
            }

            key = snapshot.TrackKey;
            if (key == _trackKey)
            {
                return; // same track (position or play state changed)
            }

            _trackKey = key;
            CancelLookup();
            if (_cache.TryGetValue(key, out var cached))
            {
                Publish(cached is null ? LyricsState.NotFound : LyricsState.Found, cached);
                return;
            }

            Publish(LyricsState.Loading, null);
            lookup = _lookup = new CancellationTokenSource();
            query = LyricsTitleCleaner.Clean(new LyricsQuery(snapshot.Title!, snapshot.Artist, snapshot.Album, snapshot.Duration));
        }

        _ = LookupAsync(key, query, settings.OnlineProvider, lookup.Token);
    }

    private async Task LookupAsync(string key, LyricsQuery query, bool allowOnline, CancellationToken token)
    {
        LyricsDocument? found = null;
        foreach (var provider in _providers)
        {
            if (provider.IsOnline && !allowOnline)
            {
                continue;
            }

            try
            {
                found = await provider.FindAsync(query, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Network errors, unreadable files… the next provider may still have them.
                _log?.LogWarning("Lyrics provider {Provider} failed: {Error}", provider.Id, ex.GetType().Name);
            }

            if (found is not null)
            {
                break;
            }
        }

        lock (_gate)
        {
            if (token.IsCancellationRequested || _trackKey != key)
            {
                return;
            }

            _cache[key] = found;
            _cacheOrder.Enqueue(key);
            while (_cacheOrder.Count > CacheSize)
            {
                _cache.Remove(_cacheOrder.Dequeue());
            }

            Publish(found is null ? LyricsState.NotFound : LyricsState.Found, found);
        }
    }

    private void CancelLookup()
    {
        _lookup?.Cancel();
        _lookup?.Dispose();
        _lookup = null;
    }

    private void Publish(LyricsState state, LyricsDocument? document)
    {
        if (State == state && ReferenceEquals(Current, document))
        {
            return;
        }

        State = state;
        Current = document;
        _log?.LogInformation("Lyrics {State} ({Source}, {Lines} lines, synced: {Synced}).", state, document?.Source ?? "-", document?.Lines.Count ?? 0, document?.Synced ?? false);
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _log?.LogError(ex, "Lyrics change handler failed.");
        }
    }

    public void Dispose()
    {
        _media.Changed -= OnMediaChanged;
        _settings.Changed -= OnSettingsChanged;
        lock (_gate)
        {
            CancelLookup();
        }
    }
}
