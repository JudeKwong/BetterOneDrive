using System;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// WebView2 implementation of the browser login provider. The visible WebView2 window is used
/// only for Microsoft sign-in; after that, a tiny off-screen window refreshes the web token when
/// needed. All file operations are performed by <see cref="Core.Web.OneDriveWebClient"/>.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WebView2WebAuthProvider : IWebAuthProvider, IDisposable
{
    private readonly string _userDataFolder;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WebView2LoginWindow? _loginWindow;
    private WebView2TokenWindow? _tokenWindow;

    public WebView2WebAuthProvider(string userDataFolder)
    {
        _userDataFolder = userDataFolder;
    }

    public bool IsAvailable => OperatingSystem.IsWindows();

    public Task<WebAuthSession> SignInAsync(CancellationToken cancellationToken = default)
    {
        return OnUiAsync(async () =>
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(true);
            try
            {
                CloseTokenWindow();
                await Task.Delay(250, CancellationToken.None).ConfigureAwait(true);
                var window = new WebView2LoginWindow(_userDataFolder);
                _loginWindow = window;
                window.Show();
                using var registration = cancellationToken.Register(window.Cancel);
                var session = await window.Result.ConfigureAwait(true);
                window.Close();
                _loginWindow = null;
                await Task.Delay(250, CancellationToken.None).ConfigureAwait(true);
                return session;
            }
            finally
            {
                if (_loginWindow is { } login)
                {
                    _loginWindow = null;
                    login.Close();
                }

                _gate.Release();
            }
        });
    }

    public Task<WebAuthSession?> RestoreAsync(CancellationToken cancellationToken = default)
    {
        return OnUiAsync(async () =>
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(true);
            try
            {
                var window = EnsureTokenWindow();
                var session = await window
                    .WaitForSessionAsync(TimeSpan.FromSeconds(20), cancellationToken)
                    .ConfigureAwait(true);
                if (session is { IsUsable: true })
                {
                    return session;
                }

                CloseTokenWindow();
                await Task.Delay(200, CancellationToken.None).ConfigureAwait(true);
                return null;
            }
            finally
            {
                _gate.Release();
            }
        });
    }

    public Task<WebAuthSession> RefreshAsync(CancellationToken cancellationToken = default)
    {
        return OnUiAsync(async () =>
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(true);
            try
            {
                var window = EnsureTokenWindow();
                var session = await window.RefreshAsync(cancellationToken).ConfigureAwait(true);
                if (session is not { IsUsable: true })
                {
                    throw new AuthenticationRequiredException(
                        "OneDrive 登录已失效，请重新使用 Microsoft 账户登录。");
                }

                return session;
            }
            finally
            {
                _gate.Release();
            }
        });
    }

    public Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        return OnUiAsync(async () =>
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(true);
            try
            {
                CloseTokenWindow();
                var window = new WebView2TokenWindow(_userDataFolder);
                window.Show();
                try
                {
                    await window.ClearSessionAsync(cancellationToken).ConfigureAwait(true);
                }
                finally
                {
                    window.Close();
                }

                await Task.Delay(250, CancellationToken.None).ConfigureAwait(true);
            }
            finally
            {
                _gate.Release();
            }
        });
    }

    public void Dispose()
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            CloseWindows();
        }
        else
        {
            Dispatcher.UIThread.Post(CloseWindows);
        }

        _gate.Dispose();
    }

    private WebView2TokenWindow EnsureTokenWindow()
    {
        if (_tokenWindow is { } existing)
        {
            return existing;
        }

        var window = new WebView2TokenWindow(_userDataFolder);
        _tokenWindow = window;
        window.Show();
        return window;
    }

    private void CloseTokenWindow()
    {
        if (_tokenWindow is not { } window)
        {
            return;
        }

        _tokenWindow = null;
        window.Close();
    }

    private void CloseWindows()
    {
        CloseTokenWindow();
        if (_loginWindow is { } login)
        {
            _loginWindow = null;
            login.Close();
        }
    }

    private static async Task<T> OnUiAsync<T>(Func<Task<T>> action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            return await action().ConfigureAwait(true);
        }

        return await Dispatcher.UIThread.InvokeAsync(action).ConfigureAwait(true);
    }

    private static async Task OnUiAsync(Func<Task> action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            await action().ConfigureAwait(true);
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(action).ConfigureAwait(true);
    }
}