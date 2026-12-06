using System.Text.Json.Serialization;

namespace BetterOneDrive.Core.Models;

public sealed class ShareLink
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("roles")]
    public List<string> Roles { get; set; } = [];

    [JsonPropertyName("link")]
    public ShareLinkDetails? Link { get; set; }
}

public sealed class ShareLinkDetails
{
    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("scope")]
    public string? Scope { get; set; }

    [JsonPropertyName("webUrl")]
    public string? WebUrl { get; set; }
}