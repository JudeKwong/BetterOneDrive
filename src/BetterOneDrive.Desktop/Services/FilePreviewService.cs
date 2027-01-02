using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using System.Runtime.Versioning;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

internal interface INavigationPreviewWindow
{
    PreviewNavigationDirection? NavigationResult { get; }
}

[SupportedOSPlatform("windows")]
internal sealed class FilePreviewService : IFilePreviewService, IDisposable
{
    private const int MaxTextCharacters = 2 * 1024 * 1024;
    private const long MaxTextBytes = 2L * 1024 * 1024;

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".json", ".xml", ".csv", ".tsv", ".log", ".ini", ".cfg", ".conf",
        ".yaml", ".yml", ".toml", ".cs", ".csx", ".js", ".mjs", ".cjs", ".ts", ".tsx", ".jsx",
        ".py", ".rb", ".php", ".java", ".kt", ".kts", ".go", ".rs", ".c", ".h", ".cpp", ".hpp",
        ".cc", ".cxx", ".m", ".mm", ".swift", ".sh", ".bash", ".zsh", ".ps1", ".psm1", ".bat",
        ".cmd", ".sql", ".html", ".htm", ".css", ".scss", ".less", ".svg", ".vue", ".svelte",
        ".dart", ".lua", ".r", ".pl", ".ex", ".exs", ".gradle", ".properties", ".gitignore",
        ".dockerfile", ".env", ".tex"
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Keep in sync with PhotoImageRules.VideoExtensions so every indexed video can reach
        // the streaming player. Formats Edge cannot decode show the player's error and can
        // still be opened in OneDrive from the window menu.
        ".mp4", ".m4v", ".mov", ".webm", ".mkv", ".avi", ".wmv", ".3gp", ".mpg", ".mpeg", ".flv"
    };

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".m4a", ".aac", ".wav", ".flac", ".ogg", ".opus", ".wma"
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".ico", ".tif", ".tiff", ".avif", ".heic", ".heif"
    };

    private static readonly HashSet<string> OfficeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".doc", ".docx", ".docm", ".dot", ".dotx", ".xls", ".xlsx", ".xlsm", ".xlsb", ".ppt", ".pptx",
        ".pptm", ".odt", ".ods", ".odp", ".rtf"
    };

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2"
    };

    private readonly IOneDrivePreviewSource _source;
    private readonly OneDrivePreviewServer _server;
    /// <summary>视频/PDF/音频预览用的 WebView2 profile：每次运行独立，避免其他实例或旧进程占用。</summary>
    private readonly string _previewProfileDirectory;
    private readonly string _sessionDirectory;
    private readonly string _documentWebViewDataFolder;
    private readonly IBrowserLauncher _browser = new SystemBrowserLauncher();
    private Window? _currentWindow;
    private NativeMediaPreviewWindow? _currentMediaWindow;
    private bool _disposed;

    /// <summary>超过这个大小的图片不做完整预取，避免单张图片占满后台带宽和磁盘。</summary>
    private const long MaxPrefetchBytes = 64L * 1024 * 1024;

    public FilePreviewService(
        IOneDrivePreviewSource source,
        IPreviewCacheService cache,
        string? authenticatedProfileDirectory = null)
    {
        _source = source;
        _sessionDirectory = cache.SessionDirectory;
        _previewProfileDirectory = EnsurePreviewProfile(cache);
        _documentWebViewDataFolder = string.IsNullOrWhiteSpace(authenticatedProfileDirectory)
            ? _previewProfileDirectory
            : authenticatedProfileDirectory;
        Directory.CreateDirectory(_documentWebViewDataFolder);
        _server = new OneDrivePreviewServer(source, cache.SessionDirectory);
    }

    /// <summary>
    /// 预览 profile 放在本次会话的预览缓存目录下，和其他进程隔离。
    /// 图片预览已改走原生 Avalonia 查看器，不依赖 WebView2；这里只服务 PDF、音频和视频。
    /// </summary>
    private static string EnsurePreviewProfile(IPreviewCacheService cache)
    {
        var preferred = Path.Combine(cache.SessionDirectory, "WebView2");
        try
        {
            Directory.CreateDirectory(preferred);
            return preferred;
        }
        catch (Exception ex)
        {
            AppLog.Info($"Preview WebView2 folder unavailable '{preferred}': {ex.GetType().Name}");
        }

        var fallback = Path.Combine(
            Path.GetTempPath(),
            "BetterOneDrive",
            "PreviewWebView2-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(fallback);
        }
        catch (Exception ex)
        {
            AppLog.Info("Preview WebView2 fallback folder could not be created: " + ex.GetType().Name);
        }

        return fallback;
    }
    public bool IsAvailable => OperatingSystem.IsWindows();

    public async Task ShowAsync(
        FilePreviewRequest request,
        IReadOnlyList<FilePreviewRequest>? sequence = null,
        int index = 0,
        CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(FilePreviewService));
        }

        var items = sequence is { Count: > 0 } ? sequence : new[] { request };
        if (IsImageFile(request))
        {
            var requestedId = request.ItemId;
            var imageItems = items.Where(IsImageFile).ToList();
            index = imageItems.FindIndex(item => item.ItemId == requestedId);
            if (index < 0)
            {
                imageItems.Insert(0, request);
                index = 0;
            }

            items = imageItems;
        }
        else if (IsMediaFile(request)
                 && items.Any(item => !IsMediaFile(item) || IsImageFile(item)))
        {
            var requestedId = request.ItemId;
            var mediaItems = items.Where(item => IsMediaFile(item) && !IsImageFile(item)).ToList();
            index = mediaItems.FindIndex(item => item.ItemId == requestedId);
            if (index < 0)
            {
                mediaItems.Insert(0, request);
                index = 0;
            }

            items = mediaItems;
        }

        index = Math.Clamp(index < 0 ? 0 : index, 0, items.Count - 1);

        // Images use the unified native lightbox. Text, Office, archives and media keep
        // their existing preview paths below.
        if (IsImageFile(request))
        {
            await ShowImagesAsync(items, index, cancellationToken).ConfigureAwait(true);
            return;
        }

        // 图片走统一原生查看器；其余媒体才进 WebView2。
        if (items.Count > 0 && items.All(IsMediaFile) && !IsImageFile(request))
        {
            NativeMediaPreviewWindow? mediaWindow = null;
            void NavigateTo(int target)
            {
                target = Math.Clamp(target, 0, items.Count - 1);
                var item = items[target];
                var kind = MediaKindFor(item.FileName);
                var key = _server.Register(item, kind);
                var mediaUrl = _server.MediaUrl(key);
                var url = kind == PreviewMediaKind.Pdf
                    ? mediaUrl
                    : _server.ViewerUrl(key, target > 0, target < items.Count - 1);
                mediaWindow?.NavigateTo(
                    kind,
                    item,
                    url,
                    mediaUrl,
                    NeighbourMediaUrls(items, target),
                    target > 0,
                    target < items.Count - 1);
                index = target;
                PrefetchNeighbours(items, target);
            }

            var first = items[index];
            var firstKind = MediaKindFor(first.FileName);
            var firstKey = _server.Register(first, firstKind);
            var firstUrl = firstKind == PreviewMediaKind.Pdf
                ? _server.MediaUrl(firstKey)
                : _server.ViewerUrl(firstKey, index > 0, index < items.Count - 1);
            var ownerWindow = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)
                ?.MainWindow;
            mediaWindow = new NativeMediaPreviewWindow(
                firstKind, first, firstUrl, _previewProfileDirectory,
                url => OpenWeb(url),
                index > 0, index < items.Count - 1,
                direction => NavigateTo(direction == PreviewNavigationDirection.Next ? index + 1 : index - 1),
                ownerWindow?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);

            // 打开当前这张之前/之后的两张，翻页时就不用等下载。
            PrefetchNeighbours(items, index);
            _currentMediaWindow = mediaWindow;
            try
            {
                await mediaWindow.ShowAsync(cancellationToken).ConfigureAwait(true);
            }
            finally
            {
                _currentMediaWindow = null;
            }

            return;
        }
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = items[index];
            if (IsImageFile(current))
            {
                // 翻到下一张后继续预热它前后的图片，连续浏览时后续图片也能从本地打开。
                PrefetchNeighbours(items, index);
            }

            Action? openWeb = string.IsNullOrWhiteSpace(current.WebUrl)
                ? null
                : () => OpenWeb(current.WebUrl!);
            var window = await CreatePreviewWindowAsync(current, index > 0, index < items.Count - 1, openWeb).ConfigureAwait(true);
            _currentWindow = window;
            try
            {
                await ShowWindowAsync(window, cancellationToken).ConfigureAwait(true);
            }
            finally
            {
                _currentWindow = null;
            }

            var navigation = (window as INavigationPreviewWindow)?.NavigationResult;
            if (navigation == PreviewNavigationDirection.Previous && index > 0)
            {
                index--;
                continue;
            }

            if (navigation == PreviewNavigationDirection.Next && index < items.Count - 1)
            {
                index++;
                continue;
            }

            break;
        }
    }

    private async Task ShowImagesAsync(
        IReadOnlyList<FilePreviewRequest> items,
        int index,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var viewerItems = new List<ImageViewerItem>(items.Count);
        foreach (var request in items)
        {
            var captured = request;
            viewerItems.Add(new ImageViewerItem(captured)
            {
                LoadAsync = (progress, token) => LoadImagePreviewAsync(captured, progress, token),
                OpenInOneDrive = string.IsNullOrWhiteSpace(captured.WebUrl)
                    ? null
                    : () => OpenWeb(captured.WebUrl!)
            });
        }

        PrefetchNeighbours(items, index);
        var window = new ImageViewerWindow(
            viewerItems,
            index,
            photoHost: null,
            title: "BetterOneDrive — 图片预览",
            onIndexChanged: newIndex => PrefetchNeighbours(items, newIndex));
        _currentWindow = window;
        try
        {
            await ShowWindowAsync(window, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            _currentWindow = null;
        }
    }

    private async Task<ImageViewerLoadResult> LoadImagePreviewAsync(
        FilePreviewRequest request,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        try
        {
            var imagePath = await _server
                .GetCompleteImageFileAsync(request, cancellationToken)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (request.Size > 0)
            {
                progress?.Report(request.Size);
            }

            try
            {
                var bitmap = new Bitmap(imagePath);
                return new ImageViewerLoadResult(bitmap, IsOriginal: true, Notice: null, Error: null);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                AppLog.Info("Image preview decode failed: " + ex.GetType().Name);
                return new ImageViewerLoadResult(
                    null,
                    IsOriginal: false,
                    Notice: null,
                    Error: "无法解码或读取这张图片。可以在 OneDrive 中打开，或下载后使用本地图片查看器查看。");
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Info("Image preview load failed: " + ex.GetType().Name);
            return new ImageViewerLoadResult(
                null,
                IsOriginal: false,
                Notice: null,
                Error: UserFacingError.From(ex));
        }
    }

    private static bool IsMediaFile(FilePreviewRequest request)
    {
        var ext = Path.GetExtension(request.FileName);
        return ImageExtensions.Contains(ext) || VideoExtensions.Contains(ext) || AudioExtensions.Contains(ext)
               || ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsImageFile(FilePreviewRequest request)
        => ImageExtensions.Contains(Path.GetExtension(request.FileName));

    /// <summary>
    /// 把相邻两张媒体注册进预览服务器并返回它们的直链：查看器页面拿这个列表去做
    /// <c>new Image()</c> 预热，翻页时浏览器缓存里已经有图。
    /// </summary>
    private List<string> NeighbourMediaUrls(IReadOnlyList<FilePreviewRequest> items, int index)
    {
        var urls = new List<string>(2);
        foreach (var neighbour in new[] { index - 1, index + 1 })
        {
            if (neighbour < 0 || neighbour >= items.Count) continue;
            var kind = MediaKindFor(items[neighbour].FileName);
            if (kind is PreviewMediaKind.Audio or PreviewMediaKind.Pdf) continue;
            urls.Add(_server.MediaUrl(_server.Register(items[neighbour], kind)));
        }

        return urls;
    }

    /// <summary>后台把相邻图片的完整数据分块抓到本地，翻页时原生查看器直接读磁盘。</summary>
    private void PrefetchNeighbours(IReadOnlyList<FilePreviewRequest> items, int index)
    {
        var requests = new List<FilePreviewRequest>(2);
        foreach (var neighbour in new[] { index - 1, index + 1 })
        {
            if (neighbour < 0 || neighbour >= items.Count) continue;
            var candidate = items[neighbour];
            if (!ImageExtensions.Contains(Path.GetExtension(candidate.FileName))) continue;
            if (candidate.Size <= 0 || candidate.Size > MaxPrefetchBytes) continue;
            requests.Add(candidate);
        }

        if (requests.Count > 0)
        {
            _ = PrefetchAsync(requests, CancellationToken.None);
        }
    }

    public async Task PrefetchAsync(IReadOnlyList<FilePreviewRequest> requests, CancellationToken cancellationToken = default)
    {
        if (_disposed || !IsAvailable)
        {
            return;
        }

        foreach (var request in requests)
        {
            if (cancellationToken.IsCancellationRequested) return;
            if (!ImageExtensions.Contains(Path.GetExtension(request.FileName))) continue;
            if (request.Size <= 0 || request.Size > MaxPrefetchBytes) continue;

            try
            {
                await _server.PrefetchAsync(request, PreviewMediaKind.Image, cancellationToken).ConfigureAwait(false);
                AppLog.Info($"Preview image preloaded ({request.Size} bytes).");
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                // 预取失败不影响正常预览，真的打开时会重新按需下载。
                AppLog.Info($"Preview prefetch failed for '{request.FileName}': {ex.GetType().Name}");
            }
        }
    }

    private static PreviewMediaKind MediaKindFor(string fileName)
    {
        var ext = Path.GetExtension(fileName);
        if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) return PreviewMediaKind.Pdf;
        if (VideoExtensions.Contains(ext)) return PreviewMediaKind.Video;
        if (AudioExtensions.Contains(ext)) return PreviewMediaKind.Audio;
        return PreviewMediaKind.Image;
    }
    private async Task<Window> CreatePreviewWindowAsync(
        FilePreviewRequest request,
        bool hasPrevious,
        bool hasNext,
        Action? openWeb)
    {
        var extension = Path.GetExtension(request.FileName);
        if (TextExtensions.Contains(extension))
        {
            var text = await ReadTextPreviewAsync(request, CancellationToken.None).ConfigureAwait(true);
            var truncated = request.Size > MaxTextBytes || text.Contains("仅显示前 2 MiB 文本", StringComparison.Ordinal);
            Func<string, Task>? save = null;
            if (!truncated && _source is BetterOneDrive.Core.Web.IOneDriveTextWriter writer)
            {
                save = value => writer.UpdateTextItemAsync(request.ItemId, value);
            }

            if (extension.Equals(".md", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".markdown", StringComparison.OrdinalIgnoreCase))
            {
                return new TextDocumentWindow(
                    request,
                    text,
                    "markdown",
                    "markdown",
                    save is not null,
                    save,
                    openWeb,
                    hasPrevious,
                    hasNext);
            }

            var language = BetterOneDrive.Core.Documents.CodeHighlighter.LanguageFor(request.FileName);
            return new TextDocumentWindow(
                request,
                text,
                language == "plain" ? "plain" : "code",
                language,
                save is not null,
                save,
                openWeb,
                hasPrevious,
                hasNext);
        }

        // OOXML documents are parsed offline first; the official OneDrive viewer remains the fallback.
        if (extension is ".docx" or ".xlsx" or ".pptx"
            && (request.Size <= 0 || request.Size <= 64L * 1024 * 1024))
        {
            string? downloaded = null;
            try
            {
                downloaded = await DownloadPreviewFileAsync(request, extension).ConfigureAwait(true);
                var extracted = BetterOneDrive.Core.Documents.OfficeTextExtractor.Extract(downloaded, request.FileName);
                if (!string.IsNullOrWhiteSpace(extracted.Text))
                {
                    return new TextDocumentWindow(
                        request,
                        extracted.Text,
                        "office",
                        "plain",
                        editable: false,
                        save: null,
                        openWeb,
                        hasPrevious,
                        hasNext);
                }
            }
            catch (Exception ex)
            {
                AppLog.Info("Local Office text extraction failed; falling back to the OneDrive viewer: " + ex.GetType().Name);
            }
            finally
            {
                try
                {
                    if (downloaded is not null && File.Exists(downloaded))
                    {
                        File.Delete(downloaded);
                    }
                }
                catch (IOException)
                {
                    // Session cache cleanup removes the temporary file later.
                }
            }
        }

        if (OfficeExtensions.Contains(extension) && !string.IsNullOrWhiteSpace(request.WebUrl))
        {
            return new WebDocumentPreviewWindow(
                request,
                request.WebUrl!,
                _documentWebViewDataFolder,
                openWeb,
                hasPrevious,
                hasNext);
        }

        if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)
            || BetterOneDrive.Core.Archives.ArchiveService.IsSupported(request.FileName)
            || ArchiveExtensions.Contains(extension))
        {
            try
            {
                var archivePath = await DownloadPreviewFileAsync(request, extension).ConfigureAwait(true);
                return new ArchivePreviewWindow(request, archivePath, openWeb, hasPrevious, hasNext);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new NativeFilePreviewWindow(
                    request,
                    null,
                    null,
                    "无法在线预览该压缩包：" + UserFacingError.From(ex),
                    openWeb,
                    hasPrevious,
                    hasNext);
            }
        }

        return new NativeFilePreviewWindow(
            request, null, null, "此格式暂不支持内嵌预览。", openWeb, hasPrevious, hasNext);
    }

    private async Task ShowWindowAsync(Window window, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)
            ?.MainWindow;
        if (owner is not null)
        {
            await window.ShowDialog(owner).ConfigureAwait(true);
            return;
        }

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Show();
        await closed.Task.ConfigureAwait(true);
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
            _currentMediaWindow?.Close();
        }
        catch (Exception ex)
        {
            AppLog.Info("Preview media window close failed: " + ex.GetType().Name);
        }

        try
        {
            _currentWindow?.Close();
        }
        catch (Exception ex)
        {
            AppLog.Info("Preview window close failed: " + ex.GetType().Name);
        }

        try
        {
            _server.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            AppLog.Info("Preview server shutdown failed: " + ex.GetType().Name);
        }
    }

    private async Task<string> DownloadPreviewFileAsync(FilePreviewRequest request, string extension)
    {
        if (request.Size > 512L * 1024 * 1024)
        {
            throw new InvalidOperationException("压缩包超过 512 MiB，已停止在线预览。请下载后使用本地解压软件打开。");
        }

        var directory = _sessionDirectory;
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "archive-" + Guid.NewGuid().ToString("N") + extension);
        using var response = await _source.OpenRangeAsync(request.ItemId, null, null, CancellationToken.None)
            .ConfigureAwait(false);
        await using (var input = response.Content)
        await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
        {
            await input.CopyToAsync(output).ConfigureAwait(false);
        }

        return path;
    }
    private async Task<string> ReadTextPreviewAsync(
        FilePreviewRequest request,
        CancellationToken cancellationToken)
    {
        var rangeEnd = request.Size <= 0 ? (long?)null : Math.Min(request.Size, MaxTextBytes) - 1;
        using var response = await _source.OpenRangeAsync(
            request.ItemId,
            request.Size <= 0 ? null : 0,
            rangeEnd,
            cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(
            response.Content,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true,
            bufferSize: 4096,
            leaveOpen: false);
        var buffer = new char[MaxTextCharacters];
        var read = await reader.ReadBlockAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
            .ConfigureAwait(false);
        var text = new string(buffer, 0, read);
        if (request.Size > MaxTextBytes || read == buffer.Length)
        {
            text += "\n\n… 文件较大，仅显示前 2 MiB 文本。";
        }

        return text;
    }

    private void OpenWeb(string url)
    {
        try
        {
            _browser.Open(url);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open the OneDrive web preview URL.", ex);
        }
    }
}
