namespace BetterOneDrive.Core.Models;

/// <summary>
/// Browser session used by Microsoft's own OneDrive web application. The cookie header is kept
/// in memory and encrypted on disk; it is only ever sent to the official OneDrive web origin.
/// </summary>
public sealed record WebAuthSession(
    string AccessToken,
    DateTimeOffset ExpiresAtUtc,
    string CookieHeader = "")
{
    public bool IsUsable => !string.IsNullOrWhiteSpace(AccessToken)
                            && !string.IsNullOrWhiteSpace(CookieHeader)
                            && ExpiresAtUtc > DateTimeOffset.UtcNow.AddMinutes(2);

    public static WebAuthSession FromMilliseconds(
        string token,
        long expirationMilliseconds,
        string cookieHeader = "")
    {
        var expires = expirationMilliseconds > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(expirationMilliseconds)
            : DateTimeOffset.UtcNow.AddMinutes(50);
        return new WebAuthSession(token, expires, cookieHeader);
    }
}