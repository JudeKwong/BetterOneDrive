using System.Net;
using System.Text;
using System.Text.Json;
using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Island;

/// <summary>
/// Posts cards to the local WinIslands API (<c>POST /v1/island/push</c>).
/// The endpoint is loopback only and every call is best effort: a missing WinIslands process must
/// never surface as an application error, so failures are reported as a status instead of throwing.
/// </summary>
public sealed class IslandPushClient : IIslandPushTransport, IDisposable
{
    /// <summary>WinIslands default port (settings → 上岛 API → 端口).</summary>
    public const int DefaultPort = IslandDefaults.Port;

    /// <summary>Header WinIslands expects when a token is configured.</summary>
    public const string TokenHeader = "X-WinIslands-Token";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        // The card text is Chinese; keeping it readable also keeps the payload small.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    private readonly Func<AppSettings> _settings;
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    /// <param name="settings">Accessor so a reloaded settings object is picked up immediately.</param>
    /// <param name="httpClient">Optional client (tests); a loopback-only client is created by default.</param>
    public IslandPushClient(Func<AppSettings> settings, HttpClient? httpClient = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _http = httpClient ?? CreateLoopbackClient();
        _ownsClient = httpClient is null;
    }

    /// <summary>
    /// A dedicated client that never uses a system proxy: the island API only listens on
    /// 127.0.0.1, and routing loopback traffic through a proxy always fails.
    /// </summary>
    public static HttpClient CreateLoopbackClient()
    {
        var handler = new HttpClientHandler
        {
            UseProxy = false,
            Proxy = null,
            AllowAutoRedirect = false
        };
        return new HttpClient(handler) { Timeout = RequestTimeout };
    }

    /// <summary>Endpoint for the push call, honouring the configured port.</summary>
    public Uri BuildEndpoint()
    {
        var port = NormalizePort(_settings().IslandApiPort);
        return new Uri($"http://127.0.0.1:{port}/v1/island/push", UriKind.Absolute);
    }

    public static int NormalizePort(int port) => port is >= 1 and <= 65535 ? port : DefaultPort;

    /// <summary>The exact JSON body that is posted; also used by tests to pin the wire contract.</summary>
    public static string Serialize(IslandPushRequest request) => JsonSerializer.Serialize(request, JsonOptions);

    public async Task<IslandPushResult> PushAsync(
        IslandPushRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = _settings();
        if (!settings.IslandNotificationsEnabled)
        {
            return new IslandPushResult(IslandPushStatus.Disabled);
        }

        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return new IslandPushResult(IslandPushStatus.Rejected, "title 不能为空");
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RequestTimeout);

            var json = Serialize(request);
            using var message = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint())
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };

            var token = (settings.IslandApiToken ?? string.Empty).Trim();
            if (token.Length > 0)
            {
                message.Headers.TryAddWithoutValidation(TokenHeader, token);
            }

            using var response = await _http.SendAsync(message, timeout.Token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return new IslandPushResult(IslandPushStatus.Delivered);
            }

            var detail = await ReadDetailAsync(response).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            var hint = response.StatusCode == HttpStatusCode.Unauthorized
                ? "Token 不匹配"
                : response.ReasonPhrase;
            var error = string.IsNullOrWhiteSpace(detail)
                ? $"HTTP {status} {hint}"
                : $"HTTP {status} {hint}：{detail}";
            return new IslandPushResult(IslandPushStatus.Rejected, error);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new IslandPushResult(IslandPushStatus.Unreachable, "请求超时");
        }
        catch (HttpRequestException ex)
        {
            return new IslandPushResult(IslandPushStatus.Unreachable, ex.Message);
        }
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _http.Dispose();
        }
    }

    private static async Task<string> ReadDetailAsync(HttpResponseMessage response)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            text = text.Trim();
            return text.Length <= 200 ? text : text[..200];
        }
        catch
        {
            return string.Empty;
        }
    }
}
