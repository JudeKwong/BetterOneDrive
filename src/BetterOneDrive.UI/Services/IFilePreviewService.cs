namespace BetterOneDrive.UI.Services;

public sealed record FilePreviewRequest(
    string ItemId,
    string FileName,
    long Size,
    string? MimeType,
    string? WebUrl);

public enum PreviewNavigationDirection
{
    Previous,
    Next
}

public interface IFilePreviewService
{
    bool IsAvailable { get; }

    Task ShowAsync(
        FilePreviewRequest request,
        IReadOnlyList<FilePreviewRequest>? sequence = null,
        int index = 0,
        CancellationToken cancellationToken = default);
}