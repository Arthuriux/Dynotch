using Dynotch.Core.Widgets;

namespace Dynotch.Infrastructure.Persistence;

/// <summary>Stores widget layouts as JSON in the <c>WidgetLayouts</c> table.</summary>
public sealed class SqliteWidgetLayoutStore(SqliteDatabase database) : IWidgetLayoutStore
{
    public async Task<string?> LoadAsync(string name, CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Json FROM WidgetLayouts WHERE Name = $name;";
        cmd.Parameters.AddWithValue("$name", name);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    public async Task SaveAsync(string name, string json, CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO WidgetLayouts (Name, Json, UpdatedAt) VALUES ($name, $json, $now)
            ON CONFLICT(Name) DO UPDATE SET Json = excluded.Json, UpdatedAt = excluded.UpdatedAt;
            """;
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$json", json);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
