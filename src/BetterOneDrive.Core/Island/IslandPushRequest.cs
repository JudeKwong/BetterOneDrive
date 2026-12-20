using System.Text.Json.Serialization;

namespace BetterOneDrive.Core.Island;

/// <summary>
/// One card pushed to the WinIslands "上岛 API" (WinIslands settings → 上岛 API).
/// Field names match the wire contract exactly: lower-case words and snake_case for the
/// multi-word v3 fields (the WinIslands server deserializes with
/// <c>PropertyNameCaseInsensitive = true</c> plus explicit <c>JsonPropertyName</c> attributes).
/// </summary>
public sealed class IslandPushRequest
{
    /// <summary>推送方自定义 ID；相同 ID 的推送会更新原卡片。</summary>
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    /// <summary>标题（必填，紧凑态和展开态都会显示）。</summary>
    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    /// <summary>副标题（标题下方小字）。</summary>
    [JsonPropertyName("subtitle")]
    public string? Subtitle { get; set; }

    /// <summary>正文详情（展开态显示）。</summary>
    [JsonPropertyName("body")]
    public string? Body { get; set; }

    /// <summary>图标：Segoe MDL2 字形（如 \uE898）或 emoji/文本。</summary>
    [JsonPropertyName("icon")]
    public string? Icon { get; set; }

    /// <summary>内容类型：info / success / warning / error。</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = "info";

    /// <summary>优先级：high / normal / low。</summary>
    [JsonPropertyName("priority")]
    public string? Priority { get; set; }

    /// <summary>显示时长（秒），覆盖 WinIslands 的全局默认值。</summary>
    [JsonPropertyName("duration_seconds")]
    public int? DurationSeconds { get; set; }

    /// <summary>进度 0~1（展开态显示进度条）。</summary>
    [JsonPropertyName("progress")]
    public double? Progress { get; set; }

    /// <summary>卡片主题：dark / light / auto。</summary>
    [JsonPropertyName("theme")]
    public string? Theme { get; set; }

    /// <summary>操作按钮。</summary>
    [JsonPropertyName("buttons")]
    public List<IslandPushButton>? Buttons { get; set; }

    /// <summary>整卡点击回跳动作。</summary>
    [JsonPropertyName("click")]
    public IslandPushButton? Click { get; set; }
}

/// <summary>
/// A card button. WinIslands executes: <c>notify</c> → WebSocket callback to the pusher,
/// <c>command</c> → <c>cmd /c {Value}</c>, anything else (<c>url</c>/<c>launch</c>) →
/// shell-open the value.
/// </summary>
public sealed class IslandPushButton
{
    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("action")]
    public string Action { get; set; } = "url";

    [JsonPropertyName("value")]
    public string Value { get; set; } = string.Empty;
}

/// <summary>Outcome of a push attempt.</summary>
public enum IslandPushStatus
{
    /// <summary>The card was accepted by WinIslands.</summary>
    Delivered,

    /// <summary>Island notifications are turned off in BetterOneDrive settings.</summary>
    Disabled,

    /// <summary>Nothing is listening on the configured loopback port (WinIslands is not running).</summary>
    Unreachable,

    /// <summary>WinIslands answered with a non-success status (bad payload, token mismatch, ...).</summary>
    Rejected
}

/// <summary>Result of one push attempt; <see cref="Error"/> is a short diagnostic, never shown raw to users.</summary>
public readonly record struct IslandPushResult(IslandPushStatus Status, string? Error = null)
{
    public bool Delivered => Status == IslandPushStatus.Delivered;
}

/// <summary>Transport seam so the batching logic can be unit tested without a socket.</summary>
public interface IIslandPushTransport
{
    Task<IslandPushResult> PushAsync(IslandPushRequest request, CancellationToken cancellationToken = default);
}
