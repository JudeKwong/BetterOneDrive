using System;
using System.Linq;
using System.Threading.Tasks;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using Microsoft.Web.WebView2.Core;

namespace BetterOneDrive.Desktop.Services;

internal static class WebView2SessionReader
{
    private const string OneDriveCookieUri = "https://onedrive.live.com/";

    public static async Task<WebAuthSession?> ReadAsync(CoreWebView2 core)
    {
        var json = await core.ExecuteScriptAsync(WebView2TokenReader.Script).ConfigureAwait(true);
        var token = WebView2TokenReader.TryParse(json);
        if (token is null)
        {
            return null;
        }

        var cookies = await core.CookieManager.GetCookiesAsync(OneDriveCookieUri)
            .ConfigureAwait(true);
        var cookieHeader = string.Join(
            "; ",
            cookies
                .Where(cookie => !string.IsNullOrWhiteSpace(cookie.Name)
                                 && !string.IsNullOrWhiteSpace(cookie.Value))
                .Select(cookie => cookie.Name + "=" + cookie.Value));

        if (string.IsNullOrWhiteSpace(cookieHeader))
        {
            return null;
        }

        AppLog.Info($"Read OneDrive web session ({cookies.Count} cookies, token valid until {token.ExpiresAtUtc:O}).");
        return token with { CookieHeader = cookieHeader };
    }
}