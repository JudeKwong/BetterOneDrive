namespace BetterOneDrive.UI.Services;

public sealed record PreviewCacheInfo(string Directory, long TotalBytes, int FileCount);

public interface IPreviewCacheService
{
    string RootDirectory { get; }

    string DefaultRootDirectory { get; }

    string SessionDirectory { get; }

    Task<PreviewCacheInfo> GetInfoAsync(CancellationToken cancellationToken = default);

    Task ClearAsync(CancellationToken cancellationToken = default);

    void Dispose();
}