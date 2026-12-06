using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;

namespace BetterOneDrive.Core.Auth;

public interface IWebAccessTokenProvider
{
    bool IsSignedIn { get; }

    Task<WebAuthSession> GetSessionAsync(bool forceRefresh, CancellationToken cancellationToken = default);
}

/// <summary>
/// Owns the WebView2-backed OneDrive web session. The provider performs the browser login and
/// extracts the token Microsoft's own OneDrive page stores for its web API.
/// </summary>
public sealed class WebAuthService : IWebAccessTokenProvider, IDisposable
{
    private readonly IWebAuthProvider _provider;
    private readonly IWebTokenStore _store;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WebAuthSession? _session;

    public WebAuthService(IWebAuthProvider provider, IWebTokenStore store)
    {
        _provider = provider;
        _store = store;
    }

    public bool IsAvailable => _provider.IsAvailable;

    public bool IsSignedIn => _session is { IsUsable: true };

    public async Task<bool> TryRestoreAsync(CancellationToken cancellationToken = default)
    {
        var stored = await _store.LoadAsync(cancellationToken);
        if (stored is { IsUsable: true })
        {
            _session = stored;
            AppLog.Info("Restored encrypted OneDrive web session.");
            return true;
        }

        if (!_provider.IsAvailable)
        {
            return false;
        }

        var restored = await _provider.RestoreAsync(cancellationToken);
        if (restored is null || !restored.IsUsable)
        {
            _session = null;
            return false;
        }

        await _store.SaveAsync(restored, cancellationToken);
        _session = restored;
        AppLog.Info("Restored OneDrive web session from the embedded browser profile.");
        return true;
    }

    public async Task SignInAsync(CancellationToken cancellationToken = default)
    {
        if (!_provider.IsAvailable)
        {
            throw new CookieLoginException("当前平台无法使用 Microsoft WebView2 浏览器登录。");
        }

        var session = await _provider.SignInAsync(cancellationToken);
        if (!session.IsUsable)
        {
            throw new CookieLoginException("登录已完成，但没有检测到有效的 OneDrive 网页会话，请重试。");
        }

        await _store.SaveAsync(session, cancellationToken);
        _session = session;
        AppLog.Info("Signed in through the Microsoft OneDrive web page.");
    }

    public async Task<WebAuthSession> GetSessionAsync(
        bool forceRefresh,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!forceRefresh && _session is { IsUsable: true })
            {
                return _session;
            }

            if (!_provider.IsAvailable)
            {
                throw new AuthenticationRequiredException("当前平台无法刷新 OneDrive 登录会话。");
            }

            WebAuthSession refreshed;
            try
            {
                refreshed = await _provider.RefreshAsync(cancellationToken);
            }
            catch (AuthenticationRequiredException)
            {
                _session = null;
                throw;
            }

            if (!refreshed.IsUsable)
            {
                _session = null;
                throw new AuthenticationRequiredException("OneDrive 登录已失效，请重新登录。");
            }

            await _store.SaveAsync(refreshed, cancellationToken);
            _session = refreshed;
            return refreshed;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        _session = null;
        await _store.ClearAsync(cancellationToken);
        if (_provider.IsAvailable)
        {
            await _provider.SignOutAsync(cancellationToken);
        }

        AppLog.Info("Signed out and cleared the OneDrive web session.");
    }

    public void Dispose()
    {
        if (_provider is IDisposable disposable)
        {
            disposable.Dispose();
        }

        _gate.Dispose();
    }
}