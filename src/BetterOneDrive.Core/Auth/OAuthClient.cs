using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Utilities;

namespace BetterOneDrive.Core.Auth;

public sealed class OAuthClient
{
    public const string Scopes = "Files.ReadWrite.All User.Read offline_access";

    private static readonly TimeSpan LoginTimeout = TimeSpan.FromMinutes(5);
    private readonly HttpClient _http;
    private readonly IBrowserLauncher _browser;

    public OAuthClient(IBrowserLauncher? browser = null, HttpClient? httpClient = null)
    {
        _browser = browser ?? new SystemBrowserLauncher();
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BetterOneDrive", "1.0.0"));
    }

    public async Task<TokenSet> SignInInteractiveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        ValidateSettings(settings);
        await using var listener = LoopbackOAuthListener.Start();
        var pkce = Pkce.Create();
        var state = Base64Url.Encode(Base64Url.RandomBytes(32));
        var authorizeUrl = BuildAuthorizeUrl(settings, listener.RedirectUri, state, pkce.Challenge);

        // The authorization page opens in the user's default browser. The loopback listener
        // receives the authorization code after Microsoft redirects back to this machine.
        _browser.Open(authorizeUrl);
        var callback = await listener.WaitForCallbackAsync(state, LoginTimeout, cancellationToken);
        return await ExchangeCodeAsync(settings, listener.RedirectUri, callback.Code, pkce.Verifier, cancellationToken);
    }

    public async Task<TokenSet> RefreshAsync(
        TokenSet current,
        AppSettings settings,
        CancellationToken cancellationToken)
    {
        ValidateSettings(settings);
        if (string.IsNullOrWhiteSpace(current.RefreshToken))
        {
            throw new AuthenticationRequiredException("登录已过期，请重新登录。");
        }

        var form = new Dictionary<string, string>
        {
            ["client_id"] = settings.ClientId,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = current.RefreshToken,
            ["scope"] = Scopes
        };

        var token = await PostTokenAsync(settings.Tenant, form, cancellationToken);
        token.ClientId = settings.ClientId;
        token.RefreshToken ??= current.RefreshToken;
        return token;
    }

    public static string BuildAuthorizeUrl(
        AppSettings settings,
        string redirectUri,
        string state,
        string codeChallenge)
    {
        ValidateSettings(settings);
        var query = new Dictionary<string, string>
        {
            ["client_id"] = settings.ClientId.Trim(),
            ["response_type"] = "code",
            ["redirect_uri"] = redirectUri,
            ["response_mode"] = "query",
            ["scope"] = Scopes,
            ["state"] = state,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account"
        };

        return $"{Authority(settings.Tenant)}/oauth2/v2.0/authorize?{BuildQuery(query)}";
    }

    private async Task<TokenSet> ExchangeCodeAsync(
        AppSettings settings,
        string redirectUri,
        string code,
        string codeVerifier,
        CancellationToken cancellationToken)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = settings.ClientId,
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
            ["code_verifier"] = codeVerifier,
            ["scope"] = Scopes
        };

        var token = await PostTokenAsync(settings.Tenant, form, cancellationToken);
        token.ClientId = settings.ClientId;
        return token;
    }

    private async Task<TokenSet> PostTokenAsync(
        string tenant,
        Dictionary<string, string> form,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Authority(tenant)}/oauth2/v2.0/token")
        {
            Content = new FormUrlEncodedContent(form)
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await _http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        using var document = ParseJson(body);
        var root = document.RootElement;

        if (!response.IsSuccessStatusCode)
        {
            var code = GetString(root, "error") ?? "token_request_failed";
            var description = GetString(root, "error_description") ?? body;
            throw new OAuthException(code, description);
        }

        var accessToken = GetString(root, "access_token");
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            throw new OAuthException("invalid_token_response", "Microsoft 登录服务没有返回访问令牌。");
        }

        var expiresIn = GetInt(root, "expires_in");
        return new TokenSet
        {
            AccessToken = accessToken,
            RefreshToken = GetString(root, "refresh_token"),
            ExpiresIn = expiresIn,
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn),
            TokenType = GetString(root, "token_type") ?? "Bearer",
            Scope = GetString(root, "scope") ?? Scopes,
            ClientId = form["client_id"]
        };
    }

    private static JsonDocument ParseJson(string body)
    {
        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            throw new OAuthException("invalid_server_response", "Microsoft 登录服务返回了无法解析的响应。", ex);
        }
    }

    private static string? GetString(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static int GetInt(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return 3600;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out var number) => number,
            JsonValueKind.String when int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) => number,
            _ => 3600
        };
    }

    private static string Authority(string tenant)
    {
        return $"https://login.microsoftonline.com/{Uri.EscapeDataString(NormalizeTenant(tenant))}";
    }

    private static string BuildQuery(Dictionary<string, string> values)
    {
        return string.Join("&", values.Select(pair =>
            $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
    }

    public static string NormalizeTenant(string tenant)
    {
        var value = string.IsNullOrWhiteSpace(tenant) ? "common" : tenant.Trim();
        if (value is "common" or "organizations" or "consumers")
        {
            return value;
        }

        if (Guid.TryParse(value, out var id))
        {
            return id.ToString("D");
        }

        if (value.All(character =>
                char.IsAsciiLetterOrDigit(character) || character is '.' or '-'))
        {
            return value;
        }

        throw new ArgumentException("租户格式无效，请填写 common、consumers、organizations 或租户域名。", nameof(tenant));
    }

    private static void ValidateSettings(AppSettings settings)
    {
        if (!Guid.TryParse(settings.ClientId, out _))
        {
            throw new ArgumentException("应用客户端 ID 必须是有效的 GUID。", nameof(settings));
        }

        _ = NormalizeTenant(settings.Tenant);
    }
}