namespace BetterOneDrive.Core.Models;

public readonly record struct FolderDownloadProgress(
    int CompletedFiles,
    int TotalFiles,
    long TransferredBytes,
    long TotalBytes,
    string? CurrentFile)
{
    public double Percentage => TotalBytes > 0
        ? Math.Clamp(TransferredBytes * 100d / TotalBytes, 0d, 100d)
        : 0d;
}

public sealed record FolderDownloadResult(int FileCount, long TotalBytes);