using Dynotch.Core.Islands;
using Dynotch.Core.Localization;
using Dynotch.Core.Modules;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.FileTray;

/// <summary>
/// Temporary shelf for files dropped on the island. Items are references to the original files (nothing is copied);
/// they live while Dynotch runs, or across sessions when the user opts in.
/// </summary>
public sealed class FileTrayModule : IIslandModule, IDisposable
{
    public const string ModuleId = "dynotch.filetray";
    public const string ActivityId = "dynotch.filetray";
    public static readonly TimeSpan ActivityDuration = TimeSpan.FromSeconds(3);

    private readonly IFileTrayStore _store;
    private readonly IFileProbe _probe;
    private readonly IslandStateMachine _states;
    private readonly SettingsService _settings;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    public FileTrayModule(IFileTrayStore store, IFileProbe probe, IslandStateMachine states, SettingsService settings,
        TimeProvider? time = null, ILogger<FileTrayModule>? logger = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _states = states ?? throw new ArgumentNullException(nameof(states));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Id => ModuleId;

    public TrayCollection Tray { get; } = new();

    public bool AcceptsDrops => _settings.Current.FileTray.Enabled;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_settings.Current.FileTray.KeepBetweenSessions)
        {
            var stored = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            Tray.Add(stored.OrderBy(s => s.AddedAt).Select(s => Probe(s.Path, s.AddedAt)).OfType<TrayItem>());
        }
        else
        {
            await _store.ReplaceAllAsync([], cancellationToken).ConfigureAwait(false); // nothing should linger on disk
        }

        _settings.Changed += OnSettingsChanged;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _settings.Changed -= OnSettingsChanged;
        await SaveAsync().ConfigureAwait(false);
    }

    /// <summary>Adds dropped paths. Missing/inaccessible paths are ignored. Returns what was added.</summary>
    public IReadOnlyList<TrayItem> AddPaths(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (!AcceptsDrops)
        {
            return [];
        }

        var now = _time.GetUtcNow();
        var items = paths
            .Where(p => !string.IsNullOrWhiteSpace(p) && System.IO.Path.IsPathFullyQualified(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(p => Probe(p, now))
            .OfType<TrayItem>()
            .ToArray();

        var added = Tray.Add(items);
        if (added.Count > 0)
        {
            _states.Post(new IslandActivity
            {
                Id = ActivityId,
                Kind = IslandActivityKind.FileDrop,
                Priority = IslandPriority.Normal,
                Duration = ActivityDuration,
                RequestsPeek = true,
                Title = added.Count == 1 ? Loc.Get("Shelf_SavedOne") : Loc.Format("Shelf_SavedMany", added.Count),
                Subtitle = added.Count == 1 ? added[0].Name : string.Join(", ", added.Take(3).Select(a => a.Name)),
                Payload = added,
            });
            _ = SaveAsync();
        }

        return added;
    }

    public void Remove(string path)
    {
        if (Tray.Remove(path))
        {
            _ = SaveAsync();
        }
    }

    public void Clear()
    {
        Tray.Clear();
        _states.Dismiss(ActivityId);
        _ = SaveAsync();
    }

    /// <summary>Drops items whose file was moved or deleted. Returns how many were removed.</summary>
    public int RemoveMissing()
    {
        var removed = Tray.RemoveWhere(i => !_probe.TryGetInfo(i.Path, out _, out _));
        if (removed > 0)
        {
            _ = SaveAsync();
        }

        return removed;
    }

    private TrayItem? Probe(string path, DateTimeOffset addedAt)
    {
        if (!_probe.TryGetInfo(path, out var isFolder, out var size))
        {
            return null;
        }

        var name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path));
        return new TrayItem(path, string.IsNullOrEmpty(name) ? path : name, isFolder, size, addedAt);
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.FileTray.KeepBetweenSessions != e.Current.FileTray.KeepBetweenSessions)
        {
            _ = SaveAsync();
        }
    }

    /// <summary>Persists the tray when the user opted in; otherwise keeps the store empty.</summary>
    public async Task SaveAsync()
    {
        await _saveLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var items = _settings.Current.FileTray.KeepBetweenSessions ? Tray.Items : [];
            await _store.ReplaceAllAsync(items).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save the file tray.");
        }
        finally
        {
            _saveLock.Release();
        }
    }

    public void Dispose() => _settings.Changed -= OnSettingsChanged;
}
