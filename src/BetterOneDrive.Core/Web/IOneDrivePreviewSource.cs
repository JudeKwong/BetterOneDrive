using System.Net;
using System.Net.Http;

namespace BetterOneDrive.Core.Web;

public sealed class PreviewRangeResponse : IDisposable
{
    public required HttpResponseMessage Response { get; init; }

    public required Stream Content { get; init; }

    public long? TotalLength { get; init; }

    public long? RangeStart { get; init; }

    public long? RangeEnd { get; init; }

    public string? ContentType { get; init; }

    public void Dispose()
    {
        Content.Dispose();
        Response.Dispose();
    }
}

public interface IOneDrivePreviewSource
{
    Task<PreviewRangeResponse> OpenRangeAsync(
        string itemId,
        long? from,
        long? to,
        CancellationToken cancellationToken = default);
}

/// <summary>Allows the text preview window to save edited text back to the item.</summary>
public interface IOneDriveTextWriter
{
    Task UpdateTextItemAsync(string itemId, string content, CancellationToken cancellationToken = default);
}
