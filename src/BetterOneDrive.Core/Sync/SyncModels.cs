namespace BetterOneDrive.Core.Sync;

/// <summary>Kinds of per-file operations recorded in the sync journal.</summary>
public static class SyncOperationKinds
{
    public const string UploadNew = "upload-new";
    public const string UploadOverwrite = "upload-overwrite";
    public const string DownloadNew = "download-new";
    public const string DownloadOverwrite = "download-overwrite";
    public const string ConflictCopy = "conflict-copy";
    public const string Failed = "failed";

    public static string ResolveDisplayName(string kind) => kind switch
    {
        UploadNew => "上传新文件",
        UploadOverwrite => "上传覆盖",
        DownloadNew => "下载新文件",
        DownloadOverwrite => "下载覆盖",
        ConflictCopy => "冲突副本",
        Failed => "失败",
        _ => kind
    };
}

public static class SyncRollbackStates
{
    public const string Pending = "pending";
    public const string RolledBack = "rolled-back";
    public const string Failed = "failed";
    public const string NotReversible = "not-reversible";
}

public static class SyncRunStatuses
{
    public const string Running = "running";
    public const string Completed = "completed";
    public const string CompletedWithErrors = "completed-with-errors";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";
    public const string RolledBack = "rolled-back";
    public const string PartiallyRolledBack = "partially-rolled-back";
}

/// <summary>Per-file sync states written by a platform-specific state sink (for example NTFS ADS).</summary>
public static class SyncFileStates
{
    public const string Synced = "synced";

    public const string Conflict = "conflict";

    public const string Error = "error";
}

/// <summary>Optional platform hook that records the local sync state of a file for shell integration.</summary>
public interface ISyncStateSink
{
    void Mark(string localPath, string state);
}

public sealed class SyncRunRecord
{
    public string Id { get; set; } = string.Empty;

    public string FolderId { get; set; } = string.Empty;

    public string LocalPath { get; set; } = string.Empty;

    public string RemotePath { get; set; } = string.Empty;

    public string Direction { get; set; } = string.Empty;

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public string Status { get; set; } = SyncRunStatuses.Running;

    public int Uploaded { get; set; }

    public int Downloaded { get; set; }

    public int Skipped { get; set; }

    public int Conflicts { get; set; }

    public string? Error { get; set; }

    public DateTimeOffset? RolledBackAt { get; set; }

    public string? RollbackStatus { get; set; }

    public string DisplayStatus => Status switch
    {
        SyncRunStatuses.Running => "进行中",
        SyncRunStatuses.Completed => "已完成",
        SyncRunStatuses.CompletedWithErrors => "完成（有失败项）",
        SyncRunStatuses.Failed => "失败",
        SyncRunStatuses.Cancelled => "已取消",
        SyncRunStatuses.RolledBack => "已回滚",
        SyncRunStatuses.PartiallyRolledBack => "部分回滚",
        _ => Status
    };
}

public sealed class SyncOperationRecord
{
    public long Id { get; set; }

    public string RunId { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    public string RelativePath { get; set; } = string.Empty;

    public string? LocalPath { get; set; }

    public string? RemotePath { get; set; }

    public string? RemoteItemId { get; set; }

    public string? PreviousVersionId { get; set; }

    public string? BackupPath { get; set; }

    public string RollbackState { get; set; } = SyncRollbackStates.Pending;

    public string? RollbackMessage { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string KindDisplay => SyncOperationKinds.ResolveDisplayName(Kind);
}

/// <summary>Result of rolling back one recorded operation.</summary>
public sealed record RollbackItemResult(
    long OperationId,
    string RelativePath,
    string Kind,
    string State,
    string Message);

/// <summary>Aggregated rollback outcome for one sync run.</summary>
public sealed record RollbackResult(
    string RunId,
    string Status,
    int Restored,
    int NotReversible,
    int Failed,
    IReadOnlyList<RollbackItemResult> Items)
{
    public int Total => Items.Count;
}
