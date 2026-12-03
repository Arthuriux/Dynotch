using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Settings;

public sealed class SettingsChangedEventArgs(AppSettings previous, AppSettings current) : EventArgs
{
    public AppSettings Previous { get; } = previous;
    public AppSettings Current { get; } = current;
}

/// <summary>
/// Owns the current <see cref="AppSettings"/> snapshot, validates updates and persists them with a debounce
/// so dragging a slider does not hammer the database.
/// </summary>
public sealed class SettingsService : IAsyncDisposable
{
    public static readonly TimeSpan DefaultSaveDelay = TimeSpan.FromMilliseconds(500);

    private readonly ISettingsStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TimeSpan _saveDelay;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    private AppSettings _current = SettingsNormalizer.Normalize(null);
    private ITimer? _saveTimer;
    private bool _dirty;

    public SettingsService(ISettingsStore store, TimeProvider? timeProvider = null, ILogger<SettingsService>? logger = null, TimeSpan? saveDelay = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _time = timeProvider ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _saveDelay = saveDelay ?? DefaultSaveDelay;
    }

    /// <summary>Raised synchronously on the thread that called <see cref="Update"/>.</summary>
    public event EventHandler<SettingsChangedEventArgs>? Changed;

    public AppSettings Current
    {
        get { lock (_gate) { return _current; } }
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        string? json = null;
        try
        {
            json = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to load settings; using defaults.");
        }

        var loaded = SettingsSerializer.Deserialize(json, out var valid);
        if (json is not null && !valid)
        {
            _logger.LogWarning("Stored settings were invalid and have been reset to defaults.");
        }

        lock (_gate)
        {
            _current = loaded;
        }
    }

    /// <summary>Applies a change. The result is normalized, published and saved after a short delay.</summary>
    public AppSettings Update(Func<AppSettings, AppSettings> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        AppSettings previous, next;
        lock (_gate)
        {
            previous = _current;
            next = SettingsNormalizer.Normalize(mutate(previous));
            if (next == previous)
            {
                return previous;
            }

            _current = next;
            _dirty = true;
            _saveTimer?.Dispose();
            _saveTimer = _time.CreateTimer(_ => _ = SafeFlushAsync(), null, _saveDelay, Timeout.InfiniteTimeSpan);
        }

        Changed?.Invoke(this, new SettingsChangedEventArgs(previous, next));
        return next;
    }

    /// <summary>Restores defaults, keeping first-run state.</summary>
    public AppSettings ResetToDefaults() =>
        Update(s => new AppSettings { General = new GeneralSettings { FirstRunCompleted = s.General.FirstRunCompleted } });

    /// <summary>Writes pending changes now.</summary>
    private int _disposed;

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        await _saveLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            AppSettings snapshot;
            lock (_gate)
            {
                if (!_dirty)
                {
                    return;
                }

                _dirty = false;
                _saveTimer?.Dispose();
                _saveTimer = null;
                snapshot = _current;
            }

            try
            {
                await _store.SaveAsync(SettingsSerializer.Serialize(snapshot), cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                lock (_gate) { _dirty = true; }
                throw;
            }
        }
        finally
        {
            _saveLock.Release();
        }
    }

    public string Export() => SettingsSerializer.Serialize(Current);

    /// <summary>Imports a JSON document. Returns false when it is not valid settings.</summary>
    public bool Import(string json)
    {
        var parsed = SettingsSerializer.Deserialize(json, out var valid);
        if (!valid)
        {
            return false;
        }

        Update(_ => parsed);
        return true;
    }

    private async Task SafeFlushAsync()
    {
        try
        {
            await FlushAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save settings.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        // The app disposes it explicitly and again through the service provider: only the first call works.
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        try
        {
            await FlushAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save settings on shutdown.");
        }

        lock (_gate)
        {
            _saveTimer?.Dispose();
        }

        _saveLock.Dispose();
    }
}
