using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;

namespace BetterOneDrive.Core.Auth;

public interface IWebTokenStore
{
    Task<WebAuthSession?> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(WebAuthSession session, CancellationToken cancellationToken = default);

    Task ClearAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Persists the OneDrive web access token with DPAPI (CurrentUser). The token never leaves the
/// machine and is only sent to the official onedrive.live.com web API.
/// </summary>
public sealed class WebTokenStore : IWebTokenStore
{
    private static readonly byte[] Magic = "BODW"u8.ToArray();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _file;
    private readonly string _legacyCookieFile;
    private readonly ITokenProtector _protector;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public WebTokenStore(IAppPaths paths, ITokenProtector? protector = null)
    {
        Directory.CreateDirectory(paths.DataDirectory);
        _file = Path.Combine(paths.DataDirectory, "session.web");
        _legacyCookieFile = Path.Combine(paths.DataDirectory, "session.cookies");
        _protector = protector ?? new DpapiTokenProtector();
    }

    /// <summary>Creates a store backed by an explicit session file (used for extra accounts).</summary>
    public WebTokenStore(string filePath, ITokenProtector? protector = null)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _file = filePath;
        _legacyCookieFile = string.Empty;
        _protector = protector ?? new DpapiTokenProtector();
    }

    public async Task<WebAuthSession?> LoadAsync(CancellationToken cancellationToken = default)
    {
        TryDeleteLegacyCookieFile();
        if (!File.Exists(_file))
        {
            return null;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var envelope = await File.ReadAllBytesAsync(_file, cancellationToken);
            if (envelope.Length < Magic.Length + 2
                || !envelope.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            {
                return null;
            }

            var encrypted = envelope[Magic.Length] == 1;
            var payload = envelope.AsSpan(Magic.Length + 1).ToArray();
            if (encrypted)
            {
                payload = _protector.Unprotect(payload);
            }

            return JsonSerializer.Deserialize<WebAuthSession>(payload, JsonOptions);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not read the saved OneDrive web session; sign-in may be required.", ex);
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(WebAuthSession session, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(session, JsonOptions);
            var encrypted = _protector.IsEncrypted;
            var payload = _protector.Protect(json);
            var envelope = new byte[Magic.Length + 1 + payload.Length];
            Magic.CopyTo(envelope, 0);
            envelope[Magic.Length] = encrypted ? (byte)1 : (byte)0;
            payload.CopyTo(envelope, Magic.Length + 1);

            var temp = _file + ".tmp";
            await File.WriteAllBytesAsync(temp, envelope, cancellationToken);
            RestrictPermissions(temp);
            File.Move(temp, _file, true);
            RestrictPermissions(_file);
            TryDeleteLegacyCookieFile();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(_file))
            {
                File.Delete(_file);
            }
        
            TryDeleteLegacyCookieFile();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void TryDeleteLegacyCookieFile()
    {
        if (string.IsNullOrEmpty(_legacyCookieFile))
        {
            return;
        }

        try
        {
            if (File.Exists(_legacyCookieFile))
            {
                File.Delete(_legacyCookieFile);
                AppLog.Info("Removed the legacy beta7 cookie cache.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Info("Could not remove the legacy beta7 cookie cache: " + ex.GetType().Name);
        }
    }
    private static void RestrictPermissions(string file)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            AppLog.Error("Could not restrict OneDrive web session file permissions.", ex);
        }
    }
}
