using System.IO.Compression;
using SharpCompress.Readers;

namespace BetterOneDrive.Core.Archives;

public sealed record ArchiveEntryInfo(string Key, bool IsDirectory, long Size, DateTime? Modified);

public sealed record ArchiveExtractionResult(
    int FileCount,
    long TotalBytes,
    IReadOnlyList<string> Files);

/// <summary>
/// Lists and extracts ZIP, RAR, 7Z and TAR archives locally with SharpCompress. Extraction
/// always writes into a caller-provided scratch directory and rejects path traversal entries.
/// </summary>
public sealed class ArchiveService
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".rar", ".7z", ".tar", ".tgz", ".gz", ".bz2", ".xz", ".zipx"
    };

    private const long DefaultMaxExtractedBytes = 4L * 1024 * 1024 * 1024;
    private const int DefaultMaxExtractedFiles = 50000;

    public static bool IsSupported(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        if (SupportedExtensions.Contains(extension))
        {
            return true;
        }

        return extension.Equals(".gz", StringComparison.OrdinalIgnoreCase)
               || fileName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
               || fileName.EndsWith(".tar.bz2", StringComparison.OrdinalIgnoreCase)
               || fileName.EndsWith(".tar.xz", StringComparison.OrdinalIgnoreCase);
    }

    public IReadOnlyList<ArchiveEntryInfo> ListEntries(string archivePath)
    {
        using var stream = File.OpenRead(archivePath);
        using var reader = ReaderFactory.OpenReader(stream, new ReaderOptions());
        var entries = new List<ArchiveEntryInfo>();
        while (reader.MoveToNextEntry())
        {
            var entry = reader.Entry;
            entries.Add(new ArchiveEntryInfo(
                entry.Key ?? string.Empty,
                entry.IsDirectory,
                entry.Size,
                entry.LastModifiedTime));
        }

        return entries;
    }

    public async Task<ArchiveExtractionResult> ExtractToDirectoryAsync(
        string archivePath,
        string destinationDirectory,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default,
        long maxExtractedBytes = DefaultMaxExtractedBytes,
        int maxExtractedFiles = DefaultMaxExtractedFiles)
    {
        var root = Path.GetFullPath(destinationDirectory);
        Directory.CreateDirectory(root);
        var rootPrefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var files = new List<string>();
        long totalBytes = 0;

        using var stream = File.OpenRead(archivePath);
        using var reader = ReaderFactory.OpenReader(stream, new ReaderOptions());
        while (reader.MoveToNextEntry())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = reader.Entry;
            if (entry.IsDirectory)
            {
                continue;
            }

            var key = entry.Key ?? string.Empty;
            var relative = key.Replace('\\', '/').TrimStart('/');
            if (relative.Length == 0 || relative.Contains(':') || relative.StartsWith('/'))
            {
                throw new InvalidDataException("压缩包包含不安全的条目路径：" + key);
            }

            var segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0 || segments.Any(segment => segment is "." or ".."))
            {
                throw new InvalidDataException("压缩包包含不安全的条目路径：" + key);
            }

            var target = Path.GetFullPath(Path.Combine(root, Path.Combine(segments)));
            if (!target.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("压缩包条目会写入目标目录之外：" + key);
            }

            if (files.Count >= maxExtractedFiles)
            {
                throw new InvalidDataException($"压缩包内的文件超过 {maxExtractedFiles} 个，已停止解压。");
            }

            var directory = Path.GetDirectoryName(target);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using (var input = reader.OpenEntryStream())
            using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 81920))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    totalBytes += read;
                    if (totalBytes > maxExtractedBytes)
                    {
                        throw new InvalidDataException("压缩包解压后的内容超过大小上限，已停止解压。");
                    }

                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    if (entry.Size > 0)
                    {
                        progress?.Report(Math.Clamp(totalBytes * 1d / entry.Size, 0d, 1d));
                    }
                }
            }

            files.Add(relative);
        }

        progress?.Report(1d);
        return new ArchiveExtractionResult(files.Count, totalBytes, files);
    }
}
