using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Photos;

/// <summary>Media recognised by the photo library. Stored as the photos.media_kind column.</summary>
public enum PhotoMediaKind
{
    Image = 0,
    Video = 1
}

public enum PhotoScanStatus
{
    Never = 0,
    Running = 1,
    Paused = 2,
    Completed = 3,
    Failed = 4
}

public enum PhotoScanFailureKind
{
    NotSignedIn = 0,
    Network = 1,
    RateLimited = 2,
    InterfaceChanged = 3,
    Storage = 4,
    Unknown = 5
}

public sealed class PhotoScanState
{
    public string DriveId { get; set; } = string.Empty;

    public string? ScanId { get; set; }

    public PhotoScanStatus Status { get; set; } = PhotoScanStatus.Never;

    public DateTimeOffset? StartedUtc { get; set; }

    public DateTimeOffset? UpdatedUtc { get; set; }

    public DateTimeOffset? LastCompletedUtc { get; set; }

    public int ScannedFolders { get; set; }

    public int FoundPhotos { get; set; }

    public string? CurrentFolderId { get; set; }

    public string? CurrentFolderPath { get; set; }

    public string? NextLink { get; set; }

    public int PendingFolders { get; set; }

    public PhotoScanFailureKind? ErrorKind { get; set; }

    public string? ErrorMessage { get; set; }

    public bool IsResumable =>
        Status is PhotoScanStatus.Running or PhotoScanStatus.Paused or PhotoScanStatus.Failed
        && !string.IsNullOrWhiteSpace(ScanId)
        && (CurrentFolderId is not null || PendingFolders > 0 || ScannedFolders > 0 || FoundPhotos > 0);
}

public sealed record PhotoScanProgress(
    int ScannedFolders,
    int FoundPhotos,
    int ActivePhotos,
    int SkippedFolders,
    string? CurrentFolder,
    DateTimeOffset AtUtc);

public sealed record PhotoScanResult(
    PhotoScanStatus Status,
    int ScannedFolders,
    int FoundPhotos,
    int InvalidatedPhotos,
    int SkippedFolders,
    bool RootUnchanged);

public sealed class PhotoLibraryStatistics
{
    /// <summary>Active images plus active videos.</summary>
    public int ActivePhotos { get; init; }

    public int ActiveImages { get; init; }

    public int ActiveVideos { get; init; }

    public int InvalidPhotos { get; init; }

    public DateTimeOffset? LastCompletedUtc { get; init; }

    public PhotoScanState Scan { get; init; } = new();
}

public sealed class PhotoAlbum
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public DateTimeOffset CreatedUtc { get; set; }

    public DateTimeOffset UpdatedUtc { get; set; }

    /// <summary>Active photos in first-added order; the first entry is the album cover.</summary>
    public List<string> PhotoKeys { get; set; } = [];

    public int InvalidPhotoCount { get; set; }

    public string? CoverKey => PhotoKeys.Count > 0 ? PhotoKeys[0] : null;

    public int ActiveCount => PhotoKeys.Count;

    public override string ToString() => Name;
}

public sealed class PhotoAlbumException : Exception
{
    public PhotoAlbumException(string message) : base(message)
    {
    }
}

public sealed class PhotoScanException : Exception
{
    public PhotoScanException(PhotoScanFailureKind kind, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public PhotoScanFailureKind Kind { get; }
}

public static class PhotoScanFailure
{
    public static PhotoScanException From(Exception exception)
    {
        if (exception is PhotoScanException scanException)
        {
            return scanException;
        }

        var kind = Classify(exception);
        return new PhotoScanException(kind, MessageFor(kind), exception);
    }

    public static PhotoScanFailureKind Classify(Exception exception)
    {
        return exception switch
        {
            AuthenticationRequiredException => PhotoScanFailureKind.NotSignedIn,
            GraphException { StatusCode: System.Net.HttpStatusCode.Unauthorized } => PhotoScanFailureKind.NotSignedIn,
            GraphException { StatusCode: System.Net.HttpStatusCode.Forbidden } => PhotoScanFailureKind.NotSignedIn,
            GraphException { StatusCode: System.Net.HttpStatusCode.TooManyRequests } => PhotoScanFailureKind.RateLimited,
            GraphException { StatusCode: System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.MethodNotAllowed or System.Net.HttpStatusCode.Gone or System.Net.HttpStatusCode.BadRequest } => PhotoScanFailureKind.InterfaceChanged,
            GraphException { StatusCode: var status } when (int)status >= 500 => PhotoScanFailureKind.Network,
            GraphException => PhotoScanFailureKind.InterfaceChanged,
            System.Text.Json.JsonException => PhotoScanFailureKind.InterfaceChanged,
            InvalidDataException => PhotoScanFailureKind.InterfaceChanged,
            System.Net.Http.HttpRequestException => PhotoScanFailureKind.Network,
            TaskCanceledException => PhotoScanFailureKind.Network,
            TimeoutException => PhotoScanFailureKind.Network,
            Microsoft.Data.Sqlite.SqliteException => PhotoScanFailureKind.Storage,
            UnauthorizedAccessException => PhotoScanFailureKind.Storage,
            IOException => PhotoScanFailureKind.Storage,
            _ => PhotoScanFailureKind.Unknown
        };
    }

    public static string MessageFor(PhotoScanFailureKind kind) => kind switch
    {
        PhotoScanFailureKind.NotSignedIn => "OneDrive 登录已失效，请重新登录后再扫描。",
        PhotoScanFailureKind.Network => "无法连接 OneDrive，请检查网络后重试；已索引的照片仍可离线查看。",
        PhotoScanFailureKind.RateLimited => "OneDrive 正在限流（429），已按 Retry-After 等待后重试，请稍后再试。",
        PhotoScanFailureKind.InterfaceChanged => "OneDrive 网页接口返回了无法识别的数据，接口可能已变化；请稍后重试或更新 BetterOneDrive。",
        PhotoScanFailureKind.Storage => "无法读写本机照片索引或临时目录，请检查磁盘空间和权限。",
        _ => "扫描 OneDrive 照片时发生错误，请重试。"
    };
}

public sealed record PhotoCacheInfo(string Directory, long TotalBytes, int FileCount);
