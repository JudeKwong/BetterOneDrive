using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;

namespace BetterOneDrive.Core.Auth;

public sealed class AuthService
{
    private readonly OAuthClient _oauth;
    private readonly ITokenStore _tokenStore;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AppSettings _settings = new();
    private TokenSet? _tokens;

    public AuthService(OAuthClient oauth, ITokenStore tokenStore)
    {
        _oauth = oauth;
        _tokenStore = tokenStore;
    }

    public bool IsSignedIn => _tokens is not null;

    public TokenSet? CurrentToken => _tokens;

    public async Task<bool> TryRestoreAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        _settings = settings;
        if (string.IsNullOrWhiteSpace(settings.ClientId))
        {
            return false;
        }

        var stored = await _tokenStore.LoadAsync(cancellationToken);
        if (stored is null || !string.Equals(stored.ClientId, settings.ClientId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        _tokens = stored;
        try
        {
            await GetAccessTokenAsync(cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Info($"Stored session could not be used ({ex.GetType().Name}).");
            await _tokenStore.ClearAsync(cancellationToken);
            _tokens = null;
            return false;
        }
    }

    public async Task SignInAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        _settings = settings;
        var tokens = await _oauth.SignInInteractiveAsync(settings, cancellationToken);
        await _tokenStore.SaveAsync(tokens, cancellationToken);
        _tokens = tokens;
    }

    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_tokens is null)
            {
                throw new AuthenticationRequiredException("尚未登录 Microsoft 账户。");
            }

            if (_tokens.IsExpired)
            {
                await RefreshLockedAsync(cancellationToken);
            }

            return _tokens.AccessToken;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<string> ForceRefreshAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_tokens is null)
            {
                throw new AuthenticationRequiredException("尚未登录 Microsoft 账户。");
            }

            await RefreshLockedAsync(cancellationToken);
            return _tokens.AccessToken;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _tokens = null;
            await _tokenStore.ClearAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RefreshLockedAsync(CancellationToken cancellationToken)
    {
        try
        {
            var refreshed = await _oauth.RefreshAsync(_tokens!, _settings, cancellationToken);
            await _tokenStore.SaveAsync(refreshed, cancellationToken);
            _tokens = refreshed;
        }
        catch (OAuthException ex) when (ex.ErrorCode is "invalid_grant" or "interaction_required" or "invalid_client")
        {
            await _tokenStore.ClearAsync(cancellationToken);
            _tokens = null;
            throw new AuthenticationRequiredException("登录已失效，请重新登录 Microsoft 账户。", ex);
        }
    }
}