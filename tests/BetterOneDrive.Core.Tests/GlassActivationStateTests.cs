using BetterOneDrive.Core.Glass;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class GlassActivationStateTests
{
    [Fact]
    public void SupportedHost_TogglesOnlyWhenEffectiveStateChanges()
    {
        var state = new GlassActivationState(isSupported: true);

        Assert.True(state.IsSupported);
        Assert.True(state.Enabled);

        Assert.True(state.SetEnabled(false));
        Assert.False(state.Enabled);

        // A redundant off event must not invalidate every window's frame cache again.
        Assert.False(state.SetEnabled(false));
        Assert.False(state.Enabled);

        Assert.True(state.SetEnabled(true));
        Assert.True(state.Enabled);
        Assert.False(state.SetEnabled(true));
    }

    [Fact]
    public void UnsupportedHost_NeverReportsEnabled_AndAllowsNoTransition()
    {
        var state = new GlassActivationState(isSupported: false, defaultEnabled: true);

        Assert.False(state.IsSupported);
        Assert.False(state.Enabled);
        Assert.False(state.SetEnabled(true));
        Assert.False(state.Enabled);
        Assert.False(state.SetEnabled(false));
        Assert.False(state.Enabled);
    }

    [Fact]
    public void SupportedHost_CanStartWithThePreferenceOff()
    {
        var state = new GlassActivationState(isSupported: true, defaultEnabled: false);

        Assert.False(state.Enabled);
        Assert.True(state.SetEnabled(true));
        Assert.True(state.Enabled);
        Assert.True(state.SetEnabled(false));
        Assert.False(state.Enabled);
    }
}
