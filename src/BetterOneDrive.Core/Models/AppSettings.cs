using System.Text.Json.Serialization;
using BetterOneDrive.Core.Island;
using BetterOneDrive.Core.Network;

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

    /// <summary>网络条件感知：按流量计费 / 漫游 / 超流量时暂停并等待不计量网络。</summary>
    public bool PauseTransfersOnMetered { get; set; } = true;

    /// <summary>网络条件感知：自动与手动同步仅在 Wi-Fi 下执行。</summary>
    public bool SyncOnlyOnWifi { get; set; }

    /// <summary>网络条件感知：仅在电脑空闲时同步。</summary>
    public bool SyncOnlyWhenIdle { get; set; }

    [JsonIgnore]
    public NetworkPolicy NetworkPolicy => new(PauseTransfersOnMetered, SyncOnlyOnWifi, SyncOnlyWhenIdle);

    /// <summary>任务栏传输进度（Windows 任务栏按钮进度）。</summary>
    public bool TaskbarProgressEnabled { get; set; } = true;

    /// <summary>托盘传输进度（托盘提示文字 / 图标进度）。</summary>
    public bool TrayProgressEnabled { get; set; } = true;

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

    /// <summary>Photo gallery thumbnail size: small, medium or large.</summary>
    public string PhotoThumbnailSize { get; set; } = "medium";

    /// <summary>Photo gallery sort order: newest or oldest.</summary>
    public string PhotoSortOrder { get; set; } = "newest";

    /// <summary>Photo gallery media filter: all, photos or videos.</summary>
    public string PhotoMediaFilter { get; set; } = "all";

    public string OfflineDirectory { get; set; } = string.Empty;

    public string ProxyUrl { get; set; } = string.Empty;

    public string UpdateManifestUrl { get; set; } = string.Empty;

    public List<string> FavoriteIds { get; set; } = [];

    public List<string> SearchHistory { get; set; } = [];

    public Dictionary<string, string> Tags { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<SyncFolderSetting> SyncFolders { get; set; } = [];

    public List<OfflineFileEntry> OfflineFiles { get; set; } = [];

    // ── 同步历史与回滚 ────────────────────────────────────────────────
    /// <summary>每个同步文件夹保留的历史运行条数（更早的运行记录会被清理）。</summary>
    public int SyncHistoryKeepRuns { get; set; } = 50;

    /// <summary>保留最近多少次同步的本地回滚备份。</summary>
    public int SyncBackupKeepRuns { get; set; } = 5;

    /// <summary>回滚备份总容量上限（MiB）。</summary>
    public int SyncBackupMaxMB { get; set; } = 500;

    // ── 快速访问：固定文件夹 / 收藏文件 ──────────────────────────────
    public List<PinnedEntry> PinnedItems { get; set; } = [];

    // ── 保存的搜索 ───────────────────────────────────────────────────
    public List<SavedSearchSetting> SavedSearches { get; set; } = [];

    // ── 我的分享记录（本机） ─────────────────────────────────────────
    public List<ShareLinkRecord> ShareLinks { get; set; } = [];

    // ── 通知中心 ─────────────────────────────────────────────────────
    public List<NotificationRecord> Notifications { get; set; } = [];

    // ── 快捷入口 ─────────────────────────────────────────────────────
    /// <summary>截图上传到 OneDrive 的目标文件夹（相对网盘根目录）；空则为“截图”。</summary>
    public string ScreenshotUploadFolder { get; set; } = "截图";

    /// <summary>上传截图或剪贴板图片后自动复制分享链接。</summary>
    public bool ScreenshotCopyShareLink { get; set; } = true;

    /// <summary>上传剪贴板/截图时使用的分享范围：anonymous（任何人）或 organization。</summary>
    public string ScreenshotShareScope { get; set; } = "anonymous";

    /// <summary>启用全局快捷键。</summary>
    public bool GlobalHotkeysEnabled { get; set; }

    /// <summary>截图并上传的全局快捷键（如 Ctrl+Alt+S）。</summary>
    public string ScreenshotHotkey { get; set; } = "Ctrl+Alt+S";

    /// <summary>上传剪贴板图片的全局快捷键（如 Ctrl+Alt+V）。</summary>
    public string ClipboardUploadHotkey { get; set; } = "Ctrl+Alt+V";

    /// <summary>桌面悬浮投放窗是否显示。</summary>
    public bool UploadWidgetVisible { get; set; }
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

/// <summary>A folder or file pinned to quick access.</summary>
public sealed class PinnedEntry
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>Remote path (folder path, or full path of a file).</summary>
    public string Path { get; set; } = string.Empty;

    public bool IsFolder { get; set; } = true;

    public DateTimeOffset AddedAt { get; set; }
}

/// <summary>A named, reusable search with advanced filters.</summary>
public sealed class SavedSearchSetting
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public string Query { get; set; } = string.Empty;

    public string Kind { get; set; } = "all";

    public string TimeRange { get; set; } = "any";

    public long MinSizeBytes { get; set; }

    public long MaxSizeBytes { get; set; }
}

/// <summary>Local record of a sharing link created from this app.</summary>
public sealed class ShareLinkRecord
{
    public string Id { get; set; } = string.Empty;

    public string ItemId { get; set; } = string.Empty;

    public string ItemName { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public string Type { get; set; } = "view";

    public string Scope { get; set; } = "anonymous";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? Expiration { get; set; }

    public bool HasPassword { get; set; }
}

public sealed class NotificationRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>failure, conflict or completed.</summary>
    public string Kind { get; set; } = "completed";

    public string Title { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public bool IsRead { get; set; }
}
