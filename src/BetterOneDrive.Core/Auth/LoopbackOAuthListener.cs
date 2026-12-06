using System.Net;
using System.Net.Sockets;
using System.Text;
using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Auth;

public sealed record OAuthCallback(string Code, string State);

/// <summary>
/// A tiny loopback HTTP listener for the OAuth authorization-code redirect.
/// It intentionally uses TcpListener instead of HttpListener so it works
/// without URL ACL reservations for non-admin desktop users.
/// </summary>
public sealed class LoopbackOAuthListener : IAsyncDisposable
{
    private readonly TcpListener _listener;

    private LoopbackOAuthListener(TcpListener listener, int port)
    {
        _listener = listener;
        Port = port;
    }

    public int Port { get; }

    public string RedirectUri => $"http://localhost:{Port}";

    public static LoopbackOAuthListener Start()
    {
        TcpListener? listener = null;
        try
        {
            var dualStack = new TcpListener(IPAddress.IPv6Loopback, 0);
            dualStack.Server.DualMode = true;
            dualStack.Start();
            listener = dualStack;
        }
        catch (SocketException)
        {
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
        }

        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        return new LoopbackOAuthListener(listener, port);
    }

    public async Task<OAuthCallback> WaitForCallbackAsync(
        string expectedState,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        try
        {
            while (true)
            {
                using var client = await _listener.AcceptTcpClientAsync(timeoutSource.Token);
                client.NoDelay = true;
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);

                var requestLine = await reader.ReadLineAsync(timeoutSource.Token);
                string? headerLine;
                do
                {
                    headerLine = await reader.ReadLineAsync(timeoutSource.Token);
                }
                while (!string.IsNullOrEmpty(headerLine));

                if (string.IsNullOrWhiteSpace(requestLine))
                {
                    await WriteResponseAsync(stream, 400, "无效请求", "浏览器返回了无效的授权请求。", timeoutSource.Token);
                    continue;
                }

                var parts = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                {
                    await WriteResponseAsync(stream, 400, "无效请求", "浏览器返回了无效的授权请求。", timeoutSource.Token);
                    continue;
                }

                var target = parts[1];
                var absolute = target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                               || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
                var uri = absolute
                    ? new Uri(target)
                    : new Uri("http://localhost" + target);

                if (!string.Equals(uri.AbsolutePath, "/", StringComparison.Ordinal) &&
                    !string.Equals(uri.AbsolutePath, "/callback", StringComparison.Ordinal))
                {
                    await WriteResponseAsync(stream, 404, "未找到", "此地址仅用于接收 Microsoft 登录回调。", timeoutSource.Token);
                    continue;
                }

                var query = ParseQuery(uri.Query);
                query.TryGetValue("error", out var error);
                query.TryGetValue("error_description", out var errorDescription);
                query.TryGetValue("state", out var state);
                query.TryGetValue("code", out var code);

                if (!string.Equals(state, expectedState, StringComparison.Ordinal))
                {
                    await WriteResponseAsync(stream, 400, "授权校验失败", "登录状态校验失败，请回到 BetterOneDrive 重新登录。", timeoutSource.Token);
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(error))
                {
                    var description = string.IsNullOrWhiteSpace(errorDescription) ? error : errorDescription;
                    await WriteResponseAsync(stream, 400, "登录未完成", WebUtility.HtmlEncode(description), timeoutSource.Token);
                    throw new OAuthException(error, description);
                }

                if (string.IsNullOrWhiteSpace(code))
                {
                    await WriteResponseAsync(stream, 400, "登录未完成", "Microsoft 没有返回授权码，请重试。", timeoutSource.Token);
                    throw new OAuthException("missing_code", "Microsoft 没有返回授权码。");
                }

                await WriteResponseAsync(
                    stream,
                    200,
                    "登录成功",
                    "授权已完成，可以关闭此页面并返回 BetterOneDrive。",
                    timeoutSource.Token);

                return new OAuthCallback(code, state!);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new OAuthException("timeout", "等待浏览器授权超时，请重新登录。");
        }
        finally
        {
            try
            {
                _listener.Stop();
            }
            catch
            {
                // Ignore listener shutdown failures.
            }
        }
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(query))
        {
            return result;
        }

        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var rawKey = separator >= 0 ? pair[..separator] : pair;
            var rawValue = separator >= 0 ? pair[(separator + 1)..] : string.Empty;

            try
            {
                var key = Uri.UnescapeDataString(rawKey.Replace("+", " ", StringComparison.Ordinal));
                var value = Uri.UnescapeDataString(rawValue.Replace("+", " ", StringComparison.Ordinal));
                result[key] = value;
            }
            catch (UriFormatException)
            {
                // Ignore malformed query pairs.
            }
        }

        return result;
    }

    private static async Task WriteResponseAsync(
        NetworkStream stream,
        int statusCode,
        string title,
        string message,
        CancellationToken cancellationToken)
    {
        var status = statusCode switch
        {
            200 => "200 OK",
            400 => "400 Bad Request",
            _ => "404 Not Found"
        };

        var html = """
                   <!doctype html>
                   <html lang="zh-CN">
                   <head>
                     <meta charset="utf-8">
                     <meta name="viewport" content="width=device-width,initial-scale=1">
                     <title>BetterOneDrive</title>
                     <style>
                       body{margin:0;min-height:100vh;display:grid;place-items:center;background:#f4f7fb;color:#111827;font-family:Segoe UI,Microsoft YaHei UI,sans-serif}
                       .card{width:min(460px,calc(100% - 40px));background:#fff;border:1px solid #e4e9f2;border-radius:20px;padding:36px;box-shadow:0 18px 60px rgba(24,42,84,.12);text-align:center}
                       .mark{width:56px;height:56px;margin:0 auto 18px;border-radius:16px;background:linear-gradient(135deg,#146ef5,#37b8ff);display:grid;place-items:center;color:#fff;font-size:28px;font-weight:700}
                       h1{font-size:22px;margin:0 0 10px}p{line-height:1.7;color:#667085;margin:0}
                     </style>
                   </head>
                   <body><div class="card"><div class="mark">B</div><h1>__TITLE__</h1><p>__MESSAGE__</p></div></body>
                   </html>
                   """;

        html = html.Replace("__TITLE__", WebUtility.HtmlEncode(title), StringComparison.Ordinal)
            .Replace("__MESSAGE__", message, StringComparison.Ordinal);

        var body = Encoding.UTF8.GetBytes(html);
        var header = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");

        await stream.WriteAsync(header, cancellationToken);
        await stream.WriteAsync(body, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            _listener.Stop();
        }
        catch
        {
            // Ignore.
        }

        return ValueTask.CompletedTask;
    }
}