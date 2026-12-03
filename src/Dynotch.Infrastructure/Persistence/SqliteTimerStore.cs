using System.Text.Json;
using System.Text.Json.Serialization;
using Dynotch.Core.Timers;

namespace Dynotch.Infrastructure.Persistence;

/// <summary>Timers (<c>Timers</c> table). The list is small, so every save rewrites it in one transaction.</summary>
public sealed class SqliteTimerStore(SqliteDatabase database) : ITimerStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task<IReadOnlyList<TimerItem>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Json FROM Timers;";
        var list = new List<TimerItem>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            try
            {
                if (JsonSerializer.Deserialize<TimerItem>(reader.GetString(0), Json) is { } timer)
                {
                    list.Add(timer);
                }
            }
            catch (JsonException)
            {
                // A damaged row is skipped, never fatal.
            }
        }

        return list.OrderBy(t => t.CreatedAt).ToList();
    }

    public async Task SaveAsync(IReadOnlyList<TimerItem> timers, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timers);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (Microsoft.Data.Sqlite.SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var clear = connection.CreateCommand())
        {
            clear.Transaction = tx;
            clear.CommandText = "DELETE FROM Timers;";
            await clear.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (var timer in timers)
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = "INSERT OR REPLACE INTO Timers (Id, Json) VALUES ($id, $json);";
            insert.Parameters.AddWithValue("$id", timer.Id);
            insert.Parameters.AddWithValue("$json", JsonSerializer.Serialize(timer, Json));
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }
}
