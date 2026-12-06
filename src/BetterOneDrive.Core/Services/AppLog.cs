using System.Text;

namespace BetterOneDrive.Core.Services;

public static class AppLog
{
    private static readonly object Gate = new();
    private static string? _logFile;

    public static void Initialize(string logFile)
    {
        _logFile = logFile;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(logFile)!);
        }
        catch
        {
            // Logging must never prevent the application from starting.
        }
    }

    public static void Info(string message) => Write("INFO", message, null);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        if (string.IsNullOrWhiteSpace(_logFile))
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_logFile)!);
                RotateIfNeeded(_logFile);

                var builder = new StringBuilder()
                    .Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"))
                    .Append(" [").Append(level).Append("] ")
                    .Append(message);

                if (exception is not null)
                {
                    builder.AppendLine();
                    builder.Append(exception.GetType().Name).Append(": ").Append(exception.Message);
                    if (!string.IsNullOrWhiteSpace(exception.StackTrace))
                    {
                        builder.AppendLine().Append(exception.StackTrace);
                    }
                }

                File.AppendAllText(_logFile, builder.AppendLine().ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Best effort only.
        }
    }

    private static void RotateIfNeeded(string file)
    {
        var info = new FileInfo(file);
        if (!info.Exists || info.Length < 1024 * 1024)
        {
            return;
        }

        var backup = file + ".1";
        if (File.Exists(backup))
        {
            File.Delete(backup);
        }

        File.Move(file, backup);
    }
}