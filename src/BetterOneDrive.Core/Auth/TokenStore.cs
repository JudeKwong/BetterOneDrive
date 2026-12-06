using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;

namespace BetterOneDrive.Core.Auth;

public interface ITokenStore
{
    Task<TokenSet?> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(TokenSet tokens, CancellationToken cancellationToken = default);

    Task ClearAsync(CancellationToken cancellationToken = default);
}

public sealed class TokenStore : ITokenStore
{
    private static readonly byte[] Magic = "BOD1"u8.ToArray();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _file;
    private readonly ITokenProtector _protector;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public TokenStore(IAppPaths paths, ITokenProtector? protector = null)
    {
        Directory.CreateDirectory(paths.DataDirectory);
        _file = Path.Combine(paths.DataDirectory, "session.token");
        _protector = protector ?? new DpapiTokenProtector();
    }

    public async Task<TokenSet?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_file))
        {
            return null;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var envelope = await File.ReadAllBytesAsync(_file, cancellationToken);
            if (envelope.Length < Magic.Length + 2 || !envelope.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            {
                return null;
            }

            var encrypted = envelope[Magic.Length] == 1;
            var payload = envelope.AsSpan(Magic.Length + 1).ToArray();
            if (encrypted)
            {
                payload = _protector.Unprotect(payload);
            }

            return JsonSerializer.Deserialize<TokenSet>(payload, JsonOptions);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException)
        {
            AppLog.Error("Could not read the saved session; sign-in will be required.", ex);
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(TokenSet tokens, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(tokens, JsonOptions);
            var encrypted = _protector.IsEncrypted;
            var payload = _protector.Protect(json);
            var envelope = new byte[Magic.Length + 1 + payload.Length];
            Magic.CopyTo(envelope, 0);
            envelope[Magic.Length] = encrypted ? (byte)1 : (byte)0;
            payload.CopyTo(envelope, Magic.Length + 1);

            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            await File.WriteAllBytesAsync(temp, envelope, cancellationToken);
            RestrictPermissions(temp);
            File.Move(temp, _file, true);
            RestrictPermissions(_file);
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
        }
        finally
        {
            _gate.Release();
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
            AppLog.Error("Could not restrict session file permissions.", ex);
        }
    }
}