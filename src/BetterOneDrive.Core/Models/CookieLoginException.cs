namespace BetterOneDrive.Core.Models;

public sealed class CookieLoginException : Exception
{
    public CookieLoginException(string message)
        : base(message)
    {
    }

    public CookieLoginException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
