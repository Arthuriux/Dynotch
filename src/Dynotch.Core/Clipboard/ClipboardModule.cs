using Dynotch.Core.Abstractions;
using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Modules;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Clipboard;

/// <summary>
/// Local clipboard history: captures what the user copies, de-duplicates it, keeps pinned items, persists according to
/// the settings and exposes the commands of the island's clipboard view.
/// </summary>
public sealed class ClipboardModule : IIslandModule, IDisposable
{
    public const string ModuleId = "dynotch.clipboard";
    public const string ActivityId = "dynotch.clipboard";
    public static readonly TimeSpan ActivityDuration = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(750);

    private readonly IClipboardProvider _provider;
    private readonly IClipboardStore _store;
    private readonly IClipboardImageStore _images;
    private readonly IslandStateMachine _states;
    private readonly SettingsService _settings;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _captureLock = new(1, 1);
    private readonly object _saveGate = new();

    private ITimer? _saveTimer;
    private bool _listening;
    private string? _echoHash;

    public ClipboardModule(IClipboardProvider provider, IClipboardStore store, IClipboardImageStore images,
        IslandStateMachine states, SettingsService settings, TimeProvider? time = null, ILogger<ClipboardModule>? logger = null)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _images = images ?? throw new ArgumentNullException(nameof(images));
        _states = states ?? throw new ArgumentNullException(nameof(states));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        History = new ClipboardHistory(settings.Current.Clipboard.Limit);
    }

    public string Id => ModuleId;

    public ClipboardHistory History { get; }

    /// <summary>The user asked to open an entry (URL, file or image); the UI layer performs it.</summary>
    public event EventHandler<ClipboardEntry>? OpenRequested;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var settings = _settings.Current.Clipboard;
        var stored = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
        var restore = settings.KeepHistory ? stored : stored.Where(e => e.IsPinned).ToArray();
        foreach (var evicted in History.Load(restore))
        {
            _images.Delete(evicted.ImagePath);
        }

        // Remove image files that no entry references (e.g. after a crash or a disabled "keep history").
        _images.DeleteAllExcept(History.Items.Select(e => e.ImagePath).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase));
        if (restore.Count != stored.Count)
        {
            ScheduleSave();
        }

        _settings.Changed += OnSettingsChanged;
        if (settings.Enabled)
        {
            await StartListeningAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _settings.Changed -= OnSettingsChanged;
        await StopListeningAsync(cancellationToken).ConfigureAwait(false);
        await FlushAsync(cancellationToken).ConfigureAwait(false);

        if (!_settings.Current.Clipboard.KeepHistory)
        {
            foreach (var e in History.Items.Where(e => !e.IsPinned))
            {
                _images.Delete(e.ImagePath);
            }
        }
    }

    private async Task StartListeningAsync(CancellationToken cancellationToken)
    {
        if (_listening)
        {
            return;
        }

        _provider.Captured += OnCaptured;
        await _provider.StartAsync(cancellationToken).ConfigureAwait(false);
        _listening = true;
    }

    private async Task StopListeningAsync(CancellationToken cancellationToken)
    {
        _provider.Captured -= OnCaptured;
        if (_listening)
        {
            await _provider.StopAsync(cancellationToken).ConfigureAwait(false);
        }

        _listening = false;
    }

    // ------------------------------------------------------------------ capture

    private async void OnCaptured(object? sender, ClipboardCapture capture)
    {
        try
        {
            await ProcessAsync(capture).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to store clipboard content.");
        }
    }

    internal async Task ProcessAsync(ClipboardCapture capture)
    {
        var settings = _settings.Current.Clipboard;
        if (!settings.Enabled
            || (capture.Kind == ClipboardItemKind.Image && !settings.CaptureImages)
            || (capture.Kind == ClipboardItemKind.Files && !settings.CaptureFiles))
        {
            return;
        }

        await _captureLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var entry = ClipboardClassifier.Create(capture, Guid.NewGuid().ToString("N"), _time.GetUtcNow());
            if (entry is null)
            {
                return;
            }

            // Only write a new image file when the content is not already in the history.
            if (entry.Kind == ClipboardItemKind.Image && !History.ContainsHash(entry.Hash))
            {
                entry = entry with { ImagePath = await _images.SaveAsync(entry.Id, capture.ImagePng!).ConfigureAwait(false) };
            }

            var (stored, _, evicted) = History.Add(entry);
            foreach (var e in evicted)
            {
                _images.Delete(e.ImagePath);
            }

            ScheduleSave();

            // Our own "copy again" comes back through the listener: reorder silently.
            var isEcho = Interlocked.Exchange(ref _echoHash, null) == stored.Hash;
            if (!isEcho)
            {
                _states.Post(new IslandActivity
                {
                    Id = ActivityId,
                    Kind = IslandActivityKind.Clipboard,
                    Priority = IslandPriority.Normal,
                    Duration = ActivityDuration,
                    RequestsPeek = settings.PeekOnCopy,
                    Title = Loc.Get("Clip_Copied"),
                    Subtitle = Describe(stored),
                    Payload = stored,
                });
            }
        }
        finally
        {
            _captureLock.Release();
        }
    }

    public static string Describe(ClipboardEntry e) => e.Kind switch
    {
        ClipboardItemKind.Image => Loc.Format("Clip_ImageSize", e.ImageWidth, e.ImageHeight),
        ClipboardItemKind.Files when e.FilePaths is { Count: > 1 } files => Loc.Format("Clip_FilesCount", files.Count),
        _ => e.Preview(80),
    };

    // ------------------------------------------------------------------ commands

    /// <summary>Puts an entry back on the clipboard (and moves it to the top).</summary>
    public async Task<bool> CopyAsync(string id)
    {
        var entry = History.Get(id);
        if (entry is null)
        {
            return false;
        }

        Volatile.Write(ref _echoHash, entry.Hash);
        try
        {
            var ok = await _provider.SetAsync(entry).ConfigureAwait(false);
            if (!ok)
            {
                Volatile.Write(ref _echoHash, null);
            }

            return ok;
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _echoHash, null);
            _logger.LogWarning(ex, "Could not copy the entry back to the clipboard.");
            return false;
        }
    }

    public void SetPinned(string id, bool pinned)
    {
        if (History.SetPinned(id, pinned) is not null)
        {
            ScheduleSave();
        }
    }

    public void Delete(string id)
    {
        if (History.Remove(id) is { } removed)
        {
            _images.Delete(removed.ImagePath);
            ScheduleSave();
        }
    }

    /// <summary>Clears the history (pinned items are kept unless <paramref name="includePinned"/>).</summary>
    public void Clear(bool includePinned = false)
    {
        foreach (var e in History.Clear(keepPinned: !includePinned))
        {
            _images.Delete(e.ImagePath);
        }

        _states.Dismiss(ActivityId);
        ScheduleSave();
    }

    public void Open(string id)
    {
        if (History.Get(id) is { } entry && entry.Kind != ClipboardItemKind.Text)
        {
            OpenRequested?.Invoke(this, entry);
        }
    }

    // ------------------------------------------------------------------ settings & persistence

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        var before = e.Previous.Clipboard;
        var after = e.Current.Clipboard;
        if (before == after)
        {
            return;
        }

        if (before.Limit != after.Limit)
        {
            foreach (var evicted in History.SetLimit(after.Limit))
            {
                _images.Delete(evicted.ImagePath);
            }
        }

        if (before.Enabled != after.Enabled)
        {
            _ = SafeAsync(after.Enabled ? StartListeningAsync : StopListeningAsync);
        }

        ScheduleSave();
    }

    private async Task SafeAsync(Func<CancellationToken, Task> action)
    {
        try
        {
            await action(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Clipboard listener state change failed.");
        }
    }

    private void ScheduleSave()
    {
        lock (_saveGate)
        {
            _saveTimer?.Dispose();
            _saveTimer = _time.CreateTimer(_ => _ = SafeFlushAsync(), null, SaveDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task SafeFlushAsync()
    {
        try
        {
            await FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save the clipboard history.");
        }
    }

    /// <summary>Writes what must survive a restart: everything (keep history) or only pinned items.</summary>
    public Task FlushAsync(CancellationToken cancellationToken = default)
    {
        lock (_saveGate)
        {
            _saveTimer?.Dispose();
            _saveTimer = null;
        }

        var keepAll = _settings.Current.Clipboard.KeepHistory;
        var persist = History.Items.Where(e => keepAll || e.IsPinned).ToArray();
        return _store.ReplaceAllAsync(persist, cancellationToken);
    }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        _provider.Captured -= OnCaptured;
        lock (_saveGate)
        {
            _saveTimer?.Dispose();
        }
    }
}
