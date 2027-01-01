using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Web;

namespace BetterOneDrive.Core.Storage;

/// <summary>
/// Recursively scans the signed-in user's own drive tree and derives storage reports and
/// duplicate candidates. Everything is read-only; deletions are issued by the caller only
/// after explicit confirmation.
/// </summary>
public sealed class StorageAnalysisService
{
    private const int MaxFolders = 20000;
    private const int MaxFiles = 200000;
    private readonly IOneDriveClient _client;

    public StorageAnalysisService(IOneDriveClient client)
    {
        _client = client;
    }

    public async Task<RemoteTreeSnapshot> ScanAsync(
        string rootPath = "",
        IProgress<StorageScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var root = OneDriveWebPaths.Normalize(rootPath);
        var snapshot = new RemoteTreeSnapshot { RootPath = root, ScannedAt = DateTimeOffset.Now };
        var queue = new Queue<(string Path, string Relative, int Depth)>();
        queue.Enqueue((root, string.Empty, 0));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root };
        var foldersScanned = 0;

        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (folderPath, relativeFolder, depth) = queue.Dequeue();
            if (depth > 64)
            {
                snapshot.Truncated = true;
                continue;
            }

            progress?.Report(new StorageScanProgress(foldersScanned, snapshot.Files.Count, folderPath));
            IReadOnlyList<DriveItem> children;
            try
            {
                children = await _client.GetChildrenAsync(folderPath, cancellationToken).ConfigureAwait(false);
            }
            catch (GraphException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound && depth > 0)
            {
                continue;
            }

            foldersScanned++;
            foreach (var child in children)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (child.RemoteItem is not null)
                {
                    // Shared shortcuts are outside the owner's tree and are skipped.
                    continue;
                }

                var relative = string.IsNullOrEmpty(relativeFolder) ? child.Name : relativeFolder + "/" + child.Name;
                if (child.IsFolder)
                {
                    if (snapshot.FolderCount >= MaxFolders)
                    {
                        snapshot.Truncated = true;
                        continue;
                    }

                    snapshot.FolderCount++;
                    if (seen.Add(relative))
                    {
                        queue.Enqueue((OneDriveWebPaths.Combine(folderPath, child.Name), relative, depth + 1));
                    }
                }
                else
                {
                    if (snapshot.Files.Count >= MaxFiles)
                    {
                        snapshot.Truncated = true;
                        continue;
                    }

                    var parentRelative = relativeFolder;
                    var effective = child.Effective;
                    snapshot.Files.Add(new RemoteFileEntry
                    {
                        Id = effective.Id,
                        Path = relative,
                        ParentPath = parentRelative,
                        Name = effective.Name,
                        Size = effective.Size,
                        Modified = effective.LastModifiedDateTime,
                        MimeType = effective.File?.MimeType,
                        Sha1Hash = effective.File?.Hashes?.Sha1Hash,
                        QuickXorHash = effective.File?.Hashes?.QuickXorHash,
                        WebUrl = effective.WebUrl
                    });
                }
            }
        }

        snapshot.ScannedAt = DateTimeOffset.Now;
        progress?.Report(new StorageScanProgress(foldersScanned, snapshot.Files.Count, root));
        return snapshot;
    }

    /// <summary>
    /// Groups equal files. Only files that carry the same size and the same non-empty hash are
    /// grouped, so a duplicate is never inferred from the name or size alone. Items without a
    /// hash in the listing are re-read individually once.
    /// </summary>
    public async Task<IReadOnlyList<DuplicateGroup>> FindDuplicatesAsync(
        RemoteTreeSnapshot snapshot,
        IProgress<StorageScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var groups = new List<DuplicateGroup>();
        var candidates = snapshot.Files.Where(file => file.Size > 0).GroupBy(file => file.Size).Where(group => group.Count() > 1).ToList();
        var checkedFiles = 0;
        foreach (var sizeGroup in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var file in sizeGroup.Where(file => string.IsNullOrWhiteSpace(file.Sha1Hash) && string.IsNullOrWhiteSpace(file.QuickXorHash)))
            {
                checkedFiles++;
                progress?.Report(new StorageScanProgress(checkedFiles, snapshot.Files.Count, file.Path));
                try
                {
                    var item = await _client.GetItemAsync(file.Id, cancellationToken).ConfigureAwait(false);
                    var effective = item.Effective;
                    file.Sha1Hash ??= effective.File?.Hashes?.Sha1Hash;
                    file.QuickXorHash ??= effective.File?.Hashes?.QuickXorHash;
                }
                catch (Exception ex) when (ex is GraphException or HttpRequestException or TaskCanceledException)
                {
                    // Leave the file unhashed: it is simply excluded from duplicate groups.
                }
            }

            foreach (var hashGroup in sizeGroup
                         .Where(file => !string.IsNullOrWhiteSpace(file.Sha1Hash) || !string.IsNullOrWhiteSpace(file.QuickXorHash))
                         .GroupBy(file => string.IsNullOrWhiteSpace(file.Sha1Hash) ? "qx:" + file.QuickXorHash : "sha1:" + file.Sha1Hash, StringComparer.OrdinalIgnoreCase)
                         .Where(group => group.Count() > 1))
            {
                var files = hashGroup.OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase).ToList();
                var algorithm = hashGroup.Key.StartsWith("qx:", StringComparison.Ordinal) ? "quickXor" : "sha1";
                groups.Add(new DuplicateGroup(hashGroup.Key[(hashGroup.Key.IndexOf(':') + 1)..], sizeGroup.Key, files) { Algorithm = algorithm });
            }
        }

        return groups.OrderByDescending(group => group.ReclaimableBytes).ToList();
    }

    /// <summary>Builds folder/type/time statistics from a snapshot.</summary>
    public static StorageReport Analyze(
        RemoteTreeSnapshot snapshot,
        DateTimeOffset now,
        TimeSpan? staleAfter = null,
        int largeFileCount = 50,
        int staleFileCount = 50)
    {
        var files = snapshot.Files;
        var folders = new Dictionary<string, (long Bytes, int Count)>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            var segments = file.ParentPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var prefix = string.Empty;
            // Count the file against every ancestor folder so the list can show subtree totals.
            for (var index = 0; index < segments.Length; index++)
            {
                prefix = index == 0 ? segments[0] : prefix + "/" + segments[index];
                var current = folders.TryGetValue(prefix, out var value) ? value : (0L, 0);
                folders[prefix] = (current.Item1 + file.Size, current.Item2 + 1);
            }
        }

        var folderUsage = folders
            .Select(pair => new FolderUsage(pair.Key, pair.Value.Item1, pair.Value.Item2))
            .OrderByDescending(item => item.TotalBytes)
            .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var categories = files
            .GroupBy(file => file.Category)
            .Select(group => new CategoryUsage(group.Key, group.Sum(file => file.Size), group.Count()))
            .OrderByDescending(item => item.TotalBytes)
            .ToList();

        var extensions = files
            .GroupBy(file => string.IsNullOrWhiteSpace(file.Extension) ? "(无扩展名)" : file.Extension.ToLowerInvariant(), StringComparer.OrdinalIgnoreCase)
            .Select(group => new ExtensionUsage(group.Key, group.Sum(file => file.Size), group.Count()))
            .OrderByDescending(item => item.TotalBytes)
            .Take(20)
            .ToList();

        var months = files
            .Where(file => file.Modified is not null)
            .GroupBy(file => file.Modified!.Value.ToLocalTime().ToString("yyyy-MM"))
            .Select(group => new MonthlyUsage(group.Key, group.Sum(file => file.Size), group.Count()))
            .OrderByDescending(item => item.Month, StringComparer.Ordinal)
            .Take(24)
            .ToList();

        var threshold = now - (staleAfter ?? TimeSpan.FromDays(180));
        var stale = files
            .Where(file => file.Modified is not null && file.Modified.Value < threshold)
            .OrderBy(file => file.Modified)
            .Take(staleFileCount)
            .ToList();

        return new StorageReport
        {
            Snapshot = snapshot,
            TotalBytes = files.Sum(file => file.Size),
            FileCount = files.Count,
            FolderCount = snapshot.FolderCount,
            Folders = folderUsage,
            Categories = categories,
            Extensions = extensions,
            Months = months,
            LargeFiles = files.OrderByDescending(file => file.Size).Take(largeFileCount).ToList(),
            StaleFiles = stale
        };
    }
}
