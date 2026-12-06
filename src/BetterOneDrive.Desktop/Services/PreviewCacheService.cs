using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterOneDrive.Core.Services;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

internal sealed class PreviewCacheService : IPreviewCacheService, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;

    public PreviewCacheService(string? configuredRoot = null)
    {
        DefaultRootDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BetterOneDrive",
            "PreviewCache");
        var resolvedRoot = ResolveRoot(configuredRoot);
        var sessionName = "session-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N");
        var resolvedSession = Path.Combine(resolvedRoot, sessionName);
        try
        {
            Directory.CreateDirectory(resolvedSession);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not create the configured preview cache directory; using the temporary directory.", ex);
            resolvedRoot = Path.Combine(
                Path.GetTempPath(),
                "BetterOneDrive",
                "PreviewCache-" + Environment.ProcessId);
            resolvedSession = Path.Combine(resolvedRoot, sessionName);
            Directory.CreateDirectory(resolvedSession);
        }

        RootDirectory = resolvedRoot;
        SessionDirectory = resolvedSession;
    }
    public string RootDirectory { get; }

    public string DefaultRootDirectory { get; }

    public string SessionDirectory { get; }

    public Task<PreviewCacheInfo> GetInfoAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(RootDirectory))
            {
                return new PreviewCacheInfo(RootDirectory, 0, 0);
            }

            long total = 0;
            var count = 0;
            foreach (var file in Directory.EnumerateFiles(RootDirectory, "*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    total += new FileInfo(file).Length;
                    count++;
                }
                catch (IOException)
                {
                    // A file may disappear while the preview session is closing.
                }
            }

            return new PreviewCacheInfo(RootDirectory, total, count);
        }, cancellationToken);
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Directory.Exists(RootDirectory))
            {
                foreach (var directory in Directory.EnumerateDirectories(RootDirectory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    TryDeleteDirectory(directory);
                }

                foreach (var file in Directory.EnumerateFiles(RootDirectory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    TryDeleteFile(file);
                }
            }

            Directory.CreateDirectory(SessionDirectory);
            AppLog.Info("Preview cache cleared.");
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        TryDeleteDirectory(SessionDirectory);
    }

    private string ResolveRoot(string? configuredRoot)
    {
        if (string.IsNullOrWhiteSpace(configuredRoot)) return DefaultRootDirectory;
        try { return Path.GetFullPath(configuredRoot); }
        catch (Exception ex) { AppLog.Info("Invalid preview cache directory: " + ex.GetType().Name); return DefaultRootDirectory; }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Info("Could not delete preview cache directory: " + ex.GetType().Name);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Info("Could not delete preview cache file: " + ex.GetType().Name);
        }
    }
}