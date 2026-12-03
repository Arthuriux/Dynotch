using System.Globalization;
using Dynotch.Core.Recording;
using Microsoft.Data.Sqlite;

namespace Dynotch.Infrastructure.Persistence;

/// <summary>Stores the recordings library in the <c>Recordings</c> table (paths and metadata only, never video data).</summary>
public sealed class SqliteRecordingStore(SqliteDatabase database) : IRecordingStore
{
    public async Task<IReadOnlyList<RecordingEntry>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Path, CreatedAt, DurationMs, SizeBytes, Width, Height FROM Recordings ORDER BY CreatedAt DESC;";
        var list = new List<RecordingEntry>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!DateTimeOffset.TryParse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var created))
            {
                continue;
            }

            list.Add(new RecordingEntry(
                reader.GetString(0),
                created,
                TimeSpan.FromMilliseconds(reader.GetInt64(2)),
                reader.GetInt64(3),
                reader.GetInt32(4),
                reader.GetInt32(5)));
        }

        return list;
    }

    public async Task UpsertAsync(RecordingEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Recordings (Path, CreatedAt, DurationMs, SizeBytes, Width, Height)
            VALUES ($path, $created, $duration, $size, $width, $height)
            ON CONFLICT(Path) DO UPDATE SET CreatedAt = $created, DurationMs = $duration, SizeBytes = $size,
                Width = $width, Height = $height;
            """;
        cmd.Parameters.AddWithValue("$path", entry.Path);
        cmd.Parameters.AddWithValue("$created", entry.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$duration", (long)entry.Duration.TotalMilliseconds);
        cmd.Parameters.AddWithValue("$size", entry.SizeBytes);
        cmd.Parameters.AddWithValue("$width", entry.Width);
        cmd.Parameters.AddWithValue("$height", entry.Height);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM Recordings WHERE Path = $path;";
        cmd.Parameters.AddWithValue("$path", path);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
