using System.Globalization;
using BetterOneDrive.Core.Models;
using Microsoft.Data.Sqlite;

namespace BetterOneDrive.Core.Sync;

/// <summary>
/// Local-only SQLite journal of sync runs and their per-file operations. It holds paths and
/// item identifiers needed for rollback, never file contents or credentials.
/// </summary>
public sealed class SyncHistoryStore
{
    private readonly string _databasePath;
    private readonly object _sync = new();

    public SyncHistoryStore(string databasePath)
    {
        _databasePath = databasePath;
        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        Initialize();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            // No connection pooling: the journal is opened per operation and the database file
            // must be releasable (for example when the user removes local application data).
            Pooling = false
        }.ToString());
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    private void Initialize()
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS sync_runs (
                    id TEXT PRIMARY KEY,
                    folder_id TEXT NOT NULL,
                    local_path TEXT NOT NULL,
                    remote_path TEXT NOT NULL,
                    direction TEXT NOT NULL,
                    started_at TEXT NOT NULL,
                    completed_at TEXT,
                    status TEXT NOT NULL,
                    uploaded INTEGER NOT NULL DEFAULT 0,
                    downloaded INTEGER NOT NULL DEFAULT 0,
                    skipped INTEGER NOT NULL DEFAULT 0,
                    conflicts INTEGER NOT NULL DEFAULT 0,
                    error TEXT,
                    rolled_back_at TEXT,
                    rollback_status TEXT
                );
                CREATE TABLE IF NOT EXISTS sync_operations (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    run_id TEXT NOT NULL,
                    kind TEXT NOT NULL,
                    relative_path TEXT NOT NULL,
                    local_path TEXT,
                    remote_path TEXT,
                    remote_item_id TEXT,
                    previous_version_id TEXT,
                    backup_path TEXT,
                    rollback_state TEXT NOT NULL DEFAULT 'pending',
                    rollback_message TEXT,
                    created_at TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_sync_operations_run ON sync_operations(run_id);
                CREATE INDEX IF NOT EXISTS ix_sync_runs_started ON sync_runs(started_at);
                """;
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Records a new run in the running state and returns its id.</summary>
    public string StartRun(SyncFolderSetting setting, string direction, DateTimeOffset startedAt)
    {
        var id = Guid.NewGuid().ToString("N");
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO sync_runs (id, folder_id, local_path, remote_path, direction, started_at, status)
                VALUES ($id, $folder, $local, $remote, $direction, $started, $status);
                """;
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$folder", setting.Id ?? string.Empty);
            command.Parameters.AddWithValue("$local", setting.LocalPath ?? string.Empty);
            command.Parameters.AddWithValue("$remote", setting.RemotePath ?? string.Empty);
            command.Parameters.AddWithValue("$direction", direction ?? string.Empty);
            command.Parameters.AddWithValue("$started", startedAt.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$status", SyncRunStatuses.Running);
            command.ExecuteNonQuery();
        }

        return id;
    }

    public void CompleteRun(
        string runId,
        DateTimeOffset completedAt,
        string status,
        int uploaded,
        int downloaded,
        int skipped,
        int conflicts,
        string? error = null)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE sync_runs
                SET completed_at = $completed, status = $status, uploaded = $uploaded,
                    downloaded = $downloaded, skipped = $skipped, conflicts = $conflicts, error = $error
                WHERE id = $id;
                """;
            command.Parameters.AddWithValue("$id", runId);
            command.Parameters.AddWithValue("$completed", completedAt.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$status", status);
            command.Parameters.AddWithValue("$uploaded", uploaded);
            command.Parameters.AddWithValue("$downloaded", downloaded);
            command.Parameters.AddWithValue("$skipped", skipped);
            command.Parameters.AddWithValue("$conflicts", conflicts);
            command.Parameters.AddWithValue("$error", (object?)error ?? DBNull.Value);
            command.ExecuteNonQuery();
        }
    }

    public long AddOperation(SyncOperationRecord operation)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO sync_operations
                    (run_id, kind, relative_path, local_path, remote_path, remote_item_id,
                     previous_version_id, backup_path, rollback_state, rollback_message, created_at)
                VALUES
                    ($run, $kind, $relative, $local, $remote, $item, $version, $backup, $state, $message, $created);
                SELECT last_insert_rowid();
                """;
            command.Parameters.AddWithValue("$run", operation.RunId);
            command.Parameters.AddWithValue("$kind", operation.Kind);
            command.Parameters.AddWithValue("$relative", operation.RelativePath);
            command.Parameters.AddWithValue("$local", (object?)operation.LocalPath ?? DBNull.Value);
            command.Parameters.AddWithValue("$remote", (object?)operation.RemotePath ?? DBNull.Value);
            command.Parameters.AddWithValue("$item", (object?)operation.RemoteItemId ?? DBNull.Value);
            command.Parameters.AddWithValue("$version", (object?)operation.PreviousVersionId ?? DBNull.Value);
            command.Parameters.AddWithValue("$backup", (object?)operation.BackupPath ?? DBNull.Value);
            command.Parameters.AddWithValue("$state", operation.RollbackState);
            command.Parameters.AddWithValue("$message", (object?)operation.RollbackMessage ?? DBNull.Value);
            command.Parameters.AddWithValue("$created", operation.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
            operation.Id = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            return operation.Id;
        }
    }

    public IReadOnlyList<SyncRunRecord> ListRuns(string? folderId = null, int limit = 100)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = folderId is null
                ? "SELECT * FROM sync_runs ORDER BY started_at DESC LIMIT $limit;"
                : "SELECT * FROM sync_runs WHERE folder_id = $folder ORDER BY started_at DESC LIMIT $limit;";
            command.Parameters.AddWithValue("$limit", Math.Max(1, limit));
            if (folderId is not null)
            {
                command.Parameters.AddWithValue("$folder", folderId);
            }

            using var reader = command.ExecuteReader();
            var runs = new List<SyncRunRecord>();
            while (reader.Read())
            {
                runs.Add(ReadRun(reader));
            }

            return runs;
        }
    }

    public SyncRunRecord? GetRun(string runId)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM sync_runs WHERE id = $id;";
            command.Parameters.AddWithValue("$id", runId);
            using var reader = command.ExecuteReader();
            return reader.Read() ? ReadRun(reader) : null;
        }
    }

    public IReadOnlyList<SyncOperationRecord> GetOperations(string runId)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM sync_operations WHERE run_id = $id ORDER BY id ASC;";
            command.Parameters.AddWithValue("$id", runId);
            using var reader = command.ExecuteReader();
            var operations = new List<SyncOperationRecord>();
            while (reader.Read())
            {
                operations.Add(ReadOperation(reader));
            }

            return operations;
        }
    }

    public void UpdateOperationRollback(long operationId, string state, string? message)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE sync_operations SET rollback_state = $state, rollback_message = $message WHERE id = $id;";
            command.Parameters.AddWithValue("$id", operationId);
            command.Parameters.AddWithValue("$state", state);
            command.Parameters.AddWithValue("$message", (object?)message ?? DBNull.Value);
            command.ExecuteNonQuery();
        }
    }

    public void MarkRunRollback(string runId, DateTimeOffset rolledBackAt, string rollbackStatus)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE sync_runs SET rolled_back_at = $at, rollback_status = $state, status = $status WHERE id = $id;
                """;
            command.Parameters.AddWithValue("$id", runId);
            command.Parameters.AddWithValue("$at", rolledBackAt.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$state", rollbackStatus);
            command.Parameters.AddWithValue("$status", rollbackStatus);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Deletes run records older than <paramref name="keepRuns"/> per folder and returns pruned run ids.</summary>
    public IReadOnlyList<string> PruneRuns(int keepRuns)
    {
        var keep = Math.Max(1, keepRuns);
        lock (_sync)
        {
            using var connection = Open();
            var stale = new List<string>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT id FROM (
                        SELECT id, ROW_NUMBER() OVER (PARTITION BY folder_id ORDER BY started_at DESC) AS rn
                        FROM sync_runs
                    ) WHERE rn > $keep;
                    """;
                command.Parameters.AddWithValue("$keep", keep);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    stale.Add(reader.GetString(0));
                }
            }

            foreach (var id in stale)
            {
                using var deleteOperations = connection.CreateCommand();
                deleteOperations.CommandText = "DELETE FROM sync_operations WHERE run_id = $id;";
                deleteOperations.Parameters.AddWithValue("$id", id);
                deleteOperations.ExecuteNonQuery();
                using var deleteRun = connection.CreateCommand();
                deleteRun.CommandText = "DELETE FROM sync_runs WHERE id = $id;";
                deleteRun.Parameters.AddWithValue("$id", id);
                deleteRun.ExecuteNonQuery();
            }

            return stale;
        }
    }

    private static SyncRunRecord ReadRun(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        FolderId = reader.GetString(reader.GetOrdinal("folder_id")),
        LocalPath = reader.GetString(reader.GetOrdinal("local_path")),
        RemotePath = reader.GetString(reader.GetOrdinal("remote_path")),
        Direction = reader.GetString(reader.GetOrdinal("direction")),
        StartedAt = ParseDate(reader.GetString(reader.GetOrdinal("started_at"))) ?? default,
        CompletedAt = ReadNullableDate(reader, "completed_at"),
        Status = reader.GetString(reader.GetOrdinal("status")),
        Uploaded = reader.GetInt32(reader.GetOrdinal("uploaded")),
        Downloaded = reader.GetInt32(reader.GetOrdinal("downloaded")),
        Skipped = reader.GetInt32(reader.GetOrdinal("skipped")),
        Conflicts = reader.GetInt32(reader.GetOrdinal("conflicts")),
        Error = ReadNullableString(reader, "error"),
        RolledBackAt = ReadNullableDate(reader, "rolled_back_at"),
        RollbackStatus = ReadNullableString(reader, "rollback_status")
    };

    private static SyncOperationRecord ReadOperation(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(reader.GetOrdinal("id")),
        RunId = reader.GetString(reader.GetOrdinal("run_id")),
        Kind = reader.GetString(reader.GetOrdinal("kind")),
        RelativePath = reader.GetString(reader.GetOrdinal("relative_path")),
        LocalPath = ReadNullableString(reader, "local_path"),
        RemotePath = ReadNullableString(reader, "remote_path"),
        RemoteItemId = ReadNullableString(reader, "remote_item_id"),
        PreviousVersionId = ReadNullableString(reader, "previous_version_id"),
        BackupPath = ReadNullableString(reader, "backup_path"),
        RollbackState = reader.GetString(reader.GetOrdinal("rollback_state")),
        RollbackMessage = ReadNullableString(reader, "rollback_message"),
        CreatedAt = ParseDate(reader.GetString(reader.GetOrdinal("created_at"))) ?? default
    };

    private static string? ReadNullableString(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static DateTimeOffset? ReadNullableDate(SqliteDataReader reader, string column) =>
        ParseDate(ReadNullableString(reader, column));

    private static DateTimeOffset? ParseDate(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var result)
            ? result
            : null;
}
