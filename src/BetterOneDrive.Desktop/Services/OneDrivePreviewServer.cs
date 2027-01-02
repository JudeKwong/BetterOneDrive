using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

internal enum PreviewMediaKind
{
    Image,
    Video,
    Audio,

    Pdf
}

/// <summary>
/// Loopback-only HTTP server used by the preview viewer. It serves byte ranges from OneDrive
/// and caches aligned chunks on disk, so image/video/PDF previews do not become a visible
/// download task and repeated views reuse the same cache.
/// </summary>
internal sealed class OneDrivePreviewServer : IAsyncDisposable
{
    private const int ChunkSize = 4 * 1024 * 1024;
    private const long MaxCompleteImageBytes = 256L * 1024 * 1024;
    private readonly IOneDrivePreviewSource _source;
    private readonly string _cacheDirectory;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<string, PreviewSession> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _itemKeys = new(StringComparer.Ordinal);
    private readonly Task _acceptLoop;

    public OneDrivePreviewServer(IOneDrivePreviewSource source, string cacheDirectory)
    {
        _source = source;
        _cacheDirectory = cacheDirectory;
        Directory.CreateDirectory(_cacheDirectory);
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        var endpoint = (IPEndPoint)_listener.LocalEndpoint;
        BaseUrl = $"http://127.0.0.1:{endpoint.Port}";
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public string BaseUrl { get; }

    public string Register(FilePreviewRequest request, PreviewMediaKind kind)
    {
        if (_itemKeys.TryGetValue(request.ItemId, out var existingKey)
            && _sessions.TryGetValue(existingKey, out var existing))
        {
            Directory.CreateDirectory(existing.CacheDirectory);
            return existingKey;
        }

        var key = Guid.NewGuid().ToString("N");
        var directory = Path.Combine(_cacheDirectory, "media-" + key);
        Directory.CreateDirectory(directory);
        _itemKeys[request.ItemId] = key;
        _sessions[key] = new PreviewSession
        {
            ItemId = request.ItemId,
            FileName = request.FileName,
            Size = Math.Max(0, request.Size),
            ContentType = ResolveContentType(request.FileName, request.MimeType),
            Kind = kind,
            CacheDirectory = directory
        };
        return key;
    }

    public string ViewerUrl(string key, bool hasPrevious = false, bool hasNext = false)
        => $"{BaseUrl}/viewer/{key}?prev={(hasPrevious ? 1 : 0)}&next={(hasNext ? 1 : 0)}";

    public string MediaUrl(string key) => $"{BaseUrl}/media/{key}";

    /// <summary>
    /// 预取整张图片：按 4 MiB 分块把图片完整抓到磁盘，后续原生查看器直接读本地缓存；
    /// 与正常播放共用同一份会话缓存与串行闸门，重复调用不会重复下载。
    /// </summary>
    public async Task PrefetchAsync(FilePreviewRequest request, PreviewMediaKind kind, CancellationToken cancellationToken)
    {
        var key = Register(request, kind);
        if (!_sessions.TryGetValue(key, out var session) || session.Size <= 0)
        {
            return;
        }

        var last = session.Size - 1;
        for (long chunkStart = 0; chunkStart <= last; chunkStart += ChunkSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunkEnd = Math.Min(last, chunkStart + ChunkSize - 1);
            await GetChunkAsync(session, chunkStart, chunkEnd, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 返回可直接交给 Avalonia Bitmap 解码的完整本地图片文件。小图直接复用唯一的分块文件，
    /// 大图在全部预取分块到齐后再拼接一次；预取完成后这里不会再访问 OneDrive。
    /// </summary>
    public async Task<string> GetCompleteImageFileAsync(
        FilePreviewRequest request,
        CancellationToken cancellationToken)
    {
        var key = Register(request, PreviewMediaKind.Image);
        if (!_sessions.TryGetValue(key, out var session))
        {
            throw new InvalidOperationException("The preview session no longer exists.");
        }

        var fullPath = Path.Combine(session.CacheDirectory, "complete-image.bin");
        if (File.Exists(fullPath))
        {
            return fullPath;
        }

        if (session.Size <= 0)
        {
            return await DownloadUnknownLengthImageAsync(session, fullPath, cancellationToken)
                .ConfigureAwait(false);
        }

        if (session.Size > MaxCompleteImageBytes)
        {
            throw new InvalidOperationException("图片超过 256 MiB，已停止在线预览。请下载后使用本地图片查看器打开。");
        }

        var last = session.Size - 1;
        for (long chunkStart = 0; chunkStart <= last; chunkStart += ChunkSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunkEnd = Math.Min(last, chunkStart + ChunkSize - 1);
            var chunkFile = await GetChunkAsync(session, chunkStart, chunkEnd, cancellationToken)
                .ConfigureAwait(false);
            if (chunkStart == 0 && chunkEnd == last)
            {
                return chunkFile;
            }
        }

        await session.ChunkGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (File.Exists(fullPath))
            {
                return fullPath;
            }

            var temp = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await using (var output = new FileStream(
                                 temp,
                                 FileMode.CreateNew,
                                 FileAccess.Write,
                                 FileShare.None,
                                 81920,
                                 FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    for (long chunkStart = 0; chunkStart <= last; chunkStart += ChunkSize)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var chunkEnd = Math.Min(last, chunkStart + ChunkSize - 1);
                        var chunkFile = Path.Combine(
                            session.CacheDirectory,
                            $"{chunkStart:D20}-{chunkEnd:D20}.bin");
                        await using var input = new FileStream(
                            chunkFile,
                            FileMode.Open,
                            FileAccess.Read,
                            FileShare.ReadWrite,
                            81920,
                            FileOptions.Asynchronous | FileOptions.SequentialScan);
                        await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                    }

                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                File.Move(temp, fullPath, true);
            }
            catch
            {
                TryDelete(temp);
                throw;
            }

            return fullPath;
        }
        finally
        {
            session.ChunkGate.Release();
        }
    }

    private async Task<string> DownloadUnknownLengthImageAsync(
        PreviewSession session,
        string fullPath,
        CancellationToken cancellationToken)
    {
        await session.ChunkGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (File.Exists(fullPath))
            {
                return fullPath;
            }

            var temp = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using var response = await _source.OpenRangeAsync(
                    session.ItemId,
                    null,
                    null,
                    cancellationToken).ConfigureAwait(false);
                await using (var output = new FileStream(
                                 temp,
                                 FileMode.CreateNew,
                                 FileAccess.Write,
                                 FileShare.None,
                                 81920,
                                 FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    var buffer = new byte[81920];
                    long total = 0;
                    int read;
                    while ((read = await response.Content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        total += read;
                        if (total > MaxCompleteImageBytes)
                        {
                            throw new InvalidOperationException("图片超过 256 MiB，已停止在线预览。请下载后使用本地图片查看器打开。");
                        }

                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    }

                    if (total == 0)
                    {
                        throw new InvalidDataException("OneDrive returned an empty image.");
                    }

                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                File.Move(temp, fullPath, true);
            }
            catch
            {
                TryDelete(temp);
                throw;
            }

            return fullPath;
        }
        finally
        {
            session.ChunkGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        try
        {
            await _acceptLoop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (SocketException)
        {
        }

        _cts.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException) when (_cts.IsCancellationRequested)
            {
                break;
            }

            _ = Task.Run(() => HandleClientAsync(client, _cts.Token));
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                using var stream = client.GetStream();
                using var reader = new StreamReader(
                    stream,
                    Encoding.ASCII,
                    detectEncodingFromByteOrderMarks: false,
                    bufferSize: 2048,
                    leaveOpen: true);
                var requestLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(requestLine))
                {
                    return;
                }

                var parts = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                {
                    return;
                }

                var method = parts[0];
                var target = parts[1];
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string? line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)))
                {
                    var separator = line.IndexOf(':');
                    if (separator > 0)
                    {
                        headers[line[..separator].Trim()] = line[(separator + 1)..].Trim();
                    }
                }

                if (!Uri.TryCreate(BaseUrl + target, UriKind.Absolute, out var uri))
                {
                    await WriteEmptyAsync(stream, 400, "Bad Request", cancellationToken).ConfigureAwait(false);
                    return;
                }

                var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (segments.Length != 2
                    || !_sessions.TryGetValue(segments[1], out var session))
                {
                    await WriteEmptyAsync(stream, 404, "Not Found", cancellationToken).ConfigureAwait(false);
                    return;
                }

                if (segments[0].Equals("viewer", StringComparison.OrdinalIgnoreCase)
                    && method.Equals("GET", StringComparison.OrdinalIgnoreCase))
                {
                    var query = uri.Query;
                    var hasPrevious = query.Contains("prev=1", StringComparison.Ordinal);
                    var hasNext = query.Contains("next=1", StringComparison.Ordinal);
                    var html = BuildViewerHtml(session, MediaUrl(segments[1]), hasPrevious, hasNext);
                    await WriteTextAsync(stream, 200, "OK", "text/html; charset=utf-8", html, cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }

                if (segments[0].Equals("media", StringComparison.OrdinalIgnoreCase))
                {
                    await ServeMediaAsync(
                        stream,
                        session,
                        segments[1],
                        method,
                        headers,
                        cancellationToken).ConfigureAwait(false);
                    return;
                }

                await WriteEmptyAsync(stream, 404, "Not Found", cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            catch (Exception ex)
            {
                AppLog.Error("Preview server request failed.", ex);
            }
        }
    }

    private async Task ServeMediaAsync(
        NetworkStream stream,
        PreviewSession session,
        string key,
        string method,
        IReadOnlyDictionary<string, string> headers,
        CancellationToken cancellationToken)
    {
        var isHead = method.Equals("HEAD", StringComparison.OrdinalIgnoreCase);
        var isGet = method.Equals("GET", StringComparison.OrdinalIgnoreCase);
        if (!isHead && !isGet)
        {
            await WriteEmptyAsync(stream, 405, "Method Not Allowed", cancellationToken).ConfigureAwait(false);
            return;
        }

        var hasRange = headers.TryGetValue("Range", out var rangeHeader);
        if (!TryParseRange(rangeHeader, session.Size, out var from, out var to))
        {
            var error = $"HTTP/1.1 416 Range Not Satisfiable\r\nContent-Range: bytes */{session.Size}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(error), cancellationToken).ConfigureAwait(false);
            return;
        }

        var status = hasRange ? 206 : 200;
        var reason = hasRange ? "Partial Content" : "OK";
        var contentLength = to >= from ? to - from + 1 : 0;
        var headerBuilder = new StringBuilder();
        headerBuilder.Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n");
        headerBuilder.Append("Content-Type: ").Append(session.ContentType).Append("\r\n");
        headerBuilder.Append("Content-Length: ").Append(contentLength).Append("\r\n");
        headerBuilder.Append("Accept-Ranges: bytes\r\n");
        // 键是每次注册生成的 GUID，内容不会变，所以允许 WebView2 缓存：同一张图来回切换时
        // 不必再走一遍本地服务器，更不必再下载。
        headerBuilder.Append("Cache-Control: private, max-age=600\r\n");
        headerBuilder.Append("Connection: close\r\n");
        if (hasRange)
        {
            headerBuilder.Append("Content-Range: bytes ").Append(from).Append('-').Append(to).Append('/').Append(session.Size).Append("\r\n");
        }

        headerBuilder.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(headerBuilder.ToString()), cancellationToken)
            .ConfigureAwait(false);

        if (isHead || session.Size <= 0 || contentLength <= 0)
        {
            return;
        }

        var firstChunkStart = AlignDown(from);
        for (var chunkStart = firstChunkStart; chunkStart <= to; chunkStart += ChunkSize)
        {
            var chunkEnd = Math.Min(session.Size - 1, chunkStart + ChunkSize - 1);
            var chunkFile = await GetChunkAsync(session, chunkStart, chunkEnd, cancellationToken)
                .ConfigureAwait(false);
            var copyFrom = Math.Max(from, chunkStart);
            var copyTo = Math.Min(to, chunkEnd);
            var count = copyTo - copyFrom + 1;
            await using var file = new FileStream(
                chunkFile,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            file.Position = copyFrom - chunkStart;
            await CopyToNetworkAsync(file, stream, count, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<string> GetChunkAsync(
        PreviewSession session,
        long chunkStart,
        long chunkEnd,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(session.CacheDirectory);

        var chunkFile = Path.Combine(

            session.CacheDirectory,
            $"{chunkStart:D20}-{chunkEnd:D20}.bin");

        await session.ChunkGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (File.Exists(chunkFile))
            {
                return chunkFile;
            }

            using var response = await _source.OpenRangeAsync(
                session.ItemId,
                chunkStart,
                chunkEnd,
                cancellationToken).ConfigureAwait(false);

            var sourceStart = response.RangeStart ?? 0;
            if (sourceStart > chunkStart)
            {
                throw new InvalidOperationException("OneDrive returned an unexpected preview range.");
            }

            var temp = chunkFile + ".tmp";
            try
            {
                await using (var output = new FileStream(
                                 temp,
                                 FileMode.Create,
                                 FileAccess.Write,
                                 FileShare.None,
                                 81920,
                                 FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    if (sourceStart < chunkStart)
                    {
                        await SkipAsync(response.Content, chunkStart - sourceStart, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    await CopyExactAsync(
                        response.Content,
                        output,
                        chunkEnd - chunkStart + 1,
                        cancellationToken).ConfigureAwait(false);
                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                File.Move(temp, chunkFile, true);
            }
            catch
            {
                TryDelete(temp);
                throw;
            }

            return chunkFile;
        }
        finally
        {
            session.ChunkGate.Release();
        }
    }

    private static async Task CopyExactAsync(
        Stream source,
        Stream destination,
        long count,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        var remaining = count;
        while (remaining > 0)
        {
            var read = await source.ReadAsync(
                buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)),
                cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("OneDrive preview stream ended unexpectedly.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            remaining -= read;
        }
    }

    private static async Task SkipAsync(Stream source, long count, CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        var remaining = count;
        while (remaining > 0)
        {
            var read = await source.ReadAsync(
                buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)),
                cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("OneDrive preview stream ended unexpectedly.");
            }

            remaining -= read;
        }
    }

    private static async Task CopyToNetworkAsync(
        Stream source,
        Stream destination,
        long count,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        var remaining = count;
        while (remaining > 0)
        {
            var read = await source.ReadAsync(
                buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)),
                cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            remaining -= read;
        }
    }

    private static async Task WriteTextAsync(
        NetworkStream stream,
        int status,
        string reason,
        string contentType,
        string text,
        CancellationToken cancellationToken)
    {
        var body = Encoding.UTF8.GetBytes(text);
        var header = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header), cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteEmptyAsync(
        NetworkStream stream,
        int status,
        string reason,
        CancellationToken cancellationToken)
    {
        var header = $"HTTP/1.1 {status} {reason}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header), cancellationToken).ConfigureAwait(false);
    }

    private static bool TryParseRange(string? header, long size, out long from, out long to)
    {
        from = 0;
        to = Math.Max(0, size - 1);
        if (string.IsNullOrWhiteSpace(header))
        {
            return true;
        }

        var value = header.Trim();
        if (!value.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var part = value[6..].Split(',')[0].Trim();
        var dash = part.IndexOf('-');
        if (dash < 0)
        {
            return false;
        }

        var startText = part[..dash].Trim();
        var endText = part[(dash + 1)..].Trim();
        if (startText.Length == 0)
        {
            if (!long.TryParse(endText, out var suffix))
            {
                return false;
            }

            from = Math.Max(0, size - suffix);
            to = size - 1;
        }
        else
        {
            if (!long.TryParse(startText, out from))
            {
                return false;
            }

            to = endText.Length == 0 ? size - 1 : long.TryParse(endText, out var parsed) ? parsed : -1;
        }

        if (size <= 0 || from < 0 || from >= size || to < from)
        {
            return false;
        }

        to = Math.Min(to, size - 1);
        return true;
    }

    private static long AlignDown(long value) => value / ChunkSize * ChunkSize;

    private static string ResolveContentType(string fileName, string? mimeType)
    {
        // A generic MIME type must not hide the real media type: Edge decides how to play a
        // <video> from Content-Type, and OneDrive occasionally reports octet-stream.
        if (!string.IsNullOrWhiteSpace(mimeType)
            && !mimeType.StartsWith("application/octet-stream", StringComparison.OrdinalIgnoreCase))
        {
            return mimeType;
        }

        return Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".bmp" => "image/bmp",
            ".svg" => "image/svg+xml",
            ".pdf" => "application/pdf",
            ".mp4" or ".m4v" => "video/mp4",
            ".webm" => "video/webm",
            ".mov" => "video/quicktime",
            ".mkv" => "video/x-matroska",
            ".avi" => "video/x-msvideo",
            ".wmv" => "video/x-ms-wmv",
            ".3gp" => "video/3gpp",
            ".mpg" or ".mpeg" => "video/mpeg",
            ".flv" => "video/x-flv",
            ".mp3" => "audio/mpeg",
            ".m4a" => "audio/mp4",
            ".wav" => "audio/wav",
            ".ogg" or ".opus" => "audio/ogg",
            ".flac" => "audio/flac",
            _ => "application/octet-stream"
        };
    }

    private static string BuildViewerHtml(PreviewSession session, string mediaUrl, bool hasPrevious, bool hasNext)
    {
        var kind = session.Kind switch
        {
            PreviewMediaKind.Image => "image",
            PreviewMediaKind.Video => "video",
            _ => "audio"
        };
        var mediaElement = session.Kind switch
        {
            PreviewMediaKind.Image => "<img id=\"content\" alt=\"\" draggable=\"false\">",
            PreviewMediaKind.Video => "<video id=\"content\" playsinline></video>",
            _ => string.Empty
        };
        var audioElement = session.Kind == PreviewMediaKind.Audio
            ? "<audio id=\"content\" controls autoplay></audio>"
            : string.Empty;
        var videoControls = session.Kind == PreviewMediaKind.Video
            ? "<button id=\"play\" type=\"button\" aria-label=\"播放\"><svg viewBox=\"0 0 512 512\" style=\"fill:currentColor;stroke:none\"><path id=\"playPath\" d=\"M133 440a35.37 35.37 0 0 1-17.5-4.67c-12-6.8-19.46-20-19.46-34.33V111c0-14.37 7.46-27.53 19.46-34.33a35.13 35.13 0 0 1 35.77.45l247.85 148.36a36 36 0 0 1 0 61l-247.89 148.4A35.5 35.5 0 0 1 133 440\"/></svg></button><input id=\"seek\" type=\"range\" min=\"0\" max=\"1000\" value=\"0\"><span id=\"time\">0:00</span>"
            : string.Empty;
        var title = WebUtility.HtmlEncode(session.FileName);
        var html = """
            <!doctype html>
            <html>
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width,initial-scale=1">
              <title>__TITLE__</title>
              <style>
                :root { color-scheme: dark; --accent:#0A84FF; --surface:rgba(28,28,30,.82); --line:rgba(255,255,255,.14); --muted:#98989D; }
                * { box-sizing: border-box; }
                html, body { margin:0; height:100%; overflow:hidden; background:#000; color:#FFF; font-family:-apple-system,BlinkMacSystemFont,"SF Pro Text","Inter","Segoe UI",sans-serif; }
                body { display:flex; flex-direction:column; }
                #toolbar { position:fixed; left:50%; bottom:18px; transform:translateX(-50%); height:52px; display:flex; align-items:center; gap:6px; padding:7px 10px; z-index:20; border:1px solid var(--line); border-radius:26px; background:var(--surface); box-shadow:0 10px 34px rgba(0,0,0,.34); backdrop-filter:blur(24px) saturate(1.4); -webkit-backdrop-filter:blur(24px) saturate(1.4); transition:opacity .2s ease, transform .2s ease; }
                #toolbar.hidden { opacity:0; pointer-events:none; transform:translateX(-50%) translateY(8px); }
                #toolbar button { width:36px; height:36px; display:flex; align-items:center; justify-content:center; padding:0; border:0; border-radius:50%; background:transparent; color:#FFF; cursor:pointer; transition:background .15s ease; }
                #toolbar button:hover { background:rgba(255,255,255,.14); }
                #toolbar svg { width:18px; height:18px; fill:none; stroke:currentColor; stroke-width:32; stroke-linecap:round; stroke-linejoin:round; }
                #seek { flex:1; min-width:120px; accent-color:var(--accent); }
                #time { min-width:82px; text-align:right; font-size:12px; font-variant-numeric:tabular-nums; color:var(--muted); padding-right:5px; }
                #stage { position:relative; flex:1; min-height:0; overflow:hidden; cursor:grab; touch-action:none; background:#000; }
                #content { position:absolute; left:50%; top:50%; transform:translate(-50%,-50%) translate(var(--tx,0px),var(--ty,0px)) scale(var(--scale,1)); transform-origin:center center; user-select:none; -webkit-user-drag:none; }
                img#content { max-width:100%; max-height:100%; }
                video#content { width:100%; height:100%; object-fit:contain; background:#000; }
                #audio-wrap { display:none; flex:1; align-items:center; justify-content:center; padding:32px; background:#000; }
                #audio-wrap audio { width:min(720px,90vw); }
                body[data-kind="audio"] #toolbar, body[data-kind="audio"] #stage { display:none; }
                body[data-kind="audio"] #audio-wrap { display:flex; }
                body[data-kind="image"] #video-only { display:none; }
                body[data-kind="image"] #seek, body[data-kind="image"] #time, body[data-kind="image"] #play { display:none; }
                #status { position:absolute; left:16px; bottom:86px; padding:7px 11px; border-radius:11px; background:rgba(28,28,30,.72); border:1px solid var(--line); color:var(--muted); font-size:11px; backdrop-filter:blur(18px); -webkit-backdrop-filter:blur(18px); }
                #stage:active { cursor:grabbing; }
                #content { transition:opacity .18s ease; }
                #status:empty { display:none; }
                .side-nav { position:fixed; top:50%; transform:translateY(-50%); width:68px; height:68px; padding:0; display:flex; align-items:center; justify-content:center; opacity:0; border:0; border-radius:50%; background:transparent; color:#FFF; cursor:pointer; z-index:12; transition:opacity .16s ease, transform .16s ease; }
                .side-nav svg { width:34px; height:34px; fill:none; stroke:currentColor; stroke-width:32; stroke-linecap:round; stroke-linejoin:round; filter:drop-shadow(0 1px 6px rgba(0,0,0,.8)); }
                .side-nav.visible, .side-nav:hover { opacity:.92; transform:translateY(-50%) scale(1.06); }
                #navPrev { left:14px; }
                #navNext { right:14px; }
              </style>
            </head>
            <body data-kind="__KIND__">
              <div id="toolbar">
                <button id="zoomOut" type="button" aria-label="缩小"><svg viewBox="0 0 512 512"><path d="M400 256H112"/></svg></button>
                <button id="zoomIn" type="button" aria-label="放大"><svg viewBox="0 0 512 512"><path d="M256 112v288M112 256h288"/></svg></button>
                <button id="reset" type="button" aria-label="适应窗口"><svg viewBox="0 0 512 512"><path d="M432 320v112H320M421.8 421.77 304 304M80 192V80h112M90.2 90.23 208 208M320 80h112v112M421.77 90.2 304 208M192 432H80V320M90.23 421.8 208 304"/></svg></button>
                <span id="video-only">__VIDEO_CONTROLS__</span>
              </div>
              <div id="stage">__MEDIA_ELEMENT__<div id="status"></div></div>
              <div id="audio-wrap">__AUDIO_ELEMENT__</div>
              <button id="navPrev" class="side-nav" type="button" aria-label="上一张"><svg viewBox="0 0 512 512"><path d="M328 112 184 256l144 144"/></svg></button>
              <button id="navNext" class="side-nav" type="button" aria-label="下一张"><svg viewBox="0 0 512 512"><path d="m184 112 144 144-144 144"/></svg></button>              <script>
                const mediaUrl = "__MEDIA_URL__";
                const kind = "__KIND__";
                const content = document.getElementById("content");
                const stage = document.getElementById("stage");
                const status = document.getElementById("status");
                let scale = 1, tx = 0, ty = 0, dragging = false, lastX = 0, lastY = 0, moved = 0;
                const webview = window.chrome?.webview;
                function apply() {
                  if (!content) return;
                  content.style.setProperty("--scale", scale);
                  content.style.setProperty("--tx", tx + "px");
                  content.style.setProperty("--ty", ty + "px");
                }
                function reset() { scale = 1; tx = 0; ty = 0; apply(); }
                function zoomAt(factor, clientX, clientY) {
                  if (!content || !stage) return;
                  const rect = stage.getBoundingClientRect();
                  const cx = clientX - rect.left - rect.width / 2;
                  const cy = clientY - rect.top - rect.height / 2;
                  const next = Math.min(64, Math.max(1, scale * factor));
                  if (next === scale) return;
                  tx = cx - (cx - tx) * (next / scale);
                  ty = cy - (cy - ty) * (next / scale);
                  scale = next;
                  apply();
                }
                let hasPrevious = __HAS_PREV__;
                let hasNext = __HAS_NEXT__;
                const navPrev = document.getElementById("navPrev");
                const navNext = document.getElementById("navNext");
                function applyNavState() {
                  if (navPrev) navPrev.style.display = hasPrevious ? "" : "none";
                  if (navNext) navNext.style.display = hasNext ? "" : "none";
                }
                applyNavState();
                function postNavigation(direction) {
                  try { window.chrome?.webview?.postMessage(direction); } catch {}
                }
                navPrev?.addEventListener("click", () => postNavigation("bod-prev"));
                navNext?.addEventListener("click", () => postNavigation("bod-next"));
                document.addEventListener("pointermove", (event) => {
                  navPrev?.classList.toggle("visible", event.clientX < 120);
                  navNext?.classList.toggle("visible", event.clientX > window.innerWidth - 120);
                }, { passive: true });
                document.addEventListener("keydown", (event) => {
                  if (event.key === "ArrowLeft" && hasPrevious) { event.preventDefault(); postNavigation("bod-prev"); }
                  if (event.key === "ArrowRight" && hasNext) { event.preventDefault(); postNavigation("bod-next"); }
                });
                function centerZoom(factor) {
                  if (!stage) return;
                  const rect = stage.getBoundingClientRect();
                  zoomAt(factor, rect.left + rect.width / 2, rect.top + rect.height / 2);
                }
                if (content) {
                  content.src = mediaUrl;
                  const revealContent = () => {
                    content.style.opacity = "1";
                    if (status && kind !== "video") status.textContent = "";
                  };
                  const reportContentLoaded = () => {
                    try { webview?.postMessage("bod-content-loaded"); } catch {}
                  };
                  content.addEventListener("load", () => { revealContent(); reportContentLoaded(); });
                  content.addEventListener("loadeddata", () => { if (kind === "video") { revealContent(); reportContentLoaded(); } });
                  content.addEventListener("canplay", () => { if (kind === "video") revealContent(); });
                  content.addEventListener("error", () => {
                    content.style.opacity = "1";
                    if (status) status.textContent = "无法加载预览";
                    try { webview?.postMessage("bod-content-error"); } catch {}
                  });
                  content.addEventListener("loadedmetadata", () => { if (status && kind === "video") status.textContent = "拖动画面可平移，滚轮可缩放"; });
                }
                // 页内切换：主程序把下一张的地址发过来，只换 src 不重建页面，
                // 新图在屏幕外解码完成后再交叉淡入，避免整页白/黑一下。
                function warm(src) {
                  if (!src) return;
                  const image = new Image();
                  image.decoding = "async";
                  image.src = src;
                }
                function navigateTo(message) {
                  if (!content || !message || !message.src) return;
                  if (status) status.textContent = "正在加载…";
                  const swap = () => {
                    content.style.opacity = "0";
                    window.setTimeout(() => {
                      reset();
                      content.src = message.src;
                    }, 90);
                  };
                  const preload = new Image();
                  preload.decoding = "async";
                  preload.onload = swap;
                  preload.onerror = () => { content.src = message.src; if (status) status.textContent = "无法加载预览"; };
                  preload.src = message.src;
                  if (message.title) document.title = message.title;
                  if (typeof message.prev === "boolean") hasPrevious = message.prev;
                  if (typeof message.next === "boolean") hasNext = message.next;
                  applyNavState();
                  (message.prefetch || []).forEach(warm);
                }
                webview?.addEventListener?.("message", (event) => {
                  const message = event.data;
                  if (message && message.type === "navigate") navigateTo(message);
                });
                // 告诉宿主页面已就绪，可以走页内切换（否则退回整页导航）。
                try { webview?.postMessage("bod-ready"); } catch {}
                if (stage && kind !== "audio") {
                  stage.addEventListener("wheel", (event) => {
                    event.preventDefault();
                    zoomAt(event.deltaY < 0 ? 1.15 : 1 / 1.15, event.clientX, event.clientY);
                  }, { passive: false });
                  stage.addEventListener("pointerdown", (event) => {
                    if (event.button !== 0) return;
                    dragging = true; moved = 0; lastX = event.clientX; lastY = event.clientY;
                    stage.setPointerCapture(event.pointerId);
                  });
                  stage.addEventListener("pointermove", (event) => {
                    if (!dragging) return;
                    const dx = event.clientX - lastX, dy = event.clientY - lastY;
                    lastX = event.clientX; lastY = event.clientY;
                    tx += dx; ty += dy; moved += Math.abs(dx) + Math.abs(dy); apply();
                  });
                  stage.addEventListener("pointerup", () => {
                    if (!dragging) return;
                    dragging = false;
                    if (kind === "video" && moved < 6) togglePlay();
                  });
                  stage.addEventListener("pointercancel", () => { dragging = false; });
                }
                document.getElementById("zoomIn")?.addEventListener("click", () => centerZoom(1.2));
                document.getElementById("zoomOut")?.addEventListener("click", () => centerZoom(1 / 1.2));
                document.getElementById("reset")?.addEventListener("click", reset);
                if (kind === "video" && content) {
                  const play = document.getElementById("play");
                  const seek = document.getElementById("seek");
                  const time = document.getElementById("time");
                  const updateTime = () => {
                    if (!time || !content.duration) return;
                    const seconds = Math.floor(content.currentTime || 0);
                    time.textContent = Math.floor(seconds / 60) + ":" + String(seconds % 60).padStart(2, "0");
                    if (seek && document.activeElement !== seek && content.duration) seek.value = String(Math.floor(content.currentTime / content.duration * 1000));
                  };
                  content.addEventListener("timeupdate", updateTime);
                  content.addEventListener("loadedmetadata", updateTime);
                  content.addEventListener("play", () => { if (play) { play.setAttribute("aria-label", "暂停"); const path = document.getElementById("playPath"); if (path) path.setAttribute("d", "M208 432h-48a16 16 0 0 1-16-16V96a16 16 0 0 1 16-16h48a16 16 0 0 1 16 16v320a16 16 0 0 1-16 16M352 432h-48a16 16 0 0 1-16-16V96a16 16 0 0 1 16-16h48a16 16 0 0 1 16 16v320a16 16 0 0 1-16 16"); } });
                  content.addEventListener("pause", () => { if (play) { play.setAttribute("aria-label", "播放"); const path = document.getElementById("playPath"); if (path) path.setAttribute("d", "M133 440a35.37 35.37 0 0 1-17.5-4.67c-12-6.8-19.46-20-19.46-34.33V111c0-14.37 7.46-27.53 19.46-34.33a35.13 35.13 0 0 1 35.77.45l247.85 148.36a36 36 0 0 1 0 61l-247.89 148.4A35.5 35.5 0 0 1 133 440"); } });
                  play?.addEventListener("click", togglePlay);
                  seek?.addEventListener("input", () => {
                    if (content.duration && seek) content.currentTime = Number(seek.value) / 1000 * content.duration;
                  });
                }
                if (kind !== "audio") {
                  const toolbar = document.getElementById("toolbar");
                  let hideTimer = 0;
                  const scheduleHide = () => {
                    clearTimeout(hideTimer);
                    hideTimer = setTimeout(() => toolbar?.classList.add("hidden"), 2500);
                  };
                  const showControls = () => {
                    toolbar?.classList.remove("hidden");
                    scheduleHide();
                  };
                  document.addEventListener("pointermove", showControls, { passive: true });
                  stage?.addEventListener("pointermove", showControls, { passive: true });
                  toolbar?.addEventListener("pointerenter", () => {
                    clearTimeout(hideTimer);
                    toolbar.classList.remove("hidden");
                  });
                  toolbar?.addEventListener("pointerleave", scheduleHide);
                  showControls();
                }
                function togglePlay() {
                  if (kind !== "video" || !content) return;
                  if (content.paused) content.play().catch(() => { if (status) status.textContent = "点击后按播放键开始"; });
                  else content.pause();
                }
              </script>
            </body>
            </html>
            """;
        return html
            .Replace("__TITLE__", title, StringComparison.Ordinal)
            .Replace("__KIND__", kind, StringComparison.Ordinal)
            .Replace("__MEDIA_URL__", WebUtility.HtmlEncode(mediaUrl), StringComparison.Ordinal)
            .Replace("__MEDIA_ELEMENT__", mediaElement, StringComparison.Ordinal)
            .Replace("__AUDIO_ELEMENT__", audioElement, StringComparison.Ordinal)
            .Replace("__VIDEO_CONTROLS__", videoControls, StringComparison.Ordinal)
            .Replace("__HAS_PREV__", hasPrevious ? "true" : "false", StringComparison.Ordinal)
            .Replace("__HAS_NEXT__", hasNext ? "true" : "false", StringComparison.Ordinal);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best effort cleanup.
        }
    }

    private sealed class PreviewSession
    {
        public required string ItemId { get; init; }
        public required string FileName { get; init; }
        public required long Size { get; init; }
        public required string ContentType { get; init; }
        public required PreviewMediaKind Kind { get; init; }
        public required string CacheDirectory { get; init; }
        public SemaphoreSlim ChunkGate { get; } = new(1, 1);
    }
}
