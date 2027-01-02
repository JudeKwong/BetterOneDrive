using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using BetterOneDrive.Core.Photos;
using BetterOneDrive.Core.Services;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

internal sealed class PhotoThumbnailService : IPhotoThumbnailService
{
    private readonly PhotoThumbnailDiskCache _cache;

    public PhotoThumbnailService(PhotoThumbnailDiskCache cache)
    {
        _cache = cache;
    }

    public async Task<Bitmap?> LoadThumbnailAsync(PhotoItem photo, CancellationToken cancellationToken = default)
    {
        try
        {
            var bytes = await _cache.GetOrFetchAsync(photo, cancellationToken).ConfigureAwait(false);
            if (bytes is null || bytes.Length == 0)
            {
                return null;
            }

            using var stream = new MemoryStream(bytes, writable: false);
            return new Bitmap(stream);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Do not put a filename or path in the log. The gallery keeps its neutral placeholder.
            AppLog.Info("Photo thumbnail decode failed: " + ex.GetType().Name);
            return null;
        }
    }

    public async Task<ulong?> ComputeFingerprintAsync(PhotoItem photo, CancellationToken cancellationToken = default)
    {
        try
        {
            var bytes = await _cache.GetOrFetchAsync(photo, cancellationToken).ConfigureAwait(false);
            if (bytes is null || bytes.Length == 0)
            {
                return null;
            }

            return PhotoFingerprintDecoder.TryCompute(bytes);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Info("Photo fingerprint failed: " + ex.GetType().Name);
            return null;
        }
    }

    public Task<PhotoCacheInfo> GetCacheInfoAsync(CancellationToken cancellationToken = default)
    {
        return _cache.GetInfoAsync(cancellationToken);
    }

    public Task ClearCacheAsync(CancellationToken cancellationToken = default)
    {
        return _cache.ClearAsync(cancellationToken);
    }

    public void Dispose()
    {
        // The disk cache owns no open handles; nothing to release here.
    }
}
