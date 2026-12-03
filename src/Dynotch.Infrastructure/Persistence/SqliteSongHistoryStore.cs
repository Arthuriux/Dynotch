using System.Globalization;
using System.Text.Json;
using Dynotch.Core.Music;
using Microsoft.Data.Sqlite;

namespace Dynotch.Infrastructure.Persistence;

/// <summary>Recognized songs (<c>RecognizedSongs</c> table): metadata and links only, never audio.</summary>
public sealed class SqliteSongHistoryStore(SqliteDatabase database) : ISongHistoryStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<RecognizedSong>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Json FROM RecognizedSongs ORDER BY RecognizedAt DESC LIMIT 500;";
        var list = new List<RecognizedSong>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            try
            {
                if (JsonSerializer.Deserialize<RecognizedSong>(reader.GetString(0), Json) is { } song)
                {
                    list.Add(song);
                }
            }
            catch (JsonException)
            {
                // A damaged row is skipped, never fatal.
            }
        }

        return list;
    }

    public async Task AddAsync(RecognizedSong song, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(song);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO RecognizedSongs (Id, Json, RecognizedAt) VALUES ($id, $json, $at);";
        cmd.Parameters.AddWithValue("$id", song.Id);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(song, Json));
        cmd.Parameters.AddWithValue("$at", song.RecognizedAt.ToString("O", CultureInfo.InvariantCulture));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM RecognizedSongs WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM RecognizedSongs;";
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
