using Avalonia.Media;
using Avalonia.Media.Imaging;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterOneDrive.UI.ViewModels;

public sealed class DriveItemViewModel : ObservableObject
{
    private static readonly Geometry FolderGeometry = Geometry.Parse(
        "M3,6 C3,4.9 3.9,4 5,4 L9.2,4 L11.4,6 L19,6 C20.1,6 21,6.9 21,8 L21,17 C21,18.1 20.1,19 19,19 L5,19 C3.9,19 3,18.1 3,17 Z");

    private static readonly Geometry FileGeometry = Geometry.Parse(
        "M6,2 L14,2 L19,7 L19,22 L6,22 Z M14,2 L14,7 L19,7");

    private static readonly Geometry ImageGeometry = Geometry.Parse(
        "M4,4 L20,4 L20,20 L4,20 Z M6,17 L10,12 L13,15 L16,11 L20,17 Z M9,9 L9.1,9 L9.1,9.1 L9,9.1 Z");

    private static readonly Geometry VideoGeometry = Geometry.Parse(
        "M3,5 L21,5 L21,19 L3,19 Z M10,9 L16,12 L10,15 Z");

    private static readonly Geometry AudioGeometry = Geometry.Parse(
        "M9,18 C9,19.7 7.7,21 6,21 C4.3,21 3,19.7 3,18 C3,16.3 4.3,15 6,15 C6.7,15 7.4,15.2 9,15.8 L9,5 L21,3 L21,15 C21,16.7 19.7,18 18,18 C16.3,18 15,16.7 15,15 C15,13.3 16.3,12 18,12 C18.7,12 19.4,12.2 21,12.8");

    private static readonly Geometry ArchiveGeometry = Geometry.Parse(
        "M4,3 L20,3 L20,7 L4,7 Z M5,7 L19,7 L19,21 L5,21 Z M11,9 L13,9 L13,11 L11,11 Z M11,13 L13,13 L13,15 L11,15 Z");

    private static readonly IBrush FolderBrush = Brush("#E8A317");
    private static readonly IBrush FileBrush = Brush("#4A7DFF");
    private static readonly IBrush ImageBrush = Brush("#8B5CF6");
    private static readonly IBrush VideoBrush = Brush("#EF4444");
    private static readonly IBrush AudioBrush = Brush("#10B981");
    private static readonly IBrush ArchiveBrush = Brush("#B7791F");
    private static readonly IBrush PdfBrush = Brush("#DC2626");
    private static readonly IBrush DocBrush = Brush("#2563EB");
    private static readonly IBrush SheetBrush = Brush("#15803D");
    private static readonly IBrush SlidesBrush = Brush("#EA580C");
    private static readonly IBrush CodeBrush = Brush("#475569");

    private Bitmap? _thumbnail;
    private bool _isFavorite;
    private string _tag = string.Empty;

    public DriveItemViewModel(DriveItem item, string? parentDisplayPath = null)
    {
        Item = item;
        ParentDisplayPath = parentDisplayPath ?? BuildParentPath(item);
        var ext = Path.GetExtension(Effective.Name).ToLowerInvariant();

        if (IsFolder)
        {
            Icon = FolderGeometry;
            IconBrush = FolderBrush;
            KindText = "文件夹";
            TypeLabel = "文件夹";
            return;
        }

        (Icon, IconBrush, TypeLabel) = ext switch
        {
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".heic" or ".svg" => (ImageGeometry, ImageBrush, "图片"),
            ".mp4" or ".mov" or ".mkv" or ".avi" or ".webm" or ".wmv" => (VideoGeometry, VideoBrush, "视频"),
            ".mp3" or ".wav" or ".flac" or ".m4a" or ".aac" or ".ogg" => (AudioGeometry, AudioBrush, "音频"),
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2" => (ArchiveGeometry, ArchiveBrush, "压缩文件"),
            ".pdf" => (FileGeometry, PdfBrush, "PDF 文档"),
            ".doc" or ".docx" or ".rtf" or ".odt" => (FileGeometry, DocBrush, "Word 文档"),
            ".xls" or ".xlsx" or ".csv" or ".ods" => (FileGeometry, SheetBrush, "Excel 工作簿"),
            ".ppt" or ".pptx" or ".odp" => (FileGeometry, SlidesBrush, "PowerPoint 演示文稿"),
            ".cs" or ".js" or ".ts" or ".py" or ".java" or ".go" or ".rs" or ".json" or ".xml" or ".html" or ".css" or ".md" or ".txt" => (FileGeometry, CodeBrush, "文本 / 代码"),
            _ => (FileGeometry, FileBrush, "文件")
        };
        KindText = TypeLabel;
    }

    public DriveItem Item { get; }

    public DriveItem Effective => Item.Effective;

    public string Id => Effective.Id;

    public string Name => Effective.Name;

    public bool IsFolder => Effective.IsFolder;

    public bool IsFile => !IsFolder;

    public bool IsImage => TypeLabel == "图片";

    public bool IsVideo => TypeLabel == "视频";

    public bool SupportsThumbnail => IsImage || IsVideo || TypeLabel == "PDF 文档";

    public ItemRef Ref => Item.ToItemRef();

    public Geometry Icon { get; }

    public IBrush IconBrush { get; }

    public string KindText { get; }

    public string TypeLabel { get; }

    public string Title => Name;

    public string ModifiedText => Effective.LastModifiedDateTime?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "—";

    public string CreatedText => Effective.CreatedDateTime?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "—";

    public string SizeText => IsFolder ? "—" : FileSizeFormatter.Format(Effective.Size);

    public string SizeLongText => IsFolder
        ? $"{Effective.Folder?.ChildCount ?? 0} 个项目"
        : FileSizeFormatter.Format(Effective.Size);

    public string? WebUrl => Effective.WebUrl;

    public string ParentDisplayPath { get; }

    public string? MimeType => Effective.MimeType;

    public string? QuickXorHash => Effective.File?.Hashes?.QuickXorHash;

    public string? Sha1Hash => Effective.File?.Hashes?.Sha1Hash;

    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        private set
        {
            if (SetProperty(ref _thumbnail, value))
            {
                OnPropertyChanged(nameof(HasThumbnail));
            }
        }
    }

    public bool HasThumbnail => Thumbnail is not null;

    public bool IsFavorite
    {
        get => _isFavorite;
        private set => SetProperty(ref _isFavorite, value);
    }

    public string Tag
    {
        get => _tag;
        private set
        {
            if (SetProperty(ref _tag, value))
            {
                OnPropertyChanged(nameof(HasTag));
                OnPropertyChanged(nameof(TagBrush));
            }
        }
    }

    public bool HasTag => !string.IsNullOrWhiteSpace(Tag);

    public IBrush TagBrush
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Tag))
            {
                return FileBrush;
            }

            var palette = new[] { "#2564CF", "#15803D", "#B45309", "#B91C1C", "#7E22CE", "#0F766E" };
            var hash = 0;
            foreach (var character in Tag)
            {
                hash = unchecked(hash * 31 + character);
            }

            return Brush(palette[Math.Abs(hash) % palette.Length]);
        }
    }

    public string DetailLine
    {
        get
        {
            if (IsFolder)
            {
                return $"{KindText} · {Effective.Folder?.ChildCount ?? 0} 个项目";
            }

            return string.IsNullOrWhiteSpace(MimeType)
                ? $"{KindText} · {SizeText}"
                : $"{KindText} · {SizeText} · {MimeType}";
        }
    }

    public string DetailsText =>
        $"名称：{Name}\n"
        + $"类型：{TypeLabel}\n"
        + $"路径：{ParentDisplayPath}\n"
        + $"大小：{SizeLongText}\n"
        + $"创建时间：{CreatedText}\n"
        + $"修改时间：{ModifiedText}\n"
        + $"MIME：{MimeType ?? "—"}\n"
        + $"SHA1：{Sha1Hash ?? "—"}\n"
        + $"QuickXor：{QuickXorHash ?? "—"}\n"
        + $"OneDrive 链接：{WebUrl ?? "—"}";

    public void SetThumbnail(Bitmap? thumbnail) => Thumbnail = thumbnail;

    public void ApplyLocalMetadata(bool favorite, string? tag)
    {
        IsFavorite = favorite;
        Tag = tag ?? string.Empty;
    }

    private string BuildParentPath(DriveItem item)
    {
        var path = item.Effective.ParentReference?.Path;
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        var marker = "root:";
        var index = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index >= 0)
        {
            var relative = path[(index + marker.Length)..].TrimStart('/').Replace('/', '\\');
            return string.IsNullOrWhiteSpace(relative) ? "我的文件" : "我的文件\\" + relative;
        }

        return path.Replace('/', '\\');
    }

    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
}