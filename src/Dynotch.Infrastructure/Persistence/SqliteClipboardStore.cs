using System.Globalization;
using System.Text.Json;
using Dynotch.Core.Clipboard;
using Microsoft.Data.Sqlite;

namespace Dynotch.Infrastructure.Persistence;

/// <summary>Stores clipboard entries in the <c>ClipboardItems</c> table (local only).</summary>
public sealed class SqliteClipboardStore(SqliteDatabase database) : IClipboardStore
{
    public async Task<IReadOnlyList<ClipboardEntry>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Id, Kind, CapturedAt, Hash, Text, FilePaths, ImagePath, ImageWidth, ImageHeight, IsPinned FROM ClipboardItems;";
        var list = new List<ClipboardEntry>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var kind = (ClipboardItemKind)reader.GetInt32(1);
            if (!Enum.IsDefined(kind))
            {
                continue;
            }

            list.Add(new ClipboardEntry(
                reader.GetString(0),
                kind,
                DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : JsonSerializer.Deserialize<string[]>(reader.GetString(5)),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.GetInt32(7),
                reader.GetInt32(8),
                reader.GetInt32(9) != 0));
        }

        return list;
    }

    public async Task ReplaceAllAsync(IReadOnlyList<ClipboardEntry> entries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var delete = connection.CreateCommand())
        {
            delete.Transaction = tx;
            delete.CommandText = "DELETE FROM ClipboardItems;";
            await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var insert = connection.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO ClipboardItems (Id, Kind, CapturedAt, Hash, Text, FilePaths, ImagePath, ImageWidth, ImageHeight, IsPinned)
                VALUES ($id, $kind, $at, $hash, $text, $files, $image, $w, $h, $pinned);
                """;
            var id = insert.Parameters.Add("$id", SqliteType.Text);
            var kind = insert.Parameters.Add("$kind", SqliteType.Integer);
            var at = insert.Parameters.Add("$at", SqliteType.Text);
            var hash = insert.Parameters.Add("$hash", SqliteType.Text);
            var text = insert.Parameters.Add("$text", SqliteType.Text);
            var files = insert.Parameters.Add("$files", SqliteType.Text);
            var image = insert.Parameters.Add("$image", SqliteType.Text);
            var w = insert.Parameters.Add("$w", SqliteType.Integer);
            var h = insert.Parameters.Add("$h", SqliteType.Integer);
            var pinned = insert.Parameters.Add("$pinned", SqliteType.Integer);

            foreach (var e in entries)
            {
                id.Value = e.Id;
                kind.Value = (int)e.Kind;
                at.Value = e.CapturedAt.ToString("O", CultureInfo.InvariantCulture);
                hash.Value = e.Hash;
                text.Value = (object?)e.Text ?? DBNull.Value;
                files.Value = e.FilePaths is null ? DBNull.Value : JsonSerializer.Serialize(e.FilePaths);
                image.Value = (object?)e.ImagePath ?? DBNull.Value;
                w.Value = e.ImageWidth;
                h.Value = e.ImageHeight;
                pinned.Value = e.IsPinned ? 1 : 0;
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }
}
