namespace BetterOneDrive.Core.Storage;

public enum FileCategory
{
    Other,
    Image,
    Video,
    Audio,
    Document,
    Archive,
    Code
}

public static class FileCategories
{
    private static readonly HashSet<string> Image = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".heif", ".tif", ".tiff", ".svg", ".avif", ".raw"
    };

    private static readonly HashSet<string> Video = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".mov", ".avi", ".wmv", ".flv", ".webm", ".m4v", ".3gp", ".mpg", ".mpeg", ".ts"
    };

    private static readonly HashSet<string> Audio = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".wma", ".opus"
    };

    private static readonly HashSet<string> Document = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".md", ".markdown", ".rtf",
        ".odt", ".ods", ".odp", ".csv", ".epub", ".one", ".onetoc2"
    };

    private static readonly HashSet<string> Archive = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".tgz", ".iso"
    };

    private static readonly HashSet<string> Code = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".js", ".ts", ".jsx", ".tsx", ".py", ".java", ".go", ".rs", ".c", ".cpp", ".h", ".hpp",
        ".json", ".xml", ".yaml", ".yml", ".html", ".htm", ".css", ".sh", ".ps1", ".sql", ".vue", ".toml"
    };

    public static FileCategory OfExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return FileCategory.Other;
        }

        var normalized = extension.StartsWith('.') ? extension : "." + extension;
        if (Image.Contains(normalized))
        {
            return FileCategory.Image;
        }

        if (Video.Contains(normalized))
        {
            return FileCategory.Video;
        }

        if (Audio.Contains(normalized))
        {
            return FileCategory.Audio;
        }

        if (Document.Contains(normalized))
        {
            return FileCategory.Document;
        }

        if (Archive.Contains(normalized))
        {
            return FileCategory.Archive;
        }

        if (Code.Contains(normalized))
        {
            return FileCategory.Code;
        }

        return FileCategory.Other;
    }

    public static FileCategory OfNameOrMime(string? name, string? mimeType)
    {
        var extension = Path.GetExtension(name ?? string.Empty);
        var category = OfExtension(extension);
        if (category != FileCategory.Other || string.IsNullOrWhiteSpace(mimeType))
        {
            return category;
        }

        if (mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            return FileCategory.Image;
        }

        if (mimeType.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
        {
            return FileCategory.Video;
        }

        if (mimeType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
        {
            return FileCategory.Audio;
        }

        return FileCategory.Other;
    }

    public static string DisplayName(FileCategory category) => category switch
    {
        FileCategory.Image => "图片",
        FileCategory.Video => "视频",
        FileCategory.Audio => "音频",
        FileCategory.Document => "文档",
        FileCategory.Archive => "压缩包",
        FileCategory.Code => "代码",
        _ => "其他"
    };

    /// <summary>Maps a lowercase filter key from search settings to a category; null means all files.</summary>
    public static FileCategory? FromFilterKey(string? key) => key?.ToLowerInvariant() switch
    {
        "image" or "images" => FileCategory.Image,
        "video" or "videos" => FileCategory.Video,
        "audio" => FileCategory.Audio,
        "document" or "documents" or "doc" => FileCategory.Document,
        "archive" or "archives" => FileCategory.Archive,
        "code" => FileCategory.Code,
        "other" => FileCategory.Other,
        _ => null
    };
}

/// <summary>One file discovered by a recursive drive scan (paths are relative to the drive root).</summary>
public sealed class RemoteFileEntry
{
    public string Id { get; set; } = string.Empty;

    public string Path { get; set; } = string.Empty;

    public string ParentPath { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public long Size { get; set; }

    public DateTimeOffset? Modified { get; set; }

    public string? MimeType { get; set; }

    public string? Sha1Hash { get; set; }

    public string? QuickXorHash { get; set; }

    public string? WebUrl { get; set; }

    public string Extension => System.IO.Path.GetExtension(Name);

    public FileCategory Category => FileCategories.OfNameOrMime(Name, MimeType);
}

public sealed record StorageScanProgress(int FoldersScanned, int FilesFound, string CurrentPath);

public sealed class RemoteTreeSnapshot
{
    public string RootPath { get; set; } = string.Empty;

    public List<RemoteFileEntry> Files { get; set; } = [];

    public int FolderCount { get; set; }

    public DateTimeOffset ScannedAt { get; set; }

    public bool Truncated { get; set; }
}

public sealed record FolderUsage(string Path, long TotalBytes, int FileCount);

public sealed record CategoryUsage(FileCategory Category, long TotalBytes, int FileCount);

public sealed record ExtensionUsage(string Extension, long TotalBytes, int FileCount);

public sealed record MonthlyUsage(string Month, long TotalBytes, int FileCount);

/// <summary>Aggregated, read-only view of a scanned remote tree.</summary>
public sealed class StorageReport
{
    public RemoteTreeSnapshot Snapshot { get; init; } = new();

    public long TotalBytes { get; init; }

    public int FileCount { get; init; }

    public int FolderCount { get; init; }

    public IReadOnlyList<FolderUsage> Folders { get; init; } = [];

    public IReadOnlyList<CategoryUsage> Categories { get; init; } = [];

    public IReadOnlyList<ExtensionUsage> Extensions { get; init; } = [];

    public IReadOnlyList<MonthlyUsage> Months { get; init; } = [];

    public IReadOnlyList<RemoteFileEntry> LargeFiles { get; init; } = [];

    public IReadOnlyList<RemoteFileEntry> StaleFiles { get; init; } = [];
}

/// <summary>A set of files with the same size and content hash.</summary>
public sealed record DuplicateGroup(string Hash, long Size, List<RemoteFileEntry> Files)
{
    /// <summary>Bytes that would be freed by keeping exactly one copy.</summary>
    public long ReclaimableBytes => Size * Math.Max(0, Files.Count - 1);

    public string Algorithm { get; init; } = "sha1";
}
