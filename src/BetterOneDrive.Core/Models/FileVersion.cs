using System.Text.Json.Serialization;

namespace BetterOneDrive.Core.Models;

public sealed class FileVersion
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("lastModifiedDateTime")]
    public DateTimeOffset? LastModifiedDateTime { get; set; }

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("lastModifiedBy")]
    public SharingIdentitySet? LastModifiedBy { get; set; }
}