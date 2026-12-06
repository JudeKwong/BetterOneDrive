using System.Globalization;

namespace BetterOneDrive.Core.Utilities;

public static class FileSizeFormatter
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    public static string Format(long bytes)
    {
        if (bytes < 0)
        {
            return "—";
        }

        if (bytes < 1024)
        {
            return $"{bytes.ToString(CultureInfo.InvariantCulture)} B";
        }

        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var decimals = value >= 100 ? 0 : value >= 10 ? 1 : 2;
        return $"{value.ToString("F" + decimals, CultureInfo.InvariantCulture)} {Units[unit]}";
    }

    public static string FormatNullable(long? bytes) => bytes is null ? "—" : Format(bytes.Value);
}