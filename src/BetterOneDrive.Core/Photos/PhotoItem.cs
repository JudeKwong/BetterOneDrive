using System.Globalization;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Utilities;

namespace BetterOneDrive.Core.Photos;

public enum PhotoTimeSource
{
    Taken = 0,
    Created = 1,
    Modified = 2
}

public static class PhotoKey
{
    public const char Separator = '\u001f';

    public static string For(string driveId, string itemId) => driveId + Separator + itemId;

    public static bool TrySplit(string? key, out string driveId, out string itemId)
    {
        driveId = string.Empty;
        itemId = string.Empty;
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        var index = key.IndexOf(Separator);
        if (index <= 0 || index >= key.Length - 1)
        {
            return false;
        }

        driveId = key[..index];
        itemId = key[(index + 1)..];
        return true;
    }
}

public sealed class PhotoItem
{
    public string DriveId { get; set; } = string.Empty;

    public string ItemId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string ParentFolderId { get; set; } = string.Empty;

    /// <summary>Current folder path relative to the drive root, e.g. Pictures/2025.</summary>
    public string FolderPath { get; set; } = string.Empty;

    /// <summary>Current full path relative to the drive root.</summary>
    public string Path { get; set; } = string.Empty;

    public long Size { get; set; }

    public string? ETag { get; set; }

    public string? CTag { get; set; }

    public string? MimeType { get; set; }

    public PhotoMediaKind MediaKind { get; set; } = PhotoMediaKind.Image;

    /// <summary>Video duration in milliseconds when the OneDrive video facet provides it.</summary>
    public long? DurationMs { get; set; }

    public bool IsVideo => MediaKind == PhotoMediaKind.Video;

    public string? WebUrl { get; set; }

    public DateTimeOffset? CreatedDateTime { get; set; }

    public DateTimeOffset? LastModifiedDateTime { get; set; }

    public DateTimeOffset? TakenDateTime { get; set; }

    public PhotoTimeSource TimeSource { get; set; } = PhotoTimeSource.Modified;

    public int? Width { get; set; }

    public int? Height { get; set; }

    public string? CameraMake { get; set; }

    public string? CameraModel { get; set; }

    public string? ExposureText { get; set; }

    public double? FNumber { get; set; }

    public int? Iso { get; set; }

    public double? FocalLength { get; set; }

    public int? Orientation { get; set; }

    public bool IsInvalid { get; set; }

    public DateTimeOffset? InvalidatedAt { get; set; }

    public DateTimeOffset IndexedAt { get; set; }

    public string Key => PhotoKey.For(DriveId, ItemId);

    public DateTimeOffset? EffectiveDateTime => TakenDateTime ?? CreatedDateTime ?? LastModifiedDateTime;

    public string TimeSourceLabel => TimeSource switch
    {
        PhotoTimeSource.Taken => "拍摄时间",
        PhotoTimeSource.Created => "创建时间",
        _ => "修改时间"
    };

    public string TimeSourceShortLabel => TimeSource switch
    {
        PhotoTimeSource.Taken => "拍摄",
        PhotoTimeSource.Created => "创建",
        _ => "修改"
    };

    public string TimeText => EffectiveDateTime?.ToLocalTime()
        .ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture) ?? "时间未知";

    public string TimeCaption => (EffectiveDateTime?.ToLocalTime()
        .ToString("yyyy-MM-dd", CultureInfo.CurrentCulture) ?? "时间未知") + " · " + TimeSourceShortLabel;

    public string MonthGroupKey => EffectiveDateTime?.ToLocalTime()
        .ToString("yyyy年M月", CultureInfo.CurrentCulture) ?? "时间未知";

    public string SizeText => FileSizeFormatter.Format(Size);

    /// <summary>Short video duration such as 0:42 or 1:02:03; empty when unknown or for images.</summary>
    public string DurationText => FormatDuration(DurationMs);

    public string MediaKindLabel => IsVideo ? "视频" : "图片";

    public static string FormatDuration(long? milliseconds)
    {
        if (milliseconds is not > 0)
        {
            return string.Empty;
        }

        var total = TimeSpan.FromMilliseconds(milliseconds.Value);
        var totalHours = (long)total.TotalHours;
        return totalHours > 0
            ? $"{totalHours}:{total.Minutes:00}:{total.Seconds:00}"
            : $"{total.Minutes}:{total.Seconds:00}";
    }

    public string FolderDisplayPath => string.IsNullOrWhiteSpace(FolderPath)
        ? "我的文件"
        : "我的文件\\" + FolderPath.Replace('/', '\\');

    public string FullPathDisplay => "我的文件\\" + Path.Replace('/', '\\');

    public string DimensionsText => Width is > 0 && Height is > 0
        ? $"{Width} × {Height}"
        : "接口未提供";

    public string ExifText
    {
        get
        {
            var parts = new List<string>();
            var camera = string.Join(
                " ",
                new[] { CameraMake, CameraModel }.Where(value => !string.IsNullOrWhiteSpace(value)));
            if (!string.IsNullOrWhiteSpace(camera))
            {
                parts.Add(camera.Trim());
            }

            if (!string.IsNullOrWhiteSpace(ExposureText))
            {
                parts.Add(ExposureText.Trim());
            }

            if (FNumber is > 0)
            {
                parts.Add($"f/{FNumber:0.#}");
            }

            if (Iso is > 0)
            {
                parts.Add($"ISO {Iso}");
            }

            if (FocalLength is > 0)
            {
                parts.Add($"{FocalLength:0.#} mm");
            }

            return parts.Count == 0 ? "接口未提供 EXIF" : string.Join(" · ", parts);
        }
    }

    public override string ToString() => Name;
}

public static class PhotoItemFactory
{
    public static PhotoItem Create(
        DriveItem item,
        string driveId,
        string parentFolderId,
        string folderPath,
        string fullPath,
        DateTimeOffset indexedAt)
    {
        var effective = item.Effective;
        var photo = effective.Photo;
        var video = effective.Video;
        var mediaKind = PhotoImageRules.Classify(item) ?? PhotoMediaKind.Image;
        var timeSource = PhotoImageRules.DetectTimeSource(effective);
        return new PhotoItem
        {
            DriveId = driveId,
            ItemId = effective.Id,
            Name = effective.Name,
            ParentFolderId = parentFolderId,
            FolderPath = folderPath,
            Path = fullPath,
            Size = effective.Size,
            ETag = effective.ETag,
            CTag = effective.CTag,
            MimeType = effective.MimeType,
            MediaKind = mediaKind,
            DurationMs = mediaKind == PhotoMediaKind.Video && video?.Duration is > 0 ? video.Duration : null,
            WebUrl = effective.WebUrl,
            CreatedDateTime = effective.CreatedDateTime,
            LastModifiedDateTime = effective.LastModifiedDateTime,
            TakenDateTime = photo?.TakenDateTime,
            TimeSource = timeSource,
            Width = Positive(effective.Image?.Width ?? photo?.Width ?? (mediaKind == PhotoMediaKind.Video ? video?.Width : null)),
            Height = Positive(effective.Image?.Height ?? photo?.Height ?? (mediaKind == PhotoMediaKind.Video ? video?.Height : null)),
            CameraMake = photo?.CameraMake,
            CameraModel = photo?.CameraModel,
            ExposureText = BuildExposure(photo),
            FNumber = photo?.FNumber is > 0 ? photo.FNumber : null,
            Iso = photo?.Iso is > 0 ? photo.Iso : null,
            FocalLength = photo?.FocalLength is > 0 ? photo.FocalLength : null,
            Orientation = photo?.Orientation is > 0 ? photo.Orientation : null,
            IndexedAt = indexedAt
        };
    }

    private static int? Positive(int? value) => value is > 0 ? value : null;

    private static string? BuildExposure(DriveItemPhoto? photo)
    {
        var numerator = photo?.ExposureNumerator;
        var denominator = photo?.ExposureDenominator;
        if (numerator is not > 0 || denominator is not > 0)
        {
            return null;
        }

        var numeratorValue = numerator.Value;
        var denominatorValue = denominator.Value;
        if (numeratorValue < denominatorValue)
        {
            var seconds = denominatorValue / numeratorValue;
            return "1/" + Math.Round(seconds).ToString("0", CultureInfo.InvariantCulture) + " s";
        }

        var value = numeratorValue / denominatorValue;
        return value.ToString("0.##", CultureInfo.InvariantCulture) + " s";
    }
}
