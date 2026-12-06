using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterOneDrive.Core.Models;

public sealed class StorageQuota
{
    [JsonPropertyName("used")]
    public long Used { get; set; }

    [JsonPropertyName("total")]
    public long Total { get; set; }

    [JsonPropertyName("remaining")]
    public long Remaining { get; set; }

    [JsonPropertyName("deleted")]
    public long Deleted { get; set; }

    [JsonPropertyName("fileCount")]
    public long? FileCount { get; set; }

    [JsonPropertyName("state")]
    public string? State { get; set; }

    [JsonPropertyName("storagePlans")]
    public JsonElement StoragePlans { get; set; }
}

public sealed record StorageTypeUsage(
    string Key,
    string Label,
    long Bytes,
    int FileCount);

public sealed record StorageScanResult(
    long TotalBytes,
    int FileCount,
    IReadOnlyList<StorageTypeUsage> Categories);

public sealed record StoragePlanUsage(
    string Label,
    long? Bytes,
    string Detail);