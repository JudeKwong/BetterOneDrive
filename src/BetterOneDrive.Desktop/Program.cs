using System;
using Avalonia;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Desktop.Services;

namespace BetterOneDrive.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var helperIndex = Array.IndexOf(args, WebViewAuthBroker.HelperArgument);
        if (OperatingSystem.IsWindows() && helperIndex >= 0 && args.Length >= helperIndex + 3)
        {
            AppLog.Initialize(new DefaultAppPaths().LogFile);
            WebViewAuthBroker.RunHelperSynchronously(
                args[helperIndex + 1],
                args[helperIndex + 2]);
            return;
        }

        var uploadIndex = Array.IndexOf(args, "--upload");
        if (uploadIndex >= 0)
        {
            StartupOptions.UploadPaths = args
                .Skip(uploadIndex + 1)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .ToArray();
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Avalonia configuration; also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
    }
}

