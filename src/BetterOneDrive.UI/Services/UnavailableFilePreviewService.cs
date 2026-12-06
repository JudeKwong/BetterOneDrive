namespace BetterOneDrive.UI.Services;

public sealed class UnavailableFilePreviewService : IFilePreviewService
{
    public bool IsAvailable => false;

    public Task ShowAsync(
        FilePreviewRequest request,
        IReadOnlyList<FilePreviewRequest>? sequence = null,
        int index = 0,
        CancellationToken cancellationToken = default)
    {
        return Task.FromException(new NotSupportedException("当前平台尚未实现文件预览。"));
    }
}