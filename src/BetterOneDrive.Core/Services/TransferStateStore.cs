using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterOneDrive.Core.Services;

/// <summary>Resume metadata for one interrupted download. The partial bytes stay in <see cref="PartialPath"/>.</summary>
public sealed class DownloadCheckpoint
{
    public string Destination { get; set; } = string.Empty;

    public string ItemId { get; set; } = string.Empty;

    public string? ETag { get; set; }

    public long TotalBytes { get; set; }

    public string PartialPath { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Resume metadata for an upload session. Byte offset is tracked by the local file itself.</summary>
public sealed class UploadCheckpoint
{
    public string LocalPath { get; set; } = string.Empty;

    public string RemotePath { get; set; } = string.Empty;

    public long Size { get; set; }

    public long LastWriteTimeUtcTicks { get; set; }

    public string UploadUrl { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }
}

/// <summary>
/// Local-only store of resumable transfer checkpoints. It lives under the application data
/// directory (never in OneDrive or the release folder) and never stores file contents or tokens.
/// The store is best-effort: a damaged file only loses resume information, not transfers.
/// </summary>
public sealed class TransferStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _sync = new();
    private readonly string _file;
    private TransferStateDocument _document;

    public TransferStateStore(string? directory = null)
    {
        BaseDirectory = string.IsNullOrWhiteSpace(directory) ? DefaultDirectory : directory;
        _file = Path.Combine(BaseDirectory, "transfers.json");
        _document = Load();
    }

    public string BaseDirectory { get; }

    public static string DefaultDirectory
    {
        get
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local))
            {
                local = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            }

            if (string.IsNullOrWhiteSpace(local))
            {
                local = AppContext.BaseDirectory;
            }

            return Path.Combine(local, "BetterOneDrive", "transfers");
        }
    }

    public DownloadCheckpoint? GetDownload(string destination)
    {
        var key = NormalizePath(destination);
        lock (_sync)
        {
            return _document.Downloads.TryGetValue(key, out var value) ? Clone(value) : null;
        }
    }

    public void SaveDownload(DownloadCheckpoint checkpoint)
    {
        var key = NormalizePath(checkpoint.Destination);
        lock (_sync)
        {
            _document.Downloads[key] = Clone(checkpoint);
            Save();
        }
    }

    public void RemoveDownload(string destination)
    {
        var key = NormalizePath(destination);
        lock (_sync)
        {
            if (_document.Downloads.Remove(key))
            {
                Save();
            }
        }
    }

    public UploadCheckpoint? GetUpload(string localPath, string remotePath, long size, long lastWriteUtcTicks)
    {
        var key = UploadKey(localPath, remotePath);
        lock (_sync)
        {
            if (!_document.Uploads.TryGetValue(key, out var value))
            {
                return null;
            }

            if (value.Size != size || value.LastWriteTimeUtcTicks != lastWriteUtcTicks)
            {
                _document.Uploads.Remove(key);
                Save();
                return null;
            }

            return Clone(value);
        }
    }

    public void SaveUpload(UploadCheckpoint checkpoint)
    {
        var key = UploadKey(checkpoint.LocalPath, checkpoint.RemotePath);
        lock (_sync)
        {
            _document.Uploads[key] = Clone(checkpoint);
            Save();
        }
    }

    public void RemoveUpload(string localPath, string remotePath)
    {
        var key = UploadKey(localPath, remotePath);
        lock (_sync)
        {
            if (_document.Uploads.Remove(key))
            {
                Save();
            }
        }
    }

    public int DownloadCount
    {
        get
        {
            lock (_sync)
            {
                return _document.Downloads.Count;
            }
        }
    }

    public int UploadCount
    {
        get
        {
            lock (_sync)
            {
                return _document.Uploads.Count;
            }
        }
    }

    /// <summary>Drops checkpoints older than <paramref name="maxAge"/>; returns how many were removed.</summary>
    public int Prune(TimeSpan maxAge)
    {
        var cutoff = DateTimeOffset.UtcNow - maxAge;
        lock (_sync)
        {
            var staleDownloads = _document.Downloads
                .Where(pair => pair.Value.UpdatedAt < cutoff)
                .Select(pair => pair.Key)
                .ToList();
            var staleUploads = _document.Uploads
                .Where(pair => pair.Value.UpdatedAt < cutoff)
                .Select(pair => pair.Key)
                .ToList();
            foreach (var key in staleDownloads)
            {
                _document.Downloads.Remove(key);
            }

            foreach (var key in staleUploads)
            {
                _document.Uploads.Remove(key);
            }

            if (staleDownloads.Count + staleUploads.Count > 0)
            {
                Save();
            }

            return staleDownloads.Count + staleUploads.Count;
        }
    }

    private TransferStateDocument Load()
    {
        try
        {
            if (!File.Exists(_file))
            {
                return new TransferStateDocument();
            }

            var json = File.ReadAllText(_file);
            return JsonSerializer.Deserialize<TransferStateDocument>(json, JsonOptions) ?? new TransferStateDocument();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not read transfer checkpoints; resume data was reset.", ex);
            return new TransferStateDocument();
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(BaseDirectory);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_document, JsonOptions));
            File.Move(temp, _file, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not persist transfer checkpoints.", ex);
        }
    }

    private static string UploadKey(string localPath, string remotePath) =>
        NormalizePath(localPath) + "|" + (remotePath ?? string.Empty).Trim('/');

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private static DownloadCheckpoint Clone(DownloadCheckpoint value) => new()
    {
        Destination = value.Destination,
        ItemId = value.ItemId,
        ETag = value.ETag,
        TotalBytes = value.TotalBytes,
        PartialPath = value.PartialPath,
        UpdatedAt = value.UpdatedAt
    };

    private static UploadCheckpoint Clone(UploadCheckpoint value) => new()
    {
        LocalPath = value.LocalPath,
        RemotePath = value.RemotePath,
        Size = value.Size,
        LastWriteTimeUtcTicks = value.LastWriteTimeUtcTicks,
        UploadUrl = value.UploadUrl,
        UpdatedAt = value.UpdatedAt,
        ExpiresAt = value.ExpiresAt
    };

    private sealed class TransferStateDocument
    {
        public Dictionary<string, DownloadCheckpoint> Downloads { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, UploadCheckpoint> Uploads { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
