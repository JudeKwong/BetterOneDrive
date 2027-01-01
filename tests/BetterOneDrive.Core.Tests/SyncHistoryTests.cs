using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Sync;
using BetterOneDrive.Core.Web;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class SyncHistoryTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sync_RecordsHistoryAndRollbackUndoesEveryOperation()
    {
        var dir = NewTempDirectory();
        try
        {
            var localDir = Path.Combine(dir, "local");
            Directory.CreateDirectory(localDir);
            var history = new SyncHistoryStore(Path.Combine(dir, "state", "sync.db"));
            var backups = new SyncBackupStore(Path.Combine(dir, "state", "backups"));
            var client = new FakeSyncClient();
            var now = DateTime.UtcNow;
            client.AddRemote("RemoteRoot/cloud-only.txt", "remote original", now);
            client.AddRemote("RemoteRoot/both-local-newer.txt", "old remote", now.AddMinutes(-10), ("v1", "old remote"));
            client.AddRemote("RemoteRoot/both-remote-newer.txt", "remote new", now);

            var localOnly = Path.Combine(localDir, "local-only.txt");
            await File.WriteAllTextAsync(localOnly, "new local", Token);
            File.SetLastWriteTimeUtc(localOnly, now);
            var localNewer = Path.Combine(localDir, "both-local-newer.txt");
            await File.WriteAllTextAsync(localNewer, "local newer", Token);
            File.SetLastWriteTimeUtc(localNewer, now);
            var localOlder = Path.Combine(localDir, "both-remote-newer.txt");
            await File.WriteAllTextAsync(localOlder, "local old", Token);
            File.SetLastWriteTimeUtc(localOlder, now.AddMinutes(-10));

            var setting = new SyncFolderSetting
            {
                Id = "folder-1",
                LocalPath = localDir,
                RemotePath = "RemoteRoot",
                Direction = "twoWay",
                ConflictPolicy = "newestWins",
                ExcludePatterns = string.Empty
            };
            var service = new FolderSyncService(client, history, backups);
            var result = await service.SyncAsync(setting, null, Token);

            Assert.Equal(2, result.Uploaded);
            Assert.Equal(2, result.Downloaded);
            Assert.NotNull(result.RunId);
            var run = history.GetRun(result.RunId!);
            Assert.NotNull(run);
            Assert.Equal(SyncRunStatuses.Completed, run!.Status);
            Assert.Equal(2, run.Uploaded);
            Assert.Equal(2, run.Downloaded);

            var operations = history.GetOperations(result.RunId!);
            Assert.Equal(4, operations.Count);
            Assert.Contains(operations, op => op.Kind == SyncOperationKinds.UploadNew && op.RelativePath == "local-only.txt");
            Assert.Contains(operations, op => op.Kind == SyncOperationKinds.DownloadNew && op.RelativePath == "cloud-only.txt");
            Assert.Contains(operations, op => op.Kind == SyncOperationKinds.UploadOverwrite && op.PreviousVersionId == "v1");
            Assert.Contains(operations, op => op.Kind == SyncOperationKinds.DownloadOverwrite && op.BackupPath is not null);

            Assert.Equal("remote original", await File.ReadAllTextAsync(Path.Combine(localDir, "cloud-only.txt"), Token));
            Assert.NotNull(client.Find("RemoteRoot/local-only.txt"));
            Assert.Equal("local newer", await File.ReadAllTextAsync(Path.Combine(localDir, "both-local-newer.txt"), Token));
            Assert.Equal("remote new", await File.ReadAllTextAsync(Path.Combine(localDir, "both-remote-newer.txt"), Token));
            Assert.Equal("local newer", client.Find("RemoteRoot/both-local-newer.txt")!.Text);

            var rollback = new SyncRollbackService(client, history, backups);
            var outcome = await rollback.RollbackAsync(result.RunId!, null, Token);

            Assert.Equal(SyncRunStatuses.RolledBack, outcome.Status);
            Assert.Equal(4, outcome.Restored);
            Assert.Equal(0, outcome.Failed);
            Assert.Equal(0, outcome.NotReversible);
            Assert.Null(client.Find("RemoteRoot/local-only.txt"));
            Assert.Contains("id-local-only.txt", client.DeletedIds);
            Assert.Equal("old remote", client.Find("RemoteRoot/both-local-newer.txt")!.Text);
            Assert.Equal(("id-both-local-newer.txt", "v1"), Assert.Single(client.RestoredVersions));
            Assert.False(File.Exists(Path.Combine(localDir, "cloud-only.txt")));
            Assert.Equal("local old", await File.ReadAllTextAsync(Path.Combine(localDir, "both-remote-newer.txt"), Token));
            Assert.Equal(SyncRunStatuses.RolledBack, history.GetRun(result.RunId!)!.Status);
            Assert.All(history.GetOperations(result.RunId!), op => Assert.Equal(SyncRollbackStates.RolledBack, op.RollbackState));

            var second = await rollback.RollbackAsync(result.RunId!, null, Token);
            Assert.Empty(second.Items);
            Assert.Equal(SyncRunStatuses.RolledBack, second.Status);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task UploadOverwrite_WithoutVersionHistory_IsReportedNotReversible()
    {
        var dir = NewTempDirectory();
        try
        {
            var localDir = Path.Combine(dir, "local");
            Directory.CreateDirectory(localDir);
            var history = new SyncHistoryStore(Path.Combine(dir, "state", "sync.db"));
            var backups = new SyncBackupStore(Path.Combine(dir, "state", "backups"));
            var client = new FakeSyncClient();
            var now = DateTime.UtcNow;
            client.AddRemote("RemoteRoot/doc.txt", "old", now.AddMinutes(-10));
            var local = Path.Combine(localDir, "doc.txt");
            await File.WriteAllTextAsync(local, "newer content", Token);
            File.SetLastWriteTimeUtc(local, now);

            var setting = new SyncFolderSetting
            {
                Id = "folder-2",
                LocalPath = localDir,
                RemotePath = "RemoteRoot",
                Direction = "twoWay",
                ConflictPolicy = "newestWins",
                ExcludePatterns = string.Empty
            };
            var service = new FolderSyncService(client, history, backups);
            var result = await service.SyncAsync(setting, null, Token);
            var rollback = new SyncRollbackService(client, history, backups);
            var outcome = await rollback.RollbackAsync(result.RunId!, null, Token);

            Assert.Equal(SyncRunStatuses.PartiallyRolledBack, outcome.Status);
            Assert.Equal(1, outcome.NotReversible);
            Assert.Equal(0, outcome.Restored);
            Assert.Equal("newer content", client.Find("RemoteRoot/doc.txt")!.Text);
            var operation = Assert.Single(history.GetOperations(result.RunId!));
            Assert.Equal(SyncRollbackStates.NotReversible, operation.RollbackState);
            Assert.Contains("版本记录", operation.RollbackMessage);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task ConflictCopy_IsRecordedAndRemovedByRollback()
    {
        var dir = NewTempDirectory();
        try
        {
            var localDir = Path.Combine(dir, "local");
            Directory.CreateDirectory(localDir);
            var history = new SyncHistoryStore(Path.Combine(dir, "state", "sync.db"));
            var backups = new SyncBackupStore(Path.Combine(dir, "state", "backups"));
            var client = new FakeSyncClient();
            var now = DateTime.UtcNow;
            client.AddRemote("RemoteRoot/conflict.txt", "remote-conflict", now);
            var local = Path.Combine(localDir, "conflict.txt");
            await File.WriteAllTextAsync(local, "local longer content", Token);
            File.SetLastWriteTimeUtc(local, now.AddMinutes(-10));

            var setting = new SyncFolderSetting
            {
                Id = "folder-3",
                LocalPath = localDir,
                RemotePath = "RemoteRoot",
                Direction = "twoWay",
                ConflictPolicy = "keepBoth",
                ExcludePatterns = string.Empty
            };
            var service = new FolderSyncService(client, history, backups);
            var result = await service.SyncAsync(setting, null, Token);

            Assert.Equal(1, result.Conflicts);
            Assert.Equal(1, result.Downloaded);
            var conflict = Assert.Single(history.GetOperations(result.RunId!), op => op.Kind == SyncOperationKinds.ConflictCopy);
            Assert.True(File.Exists(conflict.LocalPath));
            Assert.Equal("remote-conflict", await File.ReadAllTextAsync(local, Token));

            var rollback = new SyncRollbackService(client, history, backups);
            var outcome = await rollback.RollbackAsync(result.RunId!, null, Token);

            Assert.Equal(2, outcome.Restored);
            Assert.False(File.Exists(conflict.LocalPath));
            Assert.Equal("local longer content", await File.ReadAllTextAsync(local, Token));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void BackupStore_BacksUpRestoresAndPrunesByCountAndSize()
    {
        var dir = NewTempDirectory();
        try
        {
            var store = new SyncBackupStore(Path.Combine(dir, "backups"));
            var source = Path.Combine(dir, "source.txt");
            File.WriteAllText(source, "original-content");

            var backup1 = store.BackupFile("run1", "sub/a.txt", source);
            var backup2 = store.BackupFile("run2", "a.txt", source);
            store.BackupFile("run3", "a.txt", source);
            Assert.True(store.Exists(backup1));
            Assert.Equal("original-content", File.ReadAllText(Path.Combine(store.RootDirectory, backup2)));

            var target = Path.Combine(dir, "restored", "a.txt");
            store.RestoreFile(backup1, target);
            Assert.Equal("original-content", File.ReadAllText(target));

            Assert.Equal(1, store.Prune(["run3", "run2"], keepRuns: 2, maxTotalBytes: 1024));
            Assert.False(Directory.Exists(Path.Combine(store.RootDirectory, "run1")));
            Assert.True(Directory.Exists(Path.Combine(store.RootDirectory, "run2")));

            Assert.Equal(1, store.Prune(["run3", "run2"], keepRuns: 2, maxTotalBytes: 20));
            Assert.False(Directory.Exists(Path.Combine(store.RootDirectory, "run2")));
            Assert.True(Directory.Exists(Path.Combine(store.RootDirectory, "run3")));
            Assert.Throws<ArgumentException>(() => store.BackupFile("run4", "../escape.txt", source));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void HistoryStore_PrunesOldestRunsPerFolder()
    {
        var dir = NewTempDirectory();
        try
        {
            var store = new SyncHistoryStore(Path.Combine(dir, "sync.db"));
            var start = new DateTimeOffset(2027, 1, 1, 8, 0, 0, TimeSpan.Zero);
            var folderA = new SyncFolderSetting { Id = "A", LocalPath = "a", RemotePath = "A" };
            var folderB = new SyncFolderSetting { Id = "B", LocalPath = "b", RemotePath = "B" };
            var runs = new List<string>();
            for (var index = 0; index < 3; index++)
            {
                var id = store.StartRun(folderA, "twoway", start.AddMinutes(index));
                store.CompleteRun(id, start.AddMinutes(index + 1), SyncRunStatuses.Completed, 1, 0, 0, 0);
                runs.Add(id);
            }

            var other = store.StartRun(folderB, "upload", start.AddMinutes(10));
            store.CompleteRun(other, start.AddMinutes(11), SyncRunStatuses.Completed, 1, 0, 0, 0);

            var pruned = store.PruneRuns(2);
            Assert.Equal([runs[0]], pruned);
            Assert.Equal(2, store.ListRuns("A").Count);
            Assert.Null(store.GetRun(runs[0]));
            Assert.Empty(store.GetOperations(runs[0]));
            Assert.Single(store.ListRuns("B"));
            Assert.Equal(3, store.ListRuns().Count);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Sync_ReportsSyncedAndErrorStatesToOptionalStateSink()
    {
        var dir = NewTempDirectory();
        try
        {
            var localDir = Path.Combine(dir, "local");
            Directory.CreateDirectory(localDir);
            var history = new SyncHistoryStore(Path.Combine(dir, "state", "sync.db"));
            var backups = new SyncBackupStore(Path.Combine(dir, "state", "backups"));
            var sink = new RecordingStateSink();
            var client = new FakeSyncClient();
            var now = DateTime.UtcNow;
            client.AddRemote("RemoteRoot/cloud.txt", "cloud", now);
            var local = Path.Combine(localDir, "local.txt");
            await File.WriteAllTextAsync(local, "local", Token);
            File.SetLastWriteTimeUtc(local, now);

            var setting = new SyncFolderSetting
            {
                Id = "folder-state",
                LocalPath = localDir,
                RemotePath = "RemoteRoot",
                Direction = "twoWay",
                ConflictPolicy = "newestWins",
                ExcludePatterns = string.Empty
            };
            var service = new FolderSyncService(client, history, backups, sink);
            await service.SyncAsync(setting, null, Token);

            Assert.Equal(SyncFileStates.Synced, sink.States[local]);
            Assert.Equal(SyncFileStates.Synced, sink.States[Path.Combine(localDir, "cloud.txt")]);
            Assert.Equal(2, sink.States.Count);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class RecordingStateSink : ISyncStateSink
    {
        public Dictionary<string, string> States { get; } = new(StringComparer.OrdinalIgnoreCase);

        public void Mark(string localPath, string state) => States[localPath] = state;
    }

    private static string NewTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "bod-sync-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class FakeSyncClient : IOneDriveClient
    {
        private readonly List<RemoteFile> _files = [];

        public int BandwidthLimitKBps { get; set; }

        public List<string> DeletedIds { get; } = [];

        public List<(string ItemId, string VersionId)> RestoredVersions { get; } = [];

        public RemoteFile AddRemote(string path, string content, DateTime modifiedUtc, params (string Id, string Content)[] versions)
        {
            var normalized = OneDriveWebPaths.Normalize(path);
            var existing = Find(normalized);
            if (existing is not null)
            {
                _files.Remove(existing);
            }

            var file = new RemoteFile
            {
                Id = "id-" + OneDriveWebPaths.LeafName(normalized),
                Name = OneDriveWebPaths.LeafName(normalized),
                Path = normalized,
                Content = System.Text.Encoding.UTF8.GetBytes(content),
                ModifiedUtc = modifiedUtc
            };
            foreach (var (versionId, versionContent) in versions)
            {
                file.VersionIds.Add(versionId);
                file.VersionContent[versionId] = System.Text.Encoding.UTF8.GetBytes(versionContent);
            }

            _files.Add(file);
            return file;
        }

        public RemoteFile? Find(string path)
        {
            var normalized = OneDriveWebPaths.Normalize(path);
            return _files.FirstOrDefault(file => string.Equals(file.Path, normalized, StringComparison.OrdinalIgnoreCase));
        }

        public Task<IReadOnlyList<DriveItem>> GetChildrenAsync(string folderPath, CancellationToken cancellationToken = default)
        {
            var folder = OneDriveWebPaths.Normalize(folderPath);
            var result = new List<DriveItem>();
            foreach (var file in _files.Where(file => ParentOf(file.Path) == folder))
            {
                result.Add(new DriveItem
                {
                    Id = file.Id,
                    Name = file.Name,
                    Size = file.Content.Length,
                    LastModifiedDateTime = new DateTimeOffset(DateTime.SpecifyKind(file.ModifiedUtc, DateTimeKind.Utc)),
                    File = new DriveItemFile { MimeType = "application/octet-stream" }
                });
            }

            return Task.FromResult<IReadOnlyList<DriveItem>>(result);
        }

        public async Task UploadAsync(
            string localPath,
            string remotePath,
            IProgress<TransferProgress>? progress = null,
            PauseController? pause = null,
            CancellationToken cancellationToken = default)
        {
            var normalized = OneDriveWebPaths.Normalize(remotePath);
            var content = await File.ReadAllBytesAsync(localPath, cancellationToken);
            var existing = Find(normalized);
            if (existing is not null)
            {
                existing.Content = content;
                existing.ModifiedUtc = File.GetLastWriteTimeUtc(localPath);
                progress?.Report(new TransferProgress(content.Length, content.Length, TransferPhase.Completed, null));
                return;
            }

            _files.Add(new RemoteFile
            {
                Id = "id-" + OneDriveWebPaths.LeafName(normalized),
                Name = OneDriveWebPaths.LeafName(normalized),
                Path = normalized,
                Content = content,
                ModifiedUtc = File.GetLastWriteTimeUtc(localPath)
            });
            progress?.Report(new TransferProgress(content.Length, content.Length, TransferPhase.Completed, null));
        }

        public async Task DownloadAsync(
            string itemId,
            string localPath,
            IProgress<TransferProgress>? progress = null,
            PauseController? pause = null,
            CancellationToken cancellationToken = default)
        {
            var file = _files.First(candidate => candidate.Id == itemId);
            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await File.WriteAllBytesAsync(localPath, file.Content, cancellationToken);
            progress?.Report(new TransferProgress(file.Content.Length, file.Content.Length, TransferPhase.Completed, null));
        }

        public Task DeleteAsync(string itemId, CancellationToken cancellationToken = default)
        {
            var file = _files.First(candidate => candidate.Id == itemId);
            _files.Remove(file);
            DeletedIds.Add(itemId);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<FileVersion>> GetVersionsAsync(string itemId, CancellationToken cancellationToken = default)
        {
            var file = _files.First(candidate => candidate.Id == itemId);
            IReadOnlyList<FileVersion> versions = file.VersionIds
                .Select(id => new FileVersion { Id = id, Size = file.VersionContent[id].Length })
                .ToList();
            return Task.FromResult(versions);
        }

        public Task RestoreVersionAsync(string itemId, string versionId, CancellationToken cancellationToken = default)
        {
            var file = _files.First(candidate => candidate.Id == itemId);
            RestoredVersions.Add((itemId, versionId));
            file.Content = file.VersionContent[versionId];
            return Task.CompletedTask;
        }

        public Task<DriveItem> CreateFolderAsync(string parentPath, string name, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DriveItem { Id = "folder-" + name, Name = name, Folder = new DriveItemFolder() });

        private static string ParentOf(string path)
        {
            var index = path.LastIndexOf('/');
            return index < 0 ? string.Empty : path[..index];
        }

        public Task<DriveSummary> GetDriveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<StorageQuota> GetStorageQuotaAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<DriveItem> GetItemAsync(string itemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<DriveItem>> GetRecentAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<DriveItem>> GetSharedWithMeAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<DriveItem>> SearchAsync(string query, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<DriveItem>> GetRecycleBinAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task RestoreFromRecycleBinAsync(string itemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task DeletePermanentlyAsync(string itemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task EmptyRecycleBinAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<DriveItem> RenameAsync(string itemId, string newName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task MoveAsync(string itemId, string targetFolderPath, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task CopyAsync(string itemId, string targetFolderPath, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ShareLink> CreateShareLinkAsync(string itemId, string type, string scope, DateTimeOffset? expiration = null, string? password = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<DrivePermission>> GetPermissionsAsync(string itemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task RemovePermissionAsync(string itemId, string permissionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<byte[]?> GetThumbnailAsync(string itemId, string size = "medium", CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<string?> GetDownloadUrlAsync(string itemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class RemoteFile
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string Path { get; set; } = string.Empty;

        public byte[] Content { get; set; } = [];

        public DateTime ModifiedUtc { get; set; }

        public List<string> VersionIds { get; } = [];

        public Dictionary<string, byte[]> VersionContent { get; } = new(StringComparer.Ordinal);

        public string Text => System.Text.Encoding.UTF8.GetString(Content);
    }
}
