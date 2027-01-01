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

    /// <summary>
    /// 后台预取这些文件的预览数据（目前只对图片生效：按 4 MiB 分块预取完整图片，失败会被吞掉）。
    /// 用于「选中即预取」和查看器里预热前后相邻项，让打开与翻页更接近瞬时。
    /// </summary>
    Task PrefetchAsync(IReadOnlyList<FilePreviewRequest> requests, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
