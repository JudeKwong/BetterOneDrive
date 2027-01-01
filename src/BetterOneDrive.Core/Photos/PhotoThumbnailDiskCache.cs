using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace BetterOneDrive.Core.Photos;

public static class PhotoThumbnailCacheKey
{
    /// <summary>
    /// Cache identity is driveId + itemId + eTag. Items without an eTag include their
    /// last-modified ticks and size so a changed file cannot reuse a stale thumbnail.
    /// </summary>
    public static string For(PhotoItem item)
    {
        var version = !string.IsNullOrWhiteSpace(item.ETag)
            ? item.ETag!
            : $"mtime:{item.LastModifiedDateTime?.ToUniversalTime().Ticks}:{item.Size}";
        var identity = string.Join(
            '\u001f',
            item.DriveId,
            item.ItemId,
            version);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant();
    }
}

/// <summary>
/// Bounded on-disk thumbnail cache. It requests the server's largest thumbnail only when a
/// realized gallery cell asks for it, never pre-downloads originals and uses hash-only file
/// names so a photo path or filename is never written into the cache directory listing.
/// </summary>
public sealed class PhotoThumbnailDiskCache
{
    private const string ThumbnailExtension = ".thumb";
    private const string TempExtension = ".tmp";
    private readonly IOneDrivePhotoSource _source;
    private readonly SemaphoreSlim _fileGate = new(1, 1);
    private readonly SemaphoreSlim _downloadSlots;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _keyLocks = new(StringComparer.Ordinal);
    private readonly int _maxConcurrentDownloads;
    private readonly long _maxBytes;

    public PhotoThumbnailDiskCache(
        string rootDirectory,
        IOneDrivePhotoSource source,
        long maxBytes = 512L * 1024 * 1024,
        int maxConcurrentDownloads = 4)
    {
        RootDirectory = Path.GetFullPath(rootDirectory);
        _source = source;
        _maxBytes = Math.Max(8L * 1024 * 1024, maxBytes);
        _maxConcurrentDownloads = Math.Clamp(maxConcurrentDownloads, 1, 8);
        _downloadSlots = new SemaphoreSlim(_maxConcurrentDownloads, _maxConcurrentDownloads);
    }

    public string RootDirectory { get; }

    public long MaxBytes => _maxBytes;

    public async Task<byte[]?> GetOrFetchAsync(
        PhotoItem item,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(RootDirectory);
        var key = PhotoThumbnailCacheKey.For(item);
        var path = Path.Combine(RootDirectory, key + ThumbnailExtension);
        var keyLock = _keyLocks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await keyLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var cached = await TryReadAsync(path, cancellationToken).ConfigureAwait(false);
            if (cached is not null)
            {
                return cached;
            }

            await _downloadSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cached = await TryReadAsync(path, cancellationToken).ConfigureAwait(false);
                if (cached is not null)
                {
                    return cached;
                }

                cancellationToken.ThrowIfCancellationRequested();
                var bytes = await _source.GetThumbnailAsync(item.ItemId, "large", cancellationToken)
                    .ConfigureAwait(false);
                if (bytes is null || bytes.Length == 0)
                {
                    return null;
                }

                await _fileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    Directory.CreateDirectory(RootDirectory);
                    var temp = path + "." + Guid.NewGuid().ToString("N") + TempExtension;
                    try
                    {
                        await File.WriteAllBytesAsync(temp, bytes, cancellationToken).ConfigureAwait(false);
                        try
                        {
                            File.Move(temp, path, overwrite: true);
                        }
                        catch (IOException) when (File.Exists(path))
                        {
                            TryDeleteFile(temp);
                        }
                    }
                    finally
                    {
                        TryDeleteFile(temp);
                    }

                    TrimCore(cancellationToken);
                }
                finally
                {
                    _fileGate.Release();
                }

                return bytes;
            }
            finally
            {
                _downloadSlots.Release();
            }
        }
        finally
        {
            keyLock.Release();
            if (keyLock.CurrentCount == 1)
            {
                _keyLocks.TryRemove(new KeyValuePair<string, SemaphoreSlim>(key, keyLock));
            }
        }
    }

    public async Task<PhotoCacheInfo> GetInfoAsync(CancellationToken cancellationToken = default)
    {
        var (totalBytes, count) = await MeasureAsync(cancellationToken).ConfigureAwait(false);
        return new PhotoCacheInfo(RootDirectory, totalBytes, count);
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        // Wait for in-flight thumbnail writes so a download cannot immediately repopulate
        // the cache after the user asked for it to be cleared.
        var acquired = 0;
        for (var index = 0; index < _maxConcurrentDownloads; index++)
        {
            await _downloadSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired++;
        }

        try
        {
            await _fileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!Directory.Exists(RootDirectory))
                {
                    return;
                }

                foreach (var file in Directory.EnumerateFiles(RootDirectory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // Only delete files this cache owns. Any unrelated file in the folder is
                    // left untouched instead of recursively clearing a user directory.
                    if (file.EndsWith(ThumbnailExtension, StringComparison.OrdinalIgnoreCase)
                        || file.EndsWith(TempExtension, StringComparison.OrdinalIgnoreCase))
                    {
                        TryDeleteFile(file);
                    }
                }
            }
            finally
            {
                _fileGate.Release();
            }
        }
        finally
        {
            for (var index = 0; index < acquired; index++)
            {
                _downloadSlots.Release();
            }
        }
    }

    private async Task<byte[]?> TryReadAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            if (bytes.Length > 0)
            {
                return bytes;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A corrupt/unreadable cache entry is treated as a cache miss.
        }

        return null;
    }

    private void TrimCore(CancellationToken cancellationToken)
    {
        var entries = new List<(string Path, long Length, DateTime LastWriteUtc)>();
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(RootDirectory, "*" + ThumbnailExtension))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var info = new FileInfo(file);
                    total += info.Length;
                    entries.Add((file, info.Length, info.LastWriteTimeUtc));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        if (total <= _maxBytes)
        {
            return;
        }

        var target = _maxBytes * 3 / 4;
        foreach (var entry in entries.OrderBy(item => item.LastWriteUtc))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (total <= target)
            {
                break;
            }

            if (TryDeleteFile(entry.Path))
            {
                total -= entry.Length;
            }
        }
    }

    private async Task<(long TotalBytes, int FileCount)> MeasureAsync(CancellationToken cancellationToken)
    {
        await _fileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Directory.Exists(RootDirectory))
            {
                return (0, 0);
            }

            long total = 0;
            var count = 0;
            foreach (var file in Directory.EnumerateFiles(RootDirectory, "*" + ThumbnailExtension))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    total += new FileInfo(file).Length;
                    count++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }

            return (total, count);
        }
        finally
        {
            _fileGate.Release();
        }
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A thumbnail locked by another reader stays for the next trim.
        }

        return false;
    }
}
