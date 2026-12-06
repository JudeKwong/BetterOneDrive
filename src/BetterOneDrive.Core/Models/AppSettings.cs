namespace BetterOneDrive.Core.Models;

public sealed class AppSettings
{
    public string ClientId { get; set; } = string.Empty;

    public string Tenant { get; set; } = "common";

    public string Theme { get; set; } = "Light";

    public string LastSection { get; set; } = "files";

    public string? LastUserDisplayName { get; set; }

    public string? LastUserAccount { get; set; }

    public string PreviewCacheDirectory { get; set; } = string.Empty;

    public bool DirectoryPreloadEnabled { get; set; } = true;

    public int PreloadFolderCount { get; set; } = 12;

    public string DefaultDownloadDirectory { get; set; } = string.Empty;

    public string ConflictBehavior { get; set; } = "ask";

    public int ConcurrentTransferCount { get; set; } = 2;

    public int AutoRetryCount { get; set; } = 2;

    public int BandwidthLimitKBps { get; set; }

    public bool CloseToTray { get; set; } = true;

    public bool StartWithWindows { get; set; }

    public bool ExplorerContextMenu { get; set; }

    public bool ShowTransferNotifications { get; set; } = true;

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