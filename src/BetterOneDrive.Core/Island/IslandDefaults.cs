namespace BetterOneDrive.Core.Island;

/// <summary>Defaults that match a fresh WinIslands installation (settings → 上岛 API).</summary>
public static class IslandDefaults
{
    /// <summary>Loopback port of the WinIslands API.</summary>
    public const int Port = 9840;

    /// <summary>Card display time; WinIslands keeps its own global default for cards that omit it.</summary>
    public const int DurationSeconds = 8;

    /// <summary>Lowest/highest card display time accepted by BetterOneDrive settings.</summary>
    public const int MinDurationSeconds = 1;

    public const int MaxDurationSeconds = 3600;
}
