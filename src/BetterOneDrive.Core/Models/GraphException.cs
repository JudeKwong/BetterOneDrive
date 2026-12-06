using System.Net;

namespace BetterOneDrive.Core.Models;

public sealed class GraphException : Exception
{
    public GraphException(HttpStatusCode statusCode, string? code, string message)
        : base(message)
    {
        StatusCode = statusCode;
        Code = code;
    }

    public HttpStatusCode StatusCode { get; }

    public string? Code { get; }
}