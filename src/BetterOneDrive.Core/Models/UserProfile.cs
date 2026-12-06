using System.Text.Json.Serialization;

namespace BetterOneDrive.Core.Models;

public sealed class UserProfile
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }

    [JsonPropertyName("mail")]
    public string? Mail { get; set; }

    [JsonPropertyName("userPrincipalName")]
    public string? UserPrincipalName { get; set; }

    [JsonIgnore]
    public string Account => Mail ?? UserPrincipalName ?? string.Empty;

    [JsonIgnore]
    public string Name => string.IsNullOrWhiteSpace(DisplayName) ? Account : DisplayName!;
}