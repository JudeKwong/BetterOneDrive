using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Utilities;

namespace BetterOneDrive.Core.Graph;

public sealed class GraphClient
{
    public const long SimpleUploadLimit = 4L * 1024 * 1024;
    private const int UploadChunkSize = 10 * 320 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http;
    private readonly AuthService _auth;

    public GraphClient(AuthService auth, HttpClient? httpClient = null)
    {
        _auth = auth;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
        _http.BaseAddress = new Uri("https://graph.microsoft.com/v1.0/");
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BetterOneDrive", "1.0.0"));
    }

    public Task<UserProfile> GetProfileAsync(CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<UserProfile>(
            "/me?$select=id,displayName,mail,userPrincipalName",
            cancellationToken);
    }

    public Task<DriveSummary> GetDriveAsync(CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<DriveSummary>(
            "/me/drive?$select=id,driveType,quota,owner",
            cancellationToken);
    }

    public Task<IReadOnlyList<DriveItem>> GetChildrenAsync(
        ItemRef parent,
        CancellationToken cancellationToken = default)
    {
        return GetPagedAsync<DriveItem>(GraphPath.Children(parent), cancellationToken);
    }

    public Task<IReadOnlyList<DriveItem>> GetRecentAsync(CancellationToken cancellationToken = default)
    {
        return GetPagedAsync<DriveItem>(GraphPath.Recent(), cancellationToken);
    }

    public Task<IReadOnlyList<DriveItem>> GetSharedWithMeAsync(CancellationToken cancellationToken = default)
    {
        return GetPagedAsync<DriveItem>(GraphPath.SharedWithMe(), cancellationToken);
    }

    public Task<IReadOnlyList<DriveItem>> GetRecycleBinAsync(CancellationToken cancellationToken = default)
    {
        return GetPagedAsync<DriveItem>(GraphPath.RecycleBin(), cancellationToken);
    }

    public Task<IReadOnlyList<DriveItem>> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Task.FromResult<IReadOnlyList<DriveItem>>([]);
        }

        return GetPagedAsync<DriveItem>(GraphPath.Search(query.Trim()), cancellationToken);
    }

    public async Task<DriveItem> CreateFolderAsync(
        ItemRef parent,
        string name,
        CancellationToken cancellationToken = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["folder"] = new Dictionary<string, object>(),
            ["@microsoft.graph.conflictBehavior"] = "rename"
        };

        return await SendJsonAsync<DriveItem>(
            HttpMethod.Post,
            GraphPath.CreateFolder(parent),
            payload,
            cancellationToken);
    }

    public async Task<DriveItem> RenameAsync(
        ItemRef item,
        string newName,
        CancellationToken cancellationToken = default)
    {
        var payload = new Dictionary<string, object?> { ["name"] = newName };
        return await SendJsonAsync<DriveItem>(
            HttpMethod.Patch,
            GraphPath.Item(item),
            payload,
            cancellationToken);
    }

    public async Task DeleteAsync(ItemRef item, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Delete, Resolve(GraphPath.Item(item))),
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task RestoreAsync(ItemRef item, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, Resolve(GraphPath.Restore(item))),
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }
    public async Task<string> CreateShareLinkAsync(
        ItemRef item,
        CancellationToken cancellationToken = default)
    {
        foreach (var scope in new[] { "anonymous", "organization" })
        {
            try
            {
                var payload = new Dictionary<string, object?>
                {
                    ["type"] = "view",
                    ["scope"] = scope
                };

                var result = await SendJsonAsync<ShareLinkResponse>(
                    HttpMethod.Post,
                    GraphPath.CreateShareLink(item),
                    payload,
                    cancellationToken);
                if (!string.IsNullOrWhiteSpace(result.Link?.WebUrl))
                {
                    return result.Link.WebUrl;
                }
            }
            catch (GraphException ex) when (scope == "anonymous" && ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden)
            {
                // Organizational accounts commonly disallow anonymous links; try organization scope.
            }
        }

        throw new GraphException(HttpStatusCode.BadRequest, "link_failed", "无法创建共享链接。");
    }

    public async Task DownloadAsync(
        ItemRef item,
        string destinationPath,
        long? expectedSize,
        IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        var tempPath = destinationPath + ".betteronedrive.part";
        progress?.Report(new TransferProgress(0, expectedSize));

        try
        {
            using var response = await SendAsync(
                () => new HttpRequestMessage(HttpMethod.Get, Resolve(GraphPath.Content(item))),
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            await EnsureSuccessAsync(response, cancellationToken);

            var total = response.Content.Headers.ContentLength ?? expectedSize;
            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var output = new FileStream(
                tempPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                128 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var buffer = new byte[128 * 1024];
            long transferred = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                transferred += read;
                progress?.Report(new TransferProgress(transferred, total));
            }

            await output.FlushAsync(cancellationToken);
            output.Close();
            File.Move(tempPath, destinationPath, true);
            progress?.Report(new TransferProgress(transferred, total));
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    public async Task<DriveItem> UploadAsync(
        ItemRef parent,
        string localPath,
        IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(localPath);
        if (!info.Exists)
        {
            throw new FileNotFoundException("待上传文件不存在。", localPath);
        }

        progress?.Report(new TransferProgress(0, info.Length));
        if (info.Length <= SimpleUploadLimit)
        {
            var bytes = await File.ReadAllBytesAsync(localPath, cancellationToken);

            using var response = await SendAsync(
                () =>
                {
                    var request = new HttpRequestMessage(HttpMethod.Put, Resolve(GraphPath.Upload(parent, info.Name)));
                    var content = new ByteArrayContent(bytes);
                    content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                    request.Content = content;
                    return request;
                },
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            await EnsureSuccessAsync(response, cancellationToken);
            progress?.Report(new TransferProgress(info.Length, info.Length));
            return await DeserializeAsync<DriveItem>(response, cancellationToken);
        }

        return await UploadLargeAsync(parent, info, progress, cancellationToken);
    }

    private async Task<DriveItem> UploadLargeAsync(
        ItemRef parent,
        FileInfo info,
        IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        var sessionPayload = new Dictionary<string, object?>
        {
            ["item"] = new Dictionary<string, object?>
            {
                ["@microsoft.graph.conflictBehavior"] = "rename",
                ["name"] = info.Name
            }
        };

        var session = await SendJsonAsync<UploadSession>(
            HttpMethod.Post,
            GraphPath.UploadSession(parent, info.Name),
            sessionPayload,
            cancellationToken);

        if (string.IsNullOrWhiteSpace(session.UploadUrl))
        {
            throw new GraphException(HttpStatusCode.BadRequest, "upload_session_failed", "无法创建上传会话。");
        }

        try
        {
            await using var source = new FileStream(
                info.FullName,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                UploadChunkSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var buffer = new byte[UploadChunkSize];
            long offset = 0;
            while (offset < info.Length)
            {
                var count = (int)Math.Min(buffer.Length, info.Length - offset);
                var read = 0;
                while (read < count)
                {
                    var current = await source.ReadAsync(buffer.AsMemory(read, count - read), cancellationToken);
                    if (current == 0)
                    {
                        break;
                    }

                    read += current;
                }

                if (read <= 0)
                {
                    break;
                }

                var chunk = new byte[read];
                Buffer.BlockCopy(buffer, 0, chunk, 0, read);
                using var content = new ByteArrayContent(chunk);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                content.Headers.ContentRange = new ContentRangeHeaderValue(offset, offset + read - 1, info.Length);

                using var request = new HttpRequestMessage(HttpMethod.Put, session.UploadUrl) { Content = content };
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                offset += read;
                progress?.Report(new TransferProgress(offset, info.Length));

                if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created)
                {
                    return await DeserializeAsync<DriveItem>(response, cancellationToken);
                }

                if (response.StatusCode != HttpStatusCode.Accepted)
                {
                    await EnsureSuccessAsync(response, cancellationToken);
                }
            }

            throw new GraphException(HttpStatusCode.BadRequest, "upload_incomplete", "上传未完成，请重试。");
        }
        catch
        {
            try
            {
                using var cancel = new HttpRequestMessage(HttpMethod.Delete, session.UploadUrl);
                using var response = await _http.SendAsync(cancel, cancellationToken);
            }
            catch
            {
                // The upload session will expire on its own.
            }

            throw;
        }
    }

    private async Task<IReadOnlyList<T>> GetPagedAsync<T>(string path, CancellationToken cancellationToken)
    {
        var result = new List<T>();
        var next = path;
        var pages = 0;

        while (!string.IsNullOrWhiteSpace(next) && pages++ < 20)
        {
            var page = await GetJsonAsync<GraphPage<T>>(next, cancellationToken);
            result.AddRange(page.Value);
            next = page.NextLink;
        }

        return result;
    }

    private async Task<T> GetJsonAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, Resolve(path));
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await DeserializeAsync<T>(response, cancellationToken);
    }

    private async Task<T> SendJsonAsync<T>(
        HttpMethod method,
        string path,
        object payload,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        using var response = await SendAsync(
            () =>
            {
                var request = new HttpRequestMessage(method, Resolve(path));
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                request.Content = new ByteArrayContent(json);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await DeserializeAsync<T>(response, cancellationToken);
    }

    private async Task<HttpResponseMessage> SendAsync(
        Func<HttpRequestMessage> requestFactory,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken)
    {
        var refreshed = false;
        for (var attempt = 0; ; attempt++)
        {
            using var request = requestFactory();
            var token = await _auth.GetAccessTokenAsync(cancellationToken);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var response = await _http.SendAsync(request, completionOption, cancellationToken);

            if (response.StatusCode == HttpStatusCode.Unauthorized && !refreshed)
            {
                response.Dispose();
                refreshed = true;
                await _auth.ForceRefreshAsync(cancellationToken);
                continue;
            }

            var transient = response.StatusCode == HttpStatusCode.TooManyRequests
                            || (int)response.StatusCode >= 500;
            if (transient && attempt < 2)
            {
                var delay = GetRetryDelay(response, attempt);
                response.Dispose();
                await Task.Delay(delay, cancellationToken);
                continue;
            }

            return response;
        }
    }

    private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return delta > TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : delta;
        }

        if (response.Headers.RetryAfter?.Date is { } date)
        {
            var delay = date - DateTimeOffset.UtcNow;
            return delay > TimeSpan.Zero && delay < TimeSpan.FromSeconds(10) ? delay : TimeSpan.FromSeconds(2);
        }

        return TimeSpan.FromMilliseconds(500 * Math.Pow(2, attempt));
    }

    private async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        string? code = null;
        var message = body;

        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out var error))
            {
                if (error.TryGetProperty("code", out var codeValue))
                {
                    code = codeValue.GetString();
                }

                if (error.TryGetProperty("message", out var messageValue))
                {
                    message = messageValue.GetString() ?? body;
                }
            }
        }
        catch (JsonException)
        {
            // Keep the raw response body.
        }

        throw new GraphException(response.StatusCode, code, message);
    }

    private static async Task<T> DeserializeAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var result = await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken);
        if (result is null)
        {
            throw new GraphException(response.StatusCode, "empty_response", "Microsoft Graph 返回了空响应。");
        }

        return result;
    }

    private static string Resolve(string path)
    {
        return path.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
               || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? path
            : "/v1.0" + (path.StartsWith('/') ? path : "/" + path);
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
            // Best effort cleanup of a partial download.
        }
    }

    private sealed class UploadSession
    {
        [JsonPropertyName("uploadUrl")]
        public string? UploadUrl { get; set; }
    }

    private sealed class ShareLinkResponse
    {
        [JsonPropertyName("link")]
        public ShareLink? Link { get; set; }
    }

    private sealed class ShareLink
    {
        [JsonPropertyName("webUrl")]
        public string? WebUrl { get; set; }
    }
}