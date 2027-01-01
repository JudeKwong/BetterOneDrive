using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.Core.Web;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class TransferResumeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Download_ResumesFromPartialFileWithRangeAndVerifiesSha1()
    {
        var dir = NewTempDirectory();
        try
        {
            var destination = Path.Combine(dir, "file.txt");
            var part = destination + ".bod-part";
            var content = Encoding.UTF8.GetBytes("hello world");
            await File.WriteAllBytesAsync(part, content[..5], Token);
            var state = new TransferStateStore(Path.Combine(dir, "state"));
            state.SaveDownload(new DownloadCheckpoint
            {
                Destination = destination,
                ItemId = "file1",
                ETag = "v1",
                TotalBytes = content.Length,
                PartialPath = part,
                UpdatedAt = DateTimeOffset.UtcNow
            });

            string? rangeHeader = null;
            var handler = new StubHandler((request, _) =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("/content", StringComparison.Ordinal))
                {
                    rangeHeader = request.Headers.Range?.ToString();
                    var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
                    {
                        Content = new ByteArrayContent(content[5..])
                    };
                    response.Content.Headers.ContentRange = new ContentRangeHeaderValue(5, content.Length - 1, content.Length);
                    return response;
                }

                return Json($$"""
                    {
                      "id": "file1",
                      "name": "file.txt",
                      "size": {{content.Length}},
                      "eTag": "v1",
                      "file": { "hashes": { "sha1Hash": "{{Convert.ToHexString(SHA1.HashData(content)).ToLowerInvariant()}}" } }
                    }
                    """);
            });

            var progress = new List<TransferProgress>();
            var client = new OneDriveWebClient(new FakeTokenProvider(), new HttpClient(handler), state);
            await client.DownloadAsync("file1", destination, new Progress<TransferProgress>(progress.Add), null, Token);

            Assert.Equal("bytes=5-", rangeHeader);
            Assert.Equal("hello world", await File.ReadAllTextAsync(destination, Token));
            Assert.False(File.Exists(part));
            Assert.Equal(0, state.DownloadCount);
            Assert.Equal(TransferPhase.Completed, progress[^1].Phase);
            Assert.True(progress[^1].Verified);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Download_HashMismatchDiscardsPartialAndThrows()
    {
        var dir = NewTempDirectory();
        try
        {
            var destination = Path.Combine(dir, "file.txt");
            var state = new TransferStateStore(Path.Combine(dir, "state"));
            var handler = new StubHandler((request, _) =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("/content", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(Encoding.UTF8.GetBytes("hello world"))
                    };
                }

                return Json("""
                    {
                      "id": "file1",
                      "name": "file.txt",
                      "size": 11,
                      "eTag": "v1",
                      "file": { "hashes": { "sha1Hash": "0000000000000000000000000000000000000000" } }
                    }
                    """);
            });

            var client = new OneDriveWebClient(new FakeTokenProvider(), new HttpClient(handler), state);
            await Assert.ThrowsAsync<TransferVerificationException>(
                () => client.DownloadAsync("file1", destination, null, null, Token));

            Assert.False(File.Exists(destination));
            Assert.False(File.Exists(destination + ".bod-part"));
            Assert.Equal(0, state.DownloadCount);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Download_TruncatedResponseKeepsPartialAndNextCallResumes()
    {
        var dir = NewTempDirectory();
        try
        {
            var destination = Path.Combine(dir, "file.txt");
            var stateDirectory = Path.Combine(dir, "state");
            var part = destination + ".bod-part";
            var content = Encoding.UTF8.GetBytes("hello world");
            var sha1 = Convert.ToHexString(SHA1.HashData(content)).ToLowerInvariant();
            var itemJson = $$"""
                {
                  "id": "file1",
                  "name": "file.txt",
                  "size": {{content.Length}},
                  "eTag": "v1",
                  "file": { "hashes": { "sha1Hash": "{{sha1}}" } }
                }
                """;
            var first = true;
            var ranges = new List<string>();
            var handler = new StubHandler((request, _) =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("/content", StringComparison.Ordinal))
                {
                    var range = request.Headers.Range?.ToString();
                    if (range is not null)
                    {
                        ranges.Add(range);
                    }

                    if (first)
                    {
                        first = false;
                        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new TruncatedContent(content[..5], content.Length) };
                    }

                    var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
                    {
                        Content = new ByteArrayContent(content[5..])
                    };
                    response.Content.Headers.ContentRange = new ContentRangeHeaderValue(5, content.Length - 1, content.Length);
                    return response;
                }

                return Json(itemJson);
            });

            var client = new OneDriveWebClient(new FakeTokenProvider(), new HttpClient(handler), new TransferStateStore(stateDirectory));
            await Assert.ThrowsAsync<IOException>(() => client.DownloadAsync("file1", destination, null, null, Token));
            Assert.True(File.Exists(part));
            Assert.Equal(5, new FileInfo(part).Length);
            Assert.False(File.Exists(destination));

            // A new client and state store instance simulates restarting the application.
            var restarted = new OneDriveWebClient(new FakeTokenProvider(), new HttpClient(handler), new TransferStateStore(stateDirectory));
            await restarted.DownloadAsync("file1", destination, null, null, Token);

            Assert.Equal(["bytes=5-"], ranges);
            Assert.Equal("hello world", await File.ReadAllTextAsync(destination, Token));
            Assert.False(File.Exists(part));
            Assert.Equal(0, new TransferStateStore(stateDirectory).DownloadCount);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task UploadLarge_ResumesExistingSessionFromNextExpectedRangeAndVerifies()
    {
        var dir = NewTempDirectory();
        try
        {
            var localPath = Path.Combine(dir, "big.bin");
            var data = CreatePattern((int)OneDriveWebClient.SimpleUploadLimit + 17);
            await File.WriteAllBytesAsync(localPath, data, Token);
            var sha1 = Convert.ToHexString(SHA1.HashData(data)).ToLowerInvariant();
            var stateDirectory = Path.Combine(dir, "state");
            var state = new TransferStateStore(stateDirectory);
            const long offset = 3276800;
            const string uploadUrl = "https://onedrive.live.com/upload/session1";
            state.SaveUpload(new UploadCheckpoint
            {
                LocalPath = localPath,
                RemotePath = "big.bin",
                Size = data.Length,
                LastWriteTimeUtcTicks = File.GetLastWriteTimeUtc(localPath).Ticks,
                UploadUrl = uploadUrl,
                UpdatedAt = DateTimeOffset.UtcNow
            });

            var puts = new List<ContentRangeHeaderValue>();
            var gets = 0;
            var handler = new StubHandler(async (request, _) =>
            {
                if (request.RequestUri!.AbsoluteUri != uploadUrl)
                {
                    return new HttpResponseMessage(HttpStatusCode.BadRequest);
                }

                if (request.Method == HttpMethod.Get)
                {
                    gets++;
                    return Json("""{ "nextExpectedRanges": ["3276800-"] }""");
                }

                puts.Add(request.Content!.Headers.ContentRange!);
                await request.Content.ReadAsByteArrayAsync();
                return Json($$"""
                    { "id": "big", "name": "big.bin", "size": {{data.Length}}, "file": { "hashes": { "sha1Hash": "{{sha1}}" } } }
                    """);
            });

            var progress = new List<TransferProgress>();
            var client = new OneDriveWebClient(new FakeTokenProvider(), new HttpClient(handler), state);
            await client.UploadAsync(localPath, "big.bin", new Progress<TransferProgress>(progress.Add), null, Token);

            Assert.Equal(1, gets);
            var put = Assert.Single(puts);
            Assert.Equal(offset, put.From);
            Assert.Equal(data.Length - 1, put.To);
            Assert.Equal(data.Length, put.Length);
            Assert.Equal(0, new TransferStateStore(stateDirectory).UploadCount);
            Assert.Contains(progress, sample => sample.Phase == TransferPhase.Verifying);
            Assert.Equal(TransferPhase.Completed, progress[^1].Phase);
            Assert.True(progress[^1].Verified);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task UploadLarge_CreatesSessionRetriesFailedChunkAndVerifiesFinalHash()
    {
        var dir = NewTempDirectory();
        try
        {
            var localPath = Path.Combine(dir, "big.bin");
            var data = CreatePattern((int)OneDriveWebClient.SimpleUploadLimit + 17);
            await File.WriteAllBytesAsync(localPath, data, Token);
            var sha1 = Convert.ToHexString(SHA1.HashData(data)).ToLowerInvariant();
            const string uploadUrl = "https://onedrive.live.com/upload/new";
            var sessionsPosted = 0;
            var chunkOneAttempts = 0;
            var chunks = new List<(long From, long To)>();
            var handler = new StubHandler(async (request, _) =>
            {
                if (request.Method == HttpMethod.Post
                    && request.RequestUri!.AbsolutePath.EndsWith("/createUploadSession", StringComparison.Ordinal))
                {
                    sessionsPosted++;
                    return Json($$"""{ "uploadUrl": "{{uploadUrl}}", "expirationDateTime": "2099-01-01T00:00:00Z" }""");
                }

                if (request.RequestUri!.AbsoluteUri == uploadUrl && request.Method == HttpMethod.Put)
                {
                    var range = request.Content!.Headers.ContentRange!;
                    await request.Content.ReadAsByteArrayAsync();
                    if (range.From == 0)
                    {
                        chunkOneAttempts++;
                        if (chunkOneAttempts == 1)
                        {
                            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
                        }

                        chunks.Add((range.From!.Value, range.To!.Value));
                        return new HttpResponseMessage(HttpStatusCode.Accepted);
                    }

                    chunks.Add((range.From!.Value, range.To!.Value));
                    return Json($$"""
                        { "id": "big", "name": "big.bin", "size": {{data.Length}}, "file": { "hashes": { "sha1Hash": "{{sha1}}" } } }
                        """);
                }

                return new HttpResponseMessage(HttpStatusCode.BadRequest);
            });

            var progress = new List<TransferProgress>();
            var stateDirectory = Path.Combine(dir, "state");
            var client = new OneDriveWebClient(new FakeTokenProvider(), new HttpClient(handler), new TransferStateStore(stateDirectory));
            await client.UploadAsync(localPath, "big.bin", new Progress<TransferProgress>(progress.Add), null, Token);

            Assert.Equal(1, sessionsPosted);
            Assert.Equal(2, chunkOneAttempts);
            Assert.Equal(2, chunks.Count);
            Assert.Equal(0, chunks[0].From);
            Assert.Equal(chunks[0].To + 1, chunks[1].From);
            Assert.Equal(data.Length - 1, chunks[1].To);
            Assert.Equal(0, new TransferStateStore(stateDirectory).UploadCount);
            Assert.True(progress[^1].Verified);
            Assert.Equal(TransferPhase.Completed, progress[^1].Phase);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task UploadSmall_HashMismatchThrowsVerificationException()
    {
        var dir = NewTempDirectory();
        try
        {
            var file = Path.Combine(dir, "hello.txt");
            await File.WriteAllTextAsync(file, "hello", Token);
            var handler = new StubHandler((_, _) => Json(
                """{ "id": "new", "name": "hello.txt", "size": 5, "file": { "hashes": { "sha1Hash": "deadbeef" } } }""",
                HttpStatusCode.Created));

            var client = new OneDriveWebClient(new FakeTokenProvider(), new HttpClient(handler));
            await Assert.ThrowsAsync<TransferVerificationException>(
                () => client.UploadAsync(file, "hello.txt", null, null, Token));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void TransferStateStore_PersistsCheckpointsAndDropsChangedUploads()
    {
        var dir = NewTempDirectory();
        try
        {
            var stateDirectory = Path.Combine(dir, "state");
            var local = Path.Combine(dir, "a.bin");
            var destination = Path.Combine(dir, "b.bin");
            var store = new TransferStateStore(stateDirectory);
            store.SaveUpload(new UploadCheckpoint
            {
                LocalPath = local,
                RemotePath = "x/a.bin",
                Size = 100,
                LastWriteTimeUtcTicks = 42,
                UploadUrl = "https://onedrive.live.com/upload/a",
                UpdatedAt = DateTimeOffset.UtcNow
            });
            store.SaveDownload(new DownloadCheckpoint
            {
                Destination = destination,
                ItemId = "item",
                ETag = "e",
                TotalBytes = 100,
                PartialPath = destination + ".bod-part",
                UpdatedAt = DateTimeOffset.UtcNow
            });

            var reloaded = new TransferStateStore(stateDirectory);
            Assert.NotNull(reloaded.GetDownload(destination));
            Assert.Equal("item", reloaded.GetDownload(destination)!.ItemId);
            Assert.NotNull(reloaded.GetUpload(local, "x/a.bin", 100, 42));
            Assert.Null(reloaded.GetUpload(local, "x/a.bin", 101, 42));
            Assert.Equal(0, reloaded.UploadCount);
            Assert.Equal(1, reloaded.DownloadCount);
            Assert.Equal(0, reloaded.Prune(TimeSpan.FromDays(1)));
            Assert.Equal(1, reloaded.Prune(TimeSpan.FromDays(-1)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void FileHash_MatchesNormalizesHex()
    {
        Assert.True(FileHash.Matches("ABCDEF", "abcdef"));
        Assert.True(FileHash.Matches("\"0xabcdef\"", "ABCDEF"));
        Assert.False(FileHash.Matches(null, "abc"));
        Assert.False(FileHash.Matches("aa", "ab"));
    }

    private static byte[] CreatePattern(int size)
    {
        var data = new byte[size];
        for (var index = 0; index < size; index++)
        {
            data[index] = (byte)(index % 251);
        }

        return data;
    }

    private static string NewTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "bod-transfer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class TruncatedContent : HttpContent
    {
        private readonly byte[] _bytes;
        private readonly long _declaredLength;

        public TruncatedContent(byte[] bytes, long declaredLength)
        {
            _bytes = bytes;
            _declaredLength = declaredLength;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(_bytes, 0, _bytes.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = _declaredLength;
            return true;
        }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> handler)
            : this((request, token) => Task.FromResult(handler(request, token)))
        {
        }

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _handler(request, cancellationToken);
    }

    private sealed class FakeTokenProvider : IWebAccessTokenProvider
    {
        public bool IsSignedIn => true;

        public Task<WebAuthSession> GetSessionAsync(bool forceRefresh, CancellationToken cancellationToken = default) =>
            Task.FromResult(new WebAuthSession(
                "test-token",
                DateTimeOffset.UtcNow.AddHours(1),
                "FedAuth=secret"));
    }
}
