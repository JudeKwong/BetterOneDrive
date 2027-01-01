using BetterOneDrive.Core.Network;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class NetworkPolicyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void PauseOnMetered_BlocksMeteredRoamingAndOverLimitTransfers()
    {
        var policy = new NetworkPolicy(PauseOnMetered: true, SyncOnlyOnWifi: false, SyncOnlyWhenIdle: false);

        Assert.False(policy.CanTransfer(new NetworkSnapshot(true, NetworkKind.Cellular, true)));
        Assert.False(policy.CanTransfer(new NetworkSnapshot(true, NetworkKind.WiFi, false, IsRoaming: true)));
        Assert.False(policy.CanTransfer(new NetworkSnapshot(true, NetworkKind.Ethernet, false, OverDataLimit: true)));
        Assert.True(policy.CanTransfer(new NetworkSnapshot(true, NetworkKind.WiFi, false)));
        Assert.True(policy.CanTransfer(new NetworkSnapshot(true, NetworkKind.Ethernet, false)));
        Assert.False(policy.CanTransfer(new NetworkSnapshot(false, NetworkKind.Offline, false)));
    }

    [Fact]
    public void PauseOnMeteredOff_AllowsMeteredTransferButStillBlocksOffline()
    {
        var policy = new NetworkPolicy(false, false, false);

        Assert.True(policy.CanTransfer(new NetworkSnapshot(true, NetworkKind.Cellular, true)));
        Assert.False(policy.CanTransfer(new NetworkSnapshot(false, NetworkKind.Offline, false)));
    }

    [Fact]
    public void SyncOnlyOnWifi_AllowsWifiButBlocksEthernetAndCellular()
    {
        var policy = new NetworkPolicy(false, SyncOnlyOnWifi: true, SyncOnlyWhenIdle: false);

        Assert.True(policy.CanSync(new NetworkSnapshot(true, NetworkKind.WiFi, false), isIdle: false));
        Assert.False(policy.CanSync(new NetworkSnapshot(true, NetworkKind.Ethernet, false), isIdle: false));
        Assert.False(policy.CanSync(new NetworkSnapshot(true, NetworkKind.Cellular, true), isIdle: false));
        Assert.Contains("仅 Wi-Fi", policy.DescribeSyncBlock(new NetworkSnapshot(true, NetworkKind.Ethernet, false), false));
    }

    [Fact]
    public void SyncOnlyWhenIdle_RequiresIdleState()
    {
        var policy = new NetworkPolicy(false, false, SyncOnlyWhenIdle: true);

        Assert.False(policy.CanSync(new NetworkSnapshot(true, NetworkKind.Ethernet, false), isIdle: false));
        Assert.True(policy.CanSync(new NetworkSnapshot(true, NetworkKind.Ethernet, false), isIdle: true));
        Assert.Contains("空闲", policy.DescribeSyncBlock(new NetworkSnapshot(true, NetworkKind.Ethernet, false), false));
    }

    [Fact]
    public async Task Gate_WaitsWhileMeteredAndReleasesWhenNetworkChanges()
    {
        var monitor = new FakeMonitor(new NetworkSnapshot(true, NetworkKind.Cellular, true));
        using var gate = new NetworkTransferGate(monitor, () => new NetworkPolicy(true, false, false));

        Assert.False(gate.IsAllowed);
        var wait = gate.WaitUntilAllowedAsync(Token);
        await Task.Delay(50, Token);
        Assert.False(wait.IsCompleted);

        monitor.Set(new NetworkSnapshot(true, NetworkKind.WiFi, false));
        await wait.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.True(gate.IsAllowed);
    }

    [Fact]
    public async Task Gate_AwaitsCancellationWhileBlocked()
    {
        var monitor = new FakeMonitor(new NetworkSnapshot(false, NetworkKind.Offline, false));
        using var gate = new NetworkTransferGate(monitor, () => new NetworkPolicy(true, false, false));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var wait = gate.WaitUntilAllowedAsync(cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
    }

    [Fact]
    public async Task Gate_BecomesBlockedAgainAfterMeteredNetworkReturns()
    {
        var monitor = new FakeMonitor(new NetworkSnapshot(true, NetworkKind.WiFi, false));
        using var gate = new NetworkTransferGate(monitor, () => new NetworkPolicy(true, false, false));
        Assert.True(gate.IsAllowed);

        monitor.Set(new NetworkSnapshot(true, NetworkKind.Cellular, true));
        Assert.False(gate.IsAllowed);
        var wait = gate.WaitUntilAllowedAsync(Token);
        Assert.False(wait.IsCompleted);
        monitor.Set(new NetworkSnapshot(true, NetworkKind.WiFi, false));
        await wait.WaitAsync(TimeSpan.FromSeconds(5), Token);
    }

    [Fact]
    public void Snapshot_DisplayText_DescribesTransportAndCost()
    {
        Assert.Equal("离线", new NetworkSnapshot(false, NetworkKind.Offline, false).DisplayText);
        Assert.Equal("Wi-Fi", new NetworkSnapshot(true, NetworkKind.WiFi, false).DisplayText);
        Assert.Equal("移动网络（按流量计费）", new NetworkSnapshot(true, NetworkKind.Cellular, true).DisplayText);
        Assert.Equal("Wi-Fi（按流量计费）", new NetworkSnapshot(true, NetworkKind.WiFi, true).DisplayText);
    }

    private sealed class FakeMonitor : INetworkMonitor
    {
        public FakeMonitor(NetworkSnapshot initial)
        {
            Current = initial;
        }

        public NetworkSnapshot Current { get; private set; }

        public event EventHandler<NetworkSnapshot>? Changed;

        public void Set(NetworkSnapshot snapshot)
        {
            Current = snapshot;
            Changed?.Invoke(this, snapshot);
        }

        public void Refresh()
        {
        }

        public void Dispose()
        {
        }
    }
}
