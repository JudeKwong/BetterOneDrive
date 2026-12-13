using System;
using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace BetterOneDrive.UI.Services;

/// <summary>
/// Removes the rectangular DWM frame that Windows draws around a custom-chrome window
/// and keeps the native corner radius aligned with the Avalonia sheet.
/// </summary>
public static class NativeWindowChrome
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwcpRound = 2;
    private const int DwmwcpDoNotRound = 1;
    private const int DwmwaColorNone = unchecked((int)0xFFFFFFFE);

    public static void Apply(Window window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var corner = window.WindowState == WindowState.Maximized ? DwmwcpDoNotRound : DwmwcpRound;
            _ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref corner, sizeof(int));

            var border = DwmwaColorNone;
            _ = DwmSetWindowAttribute(handle, DwmwaBorderColor, ref border, sizeof(int));
        }
        catch (DllNotFoundException)
        {
            // Windows without DWM (or an older build) keeps the default frame.
        }
        catch (EntryPointNotFoundException)
        {
            // DWMWA_BORDER_COLOR / corner preference are Windows 11 additions.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}