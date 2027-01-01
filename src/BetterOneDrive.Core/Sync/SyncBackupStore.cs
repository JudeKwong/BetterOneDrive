namespace BetterOneDrive.Core.Sync;

/// <summary>
/// Keeps a local copy of files that a sync is about to overwrite, so a rollback can restore
/// them. Backups live under the application data directory and are pruned by count and size.
/// </summary>
public sealed class SyncBackupStore
{
    public SyncBackupStore(string directory)
    {
        RootDirectory = directory;
    }

    public string RootDirectory { get; }

    /// <summary>
    /// Copies <paramref name="localPath"/> into the run's backup directory and returns the
    /// backup path relative to the store root (used for rollback). Throws on IO failure so the
    /// caller can avoid overwriting a file that could not be backed up.
    /// </summary>
    public string BackupFile(string runId, string relativePath, string localPath)
    {
        var safeRelative = NormalizeRelative(relativePath);
        var backupRelative = Path.Combine(runId, safeRelative);
        var backupFull = Path.Combine(RootDirectory, backupRelative);
        var directory = Path.GetDirectoryName(backupFull);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.Copy(localPath, backupFull, true);
        return backupRelative;
    }

    public bool Exists(string backupRelativePath)
    {
        try
        {
            return File.Exists(Path.Combine(RootDirectory, backupRelativePath));
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    public void RestoreFile(string backupRelativePath, string targetLocalPath)
    {
        var backupFull = Path.Combine(RootDirectory, backupRelativePath);
        if (!File.Exists(backupFull))
        {
            throw new FileNotFoundException("回滚备份文件不存在。", backupFull);
        }

        var directory = Path.GetDirectoryName(targetLocalPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.Copy(backupFull, targetLocalPath, true);
    }

    public long GetRunSize(string runId)
    {
        var directory = Path.Combine(RootDirectory, runId);
        if (!Directory.Exists(directory))
        {
            return 0;
        }

        try
        {
            return new DirectoryInfo(directory)
                .EnumerateFiles("*", SearchOption.AllDirectories)
                .Sum(file => file.Length);
        }
        catch (IOException)
        {
            return 0;
        }
    }

    /// <summary>
    /// Removes backups for runs that are no longer retained and, when the total exceeds
    /// <paramref name="maxTotalBytes"/>, drops the oldest run directories first.
    /// <paramref name="newestRunIds"/> is ordered newest first.
    /// </summary>
    public int Prune(IReadOnlyList<string> newestRunIds, int keepRuns, long maxTotalBytes)
    {
        var removed = 0;
        var keep = Math.Max(1, keepRuns);
        var keepSet = new HashSet<string>(newestRunIds.Take(keep), StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(RootDirectory))
        {
            return 0;
        }

        foreach (var directory in Directory.GetDirectories(RootDirectory))
        {
            var name = Path.GetFileName(directory);
            if (!keepSet.Contains(name))
            {
                if (TryDeleteDirectory(directory))
                {
                    removed++;
                }
            }
        }

        long total = Directory.GetDirectories(RootDirectory)
            .Sum(directory => DirectorySize(directory));
        for (var index = newestRunIds.Count - 1; index >= 0 && total > maxTotalBytes && total > 0; index--)
        {
            var candidate = newestRunIds[index];
            var directory = Path.Combine(RootDirectory, candidate);
            if (!Directory.Exists(directory))
            {
                continue;
            }

            var size = DirectorySize(directory);
            if (TryDeleteDirectory(directory))
            {
                removed++;
                total -= size;
            }
        }

        return removed;
    }

    private static long DirectorySize(string directory)
    {
        try
        {
            return Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static bool TryDeleteDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string NormalizeRelative(string relativePath)
    {
        var normalized = relativePath.Replace('\\', '/').Trim('/');
        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(part => part is "." or ".."))
        {
            throw new ArgumentException("同步相对路径不合法。", nameof(relativePath));
        }

        return Path.Combine(parts);
    }
}
