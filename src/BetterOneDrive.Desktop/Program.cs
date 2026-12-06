using System;
using Avalonia;

namespace BetterOneDrive.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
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