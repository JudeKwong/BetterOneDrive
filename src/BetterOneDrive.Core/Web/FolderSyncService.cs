using System.Globalization;
using System.IO.Enumeration;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Sync;

namespace BetterOneDrive.Core.Web;

public enum SyncDirection
{
    Upload,
    Download,
    TwoWay
}

public sealed record SyncProgress(
    string Status,
    int Completed,
    int Total,
    string? CurrentPath = null);

public sealed record SyncResult(
    int Uploaded,
    int Downloaded,
    int Skipped,
    int Conflicts,
    DateTimeOffset CompletedAt,
    string? RunId = null);

/// <summary>
/// Conservative folder reconciliation. It never propagates deletions automatically because the
/// browser-cookie API does not expose a reliable delta token. New/changed files are transferred by
/// timestamp, and two-way conflicts can keep both copies.
/// </summary>
public sealed class FolderSyncService
{
    private readonly IOneDriveClient _client;
    private readonly SyncHistoryStore? _history;
    private readonly SyncBackupStore? _backups;
    private readonly ISyncStateSink? _stateSink;

    public FolderSyncService(
        IOneDriveClient client,
        SyncHistoryStore? history = null,
        SyncBackupStore? backups = null,
        ISyncStateSink? stateSink = null)
    {
        _client = client;
        _history = history;
        _backups = backups;
        _stateSink = stateSink;
    }

    public async Task<SyncResult> SyncAsync(
        SyncFolderSetting setting,
        IProgress<SyncProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var state = new SyncRunState(_history?.StartRun(setting, setting.Direction, DateTimeOffset.Now));
        try
        {
            var result = await SyncCoreAsync(setting, state, progress, cancellationToken).ConfigureAwait(false);
            if (state.RunId is not null)
            {
                _history!.CompleteRun(
                    state.RunId,
                    result.CompletedAt,
                    state.Failed > 0 ? SyncRunStatuses.CompletedWithErrors : SyncRunStatuses.Completed,
                    result.Uploaded,
                    result.Downloaded,
                    result.Skipped,
                    result.Conflicts);
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            if (state.RunId is not null)
            {
                _history!.CompleteRun(
                    state.RunId,
                    DateTimeOffset.Now,
                    SyncRunStatuses.Cancelled,
                    0,
                    0,
                    0,
                    0);
            }

            throw;
        }
        catch (Exception ex)
        {
            if (state.RunId is not null)
            {
                _history!.CompleteRun(
                    state.RunId,
                    DateTimeOffset.Now,
                    SyncRunStatuses.Failed,
                    0,
                    0,
                    0,
                    0,
                    ex.Message);
            }

            throw;
        }
    }

    private async Task<SyncResult> SyncCoreAsync(
        SyncFolderSetting setting,
        SyncRunState state,
        IProgress<SyncProgress>? progress,
        CancellationToken cancellationToken)
    {
        var runId = state.RunId;
        if (string.IsNullOrWhiteSpace(setting.LocalPath))
        {
            throw new InvalidOperationException("同步任务没有配置本地目录。");
        }

        var localRoot = Path.GetFullPath(setting.LocalPath);
        Directory.CreateDirectory(localRoot);
        var remoteRoot = OneDriveWebPaths.Normalize(setting.RemotePath);
        var excludes = ParseExcludes(setting.ExcludePatterns);
        var direction = ParseDirection(setting.Direction);

        progress?.Report(new SyncProgress("正在扫描本地目录", 0, 0));
        var localFiles = ScanLocalFiles(localRoot, excludes, cancellationToken);
        var localDirectories = ScanLocalDirectories(localRoot, excludes, cancellationToken);

        progress?.Report(new SyncProgress("正在扫描 OneDrive 目录", 0, 0));
        var remoteEntries = new Dictionary<string, DriveItem>(StringComparer.OrdinalIgnoreCase);
        var remoteDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await CollectRemoteAsync(
            remoteRoot,
            string.Empty,
            remoteEntries,
            remoteDirectories,
            excludes,
            0,
            cancellationToken).ConfigureAwait(false);

        var paths = new HashSet<string>(localFiles.Keys, StringComparer.OrdinalIgnoreCase);
        paths.UnionWith(remoteEntries.Keys);
        var total = paths.Count;
        var completed = 0;
        var uploaded = 0;
        var downloaded = 0;
        var skipped = 0;
        var conflicts = 0;

        if (direction is SyncDirection.Upload or SyncDirection.TwoWay)
        {
            foreach (var directory in localDirectories.OrderBy(value => value.Length))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (remoteDirectories.Add(directory))
                {
                    try
                    {
                        var fullRemoteDirectory = OneDriveWebPaths.Combine(remoteRoot, directory);
                        await _client.CreateFolderAsync(
                            OneDriveWebPaths.Parent(fullRemoteDirectory),
                            OneDriveWebPaths.LeafName(fullRemoteDirectory),
                            cancellationToken).ConfigureAwait(false);
                    }
                    catch (GraphException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Conflict)
                    {
                        // It already exists under a different casing.
                    }
                }
            }
        }

        if (direction is SyncDirection.Download or SyncDirection.TwoWay)
        {
            foreach (var directory in remoteDirectories.OrderBy(value => value.Length))
            {
                var localDirectory = Path.Combine(localRoot, directory.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(localDirectory);
            }
        }

        foreach (var relativePath in paths.OrderBy(value => value, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            localFiles.TryGetValue(relativePath, out var localFile);
            remoteEntries.TryGetValue(relativePath, out var remoteFile);
            var localExists = localFile is not null;
            var remoteExists = remoteFile is not null;
            var localPath = Path.Combine(localRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var remotePath = OneDriveWebPaths.Combine(remoteRoot, relativePath);
            progress?.Report(new SyncProgress("正在同步", completed, total, relativePath));

            try
            {
                if (localExists && !remoteExists)
                {
                    if (direction is SyncDirection.Upload or SyncDirection.TwoWay)
                    {
                        await _client.UploadAsync(localPath!, remotePath, cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                        RecordOperation(runId, SyncOperationKinds.UploadNew, relativePath, localPath, remotePath);
                        MarkState(localPath, SyncFileStates.Synced);
                        uploaded++;
                    }
                    else
                    {
                        skipped++;
                    }
                }
                else if (!localExists && remoteExists)
                {
                    if (direction is SyncDirection.Download or SyncDirection.TwoWay)
                    {
                        var parent = Path.GetDirectoryName(localPath);
                        if (!string.IsNullOrWhiteSpace(parent))
                        {
                            Directory.CreateDirectory(parent);
                        }

                        await _client.DownloadAsync(remoteFile!.Id, localPath, cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                        if (remoteFile.LastModifiedDateTime is { } remoteModified)
                        {
                            File.SetLastWriteTimeUtc(localPath, remoteModified.UtcDateTime);
                        }

                        RecordOperation(
                            runId,
                            SyncOperationKinds.DownloadNew,
                            relativePath,
                            localPath,
                            remotePath,
                            remoteFile.Id);
                        MarkState(localPath, SyncFileStates.Synced);
                        downloaded++;
                    }
                    else
                    {
                        skipped++;
                    }
                }
                else
                {
                    var localModified = localFile!.LastWriteTimeUtc;
                    var remoteModified = remoteFile!.LastModifiedDateTime?.UtcDateTime ?? DateTime.MinValue;
                    var delta = localModified - remoteModified;
                    if (Math.Abs(delta.TotalSeconds) < 2)
                    {
                        skipped++;
                    }
                    else if (delta > TimeSpan.Zero && direction is SyncDirection.Upload or SyncDirection.TwoWay)
                    {
                        var previousVersionId = await TryGetLatestVersionIdAsync(remoteFile.Id, cancellationToken)
                            .ConfigureAwait(false);
                        await _client.UploadAsync(localPath, remotePath, cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                        RecordOperation(
                            runId,
                            SyncOperationKinds.UploadOverwrite,
                            relativePath,
                            localPath,
                            remotePath,
                            remoteFile.Id,
                            previousVersionId);
                        MarkState(localPath, SyncFileStates.Synced);
                        uploaded++;
                    }
                    else if (delta < TimeSpan.Zero && direction is SyncDirection.Download or SyncDirection.TwoWay)
                    {
                        // Keep a local safety copy before replacing the file so the run can be rolled back.
                        var backupPath = runId is not null && _backups is not null
                            ? _backups.BackupFile(runId, relativePath, localPath)
                            : null;
                        await _client.DownloadAsync(remoteFile.Id, localPath, cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                        if (remoteModified > DateTime.MinValue)
                        {
                            File.SetLastWriteTimeUtc(localPath, remoteModified);
                        }

                        RecordOperation(
                            runId,
                            SyncOperationKinds.DownloadOverwrite,
                            relativePath,
                            localPath,
                            remotePath,
                            remoteFile.Id,
                            backupPath: backupPath);
                        MarkState(localPath, SyncFileStates.Synced);
                        downloaded++;
                    }
                    else
                    {
                        skipped++;
                    }

                    if (direction == SyncDirection.TwoWay
                        && !string.Equals(setting.ConflictPolicy, "newestWins", StringComparison.OrdinalIgnoreCase)
                        && Math.Abs(delta.TotalSeconds) > 2
                        && localFile.Length != remoteFile.Size)
                    {
                        var conflictPath = BuildConflictPath(localRoot, relativePath, remoteModified);
                        await _client.DownloadAsync(remoteFile.Id, conflictPath, cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                        RecordOperation(
                            runId,
                            SyncOperationKinds.ConflictCopy,
                            relativePath,
                            conflictPath,
                            remotePath,
                            remoteFile.Id);
                        MarkState(conflictPath, SyncFileStates.Conflict);
                        conflicts++;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or GraphException)
            {
                skipped++;
                state.Failed++;
                if (localFile is not null)
                {
                    MarkState(localPath, SyncFileStates.Error);
                }

                RecordOperation(
                    runId,
                    SyncOperationKinds.Failed,
                    relativePath,
                    localPath,
                    remotePath,
                    message: ex.Message);
                progress?.Report(new SyncProgress("同步项目失败：" + ex.Message, completed, total, relativePath));
            }

            completed++;
        }

        return new SyncResult(uploaded, downloaded, skipped, conflicts, DateTimeOffset.Now, runId);
    }

    private async Task<string?> TryGetLatestVersionIdAsync(string itemId, CancellationToken cancellationToken)
    {
        try
        {
            var versions = await _client.GetVersionsAsync(itemId, cancellationToken).ConfigureAwait(false);
            return versions.FirstOrDefault()?.Id;
        }
        catch (Exception ex) when (ex is GraphException or HttpRequestException or IOException or TaskCanceledException)
        {
            // Version history may be unavailable for some accounts; the rollback is then reported
            // as not reversible for this particular overwrite instead of failing the sync.
            return null;
        }
    }

    private void RecordOperation(
        string? runId,
        string kind,
        string relativePath,
        string? localPath = null,
        string? remotePath = null,
        string? remoteItemId = null,
        string? previousVersionId = null,
        string? backupPath = null,
        string? message = null)
    {
        if (runId is null || _history is null)
        {
            return;
        }

        _history.AddOperation(new SyncOperationRecord
        {
            RunId = runId,
            Kind = kind,
            RelativePath = relativePath,
            LocalPath = localPath,
            RemotePath = remotePath,
            RemoteItemId = remoteItemId,
            PreviousVersionId = previousVersionId,
            BackupPath = backupPath,
            RollbackState = kind == SyncOperationKinds.Failed
                ? SyncRollbackStates.NotReversible
                : SyncRollbackStates.Pending,
            RollbackMessage = message,
            CreatedAt = DateTimeOffset.Now
        });
    }

    private void MarkState(string? localPath, string value)
    {
        if (_stateSink is null || string.IsNullOrWhiteSpace(localPath))
        {
            return;
        }

        try
        {
            _stateSink.Mark(localPath!, value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Sync state markers are best-effort shell decoration; never fail a transfer for them.
        }
    }

    private sealed class SyncRunState
    {
        public SyncRunState(string? runId)
        {
            RunId = runId;
        }

        public string? RunId { get; }

        public int Failed { get; set; }
    }

    private async Task CollectRemoteAsync(
        string folderPath,
        string relativePath,
        Dictionary<string, DriveItem> files,
        HashSet<string> directories,
        IReadOnlyList<string> excludes,
        int depth,
        CancellationToken cancellationToken)
    {
        if (depth > 100)
        {
            return;
        }

        var children = await _client.GetChildrenAsync(folderPath, cancellationToken).ConfigureAwait(false);
        foreach (var child in children)
        {
            var childRelative = string.IsNullOrEmpty(relativePath)
                ? child.Name
                : relativePath + "/" + child.Name;
            if (IsExcluded(childRelative, excludes))
            {
                continue;
            }

            if (child.IsFolder)
            {
                directories.Add(childRelative);
                await CollectRemoteAsync(
                    OneDriveWebPaths.Combine(folderPath, child.Name),
                    childRelative,
                    files,
                    directories,
                    excludes,
                    depth + 1,
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                files[childRelative] = child;
            }
        }
    }

    private static Dictionary<string, FileInfo> ScanLocalFiles(
        string root,
        IReadOnlyList<string> excludes,
        CancellationToken cancellationToken)
    {
        var files = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        foreach (var path in Directory.EnumerateFiles(root, "*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (!IsExcluded(relative, excludes))
            {
                files[relative] = new FileInfo(path);
            }
        }

        return files;
    }

    private static HashSet<string> ScanLocalDirectories(
        string root,
        IReadOnlyList<string> excludes,
        CancellationToken cancellationToken)
    {
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        foreach (var path in Directory.EnumerateDirectories(root, "*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (!IsExcluded(relative, excludes))
            {
                directories.Add(relative);
            }
        }

        return directories;
    }

    private static List<string> ParseExcludes(string? patterns)
    {
        return (patterns ?? string.Empty)
            .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
    }

    private static bool IsExcluded(string relativePath, IReadOnlyList<string> excludes)
    {
        var normalized = relativePath.Replace('\\', '/');
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var pattern in excludes)
        {
            foreach (var segment in segments)
            {
                if (FileSystemName.MatchesSimpleExpression(pattern, segment, ignoreCase: true))
                {
                    return true;
                }
            }

            if (FileSystemName.MatchesSimpleExpression(pattern, normalized, ignoreCase: true))
            {
                return true;
            }
        }

        return false;
    }

    private static SyncDirection ParseDirection(string? value) => value?.ToLowerInvariant() switch
    {
        "upload" => SyncDirection.Upload,
        "download" => SyncDirection.Download,
        _ => SyncDirection.TwoWay
    };

    private static string BuildConflictPath(string localRoot, string relativePath, DateTime remoteModified)
    {
        var full = Path.Combine(localRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        var directory = Path.GetDirectoryName(full) ?? localRoot;
        var name = Path.GetFileNameWithoutExtension(full);
        var extension = Path.GetExtension(full);
        var stamp = remoteModified > DateTime.MinValue
            ? remoteModified.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
            : DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        return Path.Combine(directory, $"{name} (OneDrive conflict {stamp}){extension}");
    }
}
