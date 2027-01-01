using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using BetterOneDrive.Core.Network;
using BetterOneDrive.Core.Services;
using Windows.Networking.Connectivity;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Windows network awareness backed by the WinRT connection-cost API, so metered Wi-Fi,
/// cellular links, roaming and data-cap states are visible. Falls back to the interface
/// classification from <see cref="SystemNetworkMonitor"/> when the WinRT query fails.
/// </summary>
public sealed class WindowsNetworkMonitor : INetworkMonitor
{
    private readonly object _sync = new();
    private NetworkSnapshot _current;
    private bool _disposed;

    public WindowsNetworkMonitor()
    {
        _current = Detect();
        Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged += OnWinRtStatusChanged;
        NetworkChange.NetworkAvailabilityChanged += OnAvailabilityChanged;
        NetworkChange.NetworkAddressChanged += OnAddressChanged;
    }

    public NetworkSnapshot Current
    {
        get
        {
            lock (_sync)
            {
                return _current;
            }
        }
    }

    public event EventHandler<NetworkSnapshot>? Changed;

    public void Refresh()
    {
        var next = Detect();
        NetworkSnapshot? changed = null;
        lock (_sync)
        {
            if (next != _current)
            {
                _current = next;
                changed = next;
            }
        }

        if (changed is not null)
        {
            Changed?.Invoke(this, changed);
        }
    }

    private static NetworkSnapshot Detect()
    {
        try
        {
            var profile = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
            if (profile is null)
            {
                return new NetworkSnapshot(false, NetworkKind.Offline, false);
            }

            var level = profile.GetNetworkConnectivityLevel();
            if (level is not (NetworkConnectivityLevel.InternetAccess or NetworkConnectivityLevel.ConstrainedInternetAccess))
            {
                return new NetworkSnapshot(false, NetworkKind.Offline, false);
            }

            var cost = profile.GetConnectionCost();
            var metered = cost.NetworkCostType is NetworkCostType.Fixed or NetworkCostType.Variable;
            var cellular = profile.IsWwanConnectionProfile;
            var wifi = profile.IsWlanConnectionProfile;
            var kind = cellular
                ? NetworkKind.Cellular
                : wifi
                    ? NetworkKind.WiFi
                    : HasEthernet() ? NetworkKind.Ethernet : NetworkKind.Other;
            return new NetworkSnapshot(
                true,
                kind,
                metered || cellular,
                cost.Roaming,
                cost.OverDataLimit);
        }
        catch (Exception ex)
        {
            AppLog.Error("WinRT network cost query failed; using interface classification.", ex);
            return ClassifyByInterface();
        }
    }

    private static bool HasEthernet()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Any(item =>
                item.OperationalStatus == OperationalStatus.Up
                && item.NetworkInterfaceType == NetworkInterfaceType.Ethernet);
        }
        catch (NetworkInformationException)
        {
            return false;
        }
    }

    private static NetworkSnapshot ClassifyByInterface()
    {
        try
        {
            var up = NetworkInterface.GetAllNetworkInterfaces()
                .Where(item => item.OperationalStatus == OperationalStatus.Up
                               && item.NetworkInterfaceType != NetworkInterfaceType.Loopback
                               && item.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .ToList();
            if (up.Count == 0)
            {
                return new NetworkSnapshot(false, NetworkKind.Offline, false);
            }

            var cellular = up.Any(item => item.NetworkInterfaceType is NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2);
            var wifi = up.Any(item => item.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
            var ethernet = up.Any(item => item.NetworkInterfaceType == NetworkInterfaceType.Ethernet);
            if (cellular && !wifi && !ethernet)
            {
                return new NetworkSnapshot(true, NetworkKind.Cellular, true);
            }

            return new NetworkSnapshot(true, wifi ? NetworkKind.WiFi : ethernet ? NetworkKind.Ethernet : NetworkKind.Other, false);
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
        {
            return NetworkSnapshot.Online;
        }
    }

    private void OnWinRtStatusChanged(object sender) => Refresh();

    private void OnAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e) => Refresh();

    private void OnAddressChanged(object? sender, EventArgs e) => Refresh();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged -= OnWinRtStatusChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnAvailabilityChanged;
        NetworkChange.NetworkAddressChanged -= OnAddressChanged;
    }
}

/// <summary>Windows idle detection using the last input timestamp.</summary>
public sealed class WindowsIdleProvider : IIdleStateProvider
{
    public bool IsIdle(TimeSpan threshold)
    {
        try
        {
            var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref info))
            {
                return true;
            }

            var idleMilliseconds = GetTickCount64() - info.Time;
            return idleMilliseconds >= (ulong)Math.Max(0, threshold.TotalMilliseconds);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return true;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;

        public uint Time;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("kernel32.dll")]
    private static extern ulong GetTickCount64();
}
