using Dynotch.Core.Settings;

namespace Dynotch.Infrastructure.Persistence;

/// <summary>Stores the settings JSON document in the <c>Settings</c> table.</summary>
public sealed class SqliteSettingsStore(SqliteDatabase database) : ISettingsStore
{
    internal const string AppSettingsKey = "app";

    public async Task<string?> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Value FROM Settings WHERE Key = $key;";
        cmd.Parameters.AddWithValue("$key", AppSettingsKey);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    public async Task SaveAsync(string json, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(json);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Settings (Key, Value, UpdatedAt) VALUES ($key, $value, $now)
            ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value, UpdatedAt = excluded.UpdatedAt;
            """;
        cmd.Parameters.AddWithValue("$key", AppSettingsKey);
        cmd.Parameters.AddWithValue("$value", json);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
