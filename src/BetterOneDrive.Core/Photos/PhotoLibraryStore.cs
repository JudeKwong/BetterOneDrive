using System.Globalization;
using System.Text.Json;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Web;
using Microsoft.Data.Sqlite;

namespace BetterOneDrive.Core.Photos;

/// <summary>
/// Local SQLite photo index. SQLite was chosen because the library is expected to grow to
/// tens of thousands of rows and needs atomic page checkpoints, unique item keys, indexed
/// lookups and crash-safe resume without rewriting a large JSON document on every page.
/// The database and thumbnails live only under %LOCALAPPDATA%\BetterOneDrive\photos.
/// </summary>
public sealed class PhotoLibraryStore : IDisposable
{
    private const string PhotoColumns = """
        drive_id, item_id, name, parent_folder_id, folder_path, path, size, etag, ctag,
        mime_type, web_url, created_utc, modified_utc, taken_utc, time_source, width, height,
        camera_make, camera_model, exposure_text, f_number, iso, focal_length, orientation,
        invalid, invalidated_utc, indexed_utc, media_kind, duration_ms
        """;

    private const string ScanColumns = """
        drive_id, scan_id, status, started_utc, updated_utc, last_completed_utc,
        scanned_folders, found_photos, current_folder_id, current_folder_path,
        current_folder_ctag, current_folder_etag, next_link, error_kind, error_message
        """;

    private readonly string _databasePath;
    private readonly string _connectionString;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _initialized;
    private bool _disposed;

    public PhotoLibraryStore(string databasePath)
    {
        _databasePath = Path.GetFullPath(databasePath);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 10
        }.ToString();
    }

    public string DatabasePath => _databasePath;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (_initialized)
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                PRAGMA journal_mode=WAL;
                PRAGMA synchronous=NORMAL;
                CREATE TABLE IF NOT EXISTS photos (
                    drive_id TEXT NOT NULL,
                    item_id TEXT NOT NULL,
                    name TEXT NOT NULL,
                    parent_folder_id TEXT NOT NULL,
                    folder_path TEXT NOT NULL,
                    path TEXT NOT NULL,
                    size INTEGER NOT NULL,
                    etag TEXT NULL,
                    ctag TEXT NULL,
                    mime_type TEXT NULL,
                    web_url TEXT NULL,
                    created_utc TEXT NULL,
                    modified_utc TEXT NULL,
                    taken_utc TEXT NULL,
                    time_source INTEGER NOT NULL,
                    width INTEGER NULL,
                    height INTEGER NULL,
                    camera_make TEXT NULL,
                    camera_model TEXT NULL,
                    exposure_text TEXT NULL,
                    f_number REAL NULL,
                    iso INTEGER NULL,
                    focal_length REAL NULL,
                    orientation INTEGER NULL,
                    invalid INTEGER NOT NULL DEFAULT 0,
                    invalidated_utc TEXT NULL,
                    last_seen_scan_id TEXT NULL,
                    indexed_utc TEXT NOT NULL,
                    media_kind INTEGER NOT NULL DEFAULT 0,
                    duration_ms INTEGER NULL,
                    PRIMARY KEY (drive_id, item_id)
                );
                CREATE INDEX IF NOT EXISTS ix_photos_active
                    ON photos (drive_id, invalid);
                CREATE INDEX IF NOT EXISTS ix_photos_folder
                    ON photos (drive_id, parent_folder_id);
                CREATE TABLE IF NOT EXISTS folders (
                    drive_id TEXT NOT NULL,
                    folder_id TEXT NOT NULL,
                    parent_folder_id TEXT NULL,
                    name TEXT NULL,
                    path TEXT NOT NULL,
                    ctag TEXT NULL,
                    etag TEXT NULL,
                    complete INTEGER NOT NULL DEFAULT 0,
                    last_seen_scan_id TEXT NULL,
                    last_scanned_utc TEXT NULL,
                    PRIMARY KEY (drive_id, folder_id)
                );
                CREATE INDEX IF NOT EXISTS ix_folders_path
                    ON folders (drive_id, path);
                CREATE TABLE IF NOT EXISTS scan_state (
                    drive_id TEXT PRIMARY KEY,
                    scan_id TEXT NULL,
                    status TEXT NOT NULL DEFAULT 'never',
                    started_utc TEXT NULL,
                    updated_utc TEXT NULL,
                    last_completed_utc TEXT NULL,
                    scanned_folders INTEGER NOT NULL DEFAULT 0,
                    found_photos INTEGER NOT NULL DEFAULT 0,
                    current_folder_id TEXT NULL,
                    current_folder_path TEXT NULL,
                    current_folder_ctag TEXT NULL,
                    current_folder_etag TEXT NULL,
                    next_link TEXT NULL,
                    error_kind INTEGER NULL,
                    error_message TEXT NULL
                );
                CREATE TABLE IF NOT EXISTS scan_queue (
                    seq INTEGER PRIMARY KEY AUTOINCREMENT,
                    drive_id TEXT NOT NULL,
                    folder_id TEXT NOT NULL,
                    path TEXT NOT NULL,
                    ctag TEXT NULL,
                    etag TEXT NULL,
                    next_link TEXT NULL,
                    in_flight INTEGER NOT NULL DEFAULT 0,
                    UNIQUE (drive_id, folder_id)
                );
                CREATE INDEX IF NOT EXISTS ix_scan_queue_drive
                    ON scan_queue (drive_id, seq);
                CREATE TABLE IF NOT EXISTS photo_favorites (
                    photo_key TEXT PRIMARY KEY,
                    added_utc TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS photo_albums (
                    id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    created_utc TEXT NOT NULL,
                    updated_utc TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS photo_album_items (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    album_id TEXT NOT NULL,
                    photo_key TEXT NOT NULL,
                    added_utc TEXT NOT NULL,
                    UNIQUE (album_id, photo_key)
                );
                CREATE INDEX IF NOT EXISTS ix_photo_album_items_album
                    ON photo_album_items (album_id, id);
                CREATE TABLE IF NOT EXISTS app_meta (
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS photo_fingerprints (
                    photo_key TEXT PRIMARY KEY,
                    etag TEXT NULL,
                    hash_hex TEXT NOT NULL,
                    computed_utc TEXT NOT NULL
                );
                """;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await EnsureScanQueueColumnsAsync(connection, cancellationToken).ConfigureAwait(false);
            await EnsurePhotoColumnsAsync(connection, cancellationToken).ConfigureAwait(false);
            _initialized = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<PhotoItem>> GetActivePhotosAsync(
        string driveId,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT {PhotoColumns} FROM photos WHERE drive_id=$drive AND invalid=0 ORDER BY indexed_utc;";
            command.Parameters.AddWithValue("$drive", driveId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var results = new List<PhotoItem>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                results.Add(ReadPhoto(reader));
            }

            return results;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<PhotoItem>> GetAllPhotosAsync(
        string driveId,
        bool includeInvalid = false,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = includeInvalid
                ? $"SELECT {PhotoColumns} FROM photos WHERE drive_id=$drive ORDER BY indexed_utc;"
                : $"SELECT {PhotoColumns} FROM photos WHERE drive_id=$drive AND invalid=0 ORDER BY indexed_utc;";
            command.Parameters.AddWithValue("$drive", driveId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var results = new List<PhotoItem>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                results.Add(ReadPhoto(reader));
            }

            return results;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<PhotoLibraryStatistics> GetStatisticsAsync(
        string driveId,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            var active = await CountAsync(connection, "SELECT COUNT(*) FROM photos WHERE drive_id=$drive AND invalid=0;", driveId, cancellationToken)
                .ConfigureAwait(false);
            var activeImages = await CountAsync(connection, "SELECT COUNT(*) FROM photos WHERE drive_id=$drive AND invalid=0 AND media_kind=0;", driveId, cancellationToken)
                .ConfigureAwait(false);
            var activeVideos = await CountAsync(connection, "SELECT COUNT(*) FROM photos WHERE drive_id=$drive AND invalid=0 AND media_kind=1;", driveId, cancellationToken)
                .ConfigureAwait(false);
            var invalid = await CountAsync(connection, "SELECT COUNT(*) FROM photos WHERE drive_id=$drive AND invalid=1;", driveId, cancellationToken)
                .ConfigureAwait(false);
            var scan = await ReadScanStateAsync(connection, driveId, cancellationToken).ConfigureAwait(false);
            return new PhotoLibraryStatistics
            {
                ActivePhotos = active,
                ActiveImages = activeImages,
                ActiveVideos = activeVideos,
                InvalidPhotos = invalid,
                LastCompletedUtc = scan.LastCompletedUtc,
                Scan = scan
            };
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<PhotoScanState> GetScanStateAsync(
        string driveId,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            return await ReadScanStateAsync(connection, driveId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlySet<string>> GetFavoriteKeysAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT photo_key FROM photo_favorites;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                keys.Add(reader.GetString(0));
            }

            return keys;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetFavoriteAsync(
        PhotoItem item,
        bool favorite,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await SetFavoriteCoreAsync(connection, null, item.Key, favorite, DateTimeOffset.UtcNow, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetFavoritesAsync(
        IEnumerable<PhotoItem> items,
        bool favorite,
        CancellationToken cancellationToken = default)
    {
        var photos = items.GroupBy(item => item.Key, StringComparer.Ordinal).Select(group => group.First()).ToList();
        if (photos.Count == 0)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            var now = DateTimeOffset.UtcNow;
            foreach (var photo in photos)
            {
                await SetFavoriteCoreAsync(connection, transaction, photo.Key, favorite, now, cancellationToken)
                    .ConfigureAwait(false);
            }

            transaction.Commit();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Returns persisted perceptual fingerprints for active images of one drive. Stale rows for
    /// invalid or missing items are filtered out by the join and never reach the caller.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, PhotoFingerprint>> GetFingerprintsAsync(
        string driveId,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            var result = new Dictionary<string, PhotoFingerprint>(StringComparer.Ordinal);
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT f.photo_key, f.etag, f.hash_hex, f.computed_utc
                FROM photo_fingerprints f
                JOIN photos p ON p.drive_id || char(31) || p.item_id = f.photo_key
                WHERE p.drive_id=$drive AND p.invalid=0 AND p.media_kind=0;
                """;
            command.Parameters.AddWithValue("$drive", driveId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var hex = reader.GetString(2);
                if (!ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hash))
                {
                    continue;
                }

                var key = reader.GetString(0);
                result[key] = new PhotoFingerprint(
                    key,
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    hash,
                    ParseDate(reader.IsDBNull(3) ? null : reader.GetString(3)) ?? DateTimeOffset.MinValue);
            }

            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Upserts perceptual fingerprints in one transaction.</summary>
    public async Task SaveFingerprintsAsync(
        IReadOnlyList<PhotoFingerprintWrite> fingerprints,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fingerprints);
        if (fingerprints.Count == 0)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO photo_fingerprints (photo_key, etag, hash_hex, computed_utc)
                VALUES ($key, $etag, $hash, $now)
                ON CONFLICT(photo_key) DO UPDATE SET
                    etag=excluded.etag, hash_hex=excluded.hash_hex, computed_utc=excluded.computed_utc;
                """;
            var keyParameter = command.Parameters.Add("$key", SqliteType.Text);
            var etagParameter = command.Parameters.Add("$etag", SqliteType.Text);
            var hashParameter = command.Parameters.Add("$hash", SqliteType.Text);
            var nowParameter = command.Parameters.Add("$now", SqliteType.Text);
            foreach (var fingerprint in fingerprints)
            {
                keyParameter.Value = fingerprint.PhotoKey;
                etagParameter.Value = (object?)fingerprint.ETag ?? DBNull.Value;
                hashParameter.Value = fingerprint.Hash.ToString("X16", CultureInfo.InvariantCulture);
                nowParameter.Value = FormatDate(fingerprint.ComputedUtc);
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            transaction.Commit();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<PhotoAlbum>> GetAlbumsAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT a.id, a.name, a.created_utc, a.updated_utc, i.photo_key,
                       COALESCE(p.invalid, -1)
                FROM photo_albums a
                LEFT JOIN photo_album_items i ON i.album_id = a.id
                LEFT JOIN photos p
                    ON p.drive_id || char(31) || p.item_id = i.photo_key
                ORDER BY a.created_utc, a.id, i.id;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var albums = new List<PhotoAlbum>();
            var byId = new Dictionary<string, PhotoAlbum>(StringComparer.Ordinal);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetString(0);
                if (!byId.TryGetValue(id, out var album))
                {
                    album = new PhotoAlbum
                    {
                        Id = id,
                        Name = reader.GetString(1),
                        CreatedUtc = ParseDate(reader.IsDBNull(2) ? null : reader.GetString(2)) ?? DateTimeOffset.MinValue,
                        UpdatedUtc = ParseDate(reader.IsDBNull(3) ? null : reader.GetString(3)) ?? DateTimeOffset.MinValue
                    };
                    byId[id] = album;
                    albums.Add(album);
                }

                if (reader.IsDBNull(4))
                {
                    continue;
                }

                var photoKey = reader.GetString(4);
                if (!reader.IsDBNull(5) && reader.GetInt32(5) == 0)
                {
                    album.PhotoKeys.Add(photoKey);
                }
                else
                {
                    album.InvalidPhotoCount++;
                }
            }

            return albums;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<PhotoAlbum> CreateAlbumAsync(
        string name,
        CancellationToken cancellationToken = default)
    {
        var normalized = ValidateAlbumName(name);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var exists = connection.CreateCommand();
            exists.CommandText = "SELECT COUNT(*) FROM photo_albums WHERE name = $name COLLATE NOCASE;";
            exists.Parameters.AddWithValue("$name", normalized);
            if (Convert.ToInt32(await exists.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)) > 0)
            {
                throw new PhotoAlbumException("已有同名相簿。");
            }

            var album = new PhotoAlbum
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = normalized,
                CreatedUtc = DateTimeOffset.UtcNow,
                UpdatedUtc = DateTimeOffset.UtcNow
            };
            await using var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT INTO photo_albums (id, name, created_utc, updated_utc)
                VALUES ($id, $name, $created, $updated);
                """;
            insert.Parameters.AddWithValue("$id", album.Id);
            insert.Parameters.AddWithValue("$name", album.Name);
            insert.Parameters.AddWithValue("$created", FormatDate(album.CreatedUtc));
            insert.Parameters.AddWithValue("$updated", FormatDate(album.UpdatedUtc));
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return album;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<PhotoAlbum> RenameAlbumAsync(
        string albumId,
        string name,
        CancellationToken cancellationToken = default)
    {
        var normalized = ValidateAlbumName(name);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var exists = connection.CreateCommand();
            exists.CommandText = "SELECT COUNT(*) FROM photo_albums WHERE name = $name COLLATE NOCASE AND id <> $id;";
            exists.Parameters.AddWithValue("$name", normalized);
            exists.Parameters.AddWithValue("$id", albumId);
            if (Convert.ToInt32(await exists.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)) > 0)
            {
                throw new PhotoAlbumException("已有同名相簿。");
            }

            await using var update = connection.CreateCommand();
            update.CommandText = """
                UPDATE photo_albums
                SET name = $name, updated_utc = $updated
                WHERE id = $id;
                """;
            update.Parameters.AddWithValue("$name", normalized);
            update.Parameters.AddWithValue("$updated", FormatDate(DateTimeOffset.UtcNow));
            update.Parameters.AddWithValue("$id", albumId);
            var changed = await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (changed == 0)
            {
                throw new PhotoAlbumException("相簿不存在，可能已被删除。");
            }

            var albums = await GetAlbumsCoreAsync(connection, cancellationToken).ConfigureAwait(false);
            return albums.First(album => album.Id == albumId);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteAlbumAsync(string albumId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            await using (var items = connection.CreateCommand())
            {
                items.Transaction = transaction;
                items.CommandText = "DELETE FROM photo_album_items WHERE album_id = $id;";
                items.Parameters.AddWithValue("$id", albumId);
                await items.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var album = connection.CreateCommand())
            {
                album.Transaction = transaction;
                album.CommandText = "DELETE FROM photo_albums WHERE id = $id;";
                album.Parameters.AddWithValue("$id", albumId);
                await album.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            transaction.Commit();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task AddToAlbumAsync(
        string albumId,
        IEnumerable<string> photoKeys,
        CancellationToken cancellationToken = default)
    {
        var keys = photoKeys.Where(key => !string.IsNullOrWhiteSpace(key)).Distinct(StringComparer.Ordinal).ToList();
        if (keys.Count == 0)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            if (!await AlbumExistsAsync(connection, transaction, albumId, cancellationToken).ConfigureAwait(false))
            {
                throw new PhotoAlbumException("相簿不存在，可能已被删除。");
            }

            var now = FormatDate(DateTimeOffset.UtcNow);
            foreach (var key in keys)
            {
                await using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT OR IGNORE INTO photo_album_items (album_id, photo_key, added_utc)
                    SELECT $album, p.drive_id || char(31) || p.item_id, $now
                    FROM photos p
                    WHERE p.drive_id || char(31) || p.item_id = $key AND p.invalid = 0;
                    """;
                insert.Parameters.AddWithValue("$album", albumId);
                insert.Parameters.AddWithValue("$key", key);
                insert.Parameters.AddWithValue("$now", now);
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using var touch = connection.CreateCommand();
            touch.Transaction = transaction;
            touch.CommandText = "UPDATE photo_albums SET updated_utc = $now WHERE id = $id;";
            touch.Parameters.AddWithValue("$now", now);
            touch.Parameters.AddWithValue("$id", albumId);
            await touch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            transaction.Commit();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveFromAlbumAsync(
        string albumId,
        IEnumerable<string> photoKeys,
        CancellationToken cancellationToken = default)
    {
        var keys = photoKeys.Where(key => !string.IsNullOrWhiteSpace(key)).Distinct(StringComparer.Ordinal).ToList();
        if (keys.Count == 0)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            foreach (var key in keys)
            {
                await using var delete = connection.CreateCommand();
                delete.Transaction = transaction;
                delete.CommandText = "DELETE FROM photo_album_items WHERE album_id = $album AND photo_key = $key;";
                delete.Parameters.AddWithValue("$album", albumId);
                delete.Parameters.AddWithValue("$key", key);
                await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using var touch = connection.CreateCommand();
            touch.Transaction = transaction;
            touch.CommandText = "UPDATE photo_albums SET updated_utc = $now WHERE id = $id;";
            touch.Parameters.AddWithValue("$now", FormatDate(DateTimeOffset.UtcNow));
            touch.Parameters.AddWithValue("$id", albumId);
            await touch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            transaction.Commit();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<int> CleanupInvalidPhotosAsync(
        string driveId,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            var prefix = driveId + PhotoKey.Separator;
            var removed = await CountAsync(
                connection,
                "SELECT COUNT(*) FROM photos WHERE drive_id=$drive AND invalid=1;",
                driveId,
                cancellationToken,
                transaction).ConfigureAwait(false);

            await using (var albumItems = connection.CreateCommand())
            {
                albumItems.Transaction = transaction;
                albumItems.CommandText = """
                    DELETE FROM photo_album_items
                    WHERE substr(photo_key, 1, length($prefix)) = $prefix
                      AND NOT EXISTS (
                          SELECT 1 FROM photos p
                          WHERE p.drive_id = $drive AND p.invalid = 0
                            AND p.drive_id || char(31) || p.item_id = photo_album_items.photo_key
                      );
                    """;
                albumItems.Parameters.AddWithValue("$prefix", prefix);
                albumItems.Parameters.AddWithValue("$drive", driveId);
                await albumItems.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var favorites = connection.CreateCommand())
            {
                favorites.Transaction = transaction;
                favorites.CommandText = """
                    DELETE FROM photo_favorites
                    WHERE substr(photo_key, 1, length($prefix)) = $prefix
                      AND NOT EXISTS (
                          SELECT 1 FROM photos p
                          WHERE p.drive_id = $drive AND p.invalid = 0
                            AND p.drive_id || char(31) || p.item_id = photo_favorites.photo_key
                      );
                    """;
                favorites.Parameters.AddWithValue("$prefix", prefix);
                favorites.Parameters.AddWithValue("$drive", driveId);
                await favorites.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var photos = connection.CreateCommand())
            {
                photos.Transaction = transaction;
                photos.CommandText = "DELETE FROM photos WHERE drive_id=$drive AND invalid=1;";
                photos.Parameters.AddWithValue("$drive", driveId);
                await photos.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var fingerprints = connection.CreateCommand())
            {
                fingerprints.Transaction = transaction;
                fingerprints.CommandText = """
                    DELETE FROM photo_fingerprints
                    WHERE substr(photo_key, 1, length($prefix)) = $prefix
                      AND NOT EXISTS (
                          SELECT 1 FROM photos p
                          WHERE p.drive_id = $drive AND p.invalid = 0
                            AND p.drive_id || char(31) || p.item_id = photo_fingerprints.photo_key
                      );
                    """;
                fingerprints.Parameters.AddWithValue("$prefix", prefix);
                fingerprints.Parameters.AddWithValue("$drive", driveId);
                await fingerprints.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            transaction.Commit();
            return removed;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ResetPhotoIndexAsync(
        string driveId,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            foreach (var sql in new[]
                     {
                         "DELETE FROM photos WHERE drive_id=$drive;",
                         "DELETE FROM folders WHERE drive_id=$drive;",
                         "DELETE FROM scan_queue WHERE drive_id=$drive;",
                         "DELETE FROM scan_state WHERE drive_id=$drive;"
                     })
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = sql;
                command.Parameters.AddWithValue("$drive", driveId);
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var fingerprints = connection.CreateCommand())
            {
                fingerprints.Transaction = transaction;
                fingerprints.CommandText = "DELETE FROM photo_fingerprints WHERE substr(photo_key, 1, length($prefix)) = $prefix;";
                fingerprints.Parameters.AddWithValue("$prefix", driveId + PhotoKey.Separator);
                await fingerprints.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            transaction.Commit();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<string?> GetLastDriveIdAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT value FROM app_meta WHERE key='last_drive_id';";
            return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetLastDriveIdAsync(string driveId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO app_meta (key, value) VALUES ('last_drive_id', $drive)
                ON CONFLICT(key) DO UPDATE SET value=excluded.value;
                """;
            command.Parameters.AddWithValue("$drive", driveId);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    // ---------------------------------------------------------------------
    // Scanner persistence. These methods are intentionally scoped to the same
    // process; every page is committed atomically with its nextLink and queue.
    // ---------------------------------------------------------------------

    public async Task<PhotoScanState?> GetResumableScanAsync(
        string driveId,
        CancellationToken cancellationToken = default)
    {
        var state = await GetScanStateAsync(driveId, cancellationToken).ConfigureAwait(false);
        return state.IsResumable ? state : null;
    }

    public async Task RecordScanFailureBeforeStartAsync(
        string driveId,
        PhotoScanFailureKind kind,
        string message,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            await using (var clearQueue = connection.CreateCommand())
            {
                clearQueue.Transaction = transaction;
                clearQueue.CommandText = "DELETE FROM scan_queue WHERE drive_id=$drive;";
                clearQueue.Parameters.AddWithValue("$drive", driveId);
                await clearQueue.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var state = connection.CreateCommand())
            {
                state.Transaction = transaction;
                state.CommandText = """
                    INSERT INTO scan_state
                        (drive_id, scan_id, status, updated_utc, last_completed_utc,
                         scanned_folders, found_photos, error_kind, error_message)
                    VALUES ($drive, NULL, 'failed', $now, NULL, 0, 0, $kind, $message)
                    ON CONFLICT(drive_id) DO UPDATE SET
                        scan_id = NULL,
                        status = 'failed',
                        updated_utc = excluded.updated_utc,
                        scanned_folders = 0,
                        found_photos = 0,
                        current_folder_id = NULL,
                        current_folder_path = NULL,
                        current_folder_ctag = NULL,
                        current_folder_etag = NULL,
                        next_link = NULL,
                        error_kind = excluded.error_kind,
                        error_message = excluded.error_message;
                    """;
                state.Parameters.AddWithValue("$drive", driveId);
                state.Parameters.AddWithValue("$now", FormatDate(now));
                state.Parameters.AddWithValue("$kind", (int)kind);
                state.Parameters.AddWithValue("$message", message);
                await state.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            transaction.Commit();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> IsRootUnchangedAsync(
        string driveId,
        DriveItem root,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (string.IsNullOrWhiteSpace(root.CTag))
            {
                return false;
            }

            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT complete, ctag, path FROM folders
                WHERE drive_id=$drive AND folder_id=$folder;
                """;
            command.Parameters.AddWithValue("$drive", driveId);
            command.Parameters.AddWithValue("$folder", RootFolderId(root));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            return reader.GetInt32(0) == 1
                   && string.Equals(reader.IsDBNull(2) ? null : reader.GetString(2), string.Empty, StringComparison.Ordinal)
                   && !reader.IsDBNull(1)
                   && string.Equals(reader.GetString(1), root.CTag, StringComparison.Ordinal);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task CompleteUnchangedRootAsync(
        string driveId,
        string scanId,
        DateTimeOffset now,
        DriveItem root,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            await using (var folders = connection.CreateCommand())
            {
                folders.Transaction = transaction;
                folders.CommandText = """
                    UPDATE folders SET last_seen_scan_id=$scan
                    WHERE drive_id=$drive;
                    """;
                folders.Parameters.AddWithValue("$scan", scanId);
                folders.Parameters.AddWithValue("$drive", driveId);
                await folders.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var photos = connection.CreateCommand())
            {
                photos.Transaction = transaction;
                photos.CommandText = """
                    UPDATE photos SET last_seen_scan_id=$scan
                    WHERE drive_id=$drive AND invalid=0;
                    """;
                photos.Parameters.AddWithValue("$scan", scanId);
                photos.Parameters.AddWithValue("$drive", driveId);
                await photos.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await UpsertFolderAsync(
                connection,
                transaction,
                new FolderWrite(
                    driveId,
                    RootFolderId(root),
                    null,
                    root.Name,
                    string.Empty,
                    root.CTag,
                    root.ETag,
                    1,
                    scanId,
                    now),
                cancellationToken).ConfigureAwait(false);

            await DeleteQueueAsync(connection, transaction, driveId, cancellationToken).ConfigureAwait(false);
            await UpsertScanStateAsync(
                connection,
                transaction,
                new ScanStateWrite(
                    driveId,
                    scanId,
                    PhotoScanStatus.Completed,
                    now,
                    now,
                    now,
                    0,
                    0,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null),
                cancellationToken).ConfigureAwait(false);
            transaction.Commit();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task BeginFullScanAsync(
        string driveId,
        string scanId,
        DateTimeOffset now,
        DriveItem root,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            await DeleteQueueAsync(connection, transaction, driveId, cancellationToken).ConfigureAwait(false);
            var rootFolderId = RootFolderId(root);
            await UpsertFolderAsync(
                connection,
                transaction,
                new FolderWrite(
                    driveId,
                    rootFolderId,
                    null,
                    root.Name,
                    string.Empty,
                    root.CTag,
                    root.ETag,
                    0,
                    scanId,
                    null),
                cancellationToken).ConfigureAwait(false);
            await EnqueueFolderAsync(
                connection,
                transaction,
                new FolderQueueWrite(driveId, rootFolderId, string.Empty, root.CTag, root.ETag),
                cancellationToken).ConfigureAwait(false);
            await UpsertScanStateAsync(
                connection,
                transaction,
                new ScanStateWrite(
                    driveId,
                    scanId,
                    PhotoScanStatus.Running,
                    now,
                    now,
                    null,
                    0,
                    0,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null),
                cancellationToken).ConfigureAwait(false);
            transaction.Commit();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ResumeScanAsync(
        string driveId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            await using (var queue = connection.CreateCommand())
            {
                queue.Transaction = transaction;
                // Clear short-lived worker claims and migrate an in-progress page saved by an
                // earlier single-worker schema into the queue row before resuming.
                queue.CommandText = """
                    UPDATE scan_queue
                    SET in_flight = 0,
                        next_link = COALESCE(
                            next_link,
                            (
                                SELECT s.next_link FROM scan_state s
                                WHERE s.drive_id = scan_queue.drive_id
                                  AND s.current_folder_id = scan_queue.folder_id
                            ))
                    WHERE drive_id = $drive;
                    """;
                queue.Parameters.AddWithValue("$drive", driveId);
                await queue.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    UPDATE scan_state
                    SET status='running', updated_utc=$now, error_kind=NULL, error_message=NULL,
                        current_folder_id=NULL, current_folder_path=NULL,
                        current_folder_ctag=NULL, current_folder_etag=NULL, next_link=NULL
                    WHERE drive_id=$drive;
                    """;
                command.Parameters.AddWithValue("$now", FormatDate(now));
                command.Parameters.AddWithValue("$drive", driveId);
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            transaction.Commit();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Atomically claims one queued folder page for a worker. The queue row keeps its saved
    /// nextLink; non-last pages release the claim for the next worker, while the last page
    /// removes the row. Process death leaves a claim that ResumeScanAsync clears.
    /// </summary>
    public async Task<PhotoScanWork?> ClaimNextWorkAsync(
        string driveId,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            string folderId;
            string path;
            string? ctag;
            string? etag;
            string? nextLink;
            await using (var next = connection.CreateCommand())
            {
                next.Transaction = transaction;
                next.CommandText = """
                    SELECT folder_id, path, ctag, etag, next_link FROM scan_queue
                    WHERE drive_id=$drive AND in_flight=0 ORDER BY seq LIMIT 1;
                    """;
                next.Parameters.AddWithValue("$drive", driveId);
                await using var reader = await next.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    transaction.Commit();
                    return null;
                }

                folderId = reader.GetString(0);
                path = reader.GetString(1);
                ctag = reader.IsDBNull(2) ? null : reader.GetString(2);
                etag = reader.IsDBNull(3) ? null : reader.GetString(3);
                nextLink = reader.IsDBNull(4) ? null : reader.GetString(4);
            }

            await using (var claim = connection.CreateCommand())
            {
                claim.Transaction = transaction;
                claim.CommandText = """
                    UPDATE scan_queue SET in_flight=1
                    WHERE drive_id=$drive AND folder_id=$folder;
                    """;
                claim.Parameters.AddWithValue("$drive", driveId);
                claim.Parameters.AddWithValue("$folder", folderId);
                await claim.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            transaction.Commit();
            return new PhotoScanWork(folderId, path, ctag, etag, nextLink);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> HasPendingWorkAsync(
        string driveId,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            return await CountAsync(
                connection,
                "SELECT COUNT(*) FROM scan_queue WHERE drive_id=$drive;",
                driveId,
                cancellationToken).ConfigureAwait(false) > 0;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<PhotoPageApplyResult> ApplyChildrenPageAsync(
        string driveId,
        string scanId,
        PhotoScanWork work,
        IReadOnlyList<DriveItem> items,
        string? nextLink,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            var foundIncrement = 0;
            var skippedFolders = 0;
            var folderPath = work.Path;
            foreach (var item in items)
            {
                if (PhotoImageRules.IsShareShortcut(item) || !PhotoImageRules.IsOwnedByDrive(item, driveId))
                {
                    continue;
                }

                var effective = item.Effective;
                var fullPath = OneDriveWebPaths.Combine(folderPath, effective.Name);
                if (effective.IsFolder)
                {
                    if (string.IsNullOrWhiteSpace(effective.Id))
                    {
                        continue;
                    }

                    var folderId = effective.Id;
                    var existing = await ReadFolderAsync(connection, transaction, driveId, folderId, cancellationToken)
                        .ConfigureAwait(false);
                    var canSkip = existing is { Complete: true }
                                  && string.Equals(existing.Path, fullPath, StringComparison.Ordinal)
                                  && (
                                      (!string.IsNullOrWhiteSpace(effective.CTag) && string.Equals(existing.CTag, effective.CTag, StringComparison.Ordinal))
                                      || (string.IsNullOrWhiteSpace(effective.CTag)
                                          && !string.IsNullOrWhiteSpace(effective.ETag)
                                          && string.Equals(existing.ETag, effective.ETag, StringComparison.Ordinal)));
                    if (canSkip)
                    {
                        await MarkSubtreeSeenAsync(connection, transaction, driveId, scanId, folderId, cancellationToken)
                            .ConfigureAwait(false);
                        await UpsertFolderAsync(
                            connection,
                            transaction,
                            new FolderWrite(
                                driveId,
                                folderId,
                                work.FolderId,
                                effective.Name,
                                fullPath,
                                effective.CTag,
                                effective.ETag,
                                1,
                                scanId,
                                now),
                            cancellationToken).ConfigureAwait(false);
                        skippedFolders++;
                    }
                    else
                    {
                        await UpsertFolderAsync(
                            connection,
                            transaction,
                            new FolderWrite(
                                driveId,
                                folderId,
                                work.FolderId,
                                effective.Name,
                                fullPath,
                                effective.CTag,
                                effective.ETag,
                                0,
                                scanId,
                                null),
                            cancellationToken).ConfigureAwait(false);
                        await EnqueueFolderAsync(
                            connection,
                            transaction,
                            new FolderQueueWrite(driveId, folderId, fullPath, effective.CTag, effective.ETag),
                            cancellationToken).ConfigureAwait(false);
                    }
                }
                else if (PhotoImageRules.Classify(item) is not null)
                {
                    var existing = await ReadPhotoStateAsync(connection, transaction, driveId, effective.Id, cancellationToken)
                        .ConfigureAwait(false);
                    var sameEtag = !string.IsNullOrWhiteSpace(effective.ETag)
                                   && existing is not null
                                   && !existing.Invalid
                                   && string.Equals(existing.ETag, effective.ETag, StringComparison.Ordinal);
                    if (sameEtag)
                    {
                        await using var update = connection.CreateCommand();
                        update.Transaction = transaction;
                        update.CommandText = """
                            UPDATE photos
                            SET name=$name, parent_folder_id=$folder, folder_path=$folderPath,
                                path=$path, web_url=$web, last_seen_scan_id=$scan
                            WHERE drive_id=$drive AND item_id=$item;
                            """;
                        update.Parameters.AddWithValue("$name", effective.Name);
                        update.Parameters.AddWithValue("$folder", work.FolderId);
                        update.Parameters.AddWithValue("$folderPath", folderPath);
                        update.Parameters.AddWithValue("$path", fullPath);
                        update.Parameters.AddWithValue("$web", (object?)effective.WebUrl ?? DBNull.Value);
                        update.Parameters.AddWithValue("$scan", scanId);
                        update.Parameters.AddWithValue("$drive", driveId);
                        update.Parameters.AddWithValue("$item", effective.Id);
                        await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                        if (!string.Equals(existing!.LastSeenScanId, scanId, StringComparison.Ordinal))
                        {
                            foundIncrement++;
                        }
                    }
                    else
                    {
                        var photo = PhotoItemFactory.Create(
                            item,
                            driveId,
                            work.FolderId,
                            folderPath,
                            fullPath,
                            now);
                        await UpsertPhotoAsync(connection, transaction, photo, scanId, cancellationToken)
                            .ConfigureAwait(false);
                        if (existing is null || !string.Equals(existing.LastSeenScanId, scanId, StringComparison.Ordinal))
                        {
                            foundIncrement++;
                        }
                    }
                }
            }

            var folderCompleted = string.IsNullOrWhiteSpace(nextLink);
            await using (var state = connection.CreateCommand())
            {
                state.Transaction = transaction;
                state.CommandText = folderCompleted
                    ? """
                      UPDATE scan_state
                      SET found_photos = found_photos + $found,
                          scanned_folders = scanned_folders + 1,
                          updated_utc = $now
                      WHERE drive_id = $drive;
                      """
                    : """
                      UPDATE scan_state
                      SET found_photos = found_photos + $found,
                          updated_utc = $now
                      WHERE drive_id = $drive;
                      """;
                state.Parameters.AddWithValue("$found", foundIncrement);
                state.Parameters.AddWithValue("$now", FormatDate(now));
                state.Parameters.AddWithValue("$drive", driveId);

                await state.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (folderCompleted)
            {
                await using (var done = connection.CreateCommand())
                {
                    done.Transaction = transaction;
                    done.CommandText = """
                        UPDATE folders
                        SET complete=1, last_scanned_utc=$now, last_seen_scan_id=$scan
                        WHERE drive_id=$drive AND folder_id=$folder;
                        DELETE FROM scan_queue
                        WHERE drive_id=$drive AND folder_id=$folder;
                        """;
                    done.Parameters.AddWithValue("$now", FormatDate(now));
                    done.Parameters.AddWithValue("$scan", scanId);
                    done.Parameters.AddWithValue("$drive", driveId);
                    done.Parameters.AddWithValue("$folder", work.FolderId);
                    await done.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            else
            {
                await using var nextPage = connection.CreateCommand();
                nextPage.Transaction = transaction;
                nextPage.CommandText = """
                    UPDATE scan_queue
                    SET next_link=$next, in_flight=0
                    WHERE drive_id=$drive AND folder_id=$folder;
                    """;
                nextPage.Parameters.AddWithValue("$next", nextLink!);
                nextPage.Parameters.AddWithValue("$drive", driveId);
                nextPage.Parameters.AddWithValue("$folder", work.FolderId);
                await nextPage.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var stateRead = connection.CreateCommand())
            {
                stateRead.Transaction = transaction;
                stateRead.CommandText = """
                    SELECT scanned_folders, found_photos,
                           (SELECT COUNT(*) FROM photos WHERE drive_id=$drive AND invalid=0)
                    FROM scan_state WHERE drive_id=$drive;
                    """;
                stateRead.Parameters.AddWithValue("$drive", driveId);
                await using var reader = await stateRead.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                var scannedFolders = 0;
                var foundPhotos = 0;
                var activePhotos = 0;
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    scannedFolders = reader.GetInt32(0);
                    foundPhotos = reader.GetInt32(1);
                    activePhotos = reader.GetInt32(2);
                }

                await reader.DisposeAsync().ConfigureAwait(false);
                transaction.Commit();
                return new PhotoPageApplyResult(
                    scannedFolders,
                    foundPhotos,
                    activePhotos,
                    skippedFolders,
                    folderCompleted);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<PhotoScanResult> CompleteScanAsync(
        string driveId,
        string scanId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            var activeBefore = await CountAsync(
                connection,
                "SELECT COUNT(*) FROM photos WHERE drive_id=$drive AND invalid=0;",
                driveId,
                cancellationToken,
                transaction).ConfigureAwait(false);
            await using (var invalidate = connection.CreateCommand())
            {
                invalidate.Transaction = transaction;
                invalidate.CommandText = """
                    UPDATE photos
                    SET invalid=1, invalidated_utc=$now
                    WHERE drive_id=$drive AND invalid=0
                      AND (last_seen_scan_id IS NULL OR last_seen_scan_id <> $scan);
                    """;
                invalidate.Parameters.AddWithValue("$now", FormatDate(now));
                invalidate.Parameters.AddWithValue("$drive", driveId);
                invalidate.Parameters.AddWithValue("$scan", scanId);
                await invalidate.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var activeAfter = await CountAsync(
                connection,
                "SELECT COUNT(*) FROM photos WHERE drive_id=$drive AND invalid=0;",
                driveId,
                cancellationToken,
                transaction).ConfigureAwait(false);
            var invalidatedCount = Math.Max(0, activeBefore - activeAfter);

            await using (var folders = connection.CreateCommand())
            {
                folders.Transaction = transaction;
                folders.CommandText = """
                    DELETE FROM folders
                    WHERE drive_id=$drive AND (last_seen_scan_id IS NULL OR last_seen_scan_id <> $scan);
                    """;
                folders.Parameters.AddWithValue("$drive", driveId);
                folders.Parameters.AddWithValue("$scan", scanId);
                await folders.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await DeleteQueueAsync(connection, transaction, driveId, cancellationToken).ConfigureAwait(false);
            await using (var state = connection.CreateCommand())
            {
                state.Transaction = transaction;
                state.CommandText = """
                    UPDATE scan_state
                    SET status='completed', updated_utc=$now, last_completed_utc=$now,
                        current_folder_id=NULL, current_folder_path=NULL,
                        current_folder_ctag=NULL, current_folder_etag=NULL,
                        next_link=NULL, error_kind=NULL, error_message=NULL
                    WHERE drive_id=$drive AND scan_id=$scan;
                    """;
                state.Parameters.AddWithValue("$now", FormatDate(now));
                state.Parameters.AddWithValue("$drive", driveId);
                state.Parameters.AddWithValue("$scan", scanId);
                await state.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var read = connection.CreateCommand())
            {
                read.Transaction = transaction;
                read.CommandText = "SELECT scanned_folders, found_photos FROM scan_state WHERE drive_id=$drive;";
                read.Parameters.AddWithValue("$drive", driveId);
                await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                var scanned = 0;
                var found = 0;
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    scanned = reader.GetInt32(0);
                    found = reader.GetInt32(1);
                }

                await reader.DisposeAsync().ConfigureAwait(false);
                transaction.Commit();
                return new PhotoScanResult(PhotoScanStatus.Completed, scanned, found, invalidatedCount, 0, false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task PauseScanAsync(
        string driveId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        await SetScanFailureStatusAsync(driveId, PhotoScanStatus.Paused, now, null, null, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task FailScanAsync(
        string driveId,
        PhotoScanFailureKind kind,
        string message,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        await SetScanFailureStatusAsync(driveId, PhotoScanStatus.Failed, now, kind, message, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task SetScanFailureStatusAsync(
        string driveId,
        PhotoScanStatus status,
        DateTimeOffset now,
        PhotoScanFailureKind? kind,
        string? message,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE scan_state
                SET status=$status, updated_utc=$now, error_kind=$kind, error_message=$message
                WHERE drive_id=$drive;
                UPDATE scan_queue SET in_flight=0 WHERE drive_id=$drive;
                """;
            command.Parameters.AddWithValue("$status", StatusToDb(status));
            command.Parameters.AddWithValue("$now", FormatDate(now));
            command.Parameters.AddWithValue("$kind", kind.HasValue ? (object)(int)kind.Value : DBNull.Value);
            command.Parameters.AddWithValue("$message", (object?)message ?? DBNull.Value);
            command.Parameters.AddWithValue("$drive", driveId);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
    }

    // ---------------------------------------------------------------------
    // Low-level helpers
    // ---------------------------------------------------------------------

    private static async Task EnsureScanQueueColumnsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA table_info(scan_queue);";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                columns.Add(reader.GetString(1));
            }
        }

        if (!columns.Contains("next_link"))
        {
            await using var addNextLink = connection.CreateCommand();
            addNextLink.CommandText = "ALTER TABLE scan_queue ADD COLUMN next_link TEXT NULL;";
            await addNextLink.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!columns.Contains("in_flight"))
        {
            await using var addInFlight = connection.CreateCommand();
            addInFlight.CommandText = "ALTER TABLE scan_queue ADD COLUMN in_flight INTEGER NOT NULL DEFAULT 0;";
            await addInFlight.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Photo libraries created before 2.0 only index images. Adding media_kind / duration_ms is
    /// an in-place migration; cached folder signatures are cleared once so the next scan lists
    /// children again and picks up videos that unchanged-root / unchanged-subtree fast paths
    /// would otherwise skip. Existing image rows keep media_kind = 0 (Image) without a rewrite.
    /// </summary>
    private static async Task EnsurePhotoColumnsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA table_info(photos);";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                columns.Add(reader.GetString(1));
            }
        }

        var migrated = false;
        if (!columns.Contains("media_kind"))
        {
            await using var addMediaKind = connection.CreateCommand();
            addMediaKind.CommandText = "ALTER TABLE photos ADD COLUMN media_kind INTEGER NOT NULL DEFAULT 0;";
            await addMediaKind.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            migrated = true;
        }

        if (!columns.Contains("duration_ms"))
        {
            await using var addDuration = connection.CreateCommand();
            addDuration.CommandText = "ALTER TABLE photos ADD COLUMN duration_ms INTEGER NULL;";
            await addDuration.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (migrated)
        {
            // Videos were never indexed before 2.0. Clearing every cached folder signature makes
            // the next scan list each folder's children again (an unchanged subfolder cTag would
            // otherwise skip its whole subtree and hide videos inside it). Image rows keep their
            // eTags, so unchanged image metadata is still not rewritten.
            await using var invalidateFolders = connection.CreateCommand();
            invalidateFolders.CommandText = "UPDATE folders SET ctag=NULL, etag=NULL;";
            await invalidateFolders.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout=5000;";
        await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(PhotoLibraryStore));
        }
    }

    private static async Task<int> CountAsync(
        SqliteConnection connection,
        string sql,
        string driveId,
        CancellationToken cancellationToken,
        SqliteTransaction? transaction = null)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("$drive", driveId);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    private static async Task SetFavoriteCoreAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string photoKey,
        bool favorite,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        if (favorite)
        {
            command.CommandText = """
                INSERT OR IGNORE INTO photo_favorites (photo_key, added_utc)
                VALUES ($key, $now);
                """;
            command.Parameters.AddWithValue("$key", photoKey);
            command.Parameters.AddWithValue("$now", FormatDate(now));
        }
        else
        {
            command.CommandText = "DELETE FROM photo_favorites WHERE photo_key=$key;";
            command.Parameters.AddWithValue("$key", photoKey);
        }

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<List<PhotoAlbum>> GetAlbumsCoreAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT a.id, a.name, a.created_utc, a.updated_utc, i.photo_key,
                   COALESCE(p.invalid, -1)
            FROM photo_albums a
            LEFT JOIN photo_album_items i ON i.album_id=a.id
            LEFT JOIN photos p ON p.drive_id || char(31) || p.item_id = i.photo_key
            ORDER BY a.created_utc, a.id, i.id;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var albums = new List<PhotoAlbum>();
        var byId = new Dictionary<string, PhotoAlbum>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var id = reader.GetString(0);
            if (!byId.TryGetValue(id, out var album))
            {
                album = new PhotoAlbum
                {
                    Id = id,
                    Name = reader.GetString(1),
                    CreatedUtc = ParseDate(reader.IsDBNull(2) ? null : reader.GetString(2)) ?? DateTimeOffset.MinValue,
                    UpdatedUtc = ParseDate(reader.IsDBNull(3) ? null : reader.GetString(3)) ?? DateTimeOffset.MinValue
                };
                byId[id] = album;
                albums.Add(album);
            }

            if (reader.IsDBNull(4))
            {
                continue;
            }

            var key = reader.GetString(4);
            if (!reader.IsDBNull(5) && reader.GetInt32(5) == 0)
            {
                album.PhotoKeys.Add(key);
            }
            else
            {
                album.InvalidPhotoCount++;
            }
        }

        return albums;
    }

    private static async Task<bool> AlbumExistsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string albumId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM photo_albums WHERE id=$id;";
        command.Parameters.AddWithValue("$id", albumId);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)) > 0;
    }

    private static async Task<PhotoScanState> ReadScanStateAsync(
        SqliteConnection connection,
        string driveId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {ScanColumns},
                   (SELECT COUNT(*) FROM scan_queue q WHERE q.drive_id = scan_state.drive_id)
            FROM scan_state WHERE drive_id=$drive;
            """;
        command.Parameters.AddWithValue("$drive", driveId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new PhotoScanState { DriveId = driveId, Status = PhotoScanStatus.Never };
        }

        return new PhotoScanState
        {
            DriveId = reader.GetString(0),
            ScanId = reader.IsDBNull(1) ? null : reader.GetString(1),
            Status = StatusFromDb(reader.GetString(2)),
            StartedUtc = ParseDate(reader.IsDBNull(3) ? null : reader.GetString(3)),
            UpdatedUtc = ParseDate(reader.IsDBNull(4) ? null : reader.GetString(4)),
            LastCompletedUtc = ParseDate(reader.IsDBNull(5) ? null : reader.GetString(5)),
            ScannedFolders = reader.GetInt32(6),
            FoundPhotos = reader.GetInt32(7),
            CurrentFolderId = reader.IsDBNull(8) ? null : reader.GetString(8),
            CurrentFolderPath = reader.IsDBNull(9) ? null : reader.GetString(9),
            NextLink = reader.IsDBNull(12) ? null : reader.GetString(12),
            ErrorKind = reader.IsDBNull(13) ? null : (PhotoScanFailureKind)reader.GetInt32(13),
            ErrorMessage = reader.IsDBNull(14) ? null : reader.GetString(14),
            PendingFolders = reader.GetInt32(15)
        };
    }

    private static PhotoItem ReadPhoto(SqliteDataReader reader)
    {
        return new PhotoItem
        {
            DriveId = reader.GetString(0),
            ItemId = reader.GetString(1),
            Name = reader.GetString(2),
            ParentFolderId = reader.GetString(3),
            FolderPath = reader.GetString(4),
            Path = reader.GetString(5),
            Size = reader.GetInt64(6),
            ETag = reader.IsDBNull(7) ? null : reader.GetString(7),
            CTag = reader.IsDBNull(8) ? null : reader.GetString(8),
            MimeType = reader.IsDBNull(9) ? null : reader.GetString(9),
            WebUrl = reader.IsDBNull(10) ? null : reader.GetString(10),
            CreatedDateTime = ParseDate(reader.IsDBNull(11) ? null : reader.GetString(11)),
            LastModifiedDateTime = ParseDate(reader.IsDBNull(12) ? null : reader.GetString(12)),
            TakenDateTime = ParseDate(reader.IsDBNull(13) ? null : reader.GetString(13)),
            TimeSource = (PhotoTimeSource)reader.GetInt32(14),
            Width = reader.IsDBNull(15) ? null : reader.GetInt32(15),
            Height = reader.IsDBNull(16) ? null : reader.GetInt32(16),
            CameraMake = reader.IsDBNull(17) ? null : reader.GetString(17),
            CameraModel = reader.IsDBNull(18) ? null : reader.GetString(18),
            ExposureText = reader.IsDBNull(19) ? null : reader.GetString(19),
            FNumber = reader.IsDBNull(20) ? null : reader.GetDouble(20),
            Iso = reader.IsDBNull(21) ? null : reader.GetInt32(21),
            FocalLength = reader.IsDBNull(22) ? null : reader.GetDouble(22),
            Orientation = reader.IsDBNull(23) ? null : reader.GetInt32(23),
            IsInvalid = reader.GetInt32(24) != 0,
            InvalidatedAt = ParseDate(reader.IsDBNull(25) ? null : reader.GetString(25)),
            IndexedAt = ParseDate(reader.IsDBNull(26) ? null : reader.GetString(26)) ?? DateTimeOffset.MinValue,
            MediaKind = reader.IsDBNull(27) ? PhotoMediaKind.Image : (PhotoMediaKind)reader.GetInt32(27),
            DurationMs = reader.IsDBNull(28) ? null : reader.GetInt64(28)
        };
    }

    private static async Task UpsertPhotoAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        PhotoItem photo,
        string scanId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO photos (
                drive_id, item_id, name, parent_folder_id, folder_path, path, size, etag, ctag,
                mime_type, web_url, created_utc, modified_utc, taken_utc, time_source, width, height,
                camera_make, camera_model, exposure_text, f_number, iso, focal_length, orientation,
                invalid, invalidated_utc, last_seen_scan_id, indexed_utc, media_kind, duration_ms
            ) VALUES (
                $drive, $item, $name, $folder, $folderPath, $path, $size, $etag, $ctag,
                $mime, $web, $created, $modified, $taken, $source, $width, $height,
                $make, $model, $exposure, $fnumber, $iso, $focal, $orientation,
                0, NULL, $scan, $indexed, $mediaKind, $duration
            )
            ON CONFLICT(drive_id, item_id) DO UPDATE SET
                name=excluded.name, parent_folder_id=excluded.parent_folder_id,
                folder_path=excluded.folder_path, path=excluded.path, size=excluded.size,
                etag=excluded.etag, ctag=excluded.ctag, mime_type=excluded.mime_type,
                web_url=excluded.web_url, created_utc=excluded.created_utc,
                modified_utc=excluded.modified_utc, taken_utc=excluded.taken_utc,
                time_source=excluded.time_source, width=excluded.width, height=excluded.height,
                camera_make=excluded.camera_make, camera_model=excluded.camera_model,
                exposure_text=excluded.exposure_text, f_number=excluded.f_number,
                iso=excluded.iso, focal_length=excluded.focal_length, orientation=excluded.orientation,
                invalid=0, invalidated_utc=NULL, last_seen_scan_id=excluded.last_seen_scan_id,
                indexed_utc=excluded.indexed_utc, media_kind=excluded.media_kind,
                duration_ms=excluded.duration_ms;
            """;
        command.Parameters.AddWithValue("$drive", photo.DriveId);
        command.Parameters.AddWithValue("$item", photo.ItemId);
        command.Parameters.AddWithValue("$name", photo.Name);
        command.Parameters.AddWithValue("$folder", photo.ParentFolderId);
        command.Parameters.AddWithValue("$folderPath", photo.FolderPath);
        command.Parameters.AddWithValue("$path", photo.Path);
        command.Parameters.AddWithValue("$size", photo.Size);
        command.Parameters.AddWithValue("$etag", (object?)photo.ETag ?? DBNull.Value);
        command.Parameters.AddWithValue("$ctag", (object?)photo.CTag ?? DBNull.Value);
        command.Parameters.AddWithValue("$mime", (object?)photo.MimeType ?? DBNull.Value);
        command.Parameters.AddWithValue("$web", (object?)photo.WebUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", (object?)FormatDate(photo.CreatedDateTime) ?? DBNull.Value);
        command.Parameters.AddWithValue("$modified", (object?)FormatDate(photo.LastModifiedDateTime) ?? DBNull.Value);
        command.Parameters.AddWithValue("$taken", (object?)FormatDate(photo.TakenDateTime) ?? DBNull.Value);
        command.Parameters.AddWithValue("$source", (int)photo.TimeSource);
        command.Parameters.AddWithValue("$width", photo.Width.HasValue ? (object)photo.Width.Value : DBNull.Value);
        command.Parameters.AddWithValue("$height", photo.Height.HasValue ? (object)photo.Height.Value : DBNull.Value);
        command.Parameters.AddWithValue("$make", (object?)photo.CameraMake ?? DBNull.Value);
        command.Parameters.AddWithValue("$model", (object?)photo.CameraModel ?? DBNull.Value);
        command.Parameters.AddWithValue("$exposure", (object?)photo.ExposureText ?? DBNull.Value);
        command.Parameters.AddWithValue("$fnumber", photo.FNumber.HasValue ? (object)photo.FNumber.Value : DBNull.Value);
        command.Parameters.AddWithValue("$iso", photo.Iso.HasValue ? (object)photo.Iso.Value : DBNull.Value);
        command.Parameters.AddWithValue("$focal", photo.FocalLength.HasValue ? (object)photo.FocalLength.Value : DBNull.Value);
        command.Parameters.AddWithValue("$orientation", photo.Orientation.HasValue ? (object)photo.Orientation.Value : DBNull.Value);
        command.Parameters.AddWithValue("$scan", scanId);
        command.Parameters.AddWithValue("$indexed", FormatDate(photo.IndexedAt));
        command.Parameters.AddWithValue("$mediaKind", (int)photo.MediaKind);
        command.Parameters.AddWithValue("$duration", photo.DurationMs.HasValue ? (object)photo.DurationMs.Value : DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<PhotoStateRow?> ReadPhotoStateAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string driveId,
        string itemId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT etag, invalid, last_seen_scan_id FROM photos
            WHERE drive_id=$drive AND item_id=$item;
            """;
        command.Parameters.AddWithValue("$drive", driveId);
        command.Parameters.AddWithValue("$item", itemId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new PhotoStateRow(
            reader.IsDBNull(0) ? null : reader.GetString(0),
            reader.GetInt32(1) != 0,
            reader.IsDBNull(2) ? null : reader.GetString(2));
    }

    private static async Task<FolderRow?> ReadFolderAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string driveId,
        string folderId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT path, ctag, etag, complete FROM folders
            WHERE drive_id=$drive AND folder_id=$folder;
            """;
        command.Parameters.AddWithValue("$drive", driveId);
        command.Parameters.AddWithValue("$folder", folderId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new FolderRow(
            reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.GetInt32(3) != 0);
    }

    private static async Task UpsertFolderAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        FolderWrite folder,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO folders (
                drive_id, folder_id, parent_folder_id, name, path, ctag, etag,
                complete, last_seen_scan_id, last_scanned_utc
            ) VALUES (
                $drive, $folder, $parent, $name, $path, $ctag, $etag,
                $complete, $scan, $scanned
            )
            ON CONFLICT(drive_id, folder_id) DO UPDATE SET
                parent_folder_id=excluded.parent_folder_id,
                name=excluded.name,
                path=excluded.path,
                ctag=excluded.ctag,
                etag=excluded.etag,
                complete=excluded.complete,
                last_seen_scan_id=excluded.last_seen_scan_id,
                last_scanned_utc=COALESCE(excluded.last_scanned_utc, folders.last_scanned_utc);
            """;
        command.Parameters.AddWithValue("$drive", folder.DriveId);
        command.Parameters.AddWithValue("$folder", folder.FolderId);
        command.Parameters.AddWithValue("$parent", (object?)folder.ParentFolderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$name", (object?)folder.Name ?? DBNull.Value);
        command.Parameters.AddWithValue("$path", folder.Path);
        command.Parameters.AddWithValue("$ctag", (object?)folder.CTag ?? DBNull.Value);
        command.Parameters.AddWithValue("$etag", (object?)folder.ETag ?? DBNull.Value);
        command.Parameters.AddWithValue("$complete", folder.Complete);
        command.Parameters.AddWithValue("$scan", folder.ScanId);
        command.Parameters.AddWithValue("$scanned", (object?)FormatDate(folder.LastScannedUtc) ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task EnqueueFolderAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        FolderQueueWrite folder,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT OR IGNORE INTO scan_queue (drive_id, folder_id, path, ctag, etag)
            VALUES ($drive, $folder, $path, $ctag, $etag);
            """;
        command.Parameters.AddWithValue("$drive", folder.DriveId);
        command.Parameters.AddWithValue("$folder", folder.FolderId);
        command.Parameters.AddWithValue("$path", folder.Path);
        command.Parameters.AddWithValue("$ctag", (object?)folder.CTag ?? DBNull.Value);
        command.Parameters.AddWithValue("$etag", (object?)folder.ETag ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task MarkSubtreeSeenAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string driveId,
        string scanId,
        string folderId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            WITH RECURSIVE subtree(id) AS (
                SELECT $folder
                UNION ALL
                SELECT f.folder_id FROM folders f
                JOIN subtree s ON f.parent_folder_id = s.id
                WHERE f.drive_id = $drive
            )
            UPDATE folders SET last_seen_scan_id = $scan
            WHERE drive_id = $drive AND folder_id IN (SELECT id FROM subtree);

            WITH RECURSIVE subtree(id) AS (
                SELECT $folder
                UNION ALL
                SELECT f.folder_id FROM folders f
                JOIN subtree s ON f.parent_folder_id = s.id
                WHERE f.drive_id = $drive
            )
            UPDATE photos SET last_seen_scan_id = $scan
            WHERE drive_id = $drive AND invalid = 0
              AND parent_folder_id IN (SELECT id FROM subtree);
            """;
        command.Parameters.AddWithValue("$folder", folderId);
        command.Parameters.AddWithValue("$drive", driveId);
        command.Parameters.AddWithValue("$scan", scanId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task DeleteQueueAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string driveId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM scan_queue WHERE drive_id=$drive;";
        command.Parameters.AddWithValue("$drive", driveId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task UpsertScanStateAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ScanStateWrite state,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            INSERT INTO scan_state (
                drive_id, scan_id, status, started_utc, updated_utc, last_completed_utc,
                scanned_folders, found_photos, current_folder_id, current_folder_path,
                current_folder_ctag, current_folder_etag, next_link, error_kind, error_message
            ) VALUES (
                $drive, $scan, $status, $started, $updated, $lastCompleted,
                $scanned, $found, $currentId, $currentPath, $currentCtag, $currentEtag,
                $next, $errorKind, $errorMessage
            )
            ON CONFLICT(drive_id) DO UPDATE SET
                scan_id=excluded.scan_id,
                status=excluded.status,
                started_utc=excluded.started_utc,
                updated_utc=excluded.updated_utc,
                last_completed_utc=COALESCE(excluded.last_completed_utc, scan_state.last_completed_utc),
                scanned_folders=excluded.scanned_folders,
                found_photos=excluded.found_photos,
                current_folder_id=excluded.current_folder_id,
                current_folder_path=excluded.current_folder_path,
                current_folder_ctag=excluded.current_folder_ctag,
                current_folder_etag=excluded.current_folder_etag,
                next_link=excluded.next_link,
                error_kind=excluded.error_kind,
                error_message=excluded.error_message;
            """;
        command.Parameters.AddWithValue("$drive", state.DriveId);
        command.Parameters.AddWithValue("$scan", (object?)state.ScanId ?? DBNull.Value);
        command.Parameters.AddWithValue("$status", StatusToDb(state.Status));
        command.Parameters.AddWithValue("$started", (object?)FormatDate(state.StartedUtc) ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", (object?)FormatDate(state.UpdatedUtc) ?? DBNull.Value);
        command.Parameters.AddWithValue("$lastCompleted", (object?)FormatDate(state.LastCompletedUtc) ?? DBNull.Value);
        command.Parameters.AddWithValue("$scanned", state.ScannedFolders);
        command.Parameters.AddWithValue("$found", state.FoundPhotos);
        command.Parameters.AddWithValue("$currentId", (object?)state.CurrentFolderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$currentPath", (object?)state.CurrentFolderPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$currentCtag", (object?)state.CurrentFolderCTag ?? DBNull.Value);
        command.Parameters.AddWithValue("$currentEtag", (object?)state.CurrentFolderETag ?? DBNull.Value);
        command.Parameters.AddWithValue("$next", (object?)state.NextLink ?? DBNull.Value);
        command.Parameters.AddWithValue("$errorKind", state.ErrorKind.HasValue ? (object)(int)state.ErrorKind.Value : DBNull.Value);
        command.Parameters.AddWithValue("$errorMessage", (object?)state.ErrorMessage ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string RootFolderId(DriveItem root)
    {
        return string.IsNullOrWhiteSpace(root.Id) ? "root" : root.Id;
    }

    private static string ValidateAlbumName(string name)
    {
        var normalized = name?.Trim() ?? string.Empty;
        if (normalized.Length == 0)
        {
            throw new PhotoAlbumException("相簿名称不能为空。");
        }

        if (normalized.Length > 80)
        {
            throw new PhotoAlbumException("相簿名称不能超过 80 个字符。");
        }

        return normalized;
    }

    private static string StatusToDb(PhotoScanStatus status) => status switch
    {
        PhotoScanStatus.Running => "running",
        PhotoScanStatus.Paused => "paused",
        PhotoScanStatus.Completed => "completed",
        PhotoScanStatus.Failed => "failed",
        _ => "never"
    };

    private static PhotoScanStatus StatusFromDb(string status) => status switch
    {
        "running" => PhotoScanStatus.Running,
        "paused" => PhotoScanStatus.Paused,
        "completed" => PhotoScanStatus.Completed,
        "failed" => PhotoScanStatus.Failed,
        _ => PhotoScanStatus.Never
    };

    private static string? FormatDate(DateTimeOffset? value)
    {
        return value?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    }

    private static DateTimeOffset? ParseDate(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    }

    private sealed record FolderWrite(
        string DriveId,
        string FolderId,
        string? ParentFolderId,
        string? Name,
        string Path,
        string? CTag,
        string? ETag,
        int Complete,
        string ScanId,
        DateTimeOffset? LastScannedUtc);

    private sealed record FolderQueueWrite(string DriveId, string FolderId, string Path, string? CTag, string? ETag);

    private sealed record FolderRow(string Path, string? CTag, string? ETag, bool Complete);

    private sealed record PhotoStateRow(string? ETag, bool Invalid, string? LastSeenScanId);

    private sealed record ScanStateWrite(
        string DriveId,
        string? ScanId,
        PhotoScanStatus Status,
        DateTimeOffset? StartedUtc,
        DateTimeOffset? UpdatedUtc,
        DateTimeOffset? LastCompletedUtc,
        int ScannedFolders,
        int FoundPhotos,
        string? CurrentFolderId,
        string? CurrentFolderPath,
        string? CurrentFolderCTag,
        string? CurrentFolderETag,
        string? NextLink,
        PhotoScanFailureKind? ErrorKind,
        string? ErrorMessage);
}

public sealed record PhotoScanWork(
    string FolderId,
    string Path,
    string? CTag,
    string? ETag,
    string? NextLink);

public sealed record PhotoPageApplyResult(
    int ScannedFolders,
    int FoundPhotos,
    int ActivePhotos,
    int SkippedFolders,
    bool FolderCompleted);
