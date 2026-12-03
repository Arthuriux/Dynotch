namespace Dynotch.Core.Settings;

/// <summary>Persistence for <see cref="AppSettings"/> (SQLite in production, in-memory in tests).</summary>
public interface ISettingsStore
{
    /// <summary>Returns the stored JSON document or null when nothing was saved yet.</summary>
    Task<string?> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(string json, CancellationToken cancellationToken = default);
}
