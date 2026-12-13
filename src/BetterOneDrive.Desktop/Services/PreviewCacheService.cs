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
        var sessionName = "session-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N");

        // A locked-down profile or a stale ACL must never stop the whole application from
        // starting: try the configured location, then the profile and temp locations.
        var candidates = new List<string>();
        void AddCandidate(string? path)
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                candidates.Add(path);
            }
        }

        AddCandidate(ResolveRoot(configuredRoot));
        AddCandidate(DefaultRootDirectory);
        AddCandidate(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BetterOneDrive",
            "PreviewCache-" + Environment.ProcessId));
        AddCandidate(Path.Combine(
            Path.GetTempPath(),
            "BetterOneDrive",
            "PreviewCache-" + Environment.ProcessId));
        AddCandidate(Path.Combine(AppContext.BaseDirectory, "PreviewCache"));

        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var session = Path.Combine(candidate, sessionName);
            try
            {
                Directory.CreateDirectory(session);
                RootDirectory = candidate;
                SessionDirectory = session;
                return;
            }
            catch (Exception ex)
            {
                AppLog.Info($"Preview cache directory unavailable '{candidate}': {ex.GetType().Name}");
            }
        }

        // All candidates failed. Keep the window available; previews that need the cache will
        // simply report the usual per-file error instead of the process dying before startup.
        RootDirectory = Path.Combine(
            Path.GetTempPath(),
            "BetterOneDrive",
            "PreviewCache-" + Environment.ProcessId);
        SessionDirectory = Path.Combine(RootDirectory, sessionName);
        AppLog.Error("No writable preview cache directory was found; preview caching is disabled for this run.");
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
            try
            {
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
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Info("Could not inspect the preview cache: " + ex.GetType().Name);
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

            try
            {
                Directory.CreateDirectory(SessionDirectory);
                AppLog.Info("Preview cache cleared.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Info("Could not recreate the preview cache directory: " + ex.GetType().Name);
            }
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