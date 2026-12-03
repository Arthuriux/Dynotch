using System.Globalization;
using Dynotch.Core.FileTray;
using Microsoft.Data.Sqlite;

namespace Dynotch.Infrastructure.Persistence;

/// <summary>Stores the file tray's paths in the <c>FileTrayItems</c> table.</summary>
public sealed class SqliteFileTrayStore(SqliteDatabase database) : IFileTrayStore
{
    public async Task<IReadOnlyList<(string Path, DateTimeOffset AddedAt)>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Path, AddedAt FROM FileTrayItems;";
        var list = new List<(string, DateTimeOffset)>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add((reader.GetString(0), DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture)));
        }

        return list;
    }

    public async Task ReplaceAllAsync(IReadOnlyList<TrayItem> items, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var delete = connection.CreateCommand())
        {
            delete.Transaction = tx;
            delete.CommandText = "DELETE FROM FileTrayItems;";
            await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var insert = connection.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText = "INSERT OR REPLACE INTO FileTrayItems (Path, AddedAt) VALUES ($path, $at);";
            var path = insert.Parameters.Add("$path", SqliteType.Text);
            var at = insert.Parameters.Add("$at", SqliteType.Text);
            foreach (var item in items)
            {
                path.Value = item.Path;
                at.Value = item.AddedAt.ToString("O", CultureInfo.InvariantCulture);
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }
}
