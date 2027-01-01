using BetterOneDrive.Core.Web;

namespace BetterOneDrive.Core.Sync;

/// <summary>
/// Undoes the recorded operations of one sync run, newest first:
/// new remote uploads move to the OneDrive recycle bin, overwritten remote files are restored
/// from OneDrive version history, new local files are deleted and overwritten local files come
/// back from the rollback backup. Anything that cannot be undone is reported explicitly.
/// </summary>
public sealed class SyncRollbackService
{
    private readonly IOneDriveClient _client;
    private readonly SyncHistoryStore _history;
    private readonly SyncBackupStore _backups;

    public SyncRollbackService(IOneDriveClient client, SyncHistoryStore history, SyncBackupStore backups)
    {
        _client = client;
        _history = history;
        _backups = backups;
    }

    public async Task<RollbackResult> RollbackAsync(
        string runId,
        IProgress<RollbackItemResult>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var run = _history.GetRun(runId);
        var operations = _history.GetOperations(runId);
        var candidates = operations
            .Where(operation => operation.Kind != SyncOperationKinds.Failed
                                && operation.RollbackState is SyncRollbackStates.Pending or SyncRollbackStates.Failed)
            .OrderByDescending(operation => operation.Id)
            .ToList();

        var notReversibleAlready = operations.Count(operation => operation.RollbackState == SyncRollbackStates.NotReversible);
        var restoredAlready = operations.Count(operation => operation.RollbackState == SyncRollbackStates.RolledBack);
        if (candidates.Count == 0)
        {
            return new RollbackResult(
                runId,
                run?.RollbackStatus ?? "nothing-to-rollback",
                restoredAlready,
                notReversibleAlready,
                0,
                []);
        }

        var items = new List<RollbackItemResult>();
        var restored = 0;
        var notReversible = notReversibleAlready;
        var failed = 0;

        foreach (var operation in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RollbackItemResult item;
            try
            {
                item = await RollbackOperationAsync(operation, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                item = new RollbackItemResult(
                    operation.Id,
                    operation.RelativePath,
                    operation.Kind,
                    SyncRollbackStates.Failed,
                    "回滚失败：" + ex.Message);
            }

            _history.UpdateOperationRollback(operation.Id, item.State, item.Message);
            switch (item.State)
            {
                case SyncRollbackStates.RolledBack:
                    restored++;
                    break;
                case SyncRollbackStates.NotReversible:
                    notReversible++;
                    break;
                default:
                    failed++;
                    break;
            }

            items.Add(item);
            progress?.Report(item);
        }

        // Count states left over from earlier partial rollbacks as well.
        var all = _history.GetOperations(runId);
        restored = all.Count(operation => operation.RollbackState == SyncRollbackStates.RolledBack);
        notReversible = all.Count(operation => operation.RollbackState == SyncRollbackStates.NotReversible);
        failed = all.Count(operation => operation.RollbackState is SyncRollbackStates.Pending or SyncRollbackStates.Failed
                                        && operation.Kind != SyncOperationKinds.Failed);

        var status = failed == 0 && notReversible == 0
            ? SyncRunStatuses.RolledBack
            : SyncRunStatuses.PartiallyRolledBack;
        _history.MarkRunRollback(runId, DateTimeOffset.Now, status);
        return new RollbackResult(runId, status, restored, notReversible, failed, items);
    }

    private async Task<RollbackItemResult> RollbackOperationAsync(
        SyncOperationRecord operation,
        CancellationToken cancellationToken)
    {
        switch (operation.Kind)
        {
            case SyncOperationKinds.UploadNew:
            {
                var current = await FindRemoteItemAsync(operation.RemotePath, cancellationToken).ConfigureAwait(false);
                if (current is null)
                {
                    return Done(operation, SyncRollbackStates.RolledBack, "远端文件已不存在，无需回滚。");
                }

                await _client.DeleteAsync(current.Id, cancellationToken).ConfigureAwait(false);
                return Done(operation, SyncRollbackStates.RolledBack, "已将该文件移入 OneDrive 回收站。");
            }
            case SyncOperationKinds.UploadOverwrite:
            {
                if (string.IsNullOrWhiteSpace(operation.RemoteItemId)
                    || string.IsNullOrWhiteSpace(operation.PreviousVersionId))
                {
                    return Done(
                        operation,
                        SyncRollbackStates.NotReversible,
                        "OneDrive 没有提供被覆盖版本的版本记录，无法恢复远端旧版本。");
                }

                await _client.RestoreVersionAsync(
                    operation.RemoteItemId,
                    operation.PreviousVersionId,
                    cancellationToken).ConfigureAwait(false);
                return Done(operation, SyncRollbackStates.RolledBack, "已用 OneDrive 版本历史恢复上传前的远端版本。");
            }
            case SyncOperationKinds.DownloadNew:
            case SyncOperationKinds.ConflictCopy:
            {
                if (!string.IsNullOrWhiteSpace(operation.LocalPath) && File.Exists(operation.LocalPath))
                {
                    File.Delete(operation.LocalPath);
                    return Done(operation, SyncRollbackStates.RolledBack, "已删除同步新增的本地文件。");
                }

                return Done(operation, SyncRollbackStates.RolledBack, "本地文件已不存在，无需回滚。");
            }
            case SyncOperationKinds.DownloadOverwrite:
            {
                if (string.IsNullOrWhiteSpace(operation.BackupPath)
                    || string.IsNullOrWhiteSpace(operation.LocalPath)
                    || !_backups.Exists(operation.BackupPath))
                {
                    return Done(
                        operation,
                        SyncRollbackStates.NotReversible,
                        "没有找到该文件的本地回滚备份，无法恢复覆盖前的本地内容。");
                }

                _backups.RestoreFile(operation.BackupPath, operation.LocalPath);
                return Done(operation, SyncRollbackStates.RolledBack, "已从本地回滚备份恢复覆盖前的文件。");
            }
            default:
                return Done(operation, SyncRollbackStates.NotReversible, "该操作类型不支持回滚。");
        }
    }

    private async Task<Models.DriveItem?> FindRemoteItemAsync(string? remotePath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(remotePath))
        {
            return null;
        }

        var parent = OneDriveWebPaths.Parent(remotePath);
        var leaf = OneDriveWebPaths.LeafName(remotePath);
        var children = await _client.GetChildrenAsync(parent, cancellationToken).ConfigureAwait(false);
        return children.FirstOrDefault(item =>
            string.Equals(item.Name, leaf, StringComparison.OrdinalIgnoreCase));
    }

    private static RollbackItemResult Done(SyncOperationRecord operation, string state, string message) =>
        new(operation.Id, operation.RelativePath, operation.Kind, state, message);
}
