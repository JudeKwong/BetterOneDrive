using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Web;

/// <summary>
/// Scans the drive tree and aggregates file bytes by broad category. This powers the storage
/// details page without relying on an API that returns per-type storage totals.
/// </summary>
public sealed class StorageUsageService
{
    private readonly IOneDriveClient _client;

    public StorageUsageService(IOneDriveClient client)
    {
        _client = client;
    }

    public async Task<StorageScanResult> ScanAsync(
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var totals = new Dictionary<string, (string Label, long Bytes, int Files)>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(string.Empty);
        var scanned = 0;

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var folderPath = pending.Pop();
            if (!visited.Add(folderPath))
            {
                continue;
            }

            IReadOnlyList<DriveItem> children;
            try
            {
                children = await _client.GetChildrenAsync(folderPath, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception) when (folderPath.Length > 0)
            {
                // A concurrently removed or inaccessible folder should not abort the whole scan.
                continue;
            }

            foreach (var item in children)
            {
                if (item.IsFolder)
                {
                    pending.Push(OneDriveWebPaths.Combine(folderPath, item.Name));
                    continue;
                }

                var category = CategoryFor(Path.GetExtension(item.Name));
                var currentBytes = totals.TryGetValue(category.Key, out var value) ? value.Bytes : 0;
                var currentFiles = totals.TryGetValue(category.Key, out value) ? value.Files : 0;
                totals[category.Key] = (category.Label, currentBytes + item.Effective.Size, currentFiles + 1);
                scanned++;
                if (scanned % 100 == 0)
                {
                    progress?.Report(scanned);
                }
            }
        }

        progress?.Report(scanned);
        var categories = totals
            .Select(pair => new StorageTypeUsage(
                pair.Key,
                pair.Value.Label,
                pair.Value.Bytes,
                pair.Value.Files))
            .OrderByDescending(value => value.Bytes)
            .ToList();
        return new StorageScanResult(
            categories.Sum(value => value.Bytes),
            categories.Sum(value => value.FileCount),
            categories);
    }

    private static (string Key, string Label) CategoryFor(string extension)
    {
        extension = extension.ToLowerInvariant();
        return extension switch
        {
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".ico" or ".tif" or ".tiff" or ".avif" or ".heic" or ".heif"
                => ("images", "图片"),
            ".mp4" or ".m4v" or ".mov" or ".mkv" or ".avi" or ".webm" or ".wmv"
                => ("videos", "视频"),
            ".mp3" or ".m4a" or ".aac" or ".wav" or ".flac" or ".ogg" or ".opus" or ".wma"
                => ("audio", "音频"),
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2" or ".xz"
                => ("archives", "压缩包"),
            ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt" or ".md" or ".csv" or ".json" or ".xml" or ".html" or ".css" or ".cs" or ".js" or ".ts" or ".py"
                => ("documents", "文档 / 代码"),
            _ => ("other", "其他")
        };
    }
}