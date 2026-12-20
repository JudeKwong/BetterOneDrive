using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;

namespace BetterOneDrive.Core.Island;

/// <summary>
/// Collects completed transfers and pushes them to WinIslands.
/// Transfers that finish close together (a multi-file download, a folder sync) are merged into one
/// card inside <see cref="DefaultMergeWindow"/> so the island is not rewritten once per file.
/// Everything here is best effort: a missing WinIslands process only produces a log line and an
/// optional <see cref="DeliveryFailed"/> callback, never an exception in the UI thread.
/// </summary>
public sealed class IslandTransferNotifier : IDisposable
{
    /// <summary>How long completed transfers are collected before one card is pushed.</summary>
    public static readonly TimeSpan DefaultMergeWindow = TimeSpan.FromMilliseconds(800);

    private const int MaxPendingNotices = 40;

    private readonly Func<AppSettings> _settings;
    private readonly IIslandPushTransport _transport;
    private readonly bool _ownsTransport;
    private readonly TimeSpan _mergeWindow;
    private readonly object _gate = new();
    private readonly List<IslandNotice> _pending = [];
    private CancellationTokenSource? _debounce;
    private int _cardSequence;
    private bool _disposed;

    /// <param name="settings">Accessor, so settings edits take effect without recreating the notifier.</param>
    /// <param name="transport">Optional transport override (tests).</param>
    /// <param name="mergeWindow">Optional merge window override (tests).</param>
    public IslandTransferNotifier(
        Func<AppSettings> settings,
        IIslandPushTransport? transport = null,
        TimeSpan? mergeWindow = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _transport = transport ?? new IslandPushClient(settings);
        _ownsTransport = transport is null;
        _mergeWindow = mergeWindow ?? DefaultMergeWindow;
    }

    /// <summary>
    /// Raised with a plain-text summary when a card could not be delivered, so the caller can fall
    /// back to its own notification. Invoked on a background thread.
    /// </summary>
    public Action<string, string>? DeliveryFailed { get; set; }

    /// <summary>
    /// Queues one completed transfer. Returns false when island notifications are turned off or the
    /// platform has no WinIslands, in which case the caller should keep its normal notification.
    /// </summary>
    public bool TryReport(IslandNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        if (string.IsNullOrWhiteSpace(notice.Subject))
        {
            return false;
        }

        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        if (!_settings().IslandNotificationsEnabled)
        {
            return false;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return false;
            }

            if (_pending.Count >= MaxPendingNotices)
            {
                _pending.RemoveAt(0);
            }

            _pending.Add(notice);
            RestartDebounceLocked();
        }

        return true;
    }

    /// <summary>Pushes everything pending immediately (shutdown, or a caller that wants a sync card).</summary>
    public async Task FlushAsync()
    {
        IslandNotice[] batch;
        lock (_gate)
        {
            if (_pending.Count == 0)
            {
                return;
            }

            batch = _pending.ToArray();
            _pending.Clear();
            _debounce?.Cancel();
            _debounce?.Dispose();
            _debounce = null;
        }

        var settings = _settings();
        var cardId = "betteronedrive-"
                     + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                     + "-"
                     + Interlocked.Increment(ref _cardSequence);

        IslandPushRequest card;
        try
        {
            card = IslandCardBuilder.Build(
                batch,
                cardId,
                settings.IslandDurationSeconds,
                settings.IslandOpenFolderButton);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not compose the WinIslands card.", ex);
            return;
        }

        IslandPushResult result;
        try
        {
            result = await _transport.PushAsync(card).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            AppLog.Error("WinIslands push threw.", ex);
            result = new IslandPushResult(IslandPushStatus.Unreachable, ex.Message);
        }

        if (result.Delivered || result.Status == IslandPushStatus.Disabled)
        {
            return;
        }

        AppLog.Info($"WinIslands card not delivered ({result.Status}): {result.Error}");
        var handler = DeliveryFailed;
        if (handler is null)
        {
            return;
        }

        try
        {
            handler(
                IslandCardBuilder.BuildSummary(batch),
                result.Error ?? result.Status.ToString());
        }
        catch (Exception ex)
        {
            AppLog.Error("WinIslands fallback handler failed.", ex);
        }
    }

    public void Dispose()
    {
        CancellationTokenSource? pendingTimer;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            // Cards still queued at shutdown are dropped on purpose: flushing here would race the
            // transport disposal below and could block the exit path for the HTTP timeout.
            _pending.Clear();
            pendingTimer = _debounce;
            _debounce = null;
        }

        pendingTimer?.Cancel();
        pendingTimer?.Dispose();

        if (_ownsTransport)
        {
            (_transport as IDisposable)?.Dispose();
        }
    }

    private void RestartDebounceLocked()
    {
        _debounce?.Cancel();
        _debounce?.Dispose();
        var cts = new CancellationTokenSource();
        _debounce = cts;
        _ = DeliverAfterDelayAsync(cts.Token);
    }

    private async Task DeliverAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(_mergeWindow, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await FlushAsync().ConfigureAwait(false);
    }
}
