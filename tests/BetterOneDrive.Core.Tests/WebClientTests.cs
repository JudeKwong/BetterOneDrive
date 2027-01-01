using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Photos;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Web;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class WebClientTests
{
    [Fact]
    public void Paths_AreBuiltForTheOneDriveWebApi()
    {
        Assert.Equal("/drive/root/children", OneDriveWebPaths.Children(string.Empty));
        Assert.Equal(
            "/drive/root:/Documents/Sub%20Folder:/children",
            OneDriveWebPaths.Children("Documents/Sub Folder"));
        Assert.Equal(
            "/drive/root:/a%20b/file%23.txt:/content",
            OneDriveWebPaths.Content("a b/file#.txt"));
        Assert.Equal("a/b", OneDriveWebPaths.Parent("a/b/c.txt"));
        Assert.Equal("c.txt", OneDriveWebPaths.LeafName("a/b/c.txt"));
        Assert.StartsWith("/drive/items/", OneDriveWebPaths.Item("ROOT!1"));
    }

    [Fact]
    public async Task Children_FollowsNextLinkAndSendsBearerAndCookies()
    {
        var requests = new List<HttpRequestMessage>();
        var handler = new StubHandler((request, _) =>
        {
            requests.Add(request);
            if (requests.Count == 1)
            {
                return Json(
                    """
                    {
                      "value": [{ "id": "A", "name": "Alpha", "folder": {} }],
                      "@odata.nextLink": "https://onedrive.live.com/_api/v2.0/drive/root/children?$skiptoken=2"
                    }
                    """);
            }

            return Json(
                """
                { "value": [{ "id": "B", "name": "Beta", "file": { "mimeType": "text/plain" } }] }
                """);
        });

        var client = CreateClient(handler);
        var items = await client.GetChildrenAsync(string.Empty, TestContext.Current.CancellationToken);

        Assert.Equal(2, items.Count);
        Assert.Equal("Alpha", items[0].Name);
        Assert.Equal("Beta", items[1].Name);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, request =>
        {
            Assert.Equal("Bearer test-token", request.Headers.Authorization?.ToString());
            Assert.Contains("FedAuth=secret", request.Headers.GetValues("Cookie").Single());
        });
    }

    [Fact]
    public async Task Unauthorized_RefreshesOnceAndRetries()
    {
        var calls = 0;
        var provider = new FakeTokenProvider();
        var handler = new StubHandler((_, _) =>
        {
            calls++;
            if (calls == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            return Json("""{ "id": "drive", "driveType": "personal" }""");
        });

        var client = new OneDriveWebClient(provider, new HttpClient(handler));
        var drive = await client.GetDriveAsync(TestContext.Current.CancellationToken);

        Assert.Equal("drive", drive.Id);
        Assert.Equal(1, provider.ForceRefreshCount);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task OpenRange_SendsRangeAndReturnsMetadata()
    {
        HttpRequestMessage? captured = null;
        var handler = new StubHandler((request, _) =>
        {
            captured = request;
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("hello"))
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(10, 14, 100);
            return response;
        });

        var client = CreateClient(handler);
        using var range = await client.OpenRangeAsync(
            "file",
            10,
            14,
            TestContext.Current.CancellationToken);
        using var reader = new StreamReader(range.Content);

        Assert.Equal("bytes=10-14", captured?.Headers.Range?.ToString());
        Assert.Equal(100, range.TotalLength);
        Assert.Equal(10, range.RangeStart);
        Assert.Equal(14, range.RangeEnd);
        Assert.Equal("text/plain", range.ContentType);
        Assert.Equal("hello", await reader.ReadToEndAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PhotoChildrenPage_ReturnsAbsoluteNextLinkAndCanResumeFromIt()
    {
        var requests = new List<HttpRequestMessage>();
        var handler = new StubHandler((request, _) =>
        {
            requests.Add(request);
            if (requests.Count == 1)
            {
                return Json(
                    """
                    {
                      "value": [{ "id": "A", "name": "A.jpg", "file": { "mimeType": "image/jpeg" } }],
                      "@odata.nextLink": "https://onedrive.live.com/_api/v2.0/drive/root/children?$skiptoken=2"
                    }
                    """);
            }

            return Json("""{ "value": [{ "id": "B", "name": "B.jpg", "file": { "mimeType": "image/jpeg" } }] }""");
        });

        var client = CreateClient(handler);
        var first = await client.GetPhotoChildrenPageAsync(
            string.Empty,
            null,
            TestContext.Current.CancellationToken);
        Assert.Single(first.Value);
        Assert.Equal(
            "https://onedrive.live.com/_api/v2.0/drive/root/children?$skiptoken=2",
            first.NextLink);
        var second = await client.GetPhotoChildrenPageAsync(
            string.Empty,
            first.NextLink,
            TestContext.Current.CancellationToken);
        Assert.Equal("B", Assert.Single(second.Value).Id);
        Assert.Null(second.NextLink);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, request =>
        {
            Assert.Equal("Bearer test-token", request.Headers.Authorization?.ToString());
            Assert.Contains("FedAuth=secret", request.Headers.GetValues("Cookie").Single());
        });
    }
    [Fact]
    public async Task CreateRenameAndDelete_UseExpectedMethods()
    {
        var requests = new List<(HttpMethod Method, string Path, string? Body)>();
        var handler = new StubHandler(async (request, _) =>
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync();
            requests.Add((request.Method, request.RequestUri!.AbsolutePath, body));
            if (request.Method == HttpMethod.Delete)
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return Json("""{ "id": "item", "name": "Folder" }""");
        });

        var client = CreateClient(handler);
        await client.CreateFolderAsync(string.Empty, "Folder", TestContext.Current.CancellationToken);
        await client.RenameAsync("item", "Renamed", TestContext.Current.CancellationToken);
        await client.DeleteAsync("item", TestContext.Current.CancellationToken);

        Assert.Collection(
            requests,
            request =>
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal("/_api/v2.0/drive/root/children", request.Path);
                Assert.Contains("\"name\":\"Folder\"", request.Body);
            },
            request =>
            {
                Assert.Equal(HttpMethod.Patch, request.Method);
                Assert.EndsWith("/drive/items/item", request.Path);
                Assert.Contains("\"name\":\"Renamed\"", request.Body);
            },
            request =>
            {
                Assert.Equal(HttpMethod.Delete, request.Method);
                Assert.EndsWith("/drive/items/item", request.Path);
            });
    }

    [Fact]
    public async Task UploadSmallFile_PutsContentAndReportsProgress()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bod-web-upload-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "hello.txt");
        await File.WriteAllTextAsync(file, "hello", TestContext.Current.CancellationToken);
        try
        {
            HttpRequestMessage? captured = null;
            string? content = null;
            var handler = new StubHandler(async (request, _) =>
            {
                captured = request;
                content = await request.Content!.ReadAsStringAsync();
                return Json("""{ "id": "new", "name": "hello.txt", "size": 5 }""", HttpStatusCode.Created);
            });

            var progress = new List<TransferProgress>();
            var client = CreateClient(handler);
            await client.UploadAsync(
                file,
                "hello.txt",
                new Progress<TransferProgress>(progress.Add),
                pause: null,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.NotNull(captured);
            Assert.Equal(HttpMethod.Put, captured!.Method);
            Assert.EndsWith("/drive/root:/hello.txt:/content", captured.RequestUri!.AbsolutePath);
            Assert.Equal("hello", content);
            Assert.NotEmpty(progress);
            Assert.Equal(5, progress[^1].Transferred);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Download_WritesTheResponseToTheDestination()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bod-web-download-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var destination = Path.Combine(dir, "file.txt");
        try
        {
            var calls = 0;
            var handler = new StubHandler((request, _) =>
            {
                calls++;
                if (calls == 1)
                {
                    return Json("""{ "id": "file", "name": "file.txt" }""");
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Encoding.UTF8.GetBytes("download-content"))
                };
            });

            var client = CreateClient(handler);
            await client.DownloadAsync(
                "file",
                destination,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal("download-content", await File.ReadAllTextAsync(destination, TestContext.Current.CancellationToken));
            Assert.Equal(2, calls);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
    [Fact]
    public async Task Search_UsesRootSearchEndpoint()
    {
        string? path = null;
        var handler = new StubHandler((request, _) =>
        {
            path = request.RequestUri?.AbsoluteUri;
            return Json("""{ "value": [{ "id": "found", "name": "Report.txt", "file": {} }] }""");
        });

        var client = CreateClient(handler);
        var results = await client.SearchAsync("Annual Report", TestContext.Current.CancellationToken);

        Assert.Single(results);
        Assert.Equal("found", results[0].Id);
        Assert.NotNull(path);
        Assert.Contains("/drive/root/search(q='Annual%20Report')", path);
    }

    [Fact]
    public async Task CreateShareLink_SendsExpirationAndPassword()
    {
        string? body = null;
        var handler = new StubHandler(async (request, _) =>
        {
            body = request.Content is null ? null : await request.Content.ReadAsStringAsync();
            return Json("""{ "id": "perm", "roles": ["read"], "link": { "type": "view", "scope": "anonymous", "webUrl": "https://example.test/share" } }""");
        });

        var client = CreateClient(handler);
        var expiration = new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var link = await client.CreateShareLinkAsync(
            "file id",
            "view",
            "anonymous",
            expiration,
            "pw",
            TestContext.Current.CancellationToken);

        Assert.Equal("https://example.test/share", link.Link?.WebUrl);
        Assert.NotNull(body);
        Assert.Contains("\"expirationDateTime\"", body);
        Assert.Contains("\"password\":\"pw\"", body);
        Assert.Contains("\"scope\":\"anonymous\"", body);
    }

    [Fact]
    public async Task Thumbnail_ReturnsNullWhenUnavailable()
    {
        var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound));

        var client = CreateClient(handler);
        var thumbnail = await client.GetThumbnailAsync("file", "medium", TestContext.Current.CancellationToken);

        Assert.Null(thumbnail);
    }
    [Fact]
    public async Task WebTokenStore_RoundTripsEncryptedSession()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bod-web-token-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new FakePaths(dir);
            var store = new WebTokenStore(paths, new ReverseProtector());
            var session = new WebAuthSession(
                "token-value",
                DateTimeOffset.UtcNow.AddHours(1),
                "FedAuth=cookie-value");

            await store.SaveAsync(session, TestContext.Current.CancellationToken);
            var file = Path.Combine(dir, "session.web");
            Assert.True(File.Exists(file));
            var bytes = await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken);
            Assert.Equal("BODW", Encoding.ASCII.GetString(bytes, 0, 4));

            var loaded = await store.LoadAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(loaded);
            Assert.Equal("token-value", loaded!.AccessToken);
            Assert.Equal("FedAuth=cookie-value", loaded.CookieHeader);

            await store.ClearAsync(TestContext.Current.CancellationToken);
            Assert.Null(await store.LoadAsync(TestContext.Current.CancellationToken));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    private static OneDriveWebClient CreateClient(HttpMessageHandler handler)
    {
        return new OneDriveWebClient(
            new FakeTokenProvider(),
            new HttpClient(handler));
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        return new HttpResponseMessage(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        public StubHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> handler)
            : this((request, _) => Task.FromResult(handler(request, CancellationToken.None)))
        {
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return _handler(request, cancellationToken);
        }
    }

    private sealed class FakeTokenProvider : IWebAccessTokenProvider
    {
        public bool IsSignedIn => true;
        public int ForceRefreshCount { get; private set; }

        public Task<WebAuthSession> GetSessionAsync(
            bool forceRefresh,
            CancellationToken cancellationToken = default)
        {
            if (forceRefresh)
            {
                ForceRefreshCount++;
            }

            return Task.FromResult(new WebAuthSession(
                "test-token",
                DateTimeOffset.UtcNow.AddHours(1),
                "FedAuth=secret"));
        }
    }

    private sealed class FakePaths : IAppPaths
    {
        public FakePaths(string dir)
        {
            DataDirectory = dir;
            CookieFile = Path.Combine(dir, "session.cookies");
        }

        public string DataDirectory { get; }
        public string CookieFile { get; }
    }

    private sealed class ReverseProtector : ITokenProtector
    {
        public bool IsEncrypted => true;
        public byte[] Protect(byte[] plaintext) => plaintext.Reverse().ToArray();
        public byte[] Unprotect(byte[] ciphertext) => ciphertext.Reverse().ToArray();
    }
}
