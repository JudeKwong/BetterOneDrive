namespace BetterOneDrive.Core.Network;

/// <summary>
/// Platform-neutral fallback monitor that classifies the active interface from
/// <see cref="System.Net.NetworkInformation.NetworkInterface"/> and treats cellular links as
/// metered. Windows supplies a richer WinRT-backed monitor; Android and macOS use their own.
/// </summary>
public sealed class SystemNetworkMonitor : INetworkMonitor
{
    private readonly object _sync = new();
    private NetworkSnapshot _current;
    private bool _disposed;

    public SystemNetworkMonitor()
    {
        _current = Detect();
        System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += OnAvailabilityChanged;
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += OnAddressChanged;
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
            var interfaces = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces();
            var up = interfaces
                .Where(item => item.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                               && item.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback
                               && item.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Tunnel)
                .ToList();
            if (up.Count == 0)
            {
                return new NetworkSnapshot(false, NetworkKind.Offline, false);
            }

            var wifi = up.Any(item => item.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211);
            var cellular = up.Any(item => item.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wwanpp
                                          || item.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wwanpp2);
            var ethernet = up.Any(item => item.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Ethernet);
            if (cellular && !wifi && !ethernet)
            {
                return new NetworkSnapshot(true, NetworkKind.Cellular, true);
            }

            if (wifi)
            {
                return new NetworkSnapshot(true, NetworkKind.WiFi, false);
            }

            if (ethernet)
            {
                return new NetworkSnapshot(true, NetworkKind.Ethernet, false);
            }

            return new NetworkSnapshot(true, NetworkKind.Other, false);
        }
        catch (Exception ex) when (ex is System.Net.NetworkInformation.NetworkInformationException or PlatformNotSupportedException)
        {
            return NetworkSnapshot.Online;
        }
    }

    private void OnAvailabilityChanged(object? sender, System.Net.NetworkInformation.NetworkAvailabilityEventArgs e) => Refresh();

    private void OnAddressChanged(object? sender, EventArgs e) => Refresh();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged -= OnAvailabilityChanged;
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= OnAddressChanged;
    }
}
