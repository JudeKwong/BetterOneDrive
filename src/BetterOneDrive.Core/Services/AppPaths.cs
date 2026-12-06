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
}
