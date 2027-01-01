using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Photos;

public sealed class DriveItemPage
{
    public List<DriveItem> Value { get; init; } = [];

    public string? NextLink { get; init; }
}

/// <summary>
/// Narrow photo-library view of the existing authenticated OneDrive client. It only exposes
/// reads below /drive/root; no write operation is available through this interface.
/// </summary>
public interface IOneDrivePhotoSource
{
    Task<DriveItem> GetPhotoRootAsync(CancellationToken cancellationToken = default);

    Task<DriveItemPage> GetPhotoChildrenPageAsync(
        string folderPath,
        string? nextLink,
        CancellationToken cancellationToken = default);

    Task<byte[]?> GetThumbnailAsync(
        string itemId,
        string size = "large",
        CancellationToken cancellationToken = default);
}
