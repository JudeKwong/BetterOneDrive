using System.Text.Json.Serialization;

namespace BetterOneDrive.Core.Models;

public sealed class DriveThumbnailSet
{
    [JsonPropertyName("small")]
    public DriveThumbnail? Small { get; set; }

    [JsonPropertyName("medium")]
    public DriveThumbnail? Medium { get; set; }

    [JsonPropertyName("large")]
    public DriveThumbnail? Large { get; set; }
}

public sealed class DriveThumbnail
{
    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }
}