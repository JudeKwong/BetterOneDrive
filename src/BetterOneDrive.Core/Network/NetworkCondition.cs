namespace BetterOneDrive.Core.Network;

public enum NetworkKind
{
    Offline,
    WiFi,
    Ethernet,
    Cellular,
    Other
}

/// <summary>A snapshot of the current internet connection and its cost.</summary>
public sealed record NetworkSnapshot(
    bool IsOnline,
    NetworkKind Kind,
    bool IsMetered,
    bool IsRoaming = false,
    bool OverDataLimit = false)
{
    public static NetworkSnapshot Online { get; } = new(true, NetworkKind.Other, false);

    public bool IsWifi => Kind == NetworkKind.WiFi;

    public bool IsCellular => Kind == NetworkKind.Cellular;

    public string DisplayText
    {
        get
        {
            if (!IsOnline)
            {
                return "离线";
            }

            var transport = Kind switch
            {
                NetworkKind.WiFi => "Wi-Fi",
                NetworkKind.Ethernet => "有线网络",
                NetworkKind.Cellular => "移动网络",
                NetworkKind.Other => "网络",
                _ => "网络"
            };
            var notes = new List<string>();
            if (IsMetered)
            {
                notes.Add("按流量计费");
            }

            if (IsRoaming)
            {
                notes.Add("漫游");
            }

            return notes.Count == 0 ? transport : $"{transport}（{string.Join("、", notes)}）";
        }
    }
}

/// <summary>Supplies network state changes. Platform heads implement the detection.</summary>
public interface INetworkMonitor : IDisposable
{
    NetworkSnapshot Current { get; }

    event EventHandler<NetworkSnapshot>? Changed;

    void Refresh();
}

/// <summary>Reports whether the user has been idle long enough for background work.</summary>
public interface IIdleStateProvider
{
    bool IsIdle(TimeSpan threshold);
}

/// <summary>Fallback used on platforms without an idle detector: never blocks background sync.</summary>
public sealed class AlwaysIdleProvider : IIdleStateProvider
{
    public bool IsIdle(TimeSpan threshold) => true;
}

/// <summary>User-facing network policy derived from settings.</summary>
public sealed record NetworkPolicy(bool PauseOnMetered, bool SyncOnlyOnWifi, bool SyncOnlyWhenIdle)
{
    public static NetworkPolicy Unrestricted { get; } = new(false, false, false);

    /// <summary>True when a transfer may run now; metered/roaming/over-limit links pause when configured.</summary>
    public bool CanTransfer(NetworkSnapshot snapshot)
    {
        if (!snapshot.IsOnline)
        {
            return false;
        }

        return !PauseOnMetered || !(snapshot.IsMetered || snapshot.OverDataLimit || snapshot.IsRoaming);
    }

    /// <summary>Automatic and manual sync additionally obeys the Wi-Fi-only and idle-only switches.</summary>
    public bool CanSync(NetworkSnapshot snapshot, bool isIdle)
    {
        if (!CanTransfer(snapshot))
        {
            return false;
        }

        if (SyncOnlyOnWifi && !snapshot.IsWifi)
        {
            return false;
        }

        return !SyncOnlyWhenIdle || isIdle;
    }

    public string DescribeTransferBlock(NetworkSnapshot snapshot)
    {
        if (!snapshot.IsOnline)
        {
            return "当前离线，传输将在恢复网络后继续。";
        }

        return "当前为按流量计费网络，传输已暂停，等待不计量的网络后继续。";
    }

    public string DescribeSyncBlock(NetworkSnapshot snapshot, bool isIdle)
    {
        if (!snapshot.IsOnline)
        {
            return "当前离线，同步已跳过。";
        }

        if (!CanTransfer(snapshot))
        {
            return "当前为按流量计费网络，同步已跳过。";
        }

        if (SyncOnlyOnWifi && !snapshot.IsWifi)
        {
            return "已设置为仅 Wi-Fi 同步，当前不是 Wi-Fi 网络，同步已跳过。";
        }

        if (SyncOnlyWhenIdle && !isIdle)
        {
            return "已设置为仅在空闲时同步，当前正在使用电脑，同步已跳过。";
        }

        return string.Empty;
    }
}

/// <summary>
/// Lets transfers wait until the network policy allows them, and wakes them when the network
/// changes. The gate never starts a transfer while blocked.
/// </summary>
public sealed class NetworkTransferGate : IDisposable
{
    private readonly INetworkMonitor _monitor;
    private readonly Func<NetworkPolicy> _policy;
    private readonly object _sync = new();
    private TaskCompletionSource<bool> _allowed = CreateCompleted();
    private bool _disposed;

    public NetworkTransferGate(INetworkMonitor monitor, Func<NetworkPolicy> policy)
    {
        _monitor = monitor;
        _policy = policy;
        _monitor.Changed += OnMonitorChanged;
        if (!_policy().CanTransfer(_monitor.Current))
        {
            // Start blocked: callers must wait for a network change instead of observing the
            // completed initial gate and spinning.
            _allowed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public bool IsAllowed
    {
        get
        {
            lock (_sync)
            {
                return _policy().CanTransfer(_monitor.Current);
            }
        }
    }

    public async Task WaitUntilAllowedAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            Task wait;
            lock (_sync)
            {
                if (_policy().CanTransfer(_monitor.Current))
                {
                    return;
                }

                wait = _allowed.Task;
            }

            await wait.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private void OnMonitorChanged(object? sender, NetworkSnapshot snapshot)
    {
        TaskCompletionSource<bool>? release = null;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (_policy().CanTransfer(snapshot))
            {
                if (!_allowed.Task.IsCompleted)
                {
                    release = _allowed;
                }
            }
            else if (_allowed.Task.IsCompleted)
            {
                _allowed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        release?.TrySetResult(true);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (!_allowed.Task.IsCompleted)
            {
                _allowed.TrySetResult(true);
            }
        }

        _monitor.Changed -= OnMonitorChanged;
    }

    private static TaskCompletionSource<bool> CreateCompleted()
    {
        var source = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.SetResult(true);
        return source;
    }
}
