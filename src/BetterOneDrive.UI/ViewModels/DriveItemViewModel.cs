using Avalonia.Media;
using Avalonia.Media.Imaging;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterOneDrive.UI.ViewModels;

public sealed class DriveItemViewModel : ObservableObject
{

    private static readonly IBrush FolderBrush = Brush("#4C9AFF");
    private static readonly IBrush FileBrush = Brush("#8E8E93");
    private static readonly IBrush ImageBrush = Brush("#AF52DE");
    private static readonly IBrush VideoBrush = Brush("#FF375F");
    private static readonly IBrush AudioBrush = Brush("#FF9F0A");
    private static readonly IBrush ArchiveBrush = Brush("#AC8E68");
    private static readonly IBrush PdfBrush = Brush("#FF3B30");
    private static readonly IBrush DocBrush = Brush("#007AFF");
    private static readonly IBrush SheetBrush = Brush("#34C759");
    private static readonly IBrush SlidesBrush = Brush("#FF9500");
    private static readonly IBrush CodeBrush = Brush("#5856D6");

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
            Icon = IonIcons.Folder;
            IconBrush = FolderBrush;
            KindText = "文件夹";
            TypeLabel = "文件夹";
            return;
        }

        (Icon, IconBrush, TypeLabel) = ext switch
        {
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".heic" or ".svg" => (IonIcons.Image, ImageBrush, "图片"),
            ".mp4" or ".mov" or ".mkv" or ".avi" or ".webm" or ".wmv" => (IonIcons.Video, VideoBrush, "视频"),
            ".mp3" or ".wav" or ".flac" or ".m4a" or ".aac" or ".ogg" => (IonIcons.Audio, AudioBrush, "音频"),
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2" => (IonIcons.Archive, ArchiveBrush, "压缩文件"),
            ".pdf" => (IonIcons.FileText, PdfBrush, "PDF 文档"),
            ".doc" or ".docx" or ".rtf" or ".odt" => (IonIcons.FileText, DocBrush, "Word 文档"),
            ".xls" or ".xlsx" or ".csv" or ".ods" => (IonIcons.FileText, SheetBrush, "Excel 工作簿"),
            ".ppt" or ".pptx" or ".odp" => (IonIcons.FileText, SlidesBrush, "PowerPoint 演示文稿"),
            ".cs" or ".js" or ".ts" or ".py" or ".java" or ".go" or ".rs" or ".json" or ".xml" or ".html" or ".css" or ".md" or ".txt" => (IonIcons.FileText, CodeBrush, "文本 / 代码"),
            _ => (IonIcons.File, FileBrush, "文件")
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

            var palette = new[] { "#007AFF", "#34C759", "#FF9F0A", "#FF375F", "#AF52DE", "#5AC8FA" };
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

    // Screen readers announce the file name for each list item instead of the type name.
    public override string ToString() => Name;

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
