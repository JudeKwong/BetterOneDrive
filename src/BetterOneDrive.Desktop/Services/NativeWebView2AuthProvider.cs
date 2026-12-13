using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Windows browser-session provider. It discovers Chrome/Edge/Firefox OneDrive accounts so the
/// UI can offer them explicitly, and hosts WebView2 on a native STA thread instead of inside
/// Avalonia's native-control host.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class NativeWebView2AuthProvider : IWebAuthProvider, IBrowserAccountProvider, IDisposable
{
    private readonly string _userDataFolder;
    private string _activeUserDataFolder;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, BrowserCookieSource> _detectedSources =
        new(StringComparer.OrdinalIgnoreCase);

    public NativeWebView2AuthProvider(string userDataFolder)
    {
        _userDataFolder = userDataFolder;
        _activeUserDataFolder = userDataFolder;
    }

    public bool IsAvailable => OperatingSystem.IsWindows();

    public async Task<WebAuthSession> SignInAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // "Sign in with another account" must always show Microsoft's own sign-in page, and
            // must not silently reuse the app's previous WebView2 cookies.
            var session = await RunWithFallbackAsync(
                    null,
                    visible: true,
                    clearProfile: true,
                    TimeSpan.FromMinutes(10),
                    cancellationToken,
                    NativeWebView2Session.LoginUrl)
                .ConfigureAwait(false);

            if (session is not { IsUsable: true })
            {
                cancellationToken.ThrowIfCancellationRequested();
                throw new CookieLoginException(
                    "登录窗口已关闭，但没有检测到有效的 OneDrive 网页会话。请确认已登录并允许页面加载完成。");
            }

            return session;
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<WebAuthSession?> RestoreAsync(CancellationToken cancellationToken = default)
    {
        // Silent profile probing is intentionally disabled. The encrypted token store is the
        // only automatic restore path; WebView2 is started only after an explicit user action.
        return Task.FromResult<WebAuthSession?>(null);
    }

    public async Task<WebAuthSession> RefreshAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var ownSession = await WebViewAuthBroker.RunAsync(
                    _activeUserDataFolder,
                    null,
                    visible: false,
                    clearProfile: false,
                    TimeSpan.FromSeconds(20),
                    cancellationToken)
                .ConfigureAwait(false);
            if (ownSession is { IsUsable: true })
            {
                return ownSession;
            }

            throw new AuthenticationRequiredException(
                "OneDrive 登录已失效，请重新使用 Microsoft 账户登录。");
        }
        catch (CookieLoginException ex)
        {
            throw new AuthenticationRequiredException(
                "无法刷新 OneDrive 登录会话，请重新使用 Microsoft 账户登录。",
                ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            try
            {
                await WebViewAuthBroker.RunAsync(
                        _activeUserDataFolder,
                        null,
                        visible: false,
                        clearProfile: true,
                        TimeSpan.FromSeconds(15),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (CookieLoginException ex)
            {
                AppLog.Info("The WebView2 profile sign-out failed: " + ex.Message);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<WebAuthSession?> RunWithFallbackAsync(
        IReadOnlyList<BrowserCookie>? cookies,
        bool visible,
        bool clearProfile,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        string? startUrl = null)
    {
        try
        {
            return await WebViewAuthBroker.RunAsync(
                    _activeUserDataFolder,
                    cookies,
                    visible,
                    clearProfile,
                    timeout,
                    cancellationToken,
                    startUrl)
                .ConfigureAwait(false);
        }
        catch (CookieLoginException ex)
            when (ex.Message.Contains("0x80010108", StringComparison.OrdinalIgnoreCase)
                  || ex.Message.Contains("0x80080005", StringComparison.OrdinalIgnoreCase)
                  || ex.Message.Contains("断开", StringComparison.Ordinal))
        {
            AppLog.Info(
                "The clean authentication process could not start the WebView2 profile; retrying with a fresh profile.");
            var freshProfile = $"{_userDataFolder}-fresh-{Environment.ProcessId}";
            var session = await WebViewAuthBroker.RunAsync(
                    freshProfile,
                    cookies,
                    visible,
                    clearProfile,
                    timeout,
                    cancellationToken,
                    startUrl)
                .ConfigureAwait(false);
            if (session is not null)
            {
                _activeUserDataFolder = freshProfile;
            }

            return session;
        }
    }

    public async Task<IReadOnlyList<BrowserAccount>> DetectAccountsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        IReadOnlyList<BrowserCookieSource> sources;
        try
        {
            sources = await BrowserCookieScanner.ScanAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not inspect browser cookies.", ex);
            return [];
        }

        _detectedSources.Clear();
        var accounts = new List<BrowserAccount>();
        foreach (var source in sources
                     .Where(item => item.Cookies.Count > 0)
                     .OrderByDescending(item => item.Cookies.Count))
        {
            var id = source.Browser + "\u001f" + source.Profile;
            _detectedSources[id] = source;
            accounts.Add(new BrowserAccount(
                id,
                source.Browser,
                source.Profile,
                source.AccountHint,
                source.AccountHint,
                source.Cookies.Count));
        }

        AppLog.Info(
            $"Browser account detection found {accounts.Count} candidate(s); the sign-in choice is shown before opening the browser page.");
        return accounts;
    }

    public async Task<WebAuthSession> SignInWithAccountAsync(
        BrowserAccount account,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_detectedSources.TryGetValue(account.Id, out var source))
            {
                await DetectAccountsAsync(cancellationToken).ConfigureAwait(false);
                _detectedSources.TryGetValue(account.Id, out source);
            }

            if (source is null)
            {
                throw new CookieLoginException("没有找到这个浏览器账号，请重新选择或使用 Microsoft 账户登录。");
            }

            AppLog.Info(
                $"Trying the selected {source.Browser} / {source.Profile} browser account ({source.Cookies.Count} cookies).");
            var session = await RunWithFallbackAsync(
                    source.Cookies,
                    visible: false,
                    clearProfile: true,
                    TimeSpan.FromSeconds(10),
                    cancellationToken)
                .ConfigureAwait(false);

            if (session is not { IsUsable: true })
            {
                AppLog.Info(
                    $"The {source.Browser} cookies did not produce a usable session; opening Microsoft sign-in with the detected account.");
                var loginUrl = NativeWebView2Session.LoginUrl;
                if (!string.IsNullOrWhiteSpace(account.Email)
                    && account.Email.Contains('@'))
                {
                    loginUrl += "&login_hint=" + Uri.EscapeDataString(account.Email);
                }

                session = await RunWithFallbackAsync(
                        source.Cookies,
                        visible: true,
                        clearProfile: false,
                        TimeSpan.FromMinutes(10),
                        cancellationToken,
                        loginUrl)
                    .ConfigureAwait(false);

                if (session is not { IsUsable: true })
                {
                    throw new CookieLoginException(
                        $"检测到的 {source.Browser} 账号需要重新登录；登录窗口已关闭，请重试。");
                }

                return session;
            }

            AppLog.Info(
                $"Reused the selected {source.Browser} OneDrive session without opening a browser window.");
            return session;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _gate.Dispose();
    }
}