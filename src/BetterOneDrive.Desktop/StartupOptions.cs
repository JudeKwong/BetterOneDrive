namespace BetterOneDrive.Desktop;

internal static class StartupOptions
{
    public static IReadOnlyList<string> UploadPaths { get; set; } = [];

    public static string? ProfileName { get; set; }
}