namespace BetterOneDrive.Core.Services;

public interface IAppPaths
{
    string DataDirectory { get; }

    string CookieFile { get; }
}

public sealed class DefaultAppPaths : IAppPaths
{
    public DefaultAppPaths(string? dataDirectory = null)
    {
        DataDirectory = dataDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BetterOneDrive");
    }

    public string DataDirectory { get; }

    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    public string TokenFile => Path.Combine(DataDirectory, "session.token");

    public string CookieFile => Path.Combine(DataDirectory, "session.cookies");

    public string LogFile => Path.Combine(DataDirectory, "logs", "app.log");

    /// <summary>
    /// The photo library is local-only data. Its SQLite index and bounded thumbnail
    /// cache live below this directory and are never written to OneDrive.
    /// </summary>
    public string PhotosDirectory => Path.Combine(DataDirectory, "photos");

    public string PhotoIndexFile => Path.Combine(PhotosDirectory, "photos.db");

    public string PhotoThumbnailDirectory => Path.Combine(PhotosDirectory, "thumbs");

    public string PhotoViewerTempDirectory => Path.Combine(PhotosDirectory, "viewer-tmp");
}
