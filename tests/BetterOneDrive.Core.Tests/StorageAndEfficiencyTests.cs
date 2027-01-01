using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Search;
using BetterOneDrive.Core.Storage;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.Core.Web;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class StorageAndEfficiencyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ScanAndAnalyze_ComputesFoldersCategoriesMonthsLargeAndStaleFiles()
    {
        var now = new DateTimeOffset(2027, 6, 15, 0, 0, 0, TimeSpan.Zero);
        var client = new TreeFakeClient();
        client.AddFile("a.jpg", 100, now.AddDays(-1), "sha-a");
        client.AddFile("b.jpg", 100, now.AddDays(-1), "sha-a");
        client.AddFile("docs/c.pdf", 300, now.AddDays(-3), "sha-c");
        client.AddFile("docs/d.txt", 50, now.AddDays(-5), "sha-d");
        client.AddFile("docs/old/backup.zip", 5000, now.AddDays(-400), "sha-z");
        client.AddFile("docs/old/huge.bin", 90000, now.AddDays(-2), "sha-h");

        var service = new StorageAnalysisService(client);
        var snapshot = await service.ScanAsync(string.Empty, null, Token);

        Assert.Equal(6, snapshot.Files.Count);
        Assert.Equal(2, snapshot.FolderCount);
        Assert.False(snapshot.Truncated);
        var report = StorageAnalysisService.Analyze(snapshot, now);
        Assert.Equal(95550, report.TotalBytes);
        Assert.Equal("docs", report.Folders[0].Path);
        Assert.Equal(95350, report.Folders[0].TotalBytes);
        Assert.Contains(report.Folders, folder => folder.Path == "docs/old" && folder.TotalBytes == 95000);
        var images = Assert.Single(report.Categories, item => item.Category == FileCategory.Image);
        Assert.Equal(200, images.TotalBytes);
        Assert.Equal(2, images.FileCount);
        Assert.Equal(FileCategory.Other, report.Categories[0].Category);
        Assert.Contains(report.Extensions, item => item.Extension == ".jpg" && item.FileCount == 2);
        Assert.Equal(90000, report.LargeFiles[0].Size);
        var stale = Assert.Single(report.StaleFiles);
        Assert.Equal("docs/old/backup.zip", stale.Path);
        Assert.Equal("docs/old", stale.ParentPath);
        Assert.Contains(report.Months, month => month.Month == "2027-06");
        Assert.Equal(6, report.Categories.Sum(item => item.FileCount));
    }

    [Fact]
    public async Task FindDuplicates_UsesSizeAndHashAndFetchesMissingHash()
    {
        var now = DateTimeOffset.UtcNow;
        var client = new TreeFakeClient();
        client.AddFile("one.txt", 10, now, "same-hash");
        client.AddFile("copy/two.txt", 10, now, "same-hash");
        client.AddFile("copy/three.txt", 10, now, null); // hash is only available from GetItemAsync
        client.AddItemHash("copy/three.txt", "same-hash");
        client.AddFile("different.txt", 10, now, "other-hash");
        client.AddFile("unique.bin", 10, now, "unique-hash");
        client.AddFile("single.txt", 99, now, "same-hash");

        var snapshot = await new StorageAnalysisService(client).ScanAsync(string.Empty, null, Token);
        var groups = await new StorageAnalysisService(client).FindDuplicatesAsync(snapshot, null, Token);

        var group = Assert.Single(groups);
        Assert.Equal(10, group.Size);
        Assert.Equal("same-hash", group.Hash);
        Assert.Equal(3, group.Files.Count);
        Assert.Equal(20, group.ReclaimableBytes);
        Assert.Contains(group.Files, file => file.Path == "copy/three.txt");
    }

    [Fact]
    public void SearchFilter_AppliesKindTimeAndSize()
    {
        var now = new DateTimeOffset(2027, 6, 15, 12, 0, 0, TimeSpan.Zero);
        var document = new DriveItem
        {
            Id = "1",
            Name = "report.docx",
            Size = 5000,
            LastModifiedDateTime = now.AddDays(-5),
            File = new DriveItemFile { MimeType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document" }
        };
        var folder = new DriveItem { Id = "2", Name = "docs", Folder = new DriveItemFolder() };

        Assert.True(new SearchFilter().Matches(document, now));
        Assert.True(new SearchFilter { Kind = "document" }.Matches(document, now));
        Assert.False(new SearchFilter { Kind = "image" }.Matches(document, now));
        Assert.True(new SearchFilter { TimeRange = "30d" }.Matches(document, now));
        Assert.False(new SearchFilter { TimeRange = "7d" }.Matches(document, now.AddDays(10)));
        Assert.False(new SearchFilter { MinSizeBytes = 6000 }.Matches(document, now));
        Assert.False(new SearchFilter { MaxSizeBytes = 4999 }.Matches(document, now));
        Assert.True(new SearchFilter { MaxSizeBytes = 5000 }.Matches(document, now));
        Assert.False(new SearchFilter { Kind = "document" }.Matches(folder, now));
        Assert.False(new SearchFilter { TimeRange = "7d" }.Matches(folder, now));
        Assert.True(new SearchFilter().Matches(folder, now));
    }

    [Fact]
    public void BatchRename_AppliesPrefixSuffixNumberingRegexAndPattern()
    {
        var names = new[] { "photo.jpg", "IMG_2024.PNG", "notes.txt" };
        var prefixed = BatchRenamePlanner.Plan(names, new BatchRenameRule { Prefix = "Trip_" });
        Assert.Equal(["Trip_photo.jpg", "Trip_IMG_2024.PNG", "Trip_notes.txt"], prefixed.Items.Select(item => item.NewName));
        Assert.False(prefixed.HasErrors);
        Assert.Equal(3, prefixed.ChangedCount);

        var numbered = BatchRenamePlanner.Plan(names, new BatchRenameRule { Suffix = "_ok", NumberStart = 1 });
        Assert.Equal(["photo_001_ok.jpg", "IMG_2024_002_ok.PNG", "notes_003_ok.txt"], numbered.Items.Select(item => item.NewName));

        var regex = BatchRenamePlanner.Plan(names, new BatchRenameRule { Find = @"^IMG_(\d+)", Replacement = "Photo$1", UseRegex = true, NewExtension = "jpeg" });
        Assert.Equal(["photo.jpeg", "Photo2024.jpeg", "notes.jpeg"], regex.Items.Select(item => item.NewName));

        var pattern = BatchRenamePlanner.Plan(["a.txt", "b.txt"], new BatchRenameRule { Pattern = "{name}-{n}", NumberStart = 7, NumberPadding = 2, NewExtension = "." });
        Assert.Equal(["a-07", "b-08"], pattern.Items.Select(item => item.NewName));

        var literal = BatchRenamePlanner.Plan(["2024-2024.txt"], new BatchRenameRule { Find = "2024", Replacement = "2025" });
        Assert.Equal("2025-2025.txt", literal.Items[0].NewName);
    }

    [Fact]
    public void BatchRename_ReportsErrorsBeforeRenaming()
    {
        var invalidRegex = BatchRenamePlanner.Plan(["a.txt"], new BatchRenameRule { UseRegex = true, Find = "(" });
        Assert.True(invalidRegex.HasErrors);
        Assert.Equal(0, invalidRegex.ChangedCount);

        var duplicate = BatchRenamePlanner.Plan(["a.txt", "b.txt"], new BatchRenameRule { Pattern = "same" });
        Assert.True(duplicate.HasErrors);
        Assert.All(duplicate.Items, item => Assert.Contains("重复", item.Error));

        var invalidChars = BatchRenamePlanner.Plan(["a.txt"], new BatchRenameRule { Prefix = "bad:name" });
        Assert.True(invalidChars.HasErrors);

        var reserved = BatchRenamePlanner.Plan(["a.txt"], new BatchRenameRule { Pattern = "CON" });
        Assert.True(reserved.HasErrors);

        var empty = BatchRenamePlanner.Plan(["a.txt"], new BatchRenameRule { NewExtension = ".", Pattern = "{name}" , Prefix = "" });
        Assert.False(empty.HasErrors);
        Assert.Equal("a", empty.Items[0].NewName);
    }

    private sealed class TreeFakeClient : IOneDriveClient
    {
        private sealed class Node
        {
            public string Id { get; set; } = string.Empty;
            public string Path { get; set; } = string.Empty;
            public string Name { get; set; } = string.Empty;
            public long Size { get; set; }
            public DateTimeOffset Modified { get; set; }
            public string? Hash { get; set; }
            public string? ItemHash { get; set; }
        }

        private readonly List<Node> _files = [];
        private readonly HashSet<string> _folders = new(StringComparer.OrdinalIgnoreCase);

        public void AddFile(string path, long size, DateTimeOffset modified, string? hash)
        {
            var normalized = OneDriveWebPaths.Normalize(path);
            _files.Add(new Node
            {
                Id = "id-" + normalized,
                Path = normalized,
                Name = OneDriveWebPaths.LeafName(normalized),
                Size = size,
                Modified = modified,
                Hash = hash
            });
            var parent = OneDriveWebPaths.Parent(normalized);
            while (!string.IsNullOrEmpty(parent) && _folders.Add(parent))
            {
                parent = OneDriveWebPaths.Parent(parent);
            }
        }

        public void AddItemHash(string path, string hash)
        {
            var normalized = OneDriveWebPaths.Normalize(path);
            _files.First(file => file.Path == normalized).ItemHash = hash;
        }

        public int BandwidthLimitKBps { get; set; }

        public Task<IReadOnlyList<DriveItem>> GetChildrenAsync(string folderPath, CancellationToken cancellationToken = default)
        {
            var folder = OneDriveWebPaths.Normalize(folderPath);
            var result = new List<DriveItem>();
            foreach (var sub in _folders.Where(path => OneDriveWebPaths.Parent(path) == folder).OrderBy(path => path))
            {
                result.Add(new DriveItem
                {
                    Id = "folder-" + sub,
                    Name = OneDriveWebPaths.LeafName(sub),
                    Folder = new DriveItemFolder()
                });
            }

            foreach (var file in _files.Where(file => OneDriveWebPaths.Parent(file.Path) == folder))
            {
                result.Add(ToItem(file, includeHash: true));
            }

            return Task.FromResult<IReadOnlyList<DriveItem>>(result);
        }

        public Task<DriveItem> GetItemAsync(string itemId, CancellationToken cancellationToken = default)
        {
            var file = _files.First(candidate => candidate.Id == itemId);
            return Task.FromResult(ToItem(file, includeHash: false));
        }

        private static DriveItem ToItem(Node file, bool includeHash)
        {
            var hashes = new DriveItemHashes
            {
                Sha1Hash = file.Hash,
                QuickXorHash = null
            };
            if (!includeHash && file.ItemHash is not null)
            {
                hashes.Sha1Hash = file.ItemHash;
            }

            return new DriveItem
            {
                Id = file.Id,
                Name = file.Name,
                Size = file.Size,
                LastModifiedDateTime = file.Modified,
                File = new DriveItemFile { MimeType = "application/octet-stream", Hashes = hashes }
            };
        }

        public Task<DriveSummary> GetDriveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<StorageQuota> GetStorageQuotaAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DriveItem>> GetRecentAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DriveItem>> GetSharedWithMeAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DriveItem>> SearchAsync(string query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DriveItem>> GetRecycleBinAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task RestoreFromRecycleBinAsync(string itemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeletePermanentlyAsync(string itemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task EmptyRecycleBinAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DriveItem> CreateFolderAsync(string parentPath, string name, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DriveItem> RenameAsync(string itemId, string newName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteAsync(string itemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task MoveAsync(string itemId, string targetFolderPath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CopyAsync(string itemId, string targetFolderPath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ShareLink> CreateShareLinkAsync(string itemId, string type, string scope, DateTimeOffset? expiration = null, string? password = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DrivePermission>> GetPermissionsAsync(string itemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task RemovePermissionAsync(string itemId, string permissionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<FileVersion>> GetVersionsAsync(string itemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task RestoreVersionAsync(string itemId, string versionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<byte[]?> GetThumbnailAsync(string itemId, string size = "medium", CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UploadAsync(string localPath, string remotePath, IProgress<TransferProgress>? progress = null, PauseController? pause = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DownloadAsync(string itemId, string localPath, IProgress<TransferProgress>? progress = null, PauseController? pause = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> GetDownloadUrlAsync(string itemId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
