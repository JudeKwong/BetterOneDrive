using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using BetterOneDrive.Core.Photos;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

internal sealed record ImageViewerLoadResult(Bitmap? Image, bool IsOriginal, string? Notice, string? Error);

/// <summary>
/// One entry in the unified image viewer. Photo-library entries carry a <see cref="PhotoItem"/>,
/// file-manager entries carry a <see cref="FilePreviewRequest"/>; the loader is always lazy.
/// </summary>
internal sealed class ImageViewerItem
{
    private ImageViewerItem(string key, PhotoItem? photo, FilePreviewRequest? file)
    {
        Key = key;
        Photo = photo;
        File = file;
    }

    public ImageViewerItem(PhotoItem photo) : this(photo.Key, photo, null)
    {
    }

    public ImageViewerItem(FilePreviewRequest file) : this("file:" + file.ItemId, null, file)
    {
    }

    public string Key { get; }

    public PhotoItem? Photo { get; }

    public FilePreviewRequest? File { get; }

    public required Func<IProgress<long>?, CancellationToken, Task<ImageViewerLoadResult>> LoadAsync { get; init; }

    public Func<CancellationToken, Task<Bitmap?>>? LoadPlaceholderAsync { get; init; }

    public Action? OpenInOneDrive { get; init; }

    public Func<Task>? CopyPath { get; init; }

    public Func<Task>? CopyLink { get; init; }

    public string Title => Photo?.Name ?? File?.FileName ?? string.Empty;

    public string Subtitle => Photo is { } photo
        ? $"{photo.TimeCaption} · {photo.FolderDisplayPath}"
        : BuildFileSubtitle(File);

    public string InfoText => Photo is { } photo ? BuildPhotoInfo(photo) : BuildFileInfo(File);

    private static string BuildFileSubtitle(FilePreviewRequest? file)
    {
        if (file is null)
        {
            return string.Empty;
        }

        var extension = Path.GetExtension(file.FileName).TrimStart('.').ToUpperInvariant();
        var type = string.IsNullOrEmpty(extension) ? "图片" : extension;
        return file.Size > 0 ? $"{FileSizeFormatter.Format(file.Size)} · {type}" : type;
    }

    private static string BuildFileInfo(FilePreviewRequest? file)
    {
        if (file is null)
        {
            return string.Empty;
        }

        return
            $"文件名：{file.FileName}\n"
            + $"大小：{(file.Size > 0 ? FileSizeFormatter.Format(file.Size) : "接口未提供")}\n"
            + $"类型：{BuildFileSubtitle(file)}\n"
            + $"MIME：{file.MimeType ?? "未知"}\n"
            + "来源：OneDrive 原图预览缓存\n"
            + "模式：只读";
    }

    private static string BuildPhotoInfo(PhotoItem photo)
    {
        return
            $"文件名：{photo.Name}\n"
            + $"路径：{photo.FullPathDisplay}\n"
            + $"大小：{photo.SizeText}\n"
            + $"尺寸：{photo.DimensionsText}\n"
            + $"排序时间：{photo.TimeText}（来源：{photo.TimeSourceLabel}）\n"
            + $"拍摄时间：{FormatLocal(photo.TakenDateTime)}\n"
            + $"创建时间：{FormatLocal(photo.CreatedDateTime)}\n"
            + $"修改时间：{FormatLocal(photo.LastModifiedDateTime)}\n"
            + $"格式：{photo.MimeType ?? "未知"}\n"
            + $"EXIF：{photo.ExifText}";
    }

    private static string FormatLocal(DateTimeOffset? value)
    {
        return value?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "接口未提供";
    }
}
