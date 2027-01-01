using System.Net;
using System.Runtime.ExceptionServices;
using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Photos;

/// <summary>
/// Read-only recursive scanner for the current account's /drive/root tree. Each fetched page
/// is committed together with its nextLink and newly discovered folders, so cancellation,
/// failure or an app restart can continue from the last completed page.
/// </summary>
public sealed class PhotoLibraryScanner
{
    private readonly PhotoLibraryStore _store;
    private readonly IOneDrivePhotoSource _source;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<DateTimeOffset> _clock;
    private readonly int _maxRateLimitRetries;
    private readonly int _maxConcurrency;

    public PhotoLibraryScanner(
        PhotoLibraryStore store,
        IOneDrivePhotoSource source,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Func<DateTimeOffset>? clock = null,
        int maxRateLimitRetries = 2,
        int maxConcurrency = 1)
    {
        _store = store;
        _source = source;
        _delay = delay ?? Task.Delay;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _maxRateLimitRetries = Math.Max(0, maxRateLimitRetries);
        _maxConcurrency = Math.Clamp(maxConcurrency, 1, 8);
    }

    public async Task<PhotoScanResult> ScanAsync(
        string driveId,
        bool forceNew = false,
        IProgress<PhotoScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(driveId))
        {
            throw new PhotoScanException(PhotoScanFailureKind.NotSignedIn, PhotoScanFailure.MessageFor(PhotoScanFailureKind.NotSignedIn));
        }

        await _store.InitializeAsync(cancellationToken).ConfigureAwait(false);
        var resumable = forceNew
            ? null
            : await _store.GetResumableScanAsync(driveId, cancellationToken).ConfigureAwait(false);
        var skippedFolders = 0;
        string scanId;

        if (resumable is not null)
        {
            await _store.ResumeScanAsync(driveId, _clock(), cancellationToken).ConfigureAwait(false);
            scanId = resumable.ScanId!;
            var initial = await _store.GetStatisticsAsync(driveId, cancellationToken).ConfigureAwait(false);
            progress?.Report(new PhotoScanProgress(
                resumable.ScannedFolders,
                resumable.FoundPhotos,
                initial.ActivePhotos,
                skippedFolders,
                resumable.CurrentFolderPath,
                _clock()));
        }
        else
        {
            scanId = Guid.NewGuid().ToString("N");
            DriveItem root;
            try
            {
                root = await CallWithRetryAsync(
                    token => _source.GetPhotoRootAsync(token),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var failure = PhotoScanFailure.From(ex);
                await _store.RecordScanFailureBeforeStartAsync(
                    driveId,
                    failure.Kind,
                    failure.Message,
                    _clock(),
                    CancellationToken.None).ConfigureAwait(false);
                throw failure;
            }

            try
            {
                if (await _store.IsRootUnchangedAsync(driveId, root, cancellationToken).ConfigureAwait(false))
                {
                    await _store.CompleteUnchangedRootAsync(
                        driveId,
                        scanId,
                        _clock(),
                        root,
                        cancellationToken).ConfigureAwait(false);
                    var stats = await _store.GetStatisticsAsync(driveId, cancellationToken).ConfigureAwait(false);
                    progress?.Report(new PhotoScanProgress(0, 0, stats.ActivePhotos, 0, null, _clock()));
                    return new PhotoScanResult(PhotoScanStatus.Completed, 0, 0, 0, 0, RootUnchanged: true);
                }

                await _store.BeginFullScanAsync(driveId, scanId, _clock(), root, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var failure = PhotoScanFailure.From(ex);
                await _store.RecordScanFailureBeforeStartAsync(
                    driveId,
                    failure.Kind,
                    failure.Message,
                    _clock(),
                    CancellationToken.None).ConfigureAwait(false);
                throw failure;
            }
        }

        try
        {
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var workerToken = linkedCts.Token;
            Exception? firstFailure = null;
            var failureGate = new object();

            async Task WorkerAsync()
            {
                try
                {
                    while (true)
                    {
                        workerToken.ThrowIfCancellationRequested();
                        var work = await _store.ClaimNextWorkAsync(driveId, workerToken).ConfigureAwait(false);
                        if (work is null)
                        {
                            if (!await _store.HasPendingWorkAsync(driveId, workerToken).ConfigureAwait(false))
                            {
                                break;
                            }

                            // Other workers are currently fetching pages that may enqueue more
                            // folders; wait briefly instead of exiting the worker pool early.
                            await Task.Delay(25, workerToken).ConfigureAwait(false);
                            continue;
                        }

                        var page = await CallWithRetryAsync(
                            token => _source.GetPhotoChildrenPageAsync(work.Path, work.NextLink, token),
                            workerToken).ConfigureAwait(false);
                        var applied = await _store.ApplyChildrenPageAsync(
                            driveId,
                            scanId,
                            work,
                            page.Value,
                            page.NextLink,
                            _clock(),
                            workerToken).ConfigureAwait(false);
                        var skippedSoFar = Interlocked.Add(ref skippedFolders, applied.SkippedFolders);
                        progress?.Report(new PhotoScanProgress(
                            applied.ScannedFolders,
                            applied.FoundPhotos,
                            applied.ActivePhotos,
                            skippedSoFar,
                            work.Path,
                            _clock()));
                    }
                }
                catch (OperationCanceledException) when (workerToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lock (failureGate)
                    {
                        firstFailure ??= ex;
                    }

                    linkedCts.Cancel();
                    throw;
                }
            }

            var workers = new Task[_maxConcurrency];
            for (var index = 0; index < workers.Length; index++)
            {
                workers[index] = WorkerAsync();
            }

            try
            {
                await Task.WhenAll(workers).ConfigureAwait(false);
            }
            catch
            {
                // Every worker exception is observed here; the first real failure is rethrown
                // below rather than a cancellation caused by that failure.
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (firstFailure is not null)
            {
                ExceptionDispatchInfo.Capture(firstFailure).Throw();
            }

            var completion = await _store.CompleteScanAsync(driveId, scanId, _clock(), cancellationToken)
                .ConfigureAwait(false);
            return completion with { SkippedFolders = Volatile.Read(ref skippedFolders), RootUnchanged = false };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _store.PauseScanAsync(driveId, _clock(), CancellationToken.None).ConfigureAwait(false);
                var paused = await _store.GetScanStateAsync(driveId, CancellationToken.None).ConfigureAwait(false);
                return new PhotoScanResult(
                    PhotoScanStatus.Paused,
                    paused.ScannedFolders,
                    paused.FoundPhotos,
                    0,
                    Volatile.Read(ref skippedFolders),
                    RootUnchanged: false);
            }
            catch (ObjectDisposedException)
            {
                // The app is shutting down; it is safe to stop without persisting more progress.
                return new PhotoScanResult(PhotoScanStatus.Paused, 0, 0, 0, skippedFolders, RootUnchanged: false);
            }
        }
        catch (Exception ex)
        {
            var failure = PhotoScanFailure.From(ex);
            await _store.FailScanAsync(
                driveId,
                failure.Kind,
                failure.Message,
                _clock(),
                CancellationToken.None).ConfigureAwait(false);
            throw failure;
        }
    }

    private async Task<T> CallWithRetryAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await operation(cancellationToken).ConfigureAwait(false);
            }
            catch (GraphException ex) when (
                ex.StatusCode == HttpStatusCode.TooManyRequests
                && attempt < _maxRateLimitRetries)
            {
                // The underlying client already performed its short bounded retry loop.
                // The scanner honors the server's Retry-After across the longer backoff.
                var delay = ex.RetryAfter ?? TimeSpan.FromSeconds(1 << attempt);
                if (delay < TimeSpan.Zero)
                {
                    delay = TimeSpan.Zero;
                }

                await _delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
