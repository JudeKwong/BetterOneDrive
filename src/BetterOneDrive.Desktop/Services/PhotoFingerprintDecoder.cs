using System;
using BetterOneDrive.Core.Photos;
using BetterOneDrive.Core.Services;
using SkiaSharp;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Decodes already-cached thumbnail bytes and reduces them to a 9x8 luminance grid for the
/// Core dHash. Nothing here touches the network or the original file; undecodable formats
/// simply produce no fingerprint so the gallery can skip them.
/// </summary>
internal static class PhotoFingerprintDecoder
{
    public static ulong? TryCompute(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return null;
        }

        try
        {
            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data);
            if (codec is null)
            {
                return null;
            }

            using var decoded = SKBitmap.Decode(codec);
            if (decoded is null || decoded.Width <= 0 || decoded.Height <= 0)
            {
                return null;
            }

            var info = new SKImageInfo(
                PerceptualHash.SampleWidth,
                PerceptualHash.SampleHeight,
                SKColorType.Rgba8888,
                SKAlphaType.Unpremul);
            using var resized = decoded.Resize(info, SKFilterQuality.Medium);
            if (resized is null)
            {
                return null;
            }

            var luminance = new byte[PerceptualHash.SampleCount];
            for (var y = 0; y < PerceptualHash.SampleHeight; y++)
            {
                for (var x = 0; x < PerceptualHash.SampleWidth; x++)
                {
                    var color = resized.GetPixel(x, y);
                    // Composite transparency over white so cut-out PNGs do not read as black.
                    var alpha = color.Alpha / 255d;
                    var red = color.Red * alpha + 255d * (1d - alpha);
                    var green = color.Green * alpha + 255d * (1d - alpha);
                    var blue = color.Blue * alpha + 255d * (1d - alpha);
                    luminance[y * PerceptualHash.SampleWidth + x] =
                        (byte)Math.Clamp((int)Math.Round(0.299d * red + 0.587d * green + 0.114d * blue), 0, 255);
                }
            }

            return PerceptualHash.TryComputeDHash(luminance, out var hash) ? hash : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Info("Photo fingerprint decode failed: " + ex.GetType().Name);
            return null;
        }
    }
}
