using System.Diagnostics;

namespace BetterOneDrive.Core.Services;

public interface IBrowserLauncher
{
    /// <summary>Opens an authorization page in the user's default system browser.</summary>
    void Open(string url);
}

public sealed class SystemBrowserLauncher : IBrowserLauncher
{
    public void Open(string url)
    {
        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return;
        }

        if (OperatingSystem.IsMacOS())
        {
            Process.Start(new ProcessStartInfo("open", [url]) { UseShellExecute = false });
            return;
        }

        Process.Start(new ProcessStartInfo("xdg-open", [url]) { UseShellExecute = false });
    }
}