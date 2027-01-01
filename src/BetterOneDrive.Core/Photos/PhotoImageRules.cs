using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Photos;

/// <summary>
/// Pure rules for deciding what counts as a photo and which timestamp is trustworthy.
/// These rules deliberately do not inspect the local disk or any shared-with-me item.
/// </summary>
public static class PhotoImageRules
{
    public static readonly IReadOnlySet<string> ImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".tif", ".tiff", ".heic", ".heif"
    };

    /// <summary>
    /// MIME image/* wins; video/* is rejected even if the extension looks like an image;
    /// otherwise the explicitly supported image extension list is the fallback.
    /// </summary>
    public static bool IsImage(DriveItem item)
    {
        if (item.RemoteItem is not null)
        {
            return false;
        }

        var effective = item.Effective;
        if (effective.IsFolder)
        {
            return false;
        }

        var mime = effective.MimeType?.Trim();
        if (!string.IsNullOrEmpty(mime))
        {
            if (mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (mime.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return ImageExtensions.Contains(Path.GetExtension(effective.Name));
    }

    public static bool IsShareShortcut(DriveItem item) => item.RemoteItem is not null;

    /// <summary>The scanner only ever indexes items that belong to the current drive.</summary>
    public static bool IsOwnedByDrive(DriveItem item, string driveId)
    {
        var itemDriveId = item.Effective.ParentReference?.DriveId;
        return string.IsNullOrWhiteSpace(itemDriveId)
               || string.Equals(itemDriveId, driveId, StringComparison.OrdinalIgnoreCase);
    }

    public static PhotoTimeSource DetectTimeSource(DriveItem item)
    {
        var effective = item.Effective;
        if (effective.Photo?.TakenDateTime is not null)
        {
            return PhotoTimeSource.Taken;
        }

        if (effective.CreatedDateTime is not null)
        {
            return PhotoTimeSource.Created;
        }

        return PhotoTimeSource.Modified;
    }
}
