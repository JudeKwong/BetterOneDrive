using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Photos;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Fetches one original only when the viewer asks for it. The download lives in a private
/// session directory under photos/viewer-tmp and is deleted as soon as the bitmap is decoded.
/// HEIC/TIFF files that the local decoder cannot open fall back to the server's largest
/// thumbnail with an explicit notice that it is not the original.
/// </summary>
internal sealed class PhotoViewerService : IPhotoViewerService
{
    private readonly IOneDriveClient _client;
    private readonly IPhotoThumbnailService _thumbnails;
    private readonly IFilePreviewService _previews;
    private readonly string _tempRoot;
    private readonly string _sessionDirectory;
    private ImageViewerWindow? _window;
    private bool _disposed;

    public PhotoViewerService(
        IOneDriveClient client,
        IPhotoThumbnailService thumbnails,
        string tempRoot,
        IFilePreviewService previews)
    {
        _client = client;
        _thumbnails = thumbnails;
        _previews = previews;
        _tempRoot = Path.GetFullPath(tempRoot);
        _sessionDirectory = Path.Combine(
            _tempRoot,
            "session-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N"));
        CleanupStaleSessions();
    }

    public bool IsAvailable => OperatingSystem.IsWindows();

    public async Task ShowAsync(
        PhotoItem photo,
        IReadOnlyList<PhotoItem> sequence,
        int index,
        IPhotoViewerHost host,
        CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(PhotoViewerService));
        }

        var items = sequence.Count > 0 ? sequence : [photo];
        index = Math.Clamp(index < 0 ? 0 : index, 0, items.Count - 1);
        if (items.Count == 0)
        {
            items = [photo];
            index = 0;
        }

        var viewerItems = new List<ImageViewerItem>(items.Count);
        foreach (var item in items)
        {
            var captured = item;
            viewerItems.Add(new ImageViewerItem(captured)
            {
                LoadAsync = (progress, token) => LoadOriginalAsync(captured, progress, token),
                LoadPlaceholderAsync = token => _thumbnails.LoadThumbnailAsync(captured, token),
                OpenInOneDrive = () => host.OpenInWeb(captured),
                CopyPath = () => host.CopyTextAsync(captured.FullPathDisplay),
                CopyLink = string.IsNullOrWhiteSpace(captured.WebUrl)
                    ? null
                    : () => host.CopyTextAsync(captured.WebUrl!)
            });
        }

        var window = new ImageViewerWindow(
            viewerItems,
            index,
            host,
            "BetterOneDrive — 照片");
        _window = window;
        using var registration = cancellationToken.Register(
            () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (window.IsVisible)
                {
                    window.Close();
                }
            }));
        try
        {
            var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)
                ?.MainWindow;
            if (owner is not null)
            {
                await window.ShowDialog(owner).ConfigureAwait(true);
            }
            else
            {
                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                window.Closed += (_, _) => closed.TrySetResult();
                window.Show();
                await closed.Task.ConfigureAwait(true);
            }
        }
        finally
        {
            _window = null;
            TryDeleteDirectory(_sessionDirectory);
        }
    }

    /// <summary>
    /// Videos reuse the existing streaming media window (loopback Range server + WebView2
    /// player) instead of downloading the whole file first. Only videos of the same drive
    /// stay in the playlist; images remain in the native lightbox.
    /// </summary>
    public async Task ShowVideoAsync(
        PhotoItem video,
        IReadOnlyList<PhotoItem> sequence,
        int index,
        IPhotoViewerHost host,
        CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(PhotoViewerService));
        }

        if (!_previews.IsAvailable)
        {
            throw new InvalidOperationException("当前平台尚未实现视频播放，请在 OneDrive 网页中打开。");
        }

        var videos = new List<PhotoItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in sequence ?? [])
        {
            if (candidate is null
                || !candidate.IsVideo
                || !string.Equals(candidate.DriveId, video.DriveId, StringComparison.Ordinal)
                || !seen.Add(candidate.Key))
            {
                continue;
            }

            videos.Add(candidate);
        }

        var requestedIndex = videos.FindIndex(candidate => string.Equals(candidate.Key, video.Key, StringComparison.Ordinal));
        if (requestedIndex < 0)
        {
            requestedIndex = Math.Clamp(index < 0 ? 0 : index, 0, videos.Count);
            videos.Insert(requestedIndex, video);
        }

        var requests = videos
            .Select(candidate => new FilePreviewRequest(
                candidate.ItemId,
                candidate.Name,
                candidate.Size,
                candidate.MimeType,
                candidate.WebUrl))
            .ToList();
        await _previews.ShowAsync(requests[requestedIndex], requests, requestedIndex, cancellationToken)
            .ConfigureAwait(true);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _window?.Close();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Info("Photo viewer window close failed: " + ex.GetType().Name);
        }

        _window = null;
        TryDeleteDirectory(_sessionDirectory);
    }

    private async Task<ImageViewerLoadResult> LoadOriginalAsync(
        PhotoItem photo,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_sessionDirectory);
        var tempPath = Path.Combine(_sessionDirectory, "original-" + Guid.NewGuid().ToString("N") + ".img");
        try
        {
            var transferProgress = new Progress<TransferProgress>(
                value => progress?.Report(value.Transferred));
            await _client.DownloadAsync(
                photo.ItemId,
                tempPath,
                transferProgress,
                pause: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var bitmap = new Bitmap(tempPath);
                return new ImageViewerLoadResult(bitmap, IsOriginal: true, Notice: null, Error: null);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                AppLog.Info("Photo original decode failed; using server thumbnail: " + ex.GetType().Name);
                var fallback = await _thumbnails.LoadThumbnailAsync(photo, cancellationToken).ConfigureAwait(false);
                return fallback is null
                    ? new ImageViewerLoadResult(
                        null,
                        IsOriginal: false,
                        Notice: null,
                        Error: "无法在本机解码这张图片（例如 HEIC / TIFF），OneDrive 的最大缩略图也不可用。")
                    : new ImageViewerLoadResult(
                        fallback,
                        IsOriginal: false,
                        Notice: "本机无法解码此格式（例如 HEIC / TIFF）；当前显示 OneDrive 的最大缩略图，不是原图。",
                        Error: null);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Info("Photo original load failed: " + ex.GetType().Name);
            return new ImageViewerLoadResult(
                null,
                IsOriginal: false,
                Notice: null,
                Error: UserFacingError.From(ex));
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    private void CleanupStaleSessions()
    {
        try
        {
            if (!Directory.Exists(_tempRoot))
            {
                return;
            }

            var cutoff = DateTime.UtcNow.AddDays(-1);
            foreach (var directory in Directory.EnumerateDirectories(_tempRoot, "session-*"))
            {
                try
                {
                    var info = new DirectoryInfo(directory);
                    if (info.LastWriteTimeUtc < cutoff)
                    {
                        info.Delete(recursive: true);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Another BetterOneDrive instance may still be using its session directory.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Info("Photo viewer temp cleanup skipped: " + ex.GetType().Name);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Info("Photo viewer temp file cleanup skipped: " + ex.GetType().Name);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Info("Photo viewer session cleanup skipped: " + ex.GetType().Name);
        }
    }
}
