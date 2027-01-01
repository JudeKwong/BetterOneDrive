using System.Net;

namespace BetterOneDrive.Core.Models;

public sealed class GraphException : Exception
{
    public GraphException(
        HttpStatusCode statusCode,
        string? code,
        string message,
        TimeSpan? retryAfter = null)
        : base(message)
    {
        StatusCode = statusCode;
        Code = code;
        RetryAfter = retryAfter;
    }

    public HttpStatusCode StatusCode { get; }

    public string? Code { get; }

    /// <summary>Server supplied Retry-After when present (used by the photo scanner).</summary>
    public TimeSpan? RetryAfter { get; }
}
