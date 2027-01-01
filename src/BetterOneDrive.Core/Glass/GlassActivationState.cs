namespace BetterOneDrive.Core.Glass;

/// <summary>
/// Pure policy for the global liquid-glass switch. The user's preference is only effective
/// when the platform supports capture; unsupported hosts can never report an active state.
/// </summary>
public sealed class GlassActivationState
{
    private bool _requested;

    public GlassActivationState(bool isSupported, bool defaultEnabled = true)
    {
        IsSupported = isSupported;
        _requested = isSupported && defaultEnabled;
    }

    public bool IsSupported { get; }

    /// <summary>Whether the preference is currently on and supported.</summary>
    public bool Enabled => IsSupported && _requested;

    /// <summary>
    /// Applies a user preference. Returns true only when the effective state changed, so callers
    /// can raise one runtime notification instead of redrawing for redundant checkbox events.
    /// </summary>
    public bool SetEnabled(bool enabled)
    {
        var next = IsSupported && enabled;
        if (_requested == next)
        {
            return false;
        }

        _requested = next;
        return true;
    }
}
