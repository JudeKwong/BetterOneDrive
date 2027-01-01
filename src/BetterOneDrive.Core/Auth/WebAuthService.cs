using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;

namespace BetterOneDrive.Core.Auth;

public interface IWebAccessTokenProvider
{
    bool IsSignedIn { get; }

    Task<WebAuthSession> GetSessionAsync(bool forceRefresh, CancellationToken cancellationToken = default);
}

/// <summary>
/// Owns the WebView2-backed OneDrive web sessions. It supports one account (the original mode)
/// or several saved accounts that share the same local data while each keeps its own encrypted
/// token file and WebView2 profile. Switching accounts only changes which session is active.
/// </summary>
public sealed class WebAuthService : IWebAccessTokenProvider, IDisposable
{
    private const string LegacyAccountId = "default";

    private readonly IWebAuthProvider _provider;
    private readonly IWebTokenStore _store;
    private readonly Func<string, IWebAuthProvider>? _accountProviderFactory;
    private readonly Func<string, IWebTokenStore>? _accountStoreFactory;
    private readonly AccountCatalogStore? _catalogStore;
    private readonly string _defaultAccountName;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, AccountContext> _contexts = new(StringComparer.Ordinal);
    private readonly AccountCatalog _catalog = new();
    private string? _activeId;
    private string? _pendingId;

    public WebAuthService(IWebAuthProvider provider, IWebTokenStore store)
        : this(provider, store, null, null, null, "Microsoft 账号")
    {
    }

    public WebAuthService(
        IWebAuthProvider provider,
        IWebTokenStore store,
        Func<string, IWebAuthProvider>? accountProviderFactory,
        Func<string, IWebTokenStore>? accountStoreFactory,
        AccountCatalogStore? catalogStore,
        string defaultAccountName = "Microsoft 账号")
    {
        _provider = provider;
        _store = store;
        _accountProviderFactory = accountProviderFactory;
        _accountStoreFactory = accountStoreFactory;
        _catalogStore = catalogStore;
        _defaultAccountName = defaultAccountName;

        if (_catalogStore is not null)
        {
            var loaded = _catalogStore.Load();
            _catalog.Accounts.AddRange(loaded.Accounts);
            _catalog.ActiveAccountId = loaded.ActiveAccountId;
            _activeId = _catalog.Accounts.Any(account => account.Id == loaded.ActiveAccountId)
                ? loaded.ActiveAccountId
                : null;
        }
        else
        {
            // Single-account mode keeps the original behaviour with one implicit legacy account.
            var now = DateTimeOffset.UtcNow;
            _catalog.Accounts.Add(new SavedAccountInfo
            {
                Id = LegacyAccountId,
                DisplayName = _defaultAccountName,
                ProfileKey = LegacyAccountId,
                AddedAt = now,
                LastUsedAt = now
            });
            _activeId = LegacyAccountId;
        }
    }

    /// <summary>Raised when the saved-account list changes (account added, renamed or removed).</summary>
    public event EventHandler? AccountsChanged;

    /// <summary>Raised when the active account changes (switch, sign-in of a new account, sign-out).</summary>
    public event EventHandler? ActiveAccountChanged;

    public bool SupportsMultipleAccounts => _catalogStore is not null
                                            && _accountProviderFactory is not null
                                            && _accountStoreFactory is not null;

    public bool IsAvailable => _provider.IsAvailable || _accountProviderFactory is not null;

    public bool CanDetectBrowserAccounts => _provider is IBrowserAccountProvider;

    public bool IsSignedIn => _activeId is not null
                              && _contexts.TryGetValue(_activeId, out var context)
                              && context.Session is { IsUsable: true };

    public string? ActiveAccountId => _activeId;

    public IReadOnlyList<SavedAccountInfo> Accounts => _catalog.Accounts.ToList();

    public int PendingAccountCount => _pendingId is null ? 0 : 1;

    public Task<IReadOnlyList<BrowserAccount>> DetectBrowserAccountsAsync(
        CancellationToken cancellationToken = default)
    {
        var provider = CurrentProvider();
        return provider is IBrowserAccountProvider browserProvider
            ? browserProvider.DetectAccountsAsync(cancellationToken)
            : Task.FromResult<IReadOnlyList<BrowserAccount>>([]);
    }

    public async Task SignInWithBrowserAccountAsync(
        BrowserAccount account,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_activeId is null)
            {
                StartPendingAccount();
            }

            var context = RequireContext();
            if (context.Provider is not IBrowserAccountProvider browserProvider)
            {
                throw new CookieLoginException("当前平台不支持复用浏览器登录账号。");
            }

            var session = await browserProvider
                .SignInWithAccountAsync(account, cancellationToken)
                .ConfigureAwait(false);
            if (!session.IsUsable)
            {
                throw new CookieLoginException("检测到的浏览器账号已失效，请使用 Microsoft 账户登录。");
            }

            await context.Store.SaveAsync(session, cancellationToken).ConfigureAwait(false);
            context.Session = session;
            CommitPendingAccount(context, account.Title, account.Email);
            AppLog.Info($"Signed in with the detected {account.Browser} account.");
            ActiveAccountChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> TryRestoreAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_catalogStore is not null)
            {
                if (_catalog.Accounts.Count == 0)
                {
                    // First run after upgrading from a single-account version: adopt the existing
                    // encrypted session.web as the legacy account so the user stays signed in.
                    var legacy = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
                    if (legacy is { IsUsable: true })
                    {
                        var now = DateTimeOffset.UtcNow;
                        _catalog.Accounts.Add(new SavedAccountInfo
                        {
                            Id = LegacyAccountId,
                            DisplayName = _defaultAccountName,
                            ProfileKey = LegacyAccountId,
                            AddedAt = now,
                            LastUsedAt = now
                        });
                        _catalog.ActiveAccountId = LegacyAccountId;
                        _activeId = LegacyAccountId;
                        _catalogStore.Save(_catalog);
                        GetContext(LegacyAccountId).Session = legacy;
                        AccountsChanged?.Invoke(this, EventArgs.Empty);
                        ActiveAccountChanged?.Invoke(this, EventArgs.Empty);
                        AppLog.Info("Restored encrypted OneDrive web session.");
                        return true;
                    }
                }

                if (_activeId is null || _catalog.Accounts.All(account => account.Id != _activeId))
                {
                    _activeId = _catalog.Accounts.FirstOrDefault()?.Id;
                }

                if (_activeId is not null)
                {
                    _catalog.ActiveAccountId = _activeId;
                    MarkUsed(_activeId);
                }
            }

            if (_activeId is null)
            {
                return false;
            }

            var context = GetContext(_activeId);
            var stored = context.Session ?? await context.Store.LoadAsync(cancellationToken).ConfigureAwait(false);
            if (stored is { IsUsable: true })
            {
                context.Session = stored;
                AppLog.Info("Restored encrypted OneDrive web session.");
                return true;
            }

            if (!context.Provider.IsAvailable)
            {
                return false;
            }

            // Do not start WebView2 just to probe the old profile during startup.
            context.Session = null;
            AppLog.Info(
                "No saved encrypted session. Skipped the silent WebView2 profile probe; the browser account picker will be shown.");
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SignInAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_activeId is null)
            {
                StartPendingAccount();
            }

            var context = RequireContext();
            if (!context.Provider.IsAvailable)
            {
                throw new CookieLoginException("当前系统无法使用 Microsoft WebView2 浏览器登录。");
            }

            var session = await context.Provider.SignInAsync(cancellationToken).ConfigureAwait(false);
            if (!session.IsUsable)
            {
                throw new CookieLoginException("登录已完成，但没有检测到有效的 OneDrive 网页会话，请重试。");
            }

            await context.Store.SaveAsync(session, cancellationToken).ConfigureAwait(false);
            context.Session = session;
            CommitPendingAccount(context, null, null);
            AppLog.Info("Signed in through the Microsoft OneDrive web page.");
            ActiveAccountChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<WebAuthSession> GetSessionAsync(
        bool forceRefresh,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var context = RequireContext();
            if (!forceRefresh && context.Session is { IsUsable: true })
            {
                return context.Session;
            }

            if (!context.Provider.IsAvailable)
            {
                throw new AuthenticationRequiredException("当前平台无法刷新 OneDrive 登录会话。");
            }

            WebAuthSession refreshed;
            try
            {
                refreshed = await context.Provider.RefreshAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (AuthenticationRequiredException)
            {
                context.Session = null;
                throw;
            }

            if (!refreshed.IsUsable)
            {
                context.Session = null;
                throw new AuthenticationRequiredException("OneDrive 登录已失效，请重新登录。");
            }

            await context.Store.SaveAsync(refreshed, cancellationToken).ConfigureAwait(false);
            context.Session = refreshed;
            return refreshed;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Clears the active account and selects the next saved account when one remains.
    /// In single-account mode the implicit legacy account is kept for the next sign-in.
    /// </summary>
    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_activeId is null)
            {
                return;
            }

            var id = _activeId;
            var context = GetContext(id);
            context.Session = null;
            await context.Store.ClearAsync(cancellationToken).ConfigureAwait(false);
            if (context.Provider.IsAvailable)
            {
                await context.Provider.SignOutAsync(cancellationToken).ConfigureAwait(false);
            }

            if (id == _pendingId)
            {
                _pendingId = null;
            }

            if (_catalogStore is not null && _catalog.Accounts.RemoveAll(account => account.Id == id) > 0)
            {
                var next = _catalog.Accounts
                    .OrderByDescending(account => account.LastUsedAt)
                    .FirstOrDefault();
                _activeId = next?.Id;
                _catalog.ActiveAccountId = next?.Id;
                if (next is not null)
                {
                    next.LastUsedAt = DateTimeOffset.UtcNow;
                    var nextContext = GetContext(next.Id);
                    var loaded = await nextContext.Store.LoadAsync(cancellationToken).ConfigureAwait(false);
                    nextContext.Session = loaded is { IsUsable: true } ? loaded : null;
                }

                _catalogStore.Save(_catalog);
                AccountsChanged?.Invoke(this, EventArgs.Empty);
            }

            ActiveAccountChanged?.Invoke(this, EventArgs.Empty);
            AppLog.Info("Signed out and cleared the OneDrive web session.");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Prepares a fresh, not-yet-saved account with its own WebView2 profile. The returned id
    /// becomes active; the sign-in methods persist and register it after a usable session exists.
    /// Returns null when multiple accounts are not supported.
    /// </summary>
    public string? BeginAddAccount()
    {
        if (!SupportsMultipleAccounts)
        {
            return null;
        }

        var id = Guid.NewGuid().ToString("N");
        _pendingId = id;
        _activeId = id;
        _contexts.Remove(id);
        return id;
    }

    public async Task<bool> SwitchAccountAsync(string accountId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_catalogStore is null)
            {
                return false;
            }

            var account = _catalog.Accounts.FirstOrDefault(value => value.Id == accountId);
            if (account is null)
            {
                return false;
            }

            if (_pendingId is not null && _pendingId != accountId)
            {
                _pendingId = null;
            }

            _activeId = accountId;
            account.LastUsedAt = DateTimeOffset.UtcNow;
            _catalog.ActiveAccountId = accountId;
            _catalogStore.Save(_catalog);

            var context = GetContext(accountId);
            var stored = await context.Store.LoadAsync(cancellationToken).ConfigureAwait(false);
            context.Session = stored is { IsUsable: true } ? stored : null;
            ActiveAccountChanged?.Invoke(this, EventArgs.Empty);
            AppLog.Info("Switched the active OneDrive account.");
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Updates the display label of the active account (for example from the drive owner).</summary>
    public async Task UpdateActiveAccountAsync(string? displayName, string? email = null)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_activeId is null)
            {
                return;
            }

            var account = _catalog.Accounts.FirstOrDefault(value => value.Id == _activeId);
            if (account is null)
            {
                return;
            }

            var changed = false;
            if (!string.IsNullOrWhiteSpace(displayName)
                && !string.Equals(account.DisplayName, displayName, StringComparison.Ordinal))
            {
                account.DisplayName = displayName!;
                changed = true;
            }

            if (!string.IsNullOrWhiteSpace(email)
                && !string.Equals(account.Email, email, StringComparison.OrdinalIgnoreCase))
            {
                account.Email = email;
                changed = true;
            }

            if (changed)
            {
                _catalogStore?.Save(_catalog);
                AccountsChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        var disposed = new HashSet<IWebAuthProvider>(ReferenceEqualityComparer.Instance);
        foreach (var context in _contexts.Values)
        {
            if (context.Provider is IDisposable disposable && disposed.Add(context.Provider))
            {
                disposable.Dispose();
            }
        }

        if (_provider is IDisposable baseDisposable && disposed.Add(_provider))
        {
            baseDisposable.Dispose();
        }

        _gate.Dispose();
    }

    private IWebAuthProvider CurrentProvider() =>
        _activeId is not null && _contexts.TryGetValue(_activeId, out var context)
            ? context.Provider
            : _provider;

    private AccountContext RequireContext()
    {
        if (_activeId is null)
        {
            throw new AuthenticationRequiredException("请先登录 Microsoft 账户。");
        }

        return GetContext(_activeId);
    }

    private AccountContext GetContext(string id)
    {
        lock (_contexts)
        {
            if (_contexts.TryGetValue(id, out var existing))
            {
                return existing;
            }

            IWebAuthProvider provider;
            IWebTokenStore store;
            if (id == LegacyAccountId || _accountProviderFactory is null || _accountStoreFactory is null)
            {
                provider = _provider;
                store = _store;
            }
            else
            {
                provider = _accountProviderFactory(id);
                store = _accountStoreFactory(id);
            }

            var context = new AccountContext(id, provider, store);
            _contexts[id] = context;
            return context;
        }
    }

    private void StartPendingAccount()
    {
        var id = Guid.NewGuid().ToString("N");
        _pendingId = id;
        _activeId = id;
        _contexts.Remove(id);
    }

    private void CommitPendingAccount(AccountContext context, string? displayName, string? email)
    {
        if (_pendingId is null || context.Id != _pendingId)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if (_catalog.Accounts.All(account => account.Id != context.Id))
        {
            _catalog.Accounts.Add(new SavedAccountInfo
            {
                Id = context.Id,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? _defaultAccountName : displayName!,
                Email = email,
                ProfileKey = context.Id,
                AddedAt = now,
                LastUsedAt = now
            });
            _pendingId = null;
        }
        else
        {
            MarkUsed(context.Id);
        }

        _catalog.ActiveAccountId = context.Id;
        _catalogStore?.Save(_catalog);
        AccountsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void MarkUsed(string accountId)
    {
        var account = _catalog.Accounts.FirstOrDefault(value => value.Id == accountId);
        if (account is null)
        {
            return;
        }

        account.LastUsedAt = DateTimeOffset.UtcNow;
        _catalogStore?.Save(_catalog);
    }

    private sealed class AccountContext
    {
        public AccountContext(string id, IWebAuthProvider provider, IWebTokenStore store)
        {
            Id = id;
            Provider = provider;
            Store = store;
        }

        public string Id { get; }

        public IWebAuthProvider Provider { get; }

        public IWebTokenStore Store { get; }

        public WebAuthSession? Session { get; set; }
    }
}
