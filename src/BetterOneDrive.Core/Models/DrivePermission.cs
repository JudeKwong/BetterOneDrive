using System.Text.Json.Serialization;

namespace BetterOneDrive.Core.Models;

public sealed class DrivePermission
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("roles")]
    public List<string> Roles { get; set; } = [];

    [JsonPropertyName("link")]
    public ShareLinkDetails? Link { get; set; }

    [JsonPropertyName("grantedToV2")]
    public SharingIdentitySet? GrantedToV2 { get; set; }

    [JsonPropertyName("grantedTo")]
    public SharingIdentitySet? GrantedTo { get; set; }
}

public sealed class SharingIdentitySet
{
    [JsonPropertyName("user")]
    public SharingIdentity? User { get; set; }

    [JsonPropertyName("group")]
    public SharingIdentity? Group { get; set; }

    [JsonPropertyName("siteGroup")]
    public SharingIdentity? SiteGroup { get; set; }
}

public sealed class SharingIdentity
{
    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    [JsonPropertyName("id")]
    public string? Id { get; set; }
}