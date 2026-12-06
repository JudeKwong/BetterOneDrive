using System.Security.Cryptography;
using System.Text;

namespace BetterOneDrive.Core.Auth;

public interface ITokenProtector
{
    bool IsEncrypted { get; }

    byte[] Protect(byte[] plaintext);

    byte[] Unprotect(byte[] ciphertext);
}

/// <summary>
/// Uses Windows DPAPI (current user scope). On non-Windows platforms the token
/// store still applies user-only file permissions; a Keychain/Keystore-backed
/// implementation should be supplied by future platform heads.
/// </summary>
public sealed class DpapiTokenProtector : ITokenProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("BetterOneDrive.Token.v1");

    public bool IsEncrypted => OperatingSystem.IsWindows();

    public byte[] Protect(byte[] plaintext)
    {
        if (!OperatingSystem.IsWindows())
        {
            return plaintext;
        }

        return ProtectedData.Protect(plaintext, Entropy, DataProtectionScope.CurrentUser);
    }

    public byte[] Unprotect(byte[] ciphertext)
    {
        if (!OperatingSystem.IsWindows())
        {
            return ciphertext;
        }

        return ProtectedData.Unprotect(ciphertext, Entropy, DataProtectionScope.CurrentUser);
    }
}