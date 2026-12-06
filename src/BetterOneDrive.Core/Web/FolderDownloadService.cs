using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Web;

/// <summary>
/// Recursively downloads a folder tree while preserving its relative directory structure.
/// Progress is reported as a single aggregate so the UI can show one folder transfer task.
/// </summary>
public sealed class FolderDownloadService
{
    private const int MaxDepth = 100;
    private readonly IOneDriveClient _client;

    public FolderDownloadService(IOneDriveClient client)
    {
        _client = client;
    }

    public async Task<FolderDownloadResult> DownloadAsync(
        string remoteFolderPath,
        string localDestination,
        IProgress<FolderDownloadProgress>? progress = null,
        PauseController? pause = null,
        CancellationToken cancellationToken = default)
    {
        var files = new List<FileEntry>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(localDestination);
        await CollectAsync(
            remoteFolderPath,
            localDestination,
            files,
            visited,
            0,
            cancellationToken).ConfigureAwait(false);

        var totalBytes = files.Sum(file => file.Size);
        var result = new FolderDownloadResult(files.Count, totalBytes);
        progress?.Report(new FolderDownloadProgress(0, files.Count, 0, totalBytes, null));

        var completed = 0;
        long transferred = 0;
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = Path.GetDirectoryName(file.LocalPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var baseline = transferred;
            var fileProgress = new Progress<TransferProgress>(value =>
                progress?.Report(new FolderDownloadProgress(
                    completed,
                    files.Count,
                    baseline + value.Transferred,
                    totalBytes,
                    file.Name)));
            await _client.DownloadAsync(
                file.ItemId,
                file.LocalPath,
                fileProgress,
                pause,
                cancellationToken).ConfigureAwait(false);
            completed++;
            transferred += file.Size;
            progress?.Report(new FolderDownloadProgress(
                completed,
                files.Count,
                transferred,
                totalBytes,
                null));
        }

        return result;
    }

    private async Task CollectAsync(
        string remoteFolderPath,
        string localDirectory,
        List<FileEntry> files,
        HashSet<string> visited,
        int depth,
        CancellationToken cancellationToken)
    {
        if (depth > MaxDepth)
        {
            throw new InvalidOperationException("文件夹层级过深，已停止下载以避免循环。");
        }

        if (!visited.Add(remoteFolderPath))
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(localDirectory);
        var children = await _client.GetChildrenAsync(remoteFolderPath, cancellationToken)
            .ConfigureAwait(false);

        foreach (var item in children)
        {
            var localName = SafeLocalName(item.Name);
            var localPath = Path.Combine(localDirectory, localName);
            if (item.IsFolder)
            {
                await CollectAsync(
                    OneDriveWebPaths.Combine(remoteFolderPath, item.Name),
                    localPath,
                    files,
                    visited,
                    depth + 1,
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                files.Add(new FileEntry(
                    item.Id,
                    item.Name,
                    item.Effective.Size,
                    localPath));
            }
        }
    }

    private static string SafeLocalName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(name
            .Select(character => invalid.Contains(character) ? '_' : character)
            .ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? "item" : sanitized;
    }

    private sealed record FileEntry(
        string ItemId,
        string Name,
        long Size,
        string LocalPath);
}