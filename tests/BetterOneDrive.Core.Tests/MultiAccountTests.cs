using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Models;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class MultiAccountTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SingleAccountMode_KeepsOriginalSignInRestoreAndSignOutFlow()
    {
        var provider = new FakeProvider("legacy");
        var store = new MemoryTokenStore();
        using var auth = new WebAuthService(provider, store);

        Assert.False(auth.SupportsMultipleAccounts);
        Assert.False(auth.IsSignedIn);
        Assert.False(await auth.TryRestoreAsync(Token));

        await auth.SignInAsync(Token);
        Assert.True(auth.IsSignedIn);
        Assert.Equal("token-legacy", (await auth.GetSessionAsync(false, Token)).AccessToken);
        Assert.Single(auth.Accounts);
        Assert.Equal("default", auth.ActiveAccountId);

        await auth.SignOutAsync(Token);
        Assert.False(auth.IsSignedIn);
        Assert.True(provider.SignedOut);
        Assert.Null(await store.LoadAsync(Token));
        Assert.Equal("default", auth.ActiveAccountId);

        // The same implicit account can sign in again after signing out.
        await auth.SignInAsync(Token);
        Assert.True(auth.IsSignedIn);
    }

    [Fact]
    public async Task MultiAccount_AddsSwitchesPersistsAndSignsOutToNextAccount()
    {
        var dir = NewTempDirectory();
        try
        {
            var catalogStore = new AccountCatalogStore(Path.Combine(dir, "accounts.json"));
            var baseProvider = new FakeProvider("legacy");
            var baseStore = new MemoryTokenStore();
            var providers = new Dictionary<string, FakeProvider>();
            var stores = new Dictionary<string, MemoryTokenStore>();

            WebAuthService CreateAuth() => new(
                baseProvider,
                baseStore,
                id =>
                {
                    if (!providers.TryGetValue(id, out var provider))
                    {
                        provider = new FakeProvider(id);
                        providers[id] = provider;
                    }

                    return provider;
                },
                id =>
                {
                    if (!stores.TryGetValue(id, out var store))
                    {
                        store = new MemoryTokenStore();
                        stores[id] = store;
                    }

                    return store;
                },
                catalogStore);

            using var auth = CreateAuth();
            Assert.True(auth.SupportsMultipleAccounts);
            Assert.False(await auth.TryRestoreAsync(Token));

            var aliceId = auth.BeginAddAccount();
            Assert.NotNull(aliceId);
            await auth.SignInAsync(Token);
            Assert.True(auth.IsSignedIn);
            Assert.Single(auth.Accounts);
            await auth.UpdateActiveAccountAsync("Alice", "alice@example.com");
            var alice = Assert.Single(auth.Accounts);
            Assert.Equal("Alice", alice.DisplayName);
            Assert.Equal("alice@example.com", alice.Email);
            Assert.Equal("token-" + aliceId, (await auth.GetSessionAsync(false, Token)).AccessToken);

            var bobId = auth.BeginAddAccount();
            Assert.NotNull(bobId);
            Assert.NotEqual(aliceId, bobId);
            await auth.SignInAsync(Token);
            Assert.Equal(2, auth.Accounts.Count);
            Assert.Equal(bobId, auth.ActiveAccountId);
            await auth.UpdateActiveAccountAsync("Bob");
            Assert.Equal("token-" + bobId, (await auth.GetSessionAsync(false, Token)).AccessToken);

            Assert.True(await auth.SwitchAccountAsync(aliceId!, Token));
            Assert.Equal(aliceId, auth.ActiveAccountId);
            Assert.Equal("token-" + aliceId, (await auth.GetSessionAsync(false, Token)).AccessToken);
            Assert.Equal(aliceId, catalogStore.Load().ActiveAccountId);

            // A fresh service instance restores the active account from disk metadata.
            using var reopened = CreateAuth();
            Assert.True(await reopened.TryRestoreAsync(Token));
            Assert.Equal(aliceId, reopened.ActiveAccountId);
            Assert.Equal("token-" + aliceId, (await reopened.GetSessionAsync(false, Token)).AccessToken);
            Assert.Equal(2, reopened.Accounts.Count);

            // Signing out Alice removes only her session and activates the remaining account.
            await reopened.SignOutAsync(Token);
            Assert.True(reopened.IsSignedIn);
            Assert.Equal(bobId, reopened.ActiveAccountId);
            var bob = Assert.Single(reopened.Accounts);
            Assert.Equal("Bob", bob.DisplayName);
            Assert.True(providers[aliceId!].SignedOut);
            Assert.Null(await stores[aliceId!].LoadAsync(Token));

            await reopened.SignOutAsync(Token);
            Assert.False(reopened.IsSignedIn);
            Assert.Null(reopened.ActiveAccountId);
            Assert.Empty(reopened.Accounts);
            Assert.True(providers[bobId!].SignedOut);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MultiAccount_AdoptsLegacyEncryptedSessionOnFirstRun()
    {
        var dir = NewTempDirectory();
        try
        {
            var baseStore = new MemoryTokenStore();
            await baseStore.SaveAsync(Usable("legacy-token"), Token);
            var catalogStore = new AccountCatalogStore(Path.Combine(dir, "accounts.json"));
            using var auth = new WebAuthService(
                new FakeProvider("legacy"),
                baseStore,
                _ => new FakeProvider("new"),
                _ => new MemoryTokenStore(),
                catalogStore,
                "默认账号");

            Assert.True(await auth.TryRestoreAsync(Token));
            Assert.Equal("default", auth.ActiveAccountId);
            var account = Assert.Single(auth.Accounts);
            Assert.Equal("默认账号", account.DisplayName);
            Assert.Equal("legacy-token", (await auth.GetSessionAsync(false, Token)).AccessToken);
            Assert.Equal("default", catalogStore.Load().ActiveAccountId);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MultiAccount_SwitchToExpiredAccountShowsSignedOutWithoutLosingOthers()
    {
        var dir = NewTempDirectory();
        try
        {
            var catalogStore = new AccountCatalogStore(Path.Combine(dir, "accounts.json"));
            var providers = new Dictionary<string, FakeProvider>();
            var stores = new Dictionary<string, MemoryTokenStore>();
            using var auth = new WebAuthService(
                new FakeProvider("legacy"),
                new MemoryTokenStore(),
                id => providers.TryGetValue(id, out var provider) ? provider : providers[id] = new FakeProvider(id),
                id => stores.TryGetValue(id, out var store) ? store : stores[id] = new MemoryTokenStore(),
                catalogStore);

            var first = auth.BeginAddAccount()!;
            await auth.SignInAsync(Token);
            var second = auth.BeginAddAccount()!;
            await auth.SignInAsync(Token);

            await stores[first].ClearAsync(Token);
            Assert.True(await auth.SwitchAccountAsync(first, Token));
            Assert.False(auth.IsSignedIn);
            Assert.Equal(2, auth.Accounts.Count);
            Assert.Equal(second, auth.Accounts.Single(account => account.Id != first).Id);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static WebAuthSession Usable(string token) =>
        new(token, DateTimeOffset.UtcNow.AddHours(2), "FedAuth=secret");

    private static string NewTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "bod-accounts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class FakeProvider : IWebAuthProvider
    {
        private readonly string _name;

        public FakeProvider(string name)
        {
            _name = name;
        }

        public bool SignedOut { get; private set; }

        public bool IsAvailable => true;

        public Task<WebAuthSession> SignInAsync(CancellationToken cancellationToken = default)
        {
            SignedOut = false;
            return Task.FromResult(Usable("token-" + _name));
        }

        public Task<WebAuthSession?> RestoreAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<WebAuthSession?>(null);

        public Task<WebAuthSession> RefreshAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Usable("token-" + _name));

        public Task SignOutAsync(CancellationToken cancellationToken = default)
        {
            SignedOut = true;
            return Task.CompletedTask;
        }
    }

    private sealed class MemoryTokenStore : IWebTokenStore
    {
        private WebAuthSession? _session;

        public Task<WebAuthSession?> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_session);

        public Task SaveAsync(WebAuthSession session, CancellationToken cancellationToken = default)
        {
            _session = session;
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            _session = null;
            return Task.CompletedTask;
        }
    }
}
