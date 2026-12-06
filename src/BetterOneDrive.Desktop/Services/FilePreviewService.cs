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
    private readonly string _webViewDataFolder;
    private readonly string _documentWebViewDataFolder;
    private readonly IBrowserLauncher _browser = new SystemBrowserLauncher();
    private Window? _currentWindow;
    private bool _disposed;

    public FilePreviewService(
        IOneDrivePreviewSource source,
        IPreviewCacheService cache,
        string? authenticatedProfileDirectory = null)
    {
        _source = source;
        _webViewDataFolder = Path.Combine(cache.SessionDirectory, "WebView2");
        _documentWebViewDataFolder = string.IsNullOrWhiteSpace(authenticatedProfileDirectory)
            ? _webViewDataFolder
            : authenticatedProfileDirectory;
        Directory.CreateDirectory(_webViewDataFolder);
        Directory.CreateDirectory(_documentWebViewDataFolder);
        _server = new OneDrivePreviewServer(source, cache.SessionDirectory);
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
                var url = kind == PreviewMediaKind.Pdf
                    ? _server.MediaUrl(key)
                    : _server.ViewerUrl(key, target > 0, target < items.Count - 1);
                if (mediaWindow is not null)
                {
                    mediaWindow.NavigateTo(kind, item, url, target > 0, target < items.Count - 1);
                }
                index = target;
            }

            var first = items[index];
            var firstKind = MediaKindFor(first.FileName);
            var firstKey = _server.Register(first, firstKind);
            var firstUrl = firstKind == PreviewMediaKind.Pdf
                ? _server.MediaUrl(firstKey)
                : _server.ViewerUrl(firstKey, index > 0, index < items.Count - 1);
            Action? firstOpenWeb = string.IsNullOrWhiteSpace(first.WebUrl) ? null : () => OpenWeb(first.WebUrl!);
            mediaWindow = new WebView2FilePreviewWindow(
                firstKind, first, firstUrl, _webViewDataFolder, firstOpenWeb,
                index > 0, index < items.Count - 1,
                direction => NavigateTo(direction == PreviewNavigationDirection.Next ? index + 1 : index - 1));
            _currentWindow = mediaWindow;
            try { await ShowWindowAsync(mediaWindow, cancellationToken).ConfigureAwait(true); }
            finally { _currentWindow = null; }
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
                PreviewMediaKind.Image, request, _server.ViewerUrl(key, hasPrevious, hasNext), _webViewDataFolder, openWeb, hasPrevious, hasNext);
        }

        if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            var key = _server.Register(request, PreviewMediaKind.Pdf);
            return new WebView2FilePreviewWindow(
                PreviewMediaKind.Pdf, request, _server.MediaUrl(key), _webViewDataFolder, openWeb, hasPrevious, hasNext);
        }

        if (VideoExtensions.Contains(extension))
        {
            var key = _server.Register(request, PreviewMediaKind.Video);
            return new WebView2FilePreviewWindow(
                PreviewMediaKind.Video, request, _server.ViewerUrl(key, hasPrevious, hasNext), _webViewDataFolder, openWeb, hasPrevious, hasNext);
        }

        if (AudioExtensions.Contains(extension))
        {
            var key = _server.Register(request, PreviewMediaKind.Audio);
            return new WebView2FilePreviewWindow(
                PreviewMediaKind.Audio, request, _server.ViewerUrl(key, hasPrevious, hasNext), _webViewDataFolder, openWeb, hasPrevious, hasNext);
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

        var directory = Path.GetDirectoryName(_webViewDataFolder) ?? Path.GetTempPath();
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