using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Widgets;

/// <summary>Persistence of widget layouts (SQLite table <c>WidgetLayouts</c> in production).</summary>
public interface IWidgetLayoutStore
{
    Task<string?> LoadAsync(string name, CancellationToken cancellationToken = default);

    Task SaveAsync(string name, string json, CancellationToken cancellationToken = default);
}

/// <summary>Owns the current <see cref="WidgetLayout"/>: validates edits, raises <see cref="Changed"/>, saves with a debounce.</summary>
public sealed class WidgetLayoutService : IAsyncDisposable
{
    public const string PanelLayoutName = "panel";
    public static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(500);

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly IWidgetLayoutStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private WidgetLayout _current;
    private ITimer? _saveTimer;
    private bool _dirty;

    public WidgetLayoutService(IWidgetLayoutStore store, WidgetRegistry registry, TimeProvider? time = null, ILogger<WidgetLayoutService>? logger = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        Registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _current = WidgetLayout.Default.Normalize(registry);
    }

    public WidgetRegistry Registry { get; }

    /// <summary>Raised (on the caller's thread) after every effective change.</summary>
    public event EventHandler? Changed;

    public WidgetLayout Current
    {
        get { lock (_gate) { return _current; } }
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var json = await _store.LoadAsync(PanelLayoutName, cancellationToken).ConfigureAwait(false);
            if (Deserialize(json) is { } layout)
            {
                lock (_gate) { _current = layout.Normalize(Registry); }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Widget layout could not be loaded; using the default.");
        }
    }

    public WidgetLayout Update(Func<WidgetLayout, WidgetLayout> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        WidgetLayout next;
        lock (_gate)
        {
            next = change(_current).Normalize(Registry);
            _current = next;
            _dirty = true;
            _saveTimer?.Dispose();
            _saveTimer = _time.CreateTimer(_ => _ = SafeFlushAsync(), null, SaveDelay, Timeout.InfiniteTimeSpan);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return next;
    }

    public WidgetLayout ResetToDefault() => Update(_ => WidgetLayout.Default);

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        string json;
        lock (_gate)
        {
            if (!_dirty)
            {
                return;
            }

            _dirty = false;
            _saveTimer?.Dispose();
            _saveTimer = null;
            json = Serialize(_current);
        }

        await _store.SaveAsync(PanelLayoutName, json, cancellationToken).ConfigureAwait(false);
    }

    private async Task SafeFlushAsync()
    {
        try
        {
            await FlushAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save the widget layout.");
        }
    }

    public static string Serialize(WidgetLayout layout) => JsonSerializer.Serialize(layout, Json);

    public static WidgetLayout? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<WidgetLayout>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await FlushAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save the widget layout on shutdown.");
        }

        lock (_gate)
        {
            _saveTimer?.Dispose();
        }
    }
}
