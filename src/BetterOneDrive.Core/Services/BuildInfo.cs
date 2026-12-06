namespace BetterOneDrive.Core.Services;

/// <summary>
/// Non-sensitive build metadata for diagnostics. Authentication uses Microsoft's official
/// OneDrive web sign-in rendered in an embedded browser; the resulting web token and cookies are encrypted at rest
/// with the Windows DPAPI (CurrentUser scope). No application ID, tenant, client secret or
/// Microsoft Graph call is involved. File operations use the native UI against the official OneDrive web API.
/// </summary>
public static class BuildInfo
{
    public const string ProductName = "BetterOneDrive";
    public const string AuthenticationMode = "Browser cookie sign-in with native OneDrive file management";
}