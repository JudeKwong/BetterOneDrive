using System.Text.Json.Serialization;

namespace BetterOneDrive.Core.Models;

public sealed class DriveItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("createdDateTime")]
    public DateTimeOffset? CreatedDateTime { get; set; }

    [JsonPropertyName("lastModifiedDateTime")]
    public DateTimeOffset? LastModifiedDateTime { get; set; }

    [JsonPropertyName("webUrl")]
    public string? WebUrl { get; set; }

    [JsonPropertyName("eTag")]
    public string? ETag { get; set; }

    [JsonPropertyName("cTag")]
    public string? CTag { get; set; }

    [JsonPropertyName("@microsoft.graph.downloadUrl")]
    public string? DownloadUrl { get; set; }

    [JsonPropertyName("@content.downloadUrl")]
    public string? WebDownloadUrl { get; set; }

    [JsonPropertyName("folder")]
    public DriveItemFolder? Folder { get; set; }

    [JsonPropertyName("file")]
    public DriveItemFile? File { get; set; }

    [JsonPropertyName("photo")]
    public DriveItemPhoto? Photo { get; set; }

    [JsonPropertyName("image")]
    public DriveItemImage? Image { get; set; }

    [JsonPropertyName("video")]
    public DriveItemVideo? Video { get; set; }

    [JsonPropertyName("parentReference")]
    public ParentReference? ParentReference { get; set; }

    [JsonPropertyName("remoteItem")]
    public DriveItem? RemoteItem { get; set; }

    [JsonPropertyName("thumbnails")]
    public List<DriveThumbnailSet>? Thumbnails { get; set; }

    [JsonIgnore]
    public DriveItem Effective => RemoteItem ?? this;

    [JsonIgnore]
    public bool IsFolder => Effective.Folder is not null;

    [JsonIgnore]
    public bool IsFile => !IsFolder;

    [JsonIgnore]
    public string? MimeType => Effective.File?.MimeType;

    [JsonIgnore]
    public DriveItemPhoto? PhotoInfo => Effective.Photo;

    [JsonIgnore]
    public DriveItemImage? ImageInfo => Effective.Image;

    public ItemRef ToItemRef()
    {
        var item = Effective;
        return new ItemRef(item.ParentReference?.DriveId, item.Id);
    }
}

public sealed class DriveItemFolder
{
    [JsonPropertyName("childCount")]
    public int ChildCount { get; set; }
}

public sealed class DriveItemFile
{
    [JsonPropertyName("mimeType")]
    public string? MimeType { get; set; }

    [JsonPropertyName("hashes")]
    public DriveItemHashes? Hashes { get; set; }
}

public sealed class DriveItemHashes
{
    [JsonPropertyName("quickXorHash")]
    public string? QuickXorHash { get; set; }

    [JsonPropertyName("sha1Hash")]
    public string? Sha1Hash { get; set; }
}

public sealed class DriveItemPhoto
{
    [JsonPropertyName("takenDateTime")]
    public DateTimeOffset? TakenDateTime { get; set; }

    [JsonPropertyName("cameraMake")]
    public string? CameraMake { get; set; }

    [JsonPropertyName("cameraModel")]
    public string? CameraModel { get; set; }

    [JsonPropertyName("exposureNumerator")]
    public double? ExposureNumerator { get; set; }

    [JsonPropertyName("exposureDenominator")]
    public double? ExposureDenominator { get; set; }

    [JsonPropertyName("fNumber")]
    public double? FNumber { get; set; }

    [JsonPropertyName("focalLength")]
    public double? FocalLength { get; set; }

    [JsonPropertyName("iso")]
    public int? Iso { get; set; }

    [JsonPropertyName("orientation")]
    public int? Orientation { get; set; }

    /// <summary>Some OneDrive web responses place dimensions on photo instead of image.</summary>
    [JsonPropertyName("width")]
    public int? Width { get; set; }

    [JsonPropertyName("height")]
    public int? Height { get; set; }
}

public sealed class DriveItemImage
{
    [JsonPropertyName("width")]
    public int? Width { get; set; }

    [JsonPropertyName("height")]
    public int? Height { get; set; }
}

public sealed class DriveItemVideo
{
    /// <summary>Duration in milliseconds, as returned by the OneDrive web/Graph video facet.</summary>
    [JsonPropertyName("duration")]
    public long? Duration { get; set; }

    [JsonPropertyName("width")]
    public int? Width { get; set; }

    [JsonPropertyName("height")]
    public int? Height { get; set; }

    [JsonPropertyName("bitRate")]
    public long? BitRate { get; set; }

    [JsonPropertyName("fourCC")]
    public string? FourCC { get; set; }
}

public sealed class ParentReference
{
    [JsonPropertyName("driveId")]
    public string? DriveId { get; set; }

    [JsonPropertyName("driveType")]
    public string? DriveType { get; set; }

    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("path")]
    public string? Path { get; set; }
}

public sealed class GraphPage<T>
{
    [JsonPropertyName("value")]
    public List<T> Value { get; set; } = [];

    [JsonPropertyName("@odata.nextLink")]
    public string? NextLink { get; set; }
}
