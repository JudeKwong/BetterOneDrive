namespace BetterOneDrive.Core.Models;

public sealed class OAuthException : Exception
{
    public OAuthException(string errorCode, string description, Exception? innerException = null)
        : base(string.IsNullOrWhiteSpace(description) ? errorCode : description, innerException)
    {
        ErrorCode = errorCode;
        Description = description;
    }

    public string ErrorCode { get; }

    public string Description { get; }
}

public sealed class AuthenticationRequiredException : Exception
{
    public AuthenticationRequiredException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}