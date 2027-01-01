using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Photos;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Utilities;

namespace BetterOneDrive.Core.Web;

/// <summary>
/// Native file client for Microsoft's OneDrive web API. It uses the access token that the
/// official OneDrive page stores in the authenticated WebView2 profile. The UI is native; the
/// embedded browser is used only to sign in and refresh that web session.
/// </summary>
public sealed class OneDriveWebClient : IOneDriveClient, IOneDrivePreviewSource, IOneDrivePhotoSource, IOneDriveTextWriter
{
    public const long SimpleUploadLimit = 4L * 1024 * 1024;
    private const string ApiBase = "https://onedrive.live.com/_api/v2.0/";
    private const int UploadChunkSize = 10 * 320 * 1024;
    private const int MaxChunkRetries = 2;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http;
    private readonly IWebAccessTokenProvider _auth;
    private readonly TransferStateStore? _transferState;

    public int BandwidthLimitKBps { get; set; }

    public OneDriveWebClient(
        IWebAccessTokenProvider auth,
        HttpClient? httpClient = null,
        TransferStateStore? transferState = null)
    {
        _auth = auth;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        _transferState = transferState;
        _http.BaseAddress ??= new Uri(ApiBase);
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BetterOneDrive", "1.0.0"));
    }

    public Task<DriveSummary> GetDriveAsync(CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<DriveSummary>("/drive", cancellationToken);
    }

    public Task<StorageQuota> GetStorageQuotaAsync(CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<StorageQuota>("/drive/quota", cancellationToken);
    }

    public Task<IReadOnlyList<DriveItem>> GetChildrenAsync(
        string folderPath,
        CancellationToken cancellationToken = default)
    {
        return GetPagedAsync<DriveItem>(
            OneDriveWebPaths.Children(folderPath),
            cancellationToken);
    }

    /// <summary>
    /// Fetches one page below /drive/root for the recursive photo index. Unlike
    /// GetChildrenAsync this exposes @odata.nextLink so a page checkpoint can be resumed.
    /// </summary>
    public async Task<DriveItemPage> GetPhotoChildrenPageAsync(
        string folderPath,
        string? nextLink,
        CancellationToken cancellationToken = default)
    {
        var next = string.IsNullOrWhiteSpace(nextLink)
            ? Resolve(OneDriveWebPaths.Children(folderPath))
            : Resolve(nextLink);
        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Get, next),
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        var data = await response.Content.ReadFromJsonAsync<GraphPage<DriveItem>>(JsonOptions, cancellationToken)
            .ConfigureAwait(false);
        if (data is null)
        {
            throw new GraphException(HttpStatusCode.BadGateway, "empty_response", "OneDrive 返回了空响应。");
        }

        return new DriveItemPage
        {
            Value = data.Value,
            NextLink = string.IsNullOrWhiteSpace(data.NextLink) ? null : Resolve(data.NextLink).ToString()
        };
    }

    public Task<DriveItem> GetPhotoRootAsync(CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<DriveItem>("/drive/root", cancellationToken);
    }

    public Task<DriveItem> GetItemAsync(string itemId, CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<DriveItem>(OneDriveWebPaths.Item(itemId), cancellationToken);
    }

    public Task<IReadOnlyList<DriveItem>> GetRecentAsync(CancellationToken cancellationToken = default)
    {
        return GetPagedAsync<DriveItem>("/drive/recent?$top=100", cancellationToken);
    }

    public Task<IReadOnlyList<DriveItem>> GetSharedWithMeAsync(CancellationToken cancellationToken = default)
    {
        return GetPagedAsync<DriveItem>("/drive/sharedWithMe?$top=100", cancellationToken);
    }

    public Task<IReadOnlyList<DriveItem>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Task.FromResult<IReadOnlyList<DriveItem>>([]);
        }

        var escaped = Uri.EscapeDataString(query.Trim());
        return GetPagedAsync<DriveItem>($"/drive/root/search(q='{escaped}')", cancellationToken);
    }

    public async Task<IReadOnlyList<DriveItem>> GetRecycleBinAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await GetPagedAsync<DriveItem>("/drive/recycleBin/items?$top=100", cancellationToken)
                .ConfigureAwait(false);
        }
        catch (GraphException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return await GetPagedAsync<DriveItem>("/drive/recycledItems?$top=100", cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task RestoreFromRecycleBinAsync(
        string itemId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await SendEmptyAsync(
                HttpMethod.Post,
                $"/drive/recycleBin/items/{Uri.EscapeDataString(itemId)}/restore",
                cancellationToken).ConfigureAwait(false);
        }
        catch (GraphException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            await SendEmptyAsync(
                HttpMethod.Post,
                $"/drive/items/{Uri.EscapeDataString(itemId)}/restore",
                cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task DeletePermanentlyAsync(
        string itemId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await SendEmptyAsync(
                HttpMethod.Delete,
                $"/drive/recycleBin/items/{Uri.EscapeDataString(itemId)}",
                cancellationToken).ConfigureAwait(false);
        }
        catch (GraphException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            await SendEmptyAsync(
                HttpMethod.Post,
                $"/drive/items/{Uri.EscapeDataString(itemId)}/permanentDelete",
                cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task EmptyRecycleBinAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await SendEmptyAsync(HttpMethod.Delete, "/drive/recycleBin/items", cancellationToken)
                .ConfigureAwait(false);
        }
        catch (GraphException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            throw new GraphException(
                ex.StatusCode,
                "recycle_bin_unavailable",
                "当前 OneDrive 网页接口不支持原生清空回收站，请在 OneDrive 网页中操作。");
        }
    }

    public async Task<ShareLink> CreateShareLinkAsync(
        string itemId,
        string type,
        string scope,
        DateTimeOffset? expiration = null,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["type"] = string.IsNullOrWhiteSpace(type) ? "view" : type,
            ["scope"] = string.IsNullOrWhiteSpace(scope) ? "anonymous" : scope
        };
        if (expiration is { } expires)
        {
            payload["expirationDateTime"] = expires.ToUniversalTime().ToString("O");
        }

        if (!string.IsNullOrWhiteSpace(password))
        {
            payload["password"] = password;
        }

        return await SendJsonAsync<ShareLink>(
            HttpMethod.Post,
            $"/drive/items/{Uri.EscapeDataString(itemId)}/createLink",
            payload,
            cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<DrivePermission>> GetPermissionsAsync(
        string itemId,
        CancellationToken cancellationToken = default)
    {
        return GetPagedAsync<DrivePermission>(
            $"/drive/items/{Uri.EscapeDataString(itemId)}/permissions",
            cancellationToken);
    }

    public Task RemovePermissionAsync(
        string itemId,
        string permissionId,
        CancellationToken cancellationToken = default)
    {
        return SendEmptyAsync(
            HttpMethod.Delete,
            $"/drive/items/{Uri.EscapeDataString(itemId)}/permissions/{Uri.EscapeDataString(permissionId)}",
            cancellationToken);
    }

    public Task<IReadOnlyList<FileVersion>> GetVersionsAsync(
        string itemId,
        CancellationToken cancellationToken = default)
    {
        return GetPagedAsync<FileVersion>(
            $"/drive/items/{Uri.EscapeDataString(itemId)}/versions",
            cancellationToken);
    }

    public Task RestoreVersionAsync(
        string itemId,
        string versionId,
        CancellationToken cancellationToken = default)
    {
        return SendEmptyAsync(
            HttpMethod.Post,
            $"/drive/items/{Uri.EscapeDataString(itemId)}/versions/{Uri.EscapeDataString(versionId)}/restore",
            cancellationToken);
    }

    public async Task<byte[]?> GetThumbnailAsync(
        string itemId,
        string size = "medium",
        CancellationToken cancellationToken = default)
    {
        var normalizedSize = size is "small" or "medium" or "large" ? size : "medium";
        using var response = await SendAsync(
            () => new HttpRequestMessage(
                HttpMethod.Get,
                Resolve($"/drive/items/{Uri.EscapeDataString(itemId)}/thumbnails/0/{normalizedSize}/content")),
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<DriveItem> CreateFolderAsync(
        string parentPath,
        string name,
        CancellationToken cancellationToken = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["folder"] = new Dictionary<string, object>()
        };

        return await SendJsonAsync<DriveItem>(
            HttpMethod.Post,
            OneDriveWebPaths.Children(parentPath),
            payload,
            cancellationToken);
    }

    public async Task<DriveItem> RenameAsync(
        string itemId,
        string newName,
        CancellationToken cancellationToken = default)
    {
        return await SendJsonAsync<DriveItem>(
            HttpMethod.Patch,
            OneDriveWebPaths.Item(itemId),
            new Dictionary<string, object?> { ["name"] = newName },
            cancellationToken);
    }

    public async Task DeleteAsync(string itemId, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Delete, Resolve(OneDriveWebPaths.Item(itemId))),
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task MoveAsync(string itemId, string targetFolderPath, CancellationToken cancellationToken = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["parentReference"] = new Dictionary<string, object?>
            {
                ["path"] = OneDriveWebPaths.ParentReferencePath(targetFolderPath)
            }
        };
        await SendJsonAsync<DriveItem>(HttpMethod.Patch, OneDriveWebPaths.Item(itemId), payload, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task CopyAsync(string itemId, string targetFolderPath, CancellationToken cancellationToken = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["parentReference"] = new Dictionary<string, object?>
            {
                ["path"] = OneDriveWebPaths.ParentReferencePath(targetFolderPath)
            },
            ["@microsoft.graph.conflictBehavior"] = "rename"
        };
        using var response = await SendAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, Resolve($"/drive/items/{Uri.EscapeDataString(itemId)}/copy"));
                request.Content = JsonContent.Create(payload, options: JsonOptions);
                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }
    public async Task<string?> GetDownloadUrlAsync(
        string itemId,
        CancellationToken cancellationToken = default)
    {
        var item = await GetJsonAsync<DriveItem>(
            OneDriveWebPaths.Item(itemId),
            cancellationToken).ConfigureAwait(false);
        return item.WebDownloadUrl ?? item.DownloadUrl;
    }

    public async Task<PreviewRangeResponse> OpenRangeAsync(
        string itemId,
        long? from,
        long? to,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(
            () =>
            {
                var request = new HttpRequestMessage(
                    HttpMethod.Get,
                    Resolve(OneDriveWebPaths.ItemContent(itemId)));
                if (from.HasValue || to.HasValue)
                {
                    request.Headers.Range = new RangeHeaderValue(from, to);
                }

                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        try
        {
            await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
            var content = await response.Content.ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);
            var range = response.Content.Headers.ContentRange;
            return new PreviewRangeResponse
            {
                Response = response,
                Content = content,
                TotalLength = range?.Length ?? response.Content.Headers.ContentLength,
                RangeStart = range?.From,
                RangeEnd = range?.To,
                ContentType = response.Content.Headers.ContentType?.MediaType
            };
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    /// <summary>Replaces the content of an existing text item (used by the editable text preview).</summary>
    public async Task UpdateTextItemAsync(string itemId, string content, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(
            () =>
            {
                var request = new HttpRequestMessage(
                    HttpMethod.Put,
                    Resolve(OneDriveWebPaths.ItemContent(itemId)))
                {
                    Content = new StringContent(content ?? string.Empty, System.Text.Encoding.UTF8, "text/plain")
                };
                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }
    public async Task UploadAsync(
        string localPath,
        string remotePath,
        IProgress<TransferProgress>? progress = null,
        PauseController? pause = null,
        CancellationToken cancellationToken = default)
    {
        var file = new FileInfo(localPath);
        if (!file.Exists)
        {
            throw new FileNotFoundException("要上传的本地文件不存在。", localPath);
        }

        var size = file.Length;
        progress?.Report(new TransferProgress(0, size));

        string? remoteSha1;
        if (size <= SimpleUploadLimit)
        {
            remoteSha1 = await UploadSmallFileAsync(localPath, remotePath, size, progress, pause, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            remoteSha1 = await UploadLargeFileAsync(localPath, remotePath, size, progress, pause, cancellationToken)
                .ConfigureAwait(false);
        }

        bool? verified = null;
        if (!string.IsNullOrWhiteSpace(remoteSha1))
        {
            progress?.Report(new TransferProgress(size, size, TransferPhase.Verifying));
            var localSha1 = await FileHash.ComputeSha1HexAsync(localPath, cancellationToken).ConfigureAwait(false);
            if (!FileHash.Matches(remoteSha1, localSha1))
            {
                throw new TransferVerificationException(
                    "上传完成，但 OneDrive 返回的文件哈希与本地文件不一致。请重试或检查文件是否在传输期间被修改。");
            }

            verified = true;
        }

        progress?.Report(new TransferProgress(
            size,
            size,
            TransferPhase.Completed,
            verified,
            verified == true ? "哈希校验通过" : "远端未返回哈希，未校验"));
    }

    public async Task DownloadAsync(
        string itemId,
        string localPath,
        IProgress<TransferProgress>? progress = null,
        PauseController? pause = null,
        CancellationToken cancellationToken = default)
    {
        var item = await GetItemAsync(itemId, cancellationToken).ConfigureAwait(false);
        var directUrl = item.WebDownloadUrl ?? item.DownloadUrl;
        var expectedSize = item.Size > 0 ? item.Size : (long?)null;
        var directory = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var partPath = localPath + ".bod-part";
        var store = _transferState;
        var checkpoint = store?.GetDownload(localPath);
        long existing = 0;
        if (checkpoint is not null
            && string.Equals(checkpoint.ItemId, itemId, StringComparison.Ordinal)
            && (expectedSize is null || checkpoint.TotalBytes == expectedSize.Value)
            && string.Equals(checkpoint.ETag ?? string.Empty, item.ETag ?? string.Empty, StringComparison.Ordinal)
            && File.Exists(partPath))
        {
            existing = new FileInfo(partPath).Length;
            if (expectedSize is { } expected && existing > expected)
            {
                existing = 0;
                TryDelete(partPath);
            }
        }
        else if (File.Exists(partPath))
        {
            TryDelete(partPath);
        }

        // Save the checkpoint before transferring so a crash mid-stream can still resume from
        // the partial bytes already written to disk.
        store?.SaveDownload(new DownloadCheckpoint
        {
            Destination = localPath,
            ItemId = itemId,
            ETag = item.ETag,
            TotalBytes = expectedSize ?? 0,
            PartialPath = partPath,
            UpdatedAt = DateTimeOffset.UtcNow
        });

        long finalTotal = 0;
        long? knownTotal = expectedSize;
        for (var restart = 0; ; restart++)
        {
            HttpResponseMessage? response = null;
            try
            {
                response = await OpenDownloadResponseAsync(itemId, directUrl, existing, cancellationToken)
                    .ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existing > 0 && restart == 0)
                {
                    response.Dispose();
                    response = null;
                    existing = 0;
                    TryDelete(partPath);
                    continue;
                }

                await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
                var contentRange = response.Content.Headers.ContentRange;
                if (existing > 0 && response.StatusCode == HttpStatusCode.OK)
                {
                    // The server ignored the Range header; start over instead of corrupting the file.
                    existing = 0;
                }
                else if (existing > 0
                         && response.StatusCode == HttpStatusCode.PartialContent
                         && contentRange?.From is { } rangeFrom
                         && rangeFrom != existing)
                {
                    throw new IOException("服务器返回的下载范围与本地已下载部分不一致，请重试。");
                }

                knownTotal = contentRange?.Length ?? response.Content.Headers.ContentLength ?? expectedSize;
                await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using (var output = new FileStream(
                    partPath,
                    existing > 0 ? FileMode.Append : FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    81920,
                    FileOptions.Asynchronous))
                {
                    var buffer = new byte[81920];
                    long sessionBytes = 0;
                    long written = existing;
                    var throttle = System.Diagnostics.Stopwatch.StartNew();
                    int read;
                    while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        if (pause is not null)
                        {
                            await pause.WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
                        }

                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        sessionBytes += read;
                        written += read;
                        progress?.Report(new TransferProgress(written, knownTotal ?? expectedSize));
                        await ThrottleAsync(sessionBytes, throttle, cancellationToken).ConfigureAwait(false);
                    }

                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                    finalTotal = written;
                }
            }
            catch (Exception ex) when (ex is not TransferVerificationException)
            {
                // Keep the partial bytes and checkpoint so the next attempt (even after an app
                // restart) continues with an HTTP Range request instead of downloading again.
                if (File.Exists(partPath))
                {
                    store?.SaveDownload(new DownloadCheckpoint
                    {
                        Destination = localPath,
                        ItemId = itemId,
                        ETag = item.ETag,
                        TotalBytes = expectedSize ?? 0,
                        PartialPath = partPath,
                        UpdatedAt = DateTimeOffset.UtcNow
                    });
                }

                throw;
            }
            finally
            {
                response?.Dispose();
            }

            break;
        }

        if (knownTotal is { } totalBytes && finalTotal != totalBytes)
        {
            throw new IOException($"下载不完整：已收到 {finalTotal} 字节，应为 {totalBytes} 字节。已保留进度，可重试继续。");
        }

        progress?.Report(new TransferProgress(finalTotal, knownTotal ?? finalTotal, TransferPhase.Verifying));
        bool? verified = null;
        var remoteSha1 = item.File?.Hashes?.Sha1Hash;
        if (!string.IsNullOrWhiteSpace(remoteSha1))
        {
            var localSha1 = await FileHash.ComputeSha1HexAsync(partPath, cancellationToken).ConfigureAwait(false);
            if (!FileHash.Matches(remoteSha1, localSha1))
            {
                TryDelete(partPath);
                store?.RemoveDownload(localPath);
                throw new TransferVerificationException(
                    "下载校验失败：文件内容与 OneDrive 的 SHA-1 哈希不一致，已丢弃损坏的下载。");
            }

            verified = true;
        }

        File.Move(partPath, localPath, true);
        store?.RemoveDownload(localPath);
        progress?.Report(new TransferProgress(
            finalTotal,
            knownTotal ?? finalTotal,
            TransferPhase.Completed,
            verified,
            verified == true ? "哈希校验通过" : "远端未返回哈希，未校验"));
    }

    private async Task<HttpResponseMessage> OpenDownloadResponseAsync(
        string itemId,
        string? directUrl,
        long rangeFrom,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(directUrl))
        {
            using var directRequest = new HttpRequestMessage(HttpMethod.Get, directUrl);
            if (rangeFrom > 0)
            {
                directRequest.Headers.Range = new RangeHeaderValue(rangeFrom, null);
            }

            var direct = await _http.SendAsync(
                directRequest,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            if (direct.IsSuccessStatusCode)
            {
                return direct;
            }

            if (direct.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                return direct;
            }

            direct.Dispose();
        }

        return await SendAsync(
            () =>
            {
                var request = new HttpRequestMessage(
                    HttpMethod.Get,
                    Resolve(OneDriveWebPaths.ItemContent(itemId)));
                if (rangeFrom > 0)
                {
                    request.Headers.Range = new RangeHeaderValue(rangeFrom, null);
                }

                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
    }
    private async Task<string?> UploadSmallFileAsync(
        string localPath,
        string remotePath,
        long size,
        IProgress<TransferProgress>? progress,
        PauseController? pause,
        CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            () =>
            {
                var stream = File.OpenRead(localPath);
                var content = new ProgressStreamContent(stream, size, progress, pause, BandwidthLimitKBps);
                var request = new HttpRequestMessage(
                    HttpMethod.Put,
                    Resolve(OneDriveWebPaths.Content(remotePath)))
                {
                    Content = content
                };
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return await TryReadRemoteSha1Async(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string?> UploadLargeFileAsync(
        string localPath,
        string remotePath,
        long size,
        IProgress<TransferProgress>? progress,
        PauseController? pause,
        CancellationToken cancellationToken)
    {
        var fileInfo = new FileInfo(localPath);
        var lastWriteTicks = fileInfo.LastWriteTimeUtc.Ticks;
        var store = _transferState;
        Uri? uploadUri = null;
        long offset = 0;

        if (store?.GetUpload(localPath, remotePath, size, lastWriteTicks) is { } saved
            && Uri.TryCreate(saved.UploadUrl, UriKind.Absolute, out var savedUri)
            && savedUri.Scheme == Uri.UriSchemeHttps
            && IsAllowedMicrosoftHost(savedUri.Host))
        {
            var status = await TryQueryUploadStatusAsync(savedUri, cancellationToken).ConfigureAwait(false);
            if (status is { } resumeStatus && resumeStatus.NextOffset <= size)
            {
                uploadUri = savedUri;
                offset = resumeStatus.NextOffset;
            }
        }

        if (uploadUri is null)
        {
            var sessionPayload = new Dictionary<string, object?>
            {
                ["item"] = new Dictionary<string, object?>
                {
                    ["@microsoft.graph.conflictBehavior"] = "replace"
                }
            };

            var session = await SendJsonAsync<UploadSessionResponse>(
                HttpMethod.Post,
                OneDriveWebPaths.UploadSession(remotePath),
                sessionPayload,
                cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(session.UploadUrl)
                || !Uri.TryCreate(session.UploadUrl, UriKind.Absolute, out var createdUri)
                || createdUri.Scheme != Uri.UriSchemeHttps
                || !IsAllowedMicrosoftHost(createdUri.Host))
            {
                throw new GraphException(
                    HttpStatusCode.BadGateway,
                    "invalid_upload_url",
                    "OneDrive 没有返回安全的文件上传地址。");
            }

            uploadUri = createdUri;
            offset = 0;
            store?.SaveUpload(new UploadCheckpoint
            {
                LocalPath = localPath,
                RemotePath = remotePath,
                Size = size,
                LastWriteTimeUtcTicks = lastWriteTicks,
                UploadUrl = session.UploadUrl,
                UpdatedAt = DateTimeOffset.UtcNow,
                ExpiresAt = session.ExpirationDateTime
            });
        }

        if (offset > 0)
        {
            progress?.Report(new TransferProgress(offset, size, TransferPhase.Transferring, null, "从上次中断处继续上传"));
        }

        string? remoteSha1 = null;
        var buffer = new byte[UploadChunkSize];
        var throttle = System.Diagnostics.Stopwatch.StartNew();
        long sessionBytes = 0;
        await using var file = new FileStream(
            localPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81920,
            FileOptions.Asynchronous);

        while (offset < size)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (pause is not null)
            {
                await pause.WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
            }

            var chunkSize = (int)Math.Min(UploadChunkSize, size - offset);
            file.Seek(offset, SeekOrigin.Begin);
            await file.ReadExactlyAsync(buffer.AsMemory(0, chunkSize), cancellationToken).ConfigureAwait(false);

            using var response = await PutUploadChunkAsync(uploadUri, buffer, chunkSize, offset, size, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                var status = await TryQueryUploadStatusAsync(uploadUri, cancellationToken).ConfigureAwait(false);
                if (status is { } realign && realign.NextOffset != offset && realign.NextOffset <= size)
                {
                    offset = realign.NextOffset;
                    continue;
                }
            }

            if (!response.IsSuccessStatusCode)
            {
                await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
            }

            if (offset + chunkSize >= size)
            {
                remoteSha1 = await TryReadRemoteSha1Async(response, cancellationToken).ConfigureAwait(false);
            }

            offset += chunkSize;
            sessionBytes += chunkSize;
            progress?.Report(new TransferProgress(offset, size));
            await ThrottleAsync(sessionBytes, throttle, cancellationToken).ConfigureAwait(false);
        }

        store?.RemoveUpload(localPath, remotePath);
        return remoteSha1;
    }

    private async Task<HttpResponseMessage> PutUploadChunkAsync(
        Uri uploadUri,
        byte[] buffer,
        int chunkSize,
        long offset,
        long size,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Put, uploadUri);
                request.Content = new ByteArrayContent(buffer, 0, chunkSize);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                request.Content.Headers.ContentRange = new ContentRangeHeaderValue(
                    offset,
                    offset + chunkSize - 1,
                    size);
                response = await _http.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException or IOException)
                                       && !cancellationToken.IsCancellationRequested
                                       && attempt < MaxChunkRetries)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500 * Math.Pow(2, attempt)), cancellationToken)
                    .ConfigureAwait(false);
                continue;
            }

            var transient = response.StatusCode == HttpStatusCode.TooManyRequests
                            || (int)response.StatusCode >= 500;
            if (transient && attempt < MaxChunkRetries)
            {
                var delay = GetRetryDelay(response, attempt);
                response.Dispose();
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                continue;
            }

            return response;
        }
    }

    private async Task<UploadStatus?> TryQueryUploadStatusAsync(Uri uploadUri, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync(
                uploadUri,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var status = await response.Content
                .ReadFromJsonAsync<UploadSessionStatus>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);
            if (status?.NextExpectedRanges is not { Count: > 0 })
            {
                return null;
            }

            var range = status.NextExpectedRanges[0];
            var dash = range.IndexOf('-');
            var startText = dash >= 0 ? range[..dash] : range;
            return long.TryParse(startText, out var next) && next >= 0 ? new UploadStatus(next) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException
                                       or IOException or NotSupportedException)
        {
            return null;
        }
    }

    private static async Task<string?> TryReadRemoteSha1Async(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(body))
            {
                return null;
            }

            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("file", out var fileElement)
                && fileElement.ValueKind == JsonValueKind.Object
                && fileElement.TryGetProperty("hashes", out var hashes)
                && hashes.ValueKind == JsonValueKind.Object
                && hashes.TryGetProperty("sha1Hash", out var sha1)
                && sha1.ValueKind == JsonValueKind.String)
            {
                return sha1.GetString();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
        {
            // A response without a parseable hash simply skips verification.
        }

        return null;
    }

    private sealed record UploadStatus(long NextOffset);

    private sealed class UploadSessionStatus
    {
        [System.Text.Json.Serialization.JsonPropertyName("nextExpectedRanges")]
        public List<string>? NextExpectedRanges { get; set; }
    }

    private async Task SendEmptyAsync(
        HttpMethod method,
        string path,
        CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            () => new HttpRequestMessage(method, Resolve(path)),
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }
    private async Task<T> GetJsonAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Get, Resolve(path)),
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        var result = await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
            .ConfigureAwait(false);
        if (result is null)
        {
            throw new GraphException(HttpStatusCode.BadGateway, "empty_response", "OneDrive 返回了空响应。");
        }

        return result;
    }

    private async Task<IReadOnlyList<T>> GetPagedAsync<T>(
        string path,
        CancellationToken cancellationToken)
    {
        var results = new List<T>();
        var next = Resolve(path);
        for (var page = 0; next is not null && page < 100; page++)
        {
            using var response = await SendAsync(
                () => new HttpRequestMessage(HttpMethod.Get, next),
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
            var data = await response.Content.ReadFromJsonAsync<GraphPage<T>>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);
            if (data is null)
            {
                throw new GraphException(HttpStatusCode.BadGateway, "empty_response", "OneDrive 返回了空响应。");
            }

            results.AddRange(data.Value);
            next = string.IsNullOrWhiteSpace(data.NextLink) ? null : Resolve(data.NextLink);
        }

        return results;
    }

    private async Task<T> SendJsonAsync<T>(
        HttpMethod method,
        string path,
        object payload,
        CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            () =>
            {
                var request = new HttpRequestMessage(method, Resolve(path));
                request.Content = JsonContent.Create(payload, options: JsonOptions);
                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        var result = await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
            .ConfigureAwait(false);
        if (result is null)
        {
            throw new GraphException(HttpStatusCode.BadGateway, "empty_response", "OneDrive 返回了空响应。");
        }

        return result;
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
            var uri = request.RequestUri ?? throw new InvalidOperationException("请求地址为空。");
            if (!IsAllowedMicrosoftHost(uri.Host))
            {
                throw new GraphException(
                    HttpStatusCode.BadGateway,
                    "unsafe_endpoint",
                    "OneDrive 返回了非 Microsoft 地址，已拒绝发送访问令牌。");
            }

            var session = await _auth.GetSessionAsync(false, cancellationToken).ConfigureAwait(false);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            if (IsOneDriveCookieHost(uri.Host))
            {
                request.Headers.TryAddWithoutValidation("Cookie", session.CookieHeader);
            }

            var response = await _http.SendAsync(request, completionOption, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.Unauthorized && !refreshed)
            {
                response.Dispose();
                refreshed = true;
                await _auth.GetSessionAsync(true, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var transient = response.StatusCode == HttpStatusCode.TooManyRequests
                            || (int)response.StatusCode >= 500;
            if (transient && attempt < 2)
            {
                var delay = GetRetryDelay(response, attempt);
                response.Dispose();
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                continue;
            }

            return response;
        }
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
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

        throw new GraphException(response.StatusCode, code, message, ReadRetryAfter(response));
    }

    private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
    {
        if (ReadRetryAfter(response) is { } retry)
        {
            return retry > TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : retry;
        }

        return TimeSpan.FromMilliseconds(500 * Math.Pow(2, attempt));
    }

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        }

        if (response.Headers.RetryAfter?.Date is { } date)
        {
            var delay = date - DateTimeOffset.UtcNow;
            return delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
        }

        return null;
    }

    private Uri Resolve(string path)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var absolute))
        {
            return absolute;
        }

        return new Uri(_http.BaseAddress!, path.TrimStart('/'));
    }

    private static bool IsOneDriveCookieHost(string host)
    {
        return host.Equals("onedrive.live.com", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".onedrive.live.com", StringComparison.OrdinalIgnoreCase);
    }
    private static bool IsAllowedMicrosoftHost(string host)
    {
        return host.Equals("onedrive.live.com", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".onedrive.live.com", StringComparison.OrdinalIgnoreCase)
               || host.Equals("my.microsoftpersonalcontent.com", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".microsoftpersonalcontent.com", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".sharepoint.com", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".sharepoint.cn", StringComparison.OrdinalIgnoreCase);
    }

    private async Task ThrottleAsync(
        long transferredBytes,
        System.Diagnostics.Stopwatch stopwatch,
        CancellationToken cancellationToken)
    {
        await ThrottleAsync(transferredBytes, stopwatch, BandwidthLimitKBps, cancellationToken).ConfigureAwait(false);
    }

    private static async Task ThrottleAsync(
        long transferredBytes,
        System.Diagnostics.Stopwatch stopwatch,
        int bandwidthLimitKBps,
        CancellationToken cancellationToken)
    {
        if (bandwidthLimitKBps <= 0 || transferredBytes <= 0)
        {
            return;
        }

        var bytesPerSecond = bandwidthLimitKBps * 1024d;
        var expected = TimeSpan.FromSeconds(transferredBytes / bytesPerSecond);
        var delay = expected - stopwatch.Elapsed;
        if (delay > TimeSpan.FromMilliseconds(5))
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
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

    private void TryCancelUpload(string? uploadUrl)
    {
        if (string.IsNullOrWhiteSpace(uploadUrl))
        {
            return;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, uploadUrl);
            _ = _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        }
        catch
        {
            // Best effort cleanup of an abandoned upload session.
        }
    }

    private sealed class UploadSessionResponse
    {
        [System.Text.Json.Serialization.JsonPropertyName("uploadUrl")]
        public string? UploadUrl { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("expirationDateTime")]
        public DateTimeOffset? ExpirationDateTime { get; set; }
    }

    private sealed class ProgressStreamContent : HttpContent
    {
        private readonly Stream _stream;
        private readonly long _length;
        private readonly IProgress<TransferProgress>? _progress;
        private readonly PauseController? _pause;
        private readonly int _bandwidthLimitKBps;

        public ProgressStreamContent(
            Stream stream,
            long length,
            IProgress<TransferProgress>? progress,
            PauseController? pause,
            int bandwidthLimitKBps)
        {
            _stream = stream;
            _length = length;
            _progress = progress;
            _pause = pause;
            _bandwidthLimitKBps = bandwidthLimitKBps;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var buffer = new byte[81920];
            long transferred = 0;
            var throttle = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                if (_pause is not null)
                {
                    await _pause.WaitIfPausedAsync(CancellationToken.None).ConfigureAwait(false);
                }

                var read = await _stream.ReadAsync(buffer).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                await stream.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                transferred += read;
                _progress?.Report(new TransferProgress(transferred, _length));
                await ThrottleAsync(transferred, throttle, _bandwidthLimitKBps, CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _length;
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _stream.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
