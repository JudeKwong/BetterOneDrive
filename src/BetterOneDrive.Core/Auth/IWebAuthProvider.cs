using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Auth;

/// <summary>
/// Platform-specific browser login provider. Implementations must complete Microsoft's official
/// sign-in flow and return the OneDrive web access token held by the authenticated page.
/// </summary>
public interface IWebAuthProvider
{
    bool IsAvailable { get; }

    Task<WebAuthSession> SignInAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Restores an existing browser profile without showing the sign-in UI. Returns null when the
    /// profile no longer contains a usable OneDrive web session.
    /// </summary>
    Task<WebAuthSession?> RestoreAsync(CancellationToken cancellationToken = default);

    Task<WebAuthSession> RefreshAsync(CancellationToken cancellationToken = default);

    Task SignOutAsync(CancellationToken cancellationToken = default);
}