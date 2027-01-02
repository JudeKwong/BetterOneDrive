using Avalonia.Media.Imaging;
using BetterOneDrive.Core.Photos;

namespace BetterOneDrive.UI.Services;

public interface IPhotoThumbnailService : IDisposable
{
    Task<Bitmap?> LoadThumbnailAsync(PhotoItem photo, CancellationToken cancellationToken = default);

    /// <summary>
    /// Computes a 64-bit perceptual fingerprint from the same cached thumbnail, or null when the
    /// thumbnail is unavailable, cannot be decoded, or the picture is too uniform to compare.
    /// </summary>
    Task<ulong?> ComputeFingerprintAsync(PhotoItem photo, CancellationToken cancellationToken = default);

    Task<PhotoCacheInfo> GetCacheInfoAsync(CancellationToken cancellationToken = default);

    Task ClearCacheAsync(CancellationToken cancellationToken = default);
}

public interface IPhotoViewerService : IDisposable
{
    bool IsAvailable { get; }

    Task ShowAsync(
        PhotoItem photo,
        IReadOnlyList<PhotoItem> sequence,
        int index,
        IPhotoViewerHost host,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a video from the photo library in the streaming media player. The sequence is the
    /// current filtered video list so the player can move to the previous / next video.
    /// </summary>
    Task ShowVideoAsync(
        PhotoItem video,
        IReadOnlyList<PhotoItem> sequence,
        int index,
        IPhotoViewerHost host,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Operations the native photo viewer may call back into. The viewer itself never writes to
/// OneDrive; favorite/album changes are local index updates and "open in OneDrive" is a browser
/// navigation only.
/// </summary>
public interface IPhotoViewerHost
{
    bool IsFavorite(string photoKey);

    IReadOnlyList<PhotoAlbum> GetAlbums();

    Task ToggleFavoriteAsync(PhotoItem photo);

    Task<PhotoAlbum?> CreateAlbumAsync(string name);

    Task<bool> AddToAlbumAsync(PhotoItem photo, string albumId);

    void OpenInWeb(PhotoItem photo);

    Task CopyTextAsync(string text);
}

public sealed record PhotoAlbumPickResult(string? AlbumId, string? NewAlbumName)
{
    public bool IsNew => !string.IsNullOrWhiteSpace(NewAlbumName);

    public static PhotoAlbumPickResult Existing(string albumId) => new(albumId, null);

    public static PhotoAlbumPickResult New(string name) => new(null, name);
}

public sealed record PhotoSettingsInfo(
    DateTimeOffset? LastCompletedUtc,
    DateTimeOffset? LastAttemptUtc,
    string StatusText,
    int ActivePhotoCount,
    int InvalidPhotoCount,
    long ThumbnailCacheBytes,
    int ThumbnailCacheFiles,
    bool IsScanning);

public sealed record PhotoSettingsOperationResult(bool Success, string Message);

public interface IPhotoSettingsService
{
    Task<PhotoSettingsInfo> GetSettingsInfoAsync(CancellationToken cancellationToken = default);

    Task<PhotoSettingsOperationResult> RescanAsync(CancellationToken cancellationToken = default);

    Task<PhotoSettingsOperationResult> RebuildIndexAsync(CancellationToken cancellationToken = default);

    Task<PhotoSettingsOperationResult> CleanupInvalidAsync(CancellationToken cancellationToken = default);

    Task<PhotoSettingsOperationResult> ClearThumbnailCacheAsync(CancellationToken cancellationToken = default);
}
