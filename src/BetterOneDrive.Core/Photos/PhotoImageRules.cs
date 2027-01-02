using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Photos;

/// <summary>
/// Pure rules for deciding which media the photo library indexes and which timestamp is
/// trustworthy. These rules deliberately do not inspect the local disk or any shared-with-me item.
/// </summary>
public static class PhotoImageRules
{
    public static readonly IReadOnlySet<string> ImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".tif", ".tiff", ".heic", ".heif"
    };

    /// <summary>
    /// Unambiguous video container extensions used only when MIME is missing or generic.
    /// .ts / .mts are deliberately absent because they are also common TypeScript source files.
    /// </summary>
    public static readonly IReadOnlySet<string> VideoExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".webm", ".mkv", ".avi", ".wmv", ".3gp", ".mpg", ".mpeg", ".flv"
    };

    /// <summary>
    /// MIME wins: image/* is an image, video/* is a video, even when the file extension says
    /// otherwise. When the MIME type is missing or generic, the explicit extension lists are the
    /// fallback. Shared shortcuts, folders and other files return null.
    /// </summary>
    public static PhotoMediaKind? Classify(DriveItem item)
    {
        if (item.RemoteItem is not null)
        {
            return null;
        }

        var effective = item.Effective;
        if (effective.IsFolder)
        {
            return null;
        }

        var mime = effective.MimeType?.Trim();
        if (!string.IsNullOrEmpty(mime))
        {
            if (mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return PhotoMediaKind.Image;
            }

            if (mime.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
            {
                return PhotoMediaKind.Video;
            }
        }

        var extension = Path.GetExtension(effective.Name);
        if (ImageExtensions.Contains(extension))
        {
            return PhotoMediaKind.Image;
        }

        return VideoExtensions.Contains(extension) ? PhotoMediaKind.Video : null;
    }

    /// <summary>True only for images; video/* is rejected even if the extension looks like an image.</summary>
    public static bool IsImage(DriveItem item) => Classify(item) == PhotoMediaKind.Image;

    /// <summary>True only for videos; image/* is rejected even if the extension looks like a video.</summary>
    public static bool IsVideo(DriveItem item) => Classify(item) == PhotoMediaKind.Video;

    public static bool IsSupportedMedia(DriveItem item) => Classify(item) is not null;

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
