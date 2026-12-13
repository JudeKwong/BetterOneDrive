using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BetterOneDrive.Core.Services;

namespace BetterOneDrive.Desktop.Services;

internal sealed record BrowserCookie(
    string Name,
    string Value,
    string Domain,
    string Path,
    DateTimeOffset? ExpiresUtc,
    bool Secure,
    bool HttpOnly);

internal sealed record BrowserCookieSource(
    string Browser,
    string Profile,
    IReadOnlyList<BrowserCookie> Cookies,
    string? AccountHint = null);

/// <summary>
/// Reads OneDrive/Microsoft cookies from the local Chrome/Edge/Firefox profile databases.
/// The databases are copied before reading so a running browser keeps its locks. Cookie values
/// are never logged; only browser/profile/count metadata is written to the app log.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static class BrowserCookieScanner
{
    private static readonly string[] MicrosoftHostSuffixes =
    [
        "live.com",
        "onedrive.com",
        "microsoft.com",
        "microsoftonline.com",
        "office.com",
        "sharepoint.com",
        "1drv.ms"
    ];

    public static Task<IReadOnlyList<BrowserCookieSource>> ScanAsync(
        CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<BrowserCookieSource>>(
            () => Scan(cancellationToken),
            cancellationToken);
    }

    private static IReadOnlyList<BrowserCookieSource> Scan(CancellationToken cancellationToken)
    {
        var results = new List<BrowserCookieSource>();
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        ScanChromium(
            results,
            "Chrome",
            Path.Combine(local, "Google", "Chrome", "User Data"),
            cancellationToken);
        ScanChromium(
            results,
            "Edge",
            Path.Combine(local, "Microsoft", "Edge", "User Data"),
            cancellationToken);
        ScanChromium(
            results,
            "Brave",
            Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data"),
            cancellationToken);
        ScanChromium(
            results,
            "Chromium",
            Path.Combine(local, "Chromium", "User Data"),
            cancellationToken);
        ScanChromium(
            results,
            "Vivaldi",
            Path.Combine(local, "Vivaldi", "User Data"),
            cancellationToken);
        ScanChromium(
            results,
            "Opera",
            Path.Combine(roaming, "Opera Software", "Opera Stable"),
            cancellationToken);
        ScanChromium(
            results,
            "Opera GX",
            Path.Combine(roaming, "Opera Software", "Opera GX Stable"),
            cancellationToken);
        ScanFirefox(results, Path.Combine(roaming, "Mozilla", "Firefox", "Profiles"), cancellationToken);

        foreach (var source in results)
        {
            AppLog.Info(
                $"Browser cookies: {source.Browser} / {source.Profile} contains {source.Cookies.Count} Microsoft/OneDrive cookies.");
        }

        if (results.Count == 0)
        {
            AppLog.Info("Browser cookies: no signed-in Chrome/Edge/Firefox profile with OneDrive cookies was found.");
        }

        return results;
    }

    private static void ScanChromium(
        List<BrowserCookieSource> results,
        string browser,
        string userDataDirectory,
        CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(userDataDirectory) || !Directory.Exists(userDataDirectory))
            {
                return;
            }

            var key = ReadChromiumKey(Path.Combine(userDataDirectory, "Local State"));
            foreach (var profileDirectory in EnumerateChromiumProfiles(userDataDirectory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var cookieFile = new[]
                    {
                        Path.Combine(profileDirectory, "Network", "Cookies"),
                        Path.Combine(profileDirectory, "Cookies")
                    }
                    .FirstOrDefault(File.Exists);
                if (cookieFile is null)
                {
                    continue;
                }

                var profileName = Path.GetFileName(profileDirectory);
                var cookies = ReadChromiumCookies(cookieFile, key, cancellationToken);
                if (cookies.Count > 0)
                {
                    results.Add(new BrowserCookieSource(
                        browser,
                        profileName,
                        cookies,
                        ReadChromiumAccountHint(userDataDirectory, profileName)));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Info($"Browser cookies: could not read {browser}: {ex.GetType().Name}.");
        }
    }

    private static IEnumerable<string> EnumerateChromiumProfiles(string userDataDirectory)
    {
        foreach (var directory in Directory.EnumerateDirectories(userDataDirectory))
        {
            var name = Path.GetFileName(directory);
            if (name.Equals("Default", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Guest Profile", StringComparison.OrdinalIgnoreCase))
            {
                yield return directory;
            }
        }
    }

    private static byte[]? ReadChromiumKey(string localStateFile)
    {
        if (!File.Exists(localStateFile))
        {
            return null;
        }

        using var document = JsonDocument.Parse(File.ReadAllText(localStateFile));
        if (!document.RootElement.TryGetProperty("os_crypt", out var osCrypt)
            || !osCrypt.TryGetProperty("encrypted_key", out var encryptedKey)
            || encryptedKey.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var encoded = encryptedKey.GetString();
        if (string.IsNullOrWhiteSpace(encoded))
        {
            return null;
        }

        try
        {
            var blob = Convert.FromBase64String(encoded);
            if (blob.Length <= 5)
            {
                return null;
            }

            // Chromium prefixes the DPAPI-protected key with the ASCII marker "DPAPI".
            var protectedKey = blob.AsSpan(5).ToArray();
            return ProtectedData.Unprotect(protectedKey, null, DataProtectionScope.CurrentUser);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            AppLog.Info("Browser cookies: the Chromium encryption key could not be opened for this Windows user.");
            return null;
        }
    }

    private static string? ReadChromiumAccountHint(string userDataDirectory, string profileName)
    {
        try
        {
            var localState = Path.Combine(userDataDirectory, "Local State");
            if (!File.Exists(localState))
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(localState));
            if (!document.RootElement.TryGetProperty("profile", out var profile)
                || !profile.TryGetProperty("info_cache", out var cache)
                || !cache.TryGetProperty(profileName, out var info))
            {
                return null;
            }

            foreach (var property in new[] { "user_name", "gaia_name", "gaia_given_name" })
            {
                if (!info.TryGetProperty(property, out var value)
                    || value.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var hint = value.GetString();
                if (TryExtractEmail(hint) is { } email)
                {
                    return email;
                }

                if (!string.IsNullOrWhiteSpace(hint))
                {
                    return hint.Trim();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Info($"Browser account hint: could not read the {profileName} profile name.");
        }

        return null;
    }

    private static string? ReadFirefoxAccountHint(string profileDirectory)
    {
        try
        {
            var prefs = Path.Combine(profileDirectory, "prefs.js");
            if (!File.Exists(prefs))
            {
                return null;
            }

            foreach (var line in File.ReadLines(prefs))
            {
                if (!line.StartsWith("user_pref(", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!line.Contains("services.sync.username", StringComparison.Ordinal)
                    && !line.Contains("identity.fxaccounts.account.device.name", StringComparison.Ordinal))
                {
                    continue;
                }

                if (TryExtractEmail(line) is { } email)
                {
                    return email;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Info("Browser account hint: could not read the Firefox profile name.");
        }

        return null;
    }

    private static string? TryExtractEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var match = Regex.Match(
            value,
            "[A-Za-z0-9._%+\\-]+@[A-Za-z0-9.\\-]+\\.[A-Za-z]{2,}",
            RegexOptions.CultureInvariant);
        return match.Success ? match.Value : null;
    }

    private static IReadOnlyList<BrowserCookie> ReadChromiumCookies(
        string cookieFile,
        byte[]? key,
        CancellationToken cancellationToken)
    {
        var result = new List<BrowserCookie>();
        var query = """
            SELECT host_key, name, value, encrypted_value, path, expires_utc, is_secure, is_httponly
            FROM cookies
            WHERE host_key LIKE '%onedrive.live.com%'
               OR host_key LIKE '%live.com%'
               OR host_key LIKE '%microsoft.com%'
               OR host_key LIKE '%microsoftonline.com%'
               OR host_key LIKE '%office.com%'
               OR host_key LIKE '%sharepoint.com%'
            """;

        foreach (var row in SqliteReader.Query(cookieFile, query, cancellationToken))
        {
            if (row.Length < 8)
            {
                continue;
            }

            var domain = row[0] as string ?? string.Empty;
            var name = row[1] as string ?? string.Empty;
            if (!IsMicrosoftHost(domain) || string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            byte[]? encrypted = row[3] as byte[];
            var value = row[2] as string;
            if (string.IsNullOrEmpty(value) && encrypted is { Length: > 0 })
            {
                value = TryDecryptChromiumValue(encrypted, key);
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            result.Add(new BrowserCookie(
                name,
                value,
                domain,
                row[4] as string ?? "/",
                ToDateTimeOffset(row[5]),
                Convert.ToInt64(row[6] ?? 0) != 0,
                Convert.ToInt64(row[7] ?? 0) != 0));
        }

        return result;
    }

    private static void ScanFirefox(
        List<BrowserCookieSource> results,
        string profilesDirectory,
        CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(profilesDirectory) || !Directory.Exists(profilesDirectory))
            {
                return;
            }

            foreach (var profileDirectory in Directory.EnumerateDirectories(profilesDirectory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var cookieFile = Path.Combine(profileDirectory, "cookies.sqlite");
                if (!File.Exists(cookieFile))
                {
                    continue;
                }

                var cookies = ReadFirefoxCookies(cookieFile, cancellationToken);
                if (cookies.Count > 0)
                {
                    results.Add(new BrowserCookieSource(
                        "Firefox",
                        Path.GetFileName(profileDirectory),
                        cookies,
                        ReadFirefoxAccountHint(profileDirectory)));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Info($"Browser cookies: could not read Firefox: {ex.GetType().Name}.");
        }
    }

    private static IReadOnlyList<BrowserCookie> ReadFirefoxCookies(
        string cookieFile,
        CancellationToken cancellationToken)
    {
        var result = new List<BrowserCookie>();
        var query = """
            SELECT name, value, host, path, expiry, isSecure, isHttpOnly
            FROM moz_cookies
            """;

        foreach (var row in SqliteReader.Query(cookieFile, query, cancellationToken))
        {
            if (row.Length < 7)
            {
                continue;
            }

            var domain = row[2] as string ?? string.Empty;
            var name = row[0] as string ?? string.Empty;
            var value = row[1] as string;
            if (!IsMicrosoftHost(domain) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            result.Add(new BrowserCookie(
                name,
                value,
                domain,
                row[3] as string ?? "/",
                ToDateTimeOffsetFromUnixSeconds(row[4]),
                Convert.ToInt64(row[5] ?? 0) != 0,
                Convert.ToInt64(row[6] ?? 0) != 0));
        }

        return result;
    }

    private static string? TryDecryptChromiumValue(byte[] encrypted, byte[]? key)
    {
        try
        {
            if (encrypted.Length > 3
                && encrypted[0] == (byte)'v'
                && (encrypted[1] == (byte)'1' && encrypted[2] == (byte)'0'
                    || encrypted[1] == (byte)'1' && encrypted[2] == (byte)'1'))
            {
                if (key is not { Length: 32 } || encrypted.Length < 3 + 12 + 16)
                {
                    return null;
                }

                var nonce = encrypted.AsSpan(3, 12);
                var cipher = encrypted.AsSpan(15, encrypted.Length - 15 - 16);
                var tag = encrypted.AsSpan(encrypted.Length - 16, 16);
                var plaintext = new byte[cipher.Length];
                using var aes = new AesGcm(key, 16);
                aes.Decrypt(nonce, cipher, tag, plaintext);
                return Encoding.UTF8.GetString(plaintext);
            }

            if (encrypted.Length >= 3
                && encrypted[0] == (byte)'v'
                && encrypted[1] == (byte)'2'
                && encrypted[2] == (byte)'0')
            {
                // Chrome 127+ app-bound encryption. Its key is protected by the browser's
                // elevation service and intentionally cannot be extracted by a normal user app.
                return null;
            }

            var legacy = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(legacy);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    private static bool IsMicrosoftHost(string domain)
    {
        var host = domain.TrimStart('.').Trim().ToLowerInvariant();
        return MicrosoftHostSuffixes.Any(suffix =>
            host.Equals(suffix, StringComparison.Ordinal)
            || host.EndsWith("." + suffix, StringComparison.Ordinal));
    }

    private static DateTimeOffset? ToDateTimeOffset(object? value)
    {
        if (value is null)
        {
            return null;
        }

        var microseconds = Convert.ToInt64(value);
        if (microseconds <= 0)
        {
            return null;
        }

        try
        {
            var epoch = new DateTimeOffset(1601, 1, 1, 0, 0, 0, TimeSpan.Zero);
            return epoch.AddTicks(checked(microseconds * 10));
        }
        catch (Exception ex) when (ex is OverflowException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static DateTimeOffset? ToDateTimeOffsetFromUnixSeconds(object? value)
    {
        if (value is null)
        {
            return null;
        }

        var seconds = Convert.ToInt64(value);
        if (seconds <= 0)
        {
            return null;
        }

        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}

/// <summary>
/// Minimal read-only SQLite reader backed by the winsqlite3.dll that ships with Windows.
/// This avoids shipping an extra native SQLite runtime just to inspect browser cookie databases.
/// </summary>
internal static class SqliteReader
{
    private const int SqliteOk = 0;
    private const int SqliteRow = 100;
    private const int SqliteDone = 101;
    private const int SqliteOpenReadOnly = 0x00000001;
    private const int SqliteOpenUri = 0x00000040;

    public static IReadOnlyList<object?[]> Query(
        string databaseFile,
        string sql,
        CancellationToken cancellationToken)
    {
        var result = new List<object?[]>();
        var temporary = CopyForReading(databaseFile);
        var databasePath = temporary ?? databaseFile;
        var database = IntPtr.Zero;
        var statement = IntPtr.Zero;

        try
        {
            var flags = SqliteOpenReadOnly | SqliteOpenUri;
            if (sqlite3_open_v2(databasePath, out database, flags, IntPtr.Zero) != SqliteOk
                || database == IntPtr.Zero)
            {
                return result;
            }

            _ = sqlite3_busy_timeout(database, 2000);
            if (sqlite3_prepare_v2(database, sql, -1, out statement, IntPtr.Zero) != SqliteOk
                || statement == IntPtr.Zero)
            {
                return result;
            }

            var columnCount = sqlite3_column_count(statement);
            while (sqlite3_step(statement) == SqliteRow)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var values = new object?[columnCount];
                for (var index = 0; index < columnCount; index++)
                {
                    values[index] = ReadColumn(statement, index);
                }

                result.Add(values);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException)
        {
            AppLog.Info($"Browser cookies: SQLite read failed: {ex.GetType().Name}.");
        }
        finally
        {
            if (statement != IntPtr.Zero)
            {
                _ = sqlite3_finalize(statement);
            }

            if (database != IntPtr.Zero)
            {
                _ = sqlite3_close_v2(database);
            }

            if (temporary is not null)
            {
                try
                {
                    File.Delete(temporary);
                    File.Delete(temporary + "-wal");
                    File.Delete(temporary + "-shm");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The temp copy is harmless if a browser still holds it open.
                }
            }
        }

        return result;
    }

    private static object? ReadColumn(IntPtr statement, int index)
    {
        return sqlite3_column_type(statement, index) switch
        {
            1 => sqlite3_column_int64(statement, index), // SQLITE_INTEGER
            2 => ReadText(statement, index),              // SQLITE_FLOAT stored as text
            3 => ReadText(statement, index),              // SQLITE_TEXT
            4 => ReadBlob(statement, index),              // SQLITE_BLOB
            _ => null
        };
    }

    private static string? ReadText(IntPtr statement, int index)
    {
        var pointer = sqlite3_column_text(statement, index);
        return pointer == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(pointer);
    }

    private static byte[]? ReadBlob(IntPtr statement, int index)
    {
        var pointer = sqlite3_column_blob(statement, index);
        var length = sqlite3_column_bytes(statement, index);
        if (pointer == IntPtr.Zero || length <= 0)
        {
            return null;
        }

        var bytes = new byte[length];
        Marshal.Copy(pointer, bytes, 0, length);
        return bytes;
    }

    private static string? CopyForReading(string source)
    {
        try
        {
            var directory = Path.Combine(Path.GetTempPath(), "BetterOneDrive", "BrowserCookies");
            Directory.CreateDirectory(directory);
            var target = Path.Combine(
                directory,
                Path.GetFileNameWithoutExtension(source) + "-" + Guid.NewGuid().ToString("N") + ".db");
            File.Copy(source, target, true);
            foreach (var suffix in new[] { "-wal", "-shm" })
            {
                if (File.Exists(source + suffix))
                {
                    File.Copy(source + suffix, target + suffix, true);
                }
            }

            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // SQLite can still open the live file read-only in most browsers.
            return null;
        }
    }

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    private static extern int sqlite3_open_v2(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string filename,
        out IntPtr database,
        int flags,
        IntPtr vfs);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close_v2(IntPtr database);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(IntPtr database, int milliseconds);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(
        IntPtr database,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string sql,
        int bytes,
        out IntPtr statement,
        IntPtr tail);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_count(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_type(IntPtr statement, int index);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern long sqlite3_column_int64(IntPtr statement, int index);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_text(IntPtr statement, int index);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_blob(IntPtr statement, int index);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_bytes(IntPtr statement, int index);
}