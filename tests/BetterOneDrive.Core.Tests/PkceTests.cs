using BetterOneDrive.Core.Utilities;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class PkceTests
{
    [Fact]
    public void ComputeChallenge_MatchesRfc7636Vector()
    {
        const string verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
        const string expected = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";

        Assert.Equal(expected, Pkce.ComputeChallenge(verifier));
    }

    [Fact]
    public void Create_GeneratesValidVerifierLength()
    {
        var pair = Pkce.Create();

        Assert.InRange(pair.Verifier.Length, 43, 128);
        Assert.Equal(Pkce.ComputeChallenge(pair.Verifier), pair.Challenge);
        Assert.DoesNotContain('=', pair.Verifier);
        Assert.DoesNotContain('+', pair.Verifier);
        Assert.DoesNotContain('/', pair.Verifier);
    }
}