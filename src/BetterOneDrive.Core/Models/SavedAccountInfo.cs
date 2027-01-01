namespace BetterOneDrive.Core.Models;

/// <summary>Metadata of one saved Microsoft account session. Tokens stay in the encrypted store.</summary>
public sealed class SavedAccountInfo
{
    public string Id { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public string? Email { get; set; }

    /// <summary>Browser profile key; "default" reuses the original WebView2 directory.</summary>
    public string ProfileKey { get; set; } = string.Empty;

    public DateTimeOffset AddedAt { get; set; }

    public DateTimeOffset LastUsedAt { get; set; }
}
