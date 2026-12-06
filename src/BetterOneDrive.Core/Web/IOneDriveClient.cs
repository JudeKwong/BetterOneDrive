using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Web;

public interface IOneDriveClient
{
    int BandwidthLimitKBps { get; set; }

    Task<DriveSummary> GetDriveAsync(CancellationToken cancellationToken = default);

    Task<StorageQuota> GetStorageQuotaAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DriveItem>> GetChildrenAsync(
        string folderPath,
        CancellationToken cancellationToken = default);

    Task<DriveItem> GetItemAsync(string itemId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DriveItem>> GetRecentAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DriveItem>> GetSharedWithMeAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DriveItem>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DriveItem>> GetRecycleBinAsync(CancellationToken cancellationToken = default);

    Task RestoreFromRecycleBinAsync(string itemId, CancellationToken cancellationToken = default);

    Task DeletePermanentlyAsync(string itemId, CancellationToken cancellationToken = default);

    Task EmptyRecycleBinAsync(CancellationToken cancellationToken = default);

    Task<DriveItem> CreateFolderAsync(
        string parentPath,
        string name,
        CancellationToken cancellationToken = default);

    Task<DriveItem> RenameAsync(
        string itemId,
        string newName,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(string itemId, CancellationToken cancellationToken = default);
    Task MoveAsync(string itemId, string targetFolderPath, CancellationToken cancellationToken = default);
    Task CopyAsync(string itemId, string targetFolderPath, CancellationToken cancellationToken = default);

    Task<ShareLink> CreateShareLinkAsync(
        string itemId,
        string type,
        string scope,
        DateTimeOffset? expiration = null,
        string? password = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DrivePermission>> GetPermissionsAsync(
        string itemId,
        CancellationToken cancellationToken = default);

    Task RemovePermissionAsync(
        string itemId,
        string permissionId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FileVersion>> GetVersionsAsync(
        string itemId,
        CancellationToken cancellationToken = default);

    Task RestoreVersionAsync(
        string itemId,
        string versionId,
        CancellationToken cancellationToken = default);

    Task<byte[]?> GetThumbnailAsync(
        string itemId,
        string size = "medium",
        CancellationToken cancellationToken = default);

    Task UploadAsync(
        string localPath,
        string remotePath,
        IProgress<TransferProgress>? progress = null,
        PauseController? pause = null,
        CancellationToken cancellationToken = default);

    Task DownloadAsync(
        string itemId,
        string localPath,
        IProgress<TransferProgress>? progress = null,
        PauseController? pause = null,
        CancellationToken cancellationToken = default);

    Task<string?> GetDownloadUrlAsync(
        string itemId,
        CancellationToken cancellationToken = default);
}
