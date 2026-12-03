using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dynotch.Infrastructure.Persistence;

/// <summary>
/// Opens connections to the local SQLite database and applies schema migrations (tracked by <c>PRAGMA user_version</c>).
/// </summary>
public sealed class SqliteDatabase
{
    private readonly string _connectionString;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _migrateLock = new(1, 1);
    private bool _migrated;

    /// <summary>Ordered migrations. Never edit a shipped migration — append a new one.</summary>
    internal static readonly string[] Migrations =
    [
        // 1: settings key/value store.
        """
        CREATE TABLE IF NOT EXISTS Settings (
            Key       TEXT NOT NULL PRIMARY KEY,
            Value     TEXT NOT NULL,
            UpdatedAt TEXT NOT NULL
        );
        """,

        // 2: clipboard history (only pinned items unless "keep history" is on).
        """
        CREATE TABLE IF NOT EXISTS ClipboardItems (
            Id          TEXT NOT NULL PRIMARY KEY,
            Kind        INTEGER NOT NULL,
            CapturedAt  TEXT NOT NULL,
            Hash        TEXT NOT NULL,
            Text        TEXT NULL,
            FilePaths   TEXT NULL,
            ImagePath   TEXT NULL,
            ImageWidth  INTEGER NOT NULL DEFAULT 0,
            ImageHeight INTEGER NOT NULL DEFAULT 0,
            IsPinned    INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX IF NOT EXISTS IX_ClipboardItems_CapturedAt ON ClipboardItems (CapturedAt);
        """,

        // 3: file tray (paths only; used when "keep between sessions" is on).
        """
        CREATE TABLE IF NOT EXISTS FileTrayItems (
            Path    TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
            AddedAt TEXT NOT NULL
        );
        """,

        // 4: widget layouts (JSON document per named layout).
        """
        CREATE TABLE IF NOT EXISTS WidgetLayouts (
            Name      TEXT NOT NULL PRIMARY KEY,
            Json      TEXT NOT NULL,
            UpdatedAt TEXT NOT NULL
        );
        """,

        // 5: custom island themes (JSON per theme).
        """
        CREATE TABLE IF NOT EXISTS Themes (
            Id        TEXT NOT NULL PRIMARY KEY,
            Json      TEXT NOT NULL,
            UpdatedAt TEXT NOT NULL
        );
        """,

        // 6: screen recordings library.
        """
        CREATE TABLE IF NOT EXISTS Recordings (
            Path       TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
            CreatedAt  TEXT NOT NULL,
            DurationMs INTEGER NOT NULL,
            SizeBytes  INTEGER NOT NULL,
            Width      INTEGER NOT NULL,
            Height     INTEGER NOT NULL
        );
        """,

        // 7: recognized songs history.
        """
        CREATE TABLE IF NOT EXISTS RecognizedSongs (
            Id           TEXT NOT NULL PRIMARY KEY,
            Json         TEXT NOT NULL,
            RecognizedAt TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_RecognizedSongs_At ON RecognizedSongs (RecognizedAt);
        """,

        // 8: timers, countdowns, alarms and Pomodoro (spec §27).
        """
        CREATE TABLE IF NOT EXISTS Timers (
            Id   TEXT NOT NULL PRIMARY KEY,
            Json TEXT NOT NULL
        );
        """,
        // 9: tasks (§25), notes (§26) and quick launch (§29).
        """
        CREATE TABLE IF NOT EXISTS Tasks (
            Id   TEXT NOT NULL PRIMARY KEY,
            Json TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS Notes (
            Id   TEXT NOT NULL PRIMARY KEY,
            Json TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS QuickLaunch (
            Id       TEXT NOT NULL PRIMARY KEY,
            Position INTEGER NOT NULL,
            Json     TEXT NOT NULL
        );
        """,
    ];

    public SqliteDatabase(string databasePath, ILogger<SqliteDatabase>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
        }.ToString();
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public static int SchemaVersion => Migrations.Length;

    /// <summary>Opens a connection, migrating the schema on first use.</summary>
    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;";
                await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (!_migrated)
            {
                await MigrateAsync(connection, cancellationToken).ConfigureAwait(false);
            }

            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task MigrateAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await _migrateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_migrated)
            {
                return;
            }

            long version;
            await using (var get = connection.CreateCommand())
            {
                get.CommandText = "PRAGMA user_version;";
                version = (long)(await get.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? 0L);
            }

            for (var i = (int)version; i < Migrations.Length; i++)
            {
                await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = Migrations[i] + $"\nPRAGMA user_version = {i + 1};";
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                _logger.LogInformation("Database migrated to schema version {Version}.", i + 1);
            }

            _migrated = true;
        }
        finally
        {
            _migrateLock.Release();
        }
    }
}
