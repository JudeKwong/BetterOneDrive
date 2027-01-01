using System.Text.Json;
using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using AuthenticationRequiredException = BetterOneDrive.Core.Models.AuthenticationRequiredException;

namespace BetterOneDrive.Mobile;

/// <summary>App-private data directory on Android; tokens are stored with user-only file permissions.</summary>
public sealed class AndroidAppPaths : IAppPaths
{
    public AndroidAppPaths(string dataDirectory)
    {
        DataDirectory = dataDirectory;
    }

    public string DataDirectory { get; }

    public string CookieFile => Path.Combine(DataDirectory, "session.cookies");
}

/// <summary>
/// Multi-account session store for Android. Every account keeps its own encrypted token file;
/// accounts.json holds display metadata and the active account. The original single-session
/// "session.web" is adopted as the legacy account on first run.
/// </summary>
public sealed class AndroidSessionProvider : IWebAccessTokenProvider
{
    private const string LegacyAccountId = "default";
    private readonly string _dataDirectory;
    private readonly AccountCatalogStore _catalogStore;
    private readonly AccountCatalog _catalog;
    private WebAuthSession? _session;
    private string? _activeId;

    public AndroidSessionProvider(string dataDirectory)
    {
        _dataDirectory = dataDirectory;
        _catalogStore = new AccountCatalogStore(Path.Combine(dataDirectory, "accounts.json"));
        _catalog = _catalogStore.Load();
    }

    public bool IsSignedIn => _session is { IsUsable: true };

    public WebAuthSession? Session => _session;

    public string? ActiveAccountId => _activeId;

    public IReadOnlyList<SavedAccountInfo> Accounts => _catalog.Accounts.ToList();

    public SavedAccountInfo? ActiveAccount => _catalog.Accounts.FirstOrDefault(account => account.Id == _activeId);

    public async Task<bool> TryRestoreAsync()
    {
        if (_catalog.Accounts.Count == 0)
        {
            var legacy = await LegacyStore().LoadAsync().ConfigureAwait(false);
            if (legacy is not { IsUsable: true })
            {
                return false;
            }

            AddAccountRecord(LegacyAccountId, "Microsoft 账号", null);
            _activeId = LegacyAccountId;
            _catalog.ActiveAccountId = LegacyAccountId;
            _catalogStore.Save(_catalog);
            _session = legacy;
            return true;
        }

        var activeId = _catalog.ActiveAccountId;
        if (activeId is null || _catalog.Accounts.All(account => account.Id != activeId))
        {
            activeId = _catalog.Accounts.OrderByDescending(account => account.LastUsedAt).First().Id;
        }

        return await LoadAccountAsync(activeId).ConfigureAwait(false);
    }

    public async Task SaveActiveSessionAsync(WebAuthSession session)
    {
        if (_activeId is null)
        {
            AddAccountRecord(LegacyAccountId, "Microsoft 账号", null);
            _activeId = LegacyAccountId;
            _catalog.ActiveAccountId = LegacyAccountId;
            _catalogStore.Save(_catalog);
        }

        await StoreFor(_activeId).SaveAsync(session).ConfigureAwait(false);
        _session = session;
    }

    public async Task<SavedAccountInfo> AddAccountAsync(WebAuthSession session, string displayName, string? email = null)
    {
        var id = Guid.NewGuid().ToString("N");
        await StoreFor(id).SaveAsync(session).ConfigureAwait(false);
        var account = AddAccountRecord(id, string.IsNullOrWhiteSpace(displayName) ? "Microsoft 账号" : displayName, email);
        _catalog.ActiveAccountId = id;
        _catalogStore.Save(_catalog);
        _activeId = id;
        _session = session;
        return account;
    }

    public async Task<bool> SwitchAccountAsync(string accountId)
    {
        var account = _catalog.Accounts.FirstOrDefault(value => value.Id == accountId);
        if (account is null)
        {
            return false;
        }

        await LoadAccountAsync(accountId).ConfigureAwait(false);
        return _session is { IsUsable: true };
    }

    /// <summary>Removes the active account and selects the most recently used remaining account.</summary>
    public async Task SignOutActiveAsync()
    {
        if (_activeId is null)
        {
            return;
        }

        var id = _activeId;
        await StoreFor(id).ClearAsync().ConfigureAwait(false);
        _session = null;
        _catalog.Accounts.RemoveAll(account => account.Id == id);
        var next = _catalog.Accounts.OrderByDescending(account => account.LastUsedAt).FirstOrDefault();
        _activeId = next?.Id;
        _catalog.ActiveAccountId = next?.Id;
        _catalogStore.Save(_catalog);
        if (next is not null)
        {
            await LoadAccountAsync(next.Id).ConfigureAwait(false);
        }
    }

    public async Task SetActiveDisplayNameAsync(string displayName)
    {
        var account = ActiveAccount;
        if (account is null || string.IsNullOrWhiteSpace(displayName) || string.Equals(account.DisplayName, displayName, StringComparison.Ordinal))
        {
            return;
        }

        account.DisplayName = displayName;
        _catalogStore.Save(_catalog);
        await Task.CompletedTask;
    }

    public async Task ClearActiveAsync()
    {
        if (_activeId is not null)
        {
            await StoreFor(_activeId).ClearAsync().ConfigureAwait(false);
        }

        _session = null;
    }

    public Task<WebAuthSession> GetSessionAsync(bool forceRefresh, CancellationToken cancellationToken = default)
    {
        if (_session is { IsUsable: true })
        {
            return Task.FromResult(_session);
        }

        throw new AuthenticationRequiredException("OneDrive 登录已失效，请在 Android 应用中重新登录。");
    }

    private async Task<bool> LoadAccountAsync(string accountId)
    {
        var stored = await StoreFor(accountId).LoadAsync().ConfigureAwait(false);
        _activeId = accountId;
        _catalog.ActiveAccountId = accountId;
        var account = _catalog.Accounts.FirstOrDefault(value => value.Id == accountId);
        if (account is not null)
        {
            account.LastUsedAt = DateTimeOffset.UtcNow;
        }

        _catalogStore.Save(_catalog);
        _session = stored is { IsUsable: true } ? stored : null;
        return _session is not null;
    }

    private SavedAccountInfo AddAccountRecord(string id, string displayName, string? email)
    {
        var now = DateTimeOffset.UtcNow;
        var account = new SavedAccountInfo
        {
            Id = id,
            DisplayName = displayName,
            Email = email,
            ProfileKey = id,
            AddedAt = now,
            LastUsedAt = now
        };
        _catalog.Accounts.Add(account);
        return account;
    }

    private WebTokenStore StoreFor(string accountId) => accountId == LegacyAccountId
        ? LegacyStore()
        : new WebTokenStore(Path.Combine(_dataDirectory, "accounts", "session." + accountId + ".web"), new AndroidKeystoreProtector());

    private WebTokenStore LegacyStore() =>
        new(new AndroidAppPaths(_dataDirectory), new AndroidKeystoreProtector());
}

public static class AndroidSessionJson
{
    public static WebAuthSession? ParseToken(string? json, string cookieHeader)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("token", out var tokenElement) || tokenElement.GetString() is not { Length: > 0 } token)
            {
                return null;
            }

            var expiration = root.TryGetProperty("expiration", out var expirationElement) && expirationElement.TryGetInt64(out var value)
                ? value
                : 0;
            DateTimeOffset expiresAt;
            if (expiration <= 0)
            {
                expiresAt = DateTimeOffset.UtcNow.AddMinutes(50);
            }
            else if (expiration > 100_000_000_000L)
            {
                expiresAt = DateTimeOffset.FromUnixTimeMilliseconds(expiration);
            }
            else
            {
                expiresAt = DateTimeOffset.FromUnixTimeSeconds(expiration);
            }

            var session = new WebAuthSession(token, expiresAt, cookieHeader);
            return session.IsUsable ? session : null;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentOutOfRangeException or FormatException)
        {
            return null;
        }
    }
}
