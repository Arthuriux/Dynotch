using System.Text.Json;
using System.Text.Json.Serialization;
using Dynotch.Core.Productivity;
using Microsoft.Data.Sqlite;

namespace Dynotch.Infrastructure.Persistence;

/// <summary>One JSON document per row (<c>Id</c>, <c>Json</c>): new fields never need a migration.</summary>
public abstract class SqliteJsonRowStore<T>(SqliteDatabase database, string table) where T : class
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task<IReadOnlyList<T>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT Json FROM {table};";
        var list = new List<T>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            try
            {
                if (JsonSerializer.Deserialize<T>(reader.GetString(0), Json) is { } item)
                {
                    list.Add(item);
                }
            }
            catch (JsonException)
            {
                // A damaged row is skipped, never fatal.
            }
        }

        return list;
    }

    protected async Task UpsertAsync(string id, T item, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"INSERT OR REPLACE INTO {table} (Id, Json) VALUES ($id, $json);";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(item, Json));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"DELETE FROM {table} WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Tasks (spec §25).</summary>
public sealed class SqliteTaskStore(SqliteDatabase database) : SqliteJsonRowStore<TaskItem>(database, "Tasks"), ITaskStore
{
    public Task UpsertAsync(TaskItem task, CancellationToken cancellationToken = default) => UpsertAsync(task.Id, task, cancellationToken);
}

/// <summary>Notes (spec §26).</summary>
public sealed class SqliteNoteStore(SqliteDatabase database) : SqliteJsonRowStore<NoteItem>(database, "Notes"), INoteStore
{
    public Task UpsertAsync(NoteItem note, CancellationToken cancellationToken = default) => UpsertAsync(note.Id, note, cancellationToken);
}

/// <summary>Quick launch (spec §29): a short ordered list, rewritten whole in one transaction.</summary>
public sealed class SqliteQuickLaunchStore(SqliteDatabase database) : IQuickLaunchStore
{
    public async Task<IReadOnlyList<QuickLaunchItem>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Json FROM QuickLaunch ORDER BY Position;";
        var list = new List<QuickLaunchItem>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            try
            {
                if (JsonSerializer.Deserialize<QuickLaunchItem>(reader.GetString(0), SqliteJsonRowStore<QuickLaunchItem>.Json) is { } item)
                {
                    list.Add(item);
                }
            }
            catch (JsonException)
            {
                // skipped
            }
        }

        return list;
    }

    public async Task SaveAsync(IReadOnlyList<QuickLaunchItem> items, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var clear = connection.CreateCommand())
        {
            clear.Transaction = tx;
            clear.CommandText = "DELETE FROM QuickLaunch;";
            await clear.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        for (var i = 0; i < items.Count; i++)
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = "INSERT OR REPLACE INTO QuickLaunch (Id, Position, Json) VALUES ($id, $pos, $json);";
            insert.Parameters.AddWithValue("$id", items[i].Id);
            insert.Parameters.AddWithValue("$pos", i);
            insert.Parameters.AddWithValue("$json", JsonSerializer.Serialize(items[i], SqliteJsonRowStore<QuickLaunchItem>.Json));
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }
}
