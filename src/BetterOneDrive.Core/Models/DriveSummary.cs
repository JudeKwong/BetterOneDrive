using System.Text.Json.Serialization;

namespace BetterOneDrive.Core.Models;

public sealed class DriveSummary
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("driveType")]
    public string DriveType { get; set; } = string.Empty;

    [JsonPropertyName("owner")]
    public DriveOwner? Owner { get; set; }

    [JsonPropertyName("quota")]
    public DriveQuota? Quota { get; set; }
}

public sealed class DriveOwner
{
    [JsonPropertyName("user")]
    public DriveOwnerUser? User { get; set; }
}

public sealed class DriveOwnerUser
{
    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }

    [JsonPropertyName("id")]
    public string? Id { get; set; }
}

public sealed class DriveQuota
{
    [JsonPropertyName("deleted")]
    public long Deleted { get; set; }

    [JsonPropertyName("remaining")]
    public long Remaining { get; set; }

    [JsonPropertyName("state")]
    public string? State { get; set; }

    [JsonPropertyName("total")]
    public long Total { get; set; }

    [JsonPropertyName("used")]
    public long Used { get; set; }
}