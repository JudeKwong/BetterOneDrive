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