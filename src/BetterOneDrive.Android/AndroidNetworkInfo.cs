using Android.Content;
using Android.Net;

namespace BetterOneDrive.Mobile;

/// <summary>Reads the active Android network capabilities used to gate uploads and downloads.</summary>
public static class AndroidNetworkInfo
{
    public readonly record struct Snapshot(bool Online, bool Wifi, bool Metered);

    public static Snapshot Get(Context context)
    {
        try
        {
            var manager = (ConnectivityManager?)context.GetSystemService(Context.ConnectivityService);
            if (manager is null)
            {
                return new Snapshot(true, false, false);
            }

            var network = manager.ActiveNetwork;
            if (network is null)
            {
                return new Snapshot(false, false, true);
            }

            var capabilities = manager.GetNetworkCapabilities(network);
            if (capabilities is null)
            {
                return new Snapshot(false, false, true);
            }

            var online = capabilities.HasCapability(NetCapability.Internet) || capabilities.HasCapability(NetCapability.Validated);
            var wifi = capabilities.HasTransport(TransportType.Wifi);
            var cellular = capabilities.HasTransport(TransportType.Cellular);
            var metered = cellular || !capabilities.HasCapability(NetCapability.NotMetered);
            return new Snapshot(online, wifi, metered);
        }
        catch (Exception)
        {
            return new Snapshot(true, false, false);
        }
    }
}
