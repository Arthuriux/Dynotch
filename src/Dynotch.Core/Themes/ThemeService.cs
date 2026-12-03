using System.Text.Json;
using Dynotch.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Core.Themes;

/// <summary>Persistence of user themes (SQLite table <c>Themes</c>).</summary>
public interface IThemeStore
{
    Task<IReadOnlyList<string>> LoadAllAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(string id, string json, CancellationToken cancellationToken = default);

    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
}

/// <summary>
/// Built-in and custom themes, the active theme (id stored in <see cref="AppearanceSettings"/>) and a temporary
/// preview used by the editor (applied to the island without being saved).
/// </summary>
public sealed class ThemeService
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private readonly IThemeStore _store;
    private readonly SettingsService _settings;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly List<IslandTheme> _custom = [];
    private IslandTheme? _preview;

    public ThemeService(IThemeStore store, SettingsService settings, ILogger<ThemeService>? logger = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _settings.Changed += (_, e) =>
        {
            if (e.Previous.Appearance.ThemeId != e.Current.Appearance.ThemeId)
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    /// <summary>The theme to render changed (activation, preview or edit).</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<IslandTheme> Custom
    {
        get { lock (_gate) { return _custom.ToArray(); } }
    }

    public IReadOnlyList<IslandTheme> All => [.. BuiltInThemes.All, .. Custom];

    /// <summary>What the island shows: the preview when editing, otherwise the active theme.</summary>
    public IslandTheme Effective
    {
        get
        {
            lock (_gate)
            {
                return _preview ?? Active;
            }
        }
    }

    public IslandTheme Active
    {
        get
        {
            var id = _settings.Current.Appearance.ThemeId;
            lock (_gate)
            {
                return BuiltInThemes.Find(id) ?? _custom.FirstOrDefault(t => t.Id == id) ?? BuiltInThemes.Default;
            }
        }
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var stored = await _store.LoadAllAsync(cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                _custom.Clear();
                foreach (var json in stored)
                {
                    if (Deserialize(json) is { } theme && BuiltInThemes.Find(theme.Id) is null)
                    {
                        _custom.Add(theme with { BuiltIn = false });
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Custom themes could not be loaded.");
        }
    }

    public void Activate(string id)
    {
        EndPreview();
        _settings.Update(s => s with { Appearance = s.Appearance with { ThemeId = id } });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Back to the default theme (spec §35 "Restaurar predeterminado").</summary>
    public void RestoreDefault() => Activate(BuiltInThemes.DefaultId);

    /// <summary>Shows a theme on the island without saving it (live editor preview).</summary>
    public void Preview(IslandTheme theme)
    {
        lock (_gate)
        {
            _preview = theme.Normalize();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void EndPreview()
    {
        bool had;
        lock (_gate)
        {
            had = _preview is not null;
            _preview = null;
        }

        if (had)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Saves a custom theme (built-in themes are copied with a new id) and activates it.</summary>
    public async Task<IslandTheme> SaveAsync(IslandTheme theme)
    {
        var saved = theme.Normalize() with { BuiltIn = false };
        if (BuiltInThemes.Find(saved.Id) is not null)
        {
            saved = saved with { Id = IslandTheme.NewId() };
        }

        lock (_gate)
        {
            _custom.RemoveAll(t => t.Id == saved.Id);
            _custom.Add(saved);
        }

        await _store.SaveAsync(saved.Id, Serialize(saved)).ConfigureAwait(false);
        Activate(saved.Id);
        return saved;
    }

    public async Task DeleteAsync(string id)
    {
        bool removed;
        lock (_gate)
        {
            removed = _custom.RemoveAll(t => t.Id == id) > 0;
        }

        if (!removed)
        {
            return;
        }

        await _store.DeleteAsync(id).ConfigureAwait(false);
        if (_settings.Current.Appearance.ThemeId == id)
        {
            RestoreDefault();
        }
        else
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public static string Serialize(IslandTheme theme) => JsonSerializer.Serialize(theme, Json);

    /// <summary>Parses and validates a theme document; null when it is not a theme.</summary>
    public static IslandTheme? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > 64 * 1024)
        {
            return null;
        }

        try
        {
            var theme = JsonSerializer.Deserialize<IslandTheme>(json, Json);
            return theme?.Normalize();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Import: always becomes a new custom theme (never overwrites an existing one).</summary>
    public async Task<IslandTheme?> ImportAsync(string json)
    {
        var theme = Deserialize(json);
        return theme is null ? null : await SaveAsync(theme with { Id = IslandTheme.NewId() }).ConfigureAwait(false);
    }
}
