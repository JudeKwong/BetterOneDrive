using BetterOneDrive.Core.Island;

namespace BetterOneDrive.Core.Models;

public sealed class AppSettings
{
    public string ClientId { get; set; } = string.Empty;

    public string Tenant { get; set; } = "common";

    public string Theme { get; set; } = "System";

    /// <summary>
    /// 液态玻璃材质：实时抓取窗口背后的桌面，做透镜折射、色散与边沿高光。
    /// 为了让玻璃看到背后的内容，窗口会被排除出屏幕捕获 —— 开启期间截图/录屏里看不到窗口本身。
    /// </summary>
    public bool LiquidGlass { get; set; } = true;

    public string LastSection { get; set; } = "files";

    public string? LastUserDisplayName { get; set; }

    public string? LastUserAccount { get; set; }

    public string PreviewCacheDirectory { get; set; } = string.Empty;

    public bool DirectoryPreloadEnabled { get; set; } = true;

    public int PreloadFolderCount { get; set; } = 64;

    public string DefaultDownloadDirectory { get; set; } = string.Empty;

    public string ConflictBehavior { get; set; } = "ask";

    public int ConcurrentTransferCount { get; set; } = 2;

    public int AutoRetryCount { get; set; } = 2;

    public int BandwidthLimitKBps { get; set; }

    public bool CloseToTray { get; set; }

    public bool StartWithWindows { get; set; }

    public bool ExplorerContextMenu { get; set; }

    public bool ShowTransferNotifications { get; set; } = true;

    /// <summary>
    /// Push a WinIslands ("上岛") card when an upload/download/sync finishes. When enabled, the island
    /// card replaces the in-app toast; if WinIslands is not reachable the toast is used again.
    /// </summary>
    public bool IslandNotificationsEnabled { get; set; } = true;

    /// <summary>WinIslands 上岛 API port (settings → 上岛 API), default 9840.</summary>
    public int IslandApiPort { get; set; } = IslandDefaults.Port;

    /// <summary>Optional token; sent as X-WinIslands-Token when WinIslands requires one.</summary>
    public string IslandApiToken { get; set; } = string.Empty;

    /// <summary>How long a completion card stays on the island, in seconds.</summary>
    public int IslandDurationSeconds { get; set; } = IslandDefaults.DurationSeconds;

    /// <summary>Offer an "打开文件夹" button on download cards.</summary>
    public bool IslandOpenFolderButton { get; set; } = true;

    public string ViewMode { get; set; } = "list";

    public string OfflineDirectory { get; set; } = string.Empty;

    public string ProxyUrl { get; set; } = string.Empty;

    public string UpdateManifestUrl { get; set; } = string.Empty;

    public List<string> FavoriteIds { get; set; } = [];

    public List<string> SearchHistory { get; set; } = [];

    public Dictionary<string, string> Tags { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<SyncFolderSetting> SyncFolders { get; set; } = [];

    public List<OfflineFileEntry> OfflineFiles { get; set; } = [];
}

public sealed class SyncFolderSetting
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string LocalPath { get; set; } = string.Empty;

    public string RemotePath { get; set; } = string.Empty;

    public string Direction { get; set; } = "twoWay";

    public bool Enabled { get; set; } = true;

    public string ExcludePatterns { get; set; } = ".git;node_modules;bin;obj;$RECYCLE.BIN";

    public int IntervalMinutes { get; set; } = 5;

    public string ConflictPolicy { get; set; } = "keepBoth";

    public DateTimeOffset? LastSync { get; set; }

    public string LastStatus { get; set; } = "尚未同步";
}
public sealed class OfflineFileEntry
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string RemotePath { get; set; } = string.Empty;

    public string LocalPath { get; set; } = string.Empty;

    public long Size { get; set; }

    public DateTimeOffset? LastSync { get; set; }
}
