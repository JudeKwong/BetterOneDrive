using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BetterOneDrive.Core.Island;
using BetterOneDrive.Core.Models;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class IslandPushTests
{
    // ── Card composition (the wire contract WinIslands reads) ────────────────────────────

    [Fact]
    public void Build_SingleUpload_ProducesSuccessCardWithSnakeCaseDuration()
    {
        var card = IslandCardBuilder.Build(
            [new IslandNotice(IslandNoticeKind.Upload, "季度报告.pdf", "1.20 MB")],
            cardId: "card-1",
            durationSeconds: 8);

        Assert.Equal("上传完成", card.Title);
        Assert.Equal("季度报告.pdf", card.Subtitle);
        Assert.Equal("1.20 MB", card.Body);
        Assert.Equal("success", card.Type);
        Assert.Equal("\uE898", card.Icon);

        using var json = JsonDocument.Parse(IslandPushClient.Serialize(card));
        Assert.Equal("card-1", json.RootElement.GetProperty("id").GetString());
        Assert.Equal("上传完成", json.RootElement.GetProperty("title").GetString());
        Assert.Equal(8, json.RootElement.GetProperty("duration_seconds").GetInt32());
        Assert.False(json.RootElement.TryGetProperty("durationSeconds", out _));
        // Null fields are omitted so WinIslands keeps its own defaults.
        Assert.False(json.RootElement.TryGetProperty("progress", out _));
        Assert.False(json.RootElement.TryGetProperty("buttons", out _));
    }

    [Fact]
    public void Build_SingleDownload_AddsOpenFolderCommand()
    {
        var card = IslandCardBuilder.Build(
            [
                new IslandNotice(
                    IslandNoticeKind.Download,
                    "安装包.iso",
                    "4.00 GB",
                    @"C:\Users\me\Downloads",
                    @"C:\Users\me\Downloads")
            ]);

        var button = Assert.Single(card.Buttons!);
        Assert.Equal("打开文件夹", button.Label);
        Assert.Equal("command", button.Action);
        Assert.Equal("explorer.exe \"C:\\Users\\me\\Downloads\"", button.Value);
    }

    [Fact]
    public void Build_SingleDownload_CanOmitFolderButton()
    {
        var card = IslandCardBuilder.Build(
            [new IslandNotice(IslandNoticeKind.Download, "a.txt", LocalFolder: @"C:\Temp")],
            includeOpenFolderButton: false);

        Assert.Null(card.Buttons);
    }

    [Fact]
    public void Build_FolderDownload_ReportsFileCountAndSize()
    {
        var card = IslandCardBuilder.Build(
            [
                new IslandNotice(
                    IslandNoticeKind.Download,
                    "照片",
                    "12 个文件 · 840.00 MB",
                    @"D:\备份",
                    @"D:\备份\照片",
                    IsFolder: true,
                    FileCount: 12)
            ]);

        Assert.Equal("文件夹下载完成", card.Title);
        Assert.Equal("照片", card.Subtitle);
        Assert.Equal("12 个文件 · 840.00 MB\nD:\\备份", card.Body);
    }

    [Fact]
    public void Build_MultipleTransfers_MergeIntoOneCard()
    {
        var card = IslandCardBuilder.Build(
            [
                new IslandNotice(IslandNoticeKind.Upload, "a.zip", "1.00 MB"),
                new IslandNotice(IslandNoticeKind.Upload, "b.zip", "2.00 MB"),
                new IslandNotice(IslandNoticeKind.Download, "c.iso", "3.00 MB")
            ]);

        Assert.Equal("3 项传输完成", card.Title);
        Assert.Equal("上传 2 · 下载 1 · 6.00 MB", card.Subtitle);
        Assert.Equal("上传 · a.zip\n上传 · b.zip\n下载 · c.iso", card.Body);
        Assert.Null(card.Buttons);
    }

    [Fact]
    public void Build_MergedCard_IsCappedAtThreeLines()
    {
        var notices = Enumerable.Range(1, 5)
            .Select(index => new IslandNotice(IslandNoticeKind.Upload, $"file-{index}.txt"))
            .ToList();

        var card = IslandCardBuilder.Build(notices);

        Assert.Equal("5 项传输完成", card.Title);
        Assert.Equal(4, card.Body!.Split('\n').Length);
        Assert.EndsWith("等 5 项", card.Body);
    }

    [Fact]
    public void Build_MergedSyncAndTransfer_UsesTaskWording()
    {
        var card = IslandCardBuilder.Build(
            [
                new IslandNotice(IslandNoticeKind.Sync, "工作文档", "上传 3 · 下载 2"),
                new IslandNotice(IslandNoticeKind.Upload, "a.docx", "18.00 KB")
            ]);

        Assert.Equal("2 项任务已完成", card.Title);
        Assert.Equal("\uE895", card.Icon);
    }

    [Fact]
    public void Build_TruncatesLongSubjects()
    {
        var name = new string('x', 80);
        var card = IslandCardBuilder.Build([new IslandNotice(IslandNoticeKind.Upload, name)]);

        Assert.Equal(46, card.Subtitle!.Length);
        Assert.EndsWith("…", card.Subtitle);
    }

    [Fact]
    public void Build_RejectsEmptyBatch()
    {
        Assert.Throws<ArgumentException>(() => IslandCardBuilder.Build([]));
    }

    [Fact]
    public void Build_ClampsDuration()
    {
        var card = IslandCardBuilder.Build(
            [new IslandNotice(IslandNoticeKind.Upload, "a.txt")],
            durationSeconds: 10_000);

        Assert.Equal(IslandDefaults.MaxDurationSeconds, card.DurationSeconds);
    }

    [Fact]
    public void Build_AcceptsUserEnteredDurationFromOneSecondUp()
    {
        // The settings window lets the user type any duration; 1 second is the lowest valid value.
        Assert.Equal(1, BuildWithDuration(1).DurationSeconds);
        Assert.Equal(1, BuildWithDuration(0).DurationSeconds);
        Assert.Equal(1, BuildWithDuration(-30).DurationSeconds);
        Assert.Equal(90, BuildWithDuration(90).DurationSeconds);
        Assert.Equal(3600, BuildWithDuration(3600).DurationSeconds);
        Assert.Equal(3600, BuildWithDuration(99_999).DurationSeconds);

        static IslandPushRequest BuildWithDuration(int seconds) =>
            IslandCardBuilder.Build(
                [new IslandNotice(IslandNoticeKind.Upload, "a.txt")],
                durationSeconds: seconds);
    }

    [Fact]
    public void BuildTestCard_IsAvailableForSettingsProbe()
    {
        var card = IslandCardBuilder.BuildTestCard();

        Assert.Equal("上岛测试", card.Title);
        Assert.False(string.IsNullOrWhiteSpace(card.Id));
        Assert.Equal("info", card.Type);
    }

    [Fact]
    public void BuildSummary_DescribesSingleAndMergedBatches()
    {
        Assert.Equal(
            "上传完成：a.zip",
            IslandCardBuilder.BuildSummary([new IslandNotice(IslandNoticeKind.Upload, "a.zip")]));
        Assert.Equal(
            "2 项任务已完成：上传 2",
            IslandCardBuilder.BuildSummary(
            [
                new IslandNotice(IslandNoticeKind.Upload, "a.zip"),
                new IslandNotice(IslandNoticeKind.Upload, "b.zip")
            ]));
    }

    // ── HTTP client ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Push_PostsToConfiguredLoopbackPortWithToken()
    {
        var settings = new AppSettings
        {
            IslandNotificationsEnabled = true,
            IslandApiPort = 9850,
            IslandApiToken = "  secret-token  "
        };
        var handler = new StubHandler(HttpStatusCode.OK, """{"id":"abc","position":1}""");
        using var http = new HttpClient(handler);
        using var client = new IslandPushClient(() => settings, http);

        var result = await client.PushAsync(
            new IslandPushRequest { Title = "下载完成", DurationSeconds = 7 },
            TestContext.Current.CancellationToken);

        Assert.True(result.Delivered);
        Assert.Equal(1, handler.Calls);
        Assert.Equal("http://127.0.0.1:9850/v1/island/push", handler.LastUri!.ToString());
        Assert.Equal("secret-token", handler.LastToken);
        Assert.Contains("\"duration_seconds\":7", handler.LastBody);
        Assert.Contains("\"title\":\"下载完成\"", handler.LastBody);
    }

    [Fact]
    public async Task Push_FallsBackToDefaultPortForInvalidSetting()
    {
        var settings = new AppSettings { IslandNotificationsEnabled = true, IslandApiPort = 0 };
        var handler = new StubHandler(HttpStatusCode.OK);
        using var http = new HttpClient(handler);
        using var client = new IslandPushClient(() => settings, http);

        await client.PushAsync(
            new IslandPushRequest { Title = "t" },
            TestContext.Current.CancellationToken);

        Assert.Equal(
            $"http://127.0.0.1:{IslandDefaults.Port}/v1/island/push",
            handler.LastUri!.ToString());
        Assert.Null(handler.LastToken);
    }

    [Fact]
    public async Task Push_DoesNotSendWhenIslandNotificationsAreOff()
    {
        var settings = new AppSettings { IslandNotificationsEnabled = false };
        var handler = new StubHandler(HttpStatusCode.OK);
        using var http = new HttpClient(handler);
        using var client = new IslandPushClient(() => settings, http);

        var result = await client.PushAsync(
            new IslandPushRequest { Title = "t" },
            TestContext.Current.CancellationToken);

        Assert.Equal(IslandPushStatus.Disabled, result.Status);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Push_ReportsRejectedWhenTokenIsNotAccepted()
    {
        var settings = new AppSettings { IslandNotificationsEnabled = true, IslandApiToken = "wrong" };
        var handler = new StubHandler(HttpStatusCode.Unauthorized, "unauthorized");
        using var http = new HttpClient(handler);
        using var client = new IslandPushClient(() => settings, http);

        var result = await client.PushAsync(
            new IslandPushRequest { Title = "t" },
            TestContext.Current.CancellationToken);

        Assert.Equal(IslandPushStatus.Rejected, result.Status);
        Assert.Contains("Token", result.Error);
    }

    [Fact]
    public async Task Push_ReportsUnreachableWhenNothingListens()
    {
        var settings = new AppSettings { IslandNotificationsEnabled = true, IslandApiPort = 9 };
        using var client = new IslandPushClient(() => settings);

        var result = await client.PushAsync(
            new IslandPushRequest { Title = "t" },
            TestContext.Current.CancellationToken);

        Assert.Equal(IslandPushStatus.Unreachable, result.Status);
    }

    [Fact]
    public async Task Push_RejectsEmptyTitle()
    {
        var settings = new AppSettings { IslandNotificationsEnabled = true };
        var handler = new StubHandler(HttpStatusCode.OK);
        using var http = new HttpClient(handler);
        using var client = new IslandPushClient(() => settings, http);

        var result = await client.PushAsync(
            new IslandPushRequest(),
            TestContext.Current.CancellationToken);

        Assert.Equal(IslandPushStatus.Rejected, result.Status);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Push_DeliversOverRealLoopbackSocket()
    {
        // The production client is used here, so proxy settings and the actual HTTP shape are covered.
        using var server = new LoopbackStub();
        var settings = new AppSettings
        {
            IslandNotificationsEnabled = true,
            IslandApiPort = server.Port,
            IslandApiToken = "t0ken"
        };
        using var client = new IslandPushClient(() => settings);

        var result = await client.PushAsync(
            new IslandPushRequest { Title = "下载完成", DurationSeconds = 6 },
            TestContext.Current.CancellationToken);

        Assert.True(result.Delivered);
        var request = await server.NextRequestAsync(TestContext.Current.CancellationToken);
        Assert.StartsWith("POST /v1/island/push HTTP/1.1", request.Head);
        Assert.Contains("X-WinIslands-Token: t0ken", request.Head);
        Assert.Contains("\"title\":\"下载完成\"", request.Body);
        Assert.Contains("\"duration_seconds\":6", request.Body);
    }

    // ── Batching notifier ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Notifier_MergesQueuedTransfersIntoSingleRequest()
    {
        var settings = new AppSettings();
        var transport = new CapturingTransport();
        using var notifier = new IslandTransferNotifier(
            () => settings,
            transport,
            TimeSpan.FromMilliseconds(50));

        Assert.True(notifier.TryReport(new IslandNotice(IslandNoticeKind.Upload, "a.zip")));
        Assert.True(notifier.TryReport(new IslandNotice(IslandNoticeKind.Upload, "b.zip")));

        await notifier.FlushAsync();

        var request = Assert.Single(transport.Requests);
        Assert.Equal("2 项传输完成", request.Title);
    }

    [Fact]
    public async Task Notifier_DeliversAfterMergeWindowWithoutExplicitFlush()
    {
        var settings = new AppSettings();
        var transport = new CapturingTransport();
        using var notifier = new IslandTransferNotifier(
            () => settings,
            transport,
            TimeSpan.FromMilliseconds(60));

        notifier.TryReport(new IslandNotice(IslandNoticeKind.Download, "a.iso"));

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (transport.Requests.Count == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        var request = Assert.Single(transport.Requests);
        Assert.Equal("下载完成", request.Title);
    }

    [Fact]
    public void Notifier_SkipsReportWhenFeatureIsOff()
    {
        var settings = new AppSettings { IslandNotificationsEnabled = false };
        using var notifier = new IslandTransferNotifier(
            () => settings,
            new CapturingTransport(),
            TimeSpan.FromMilliseconds(50));

        Assert.False(notifier.TryReport(new IslandNotice(IslandNoticeKind.Upload, "a.zip")));
    }

    [Fact]
    public async Task Notifier_InvokesFallbackWhenDeliveryFails()
    {
        var settings = new AppSettings();
        var transport = new CapturingTransport
        {
            Result = new IslandPushResult(IslandPushStatus.Unreachable, "connection refused")
        };
        using var notifier = new IslandTransferNotifier(
            () => settings,
            transport,
            TimeSpan.FromMilliseconds(50));
        string? summary = null;
        string? reason = null;
        notifier.DeliveryFailed = (text, detail) =>
        {
            summary = text;
            reason = detail;
        };

        notifier.TryReport(new IslandNotice(IslandNoticeKind.Download, "a.iso"));
        await notifier.FlushAsync();

        Assert.Equal("下载完成：a.iso", summary);
        Assert.Equal("connection refused", reason);
    }

    [Fact]
    public async Task Notifier_DoesNotInvokeFallbackWhenDelivered()
    {
        var settings = new AppSettings();
        var transport = new CapturingTransport();
        using var notifier = new IslandTransferNotifier(
            () => settings,
            transport,
            TimeSpan.FromMilliseconds(50));
        var failed = false;
        notifier.DeliveryFailed = (_, _) => failed = true;

        notifier.TryReport(new IslandNotice(IslandNoticeKind.Upload, "a.zip"));
        await notifier.FlushAsync();

        Assert.False(failed);
        Assert.Single(transport.Requests);
    }

    // ── Test doubles ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Minimal single-request HTTP server on a real loopback socket, so the production
    /// <see cref="IslandPushClient"/> (including its own HttpClient) is exercised end to end.
    /// A raw TcpListener is used instead of HttpListener because it needs no URL ACL.
    /// </summary>
    private sealed class LoopbackStub : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly TaskCompletionSource<StubRequest> _received =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public LoopbackStub()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = AcceptAsync();
        }

        public int Port { get; }

        public Task<StubRequest> NextRequestAsync(CancellationToken cancellationToken) =>
            _received.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

        public void Dispose()
        {
            _listener.Stop();
        }

        private async Task AcceptAsync()
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                using var stream = client.GetStream();
                var buffer = new MemoryStream();
                var chunk = new byte[4096];

                while (true)
                {
                    var read = await stream.ReadAsync(chunk).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        break;
                    }

                    buffer.Write(chunk, 0, read);
                    var text = Encoding.UTF8.GetString(buffer.ToArray());
                    var headerEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (headerEnd < 0)
                    {
                        continue;
                    }

                    var head = text[..headerEnd];
                    var body = text[(headerEnd + 4)..];
                    var length = ParseContentLength(head);
                    if (Encoding.UTF8.GetByteCount(body) < length)
                    {
                        continue;
                    }

                    _received.TrySetResult(new StubRequest(head, body));
                    break;
                }

                const string bodyJson = """{"id":"stub","position":1}""";
                var response = Encoding.UTF8.GetBytes(
                    "HTTP/1.1 200 OK\r\n"
                    + "Content-Type: application/json\r\n"
                    + $"Content-Length: {Encoding.UTF8.GetByteCount(bodyJson)}\r\n"
                    + "Connection: close\r\n\r\n"
                    + bodyJson);
                await stream.WriteAsync(response).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _received.TrySetException(ex);
            }
        }

        private static int ParseContentLength(string head)
        {
            foreach (var line in head.Split("\r\n"))
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(line["Content-Length:".Length..].Trim(), out var length))
                {
                    return length;
                }
            }

            return 0;
        }
    }

    private sealed record StubRequest(string Head, string Body);

    private sealed class CapturingTransport : IIslandPushTransport
    {
        public List<IslandPushRequest> Requests { get; } = [];

        public IslandPushResult Result { get; init; } = new(IslandPushStatus.Delivered);

        public Task<IslandPushResult> PushAsync(
            IslandPushRequest request,
            CancellationToken cancellationToken = default)
        {
            lock (Requests)
            {
                Requests.Add(request);
            }

            return Task.FromResult(Result);
        }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;

        public StubHandler(HttpStatusCode status, string body = "")
        {
            _status = status;
            _body = body;
        }

        public int Calls { get; private set; }

        public Uri? LastUri { get; private set; }

        public string? LastToken { get; private set; }

        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            LastUri = request.RequestUri;
            LastToken = request.Headers.TryGetValues(IslandPushClient.TokenHeader, out var values)
                ? values.FirstOrDefault()
                : null;
            LastBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(_status)
            {
                Content = new StringContent(_body)
            };
        }
    }
}
