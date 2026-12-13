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

    /// <summary>
    /// Completes a token received from the injected page bridge by attaching the OneDrive cookies
    /// that belong to the same WebView2 profile.
    /// </summary>
    public static async Task<WebAuthSession?> CompleteAsync(
        CoreWebView2 core,
        WebAuthSession token)
    {
        var cookiesTask = core.CookieManager.GetCookiesAsync(OneDriveCookieUri);
        var completed = await Task.WhenAny(
                cookiesTask,
                Task.Delay(TimeSpan.FromSeconds(3)))
            .ConfigureAwait(true);
        if (completed != cookiesTask)
        {
            AppLog.Info("Reading OneDrive cookies from the page bridge timed out; will retry.");
            return null;
        }

        var cookies = await cookiesTask.ConfigureAwait(true);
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

        AppLog.Info(
            $"Read OneDrive web session from the page bridge ({cookies.Count} cookies, token valid until {token.ExpiresAtUtc:O}).");
        return token with { CookieHeader = cookieHeader };
    }
}