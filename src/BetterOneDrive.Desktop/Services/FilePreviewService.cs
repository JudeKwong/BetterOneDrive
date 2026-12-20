using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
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
        ".mp4", ".m4v", ".mov", ".webm", ".mkv", ".avi", ".wmv"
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
    /// <summary>预览用的 WebView2 profile：跨次启动复用，浏览器进程与 HTTP 缓存都能留下来。</summary>
    private readonly string _previewProfileDirectory;
    private readonly string _sessionDirectory;
    private readonly string _documentWebViewDataFolder;
    private readonly IBrowserLauncher _browser = new SystemBrowserLauncher();
    private Window? _currentWindow;
    private int _mediaWindowsOpen;
    private bool _disposed;

    /// <summary>超过这个大小的文件不做预取（一张 60 MiB 的图预取一整块会白占带宽）。</summary>
    private const long MaxPrefetchBytes = 64L * 1024 * 1024;

    /// <summary>最后一个预览窗口关闭后，多久释放共享的 WebView2 环境（让浏览器进程退出）。</summary>
    private const int PreviewEnvironmentIdleSeconds = 120;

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

        // 启动时先把 WebView2 浏览器进程拉起来，第一次点开图片就不用等环境创建。
        WebView2Host.Prewarm(_previewProfileDirectory);
    }

    /// <summary>
    /// 预览 profile 放在预览缓存目录的旁边（默认 %LOCALAPPDATA%\BetterOneDrive\PreviewWebView2）。
    /// 以前它挂在每次启动都不同的会话目录下，等于每次运行都是全新浏览器，冷启动特别慢。
    /// </summary>
    private static string ResolvePreviewProfile(IPreviewCacheService cache)
    {
        try
        {
            var parent = Path.GetDirectoryName(Path.GetFullPath(cache.DefaultRootDirectory));
            if (!string.IsNullOrEmpty(parent))
            {
                return Path.Combine(parent, "PreviewWebView2");
            }
        }
        catch (Exception ex)
        {
            AppLog.Info("Preview profile path could not be resolved: " + ex.GetType().Name);
        }

        return Path.Combine(cache.SessionDirectory, "WebView2");
    }

    /// <summary>
    /// 建好预览 profile 目录；万一某个受限 profile 不让我们创建，就退回本次会话目录，
    /// 只损失「跨次启动复用」这一点，不能让预览服务构造失败拖垮整个应用启动。
    /// </summary>
    private static string EnsurePreviewProfile(IPreviewCacheService cache)
    {
        var preferred = ResolvePreviewProfile(cache);
        try
        {
            Directory.CreateDirectory(preferred);
            return preferred;
        }
        catch (Exception ex)
        {
            AppLog.Info($"Preview profile unavailable '{preferred}', using the session folder: {ex.GetType().Name}");
        }

        var fallback = Path.Combine(cache.SessionDirectory, "WebView2");
        try
        {
            Directory.CreateDirectory(fallback);
        }
        catch (Exception ex)
        {
            AppLog.Info("Preview WebView2 folder could not be created: " + ex.GetType().Name);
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
        if (IsMediaFile(request) && items.Any(item => !IsMediaFile(item)))
        {
            var requestedId = request.ItemId;
            items = items.Where(IsMediaFile).ToList();
            index = items.ToList().FindIndex(item => item.ItemId == requestedId);
        }

        index = Math.Clamp(index < 0 ? 0 : index, 0, items.Count - 1);

        if (items.Count > 0 && items.All(IsMediaFile))
        {
            WebView2FilePreviewWindow? mediaWindow = null;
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
                if (mediaWindow is not null)
                {
                    mediaWindow.NavigateTo(
                        kind,
                        item,
                        url,
                        mediaUrl,
                        NeighbourMediaUrls(items, target),
                        target > 0,
                        target < items.Count - 1);
                }
                index = target;
                PrefetchNeighbours(items, target);
            }

            var first = items[index];
            var firstKind = MediaKindFor(first.FileName);
            var firstKey = _server.Register(first, firstKind);
            var firstUrl = firstKind == PreviewMediaKind.Pdf
                ? _server.MediaUrl(firstKey)
                : _server.ViewerUrl(firstKey, index > 0, index < items.Count - 1);
            Action? firstOpenWeb = string.IsNullOrWhiteSpace(first.WebUrl) ? null : () => OpenWeb(first.WebUrl!);
            mediaWindow = new WebView2FilePreviewWindow(
                firstKind, first, firstUrl, _previewProfileDirectory, firstOpenWeb,
                index > 0, index < items.Count - 1,
                direction => NavigateTo(direction == PreviewNavigationDirection.Next ? index + 1 : index - 1));

            // 打开当前这张之前/之后的两张，翻页时就不用等下载。
            PrefetchNeighbours(items, index);
            _currentWindow = mediaWindow;
            Interlocked.Increment(ref _mediaWindowsOpen);
            try { await ShowWindowAsync(mediaWindow, cancellationToken).ConfigureAwait(true); }
            finally
            {
                _currentWindow = null;
                if (Interlocked.Decrement(ref _mediaWindowsOpen) == 0)
                {
                    SchedulePreviewEnvironmentRelease();
                }
            }

            return;
        }
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = items[index];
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

    private static bool IsMediaFile(FilePreviewRequest request)
    {
        var ext = Path.GetExtension(request.FileName);
        return ImageExtensions.Contains(ext) || VideoExtensions.Contains(ext) || AudioExtensions.Contains(ext)
               || ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase);
    }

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

    /// <summary>后台把相邻图片的第一个分块抓到本地，翻页时查看器的 Range 请求直接命中磁盘。</summary>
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

    /// <summary>
    /// 最后一个预览窗口关掉后等一会儿再释放共享的 WebView2 环境：连着看几张图时浏览器一直热着，
    /// 真的不再看了就让浏览器进程退出，不长期占着几十 MB 内存。
    /// </summary>
    private void SchedulePreviewEnvironmentRelease()
    {
        var profile = _previewProfileDirectory;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(PreviewEnvironmentIdleSeconds)).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return;
            }

            if (_disposed || Volatile.Read(ref _mediaWindowsOpen) > 0)
            {
                return;
            }

            WebView2Host.ForgetEnvironment(profile);
            AppLog.Info("Preview WebView2 environment released after idle.");
        });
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
            return new NativeFilePreviewWindow(request, null, text, null, openWeb, hasPrevious, hasNext);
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

        if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            var archivePath = await DownloadPreviewFileAsync(request, ".zip").ConfigureAwait(true);
            return new ArchivePreviewWindow(request, archivePath, openWeb, hasPrevious, hasNext);
        }

        if (ArchiveExtensions.Contains(extension))
        {
            return new NativeFilePreviewWindow(
                request,
                null,
                null,
                "当前内置压缩包预览支持 ZIP。RAR、7Z、TAR 等格式请下载后使用本地解压软件打开。",
                openWeb,
                hasPrevious,
                hasNext);
        }
        if (ImageExtensions.Contains(extension))
        {
            var key = _server.Register(request, PreviewMediaKind.Image);
            return new WebView2FilePreviewWindow(
                PreviewMediaKind.Image, request, _server.ViewerUrl(key, hasPrevious, hasNext), _previewProfileDirectory, openWeb, hasPrevious, hasNext);
        }

        if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            var key = _server.Register(request, PreviewMediaKind.Pdf);
            return new WebView2FilePreviewWindow(
                PreviewMediaKind.Pdf, request, _server.MediaUrl(key), _previewProfileDirectory, openWeb, hasPrevious, hasNext);
        }

        if (VideoExtensions.Contains(extension))
        {
            var key = _server.Register(request, PreviewMediaKind.Video);
            return new WebView2FilePreviewWindow(
                PreviewMediaKind.Video, request, _server.ViewerUrl(key, hasPrevious, hasNext), _previewProfileDirectory, openWeb, hasPrevious, hasNext);
        }

        if (AudioExtensions.Contains(extension))
        {
            var key = _server.Register(request, PreviewMediaKind.Audio);
            return new WebView2FilePreviewWindow(
                PreviewMediaKind.Audio, request, _server.ViewerUrl(key, hasPrevious, hasNext), _previewProfileDirectory, openWeb, hasPrevious, hasNext);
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
