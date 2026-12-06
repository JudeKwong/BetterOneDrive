using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using System.Net;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class OAuthTests
{
    [Fact]
    public void AuthorizeUrl_ContainsPkceAndEncodedRedirect()
    {
        var settings = new AppSettings
        {
            ClientId = "11111111-2222-3333-4444-555555555555",
            Tenant = "common"
        };

        var url = OAuthClient.BuildAuthorizeUrl(
            settings,
            "http://localhost:49152",
            "state-value",
            "challenge-value");

        Assert.StartsWith("https://login.microsoftonline.com/common/oauth2/v2.0/authorize?", url);
        Assert.Contains("code_challenge_method=S256", url);
        Assert.DoesNotContain("code_verifier", url);
        Assert.Contains("redirect_uri=http%3A%2F%2Flocalhost%3A49152&", url);
        Assert.Contains("scope=Files.ReadWrite.All%20User.Read%20offline_access", url);
    }

    [Theory]
    [InlineData("common", "common")]
    [InlineData("consumers", "consumers")]
    [InlineData("Contoso.onmicrosoft.com", "Contoso.onmicrosoft.com")]
    [InlineData("11111111-2222-3333-4444-555555555555", "11111111-2222-3333-4444-555555555555")]
    public void NormalizeTenant_AcceptsSupportedValues(string input, string expected)
    {
        Assert.Equal(expected, OAuthClient.NormalizeTenant(input));
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("common/path")]
    [InlineData("bad tenant")]
    public void NormalizeTenant_RejectsUnsafeValues(string input)
    {
        Assert.Throws<ArgumentException>(() => OAuthClient.NormalizeTenant(input));
    }

    [Fact]
    public async Task LoopbackListener_AcceptsRootPathCallback()
    {
        await using var listener = LoopbackOAuthListener.Start();
        var state = "state-123";
        using var http = new HttpClient();

        var waiting = listener.WaitForCallbackAsync(state, TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        using var response = await http.GetAsync($"{listener.RedirectUri}/?code=the-code&state={state}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var callback = await waiting;
        Assert.Equal("the-code", callback.Code);
        Assert.Equal(state, callback.State);
    }

    [Fact]
    public async Task RefreshTokenRequest_DoesNotSendClientSecret()
    {
        string? body = null;
        var handler = new CapturingHandler(async request =>
        {
            body = await request.Content!.ReadAsStringAsync(TestContext.Current.CancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"access_token\":\"new-token\",\"refresh_token\":\"new-refresh\",\"expires_in\":3600,\"token_type\":\"Bearer\"}",
                    System.Text.Encoding.UTF8,
                    "application/json")
            };
        });

        var settings = new AppSettings
        {
            ClientId = "11111111-2222-3333-4444-555555555555",
            Tenant = "common"
        };
        var current = new TokenSet { AccessToken = "old", RefreshToken = "old-refresh" };
        using var http = new HttpClient(handler);
        var client = new OAuthClient(new SilentBrowser(), http);

        var refreshed = await client.RefreshAsync(current, settings, TestContext.Current.CancellationToken);

        Assert.Equal("new-token", refreshed.AccessToken);
        Assert.NotNull(body);
        Assert.DoesNotContain("client_secret", body);
    }

    private sealed class SilentBrowser : IBrowserLauncher
    {
        public void Open(string url)
        {
        }
    }

    private sealed class CapturingHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return handler(request);
        }
    }
}