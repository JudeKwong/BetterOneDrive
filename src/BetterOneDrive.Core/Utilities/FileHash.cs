using System.Security.Cryptography;

namespace BetterOneDrive.Core.Utilities;

/// <summary>Streaming hash helpers used to verify transfers against OneDrive's file hashes.</summary>
public static class FileHash
{
    private const int BufferSize = 1024 * 1024;

    public static async Task<string> ComputeSha1HexAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            BufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await ComputeSha1HexAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<string> ComputeSha1HexAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        var buffer = new byte[BufferSize];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            hash.AppendData(buffer, 0, read);
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    public static async Task<string> ComputeSha256HexAsync(string path, CancellationToken cancellationToken = default)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            BufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var buffer = new byte[BufferSize];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            hash.AppendData(buffer, 0, read);
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>Compares hex hashes case-insensitively; either value may carry "0x" or quotes.</summary>
    public static bool Matches(string? expectedHex, string? actualHex)
    {
        var expected = Normalize(expectedHex);
        var actual = Normalize(actualHex);
        return expected.Length > 0 && string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase);
    }

    public static string Normalize(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return string.Empty;
        }

        var value = hex.Trim().Trim('"');
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            value = value[2..];
        }

        return value;
    }
}
