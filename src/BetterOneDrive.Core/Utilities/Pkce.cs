using System.Security.Cryptography;
using System.Text;

namespace BetterOneDrive.Core.Utilities;

public readonly record struct PkcePair(string Verifier, string Challenge);

public static class Pkce
{
    public static PkcePair Create()
    {
        var verifier = Base64Url.Encode(Base64Url.RandomBytes(64));
        return new PkcePair(verifier, ComputeChallenge(verifier));
    }

    public static string ComputeChallenge(string verifier)
    {
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        return Base64Url.Encode(hash);
    }
}