using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Auth;

/// <summary>
/// A Microsoft account discovered in a local browser profile. The browser cookie values stay
/// inside the platform provider; the UI only receives display metadata.
/// </summary>
public sealed record BrowserAccount(
    string Id,
    string Browser,
    string Profile,
    string? DisplayName,
    string? Email,
    int CookieCount)
{
    public string Title => !string.IsNullOrWhiteSpace(Email)
        ? Email!
        : !string.IsNullOrWhiteSpace(DisplayName)
            ? DisplayName!
            : "Microsoft 账户";

    public string Detail => $"{Browser} · {Profile} · 检测到 {CookieCount} 个登录 Cookie";
}

/// <summary>
/// Optional capability implemented by providers that can discover and reuse a Microsoft account
/// already signed in inside a local browser.
/// </summary>
public interface IBrowserAccountProvider
{
    Task<IReadOnlyList<BrowserAccount>> DetectAccountsAsync(
        CancellationToken cancellationToken = default);

    Task<WebAuthSession> SignInWithAccountAsync(
        BrowserAccount account,
        CancellationToken cancellationToken = default);
}