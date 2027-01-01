using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace BetterOneDrive.Desktop.Services;

/// <summary>Reads an image from the Windows clipboard (PNG format first, then CF_DIB) and saves it as PNG.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsClipboardImage
{
    private const uint CfDib = 8;

    public static string? TrySavePng()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (!OpenClipboard(IntPtr.Zero))
            {
                Thread.Sleep(70);
                continue;
            }

            try
            {
                var directory = Path.Combine(Path.GetTempPath(), "BetterOneDrive");
                Directory.CreateDirectory(directory);
                var pngFormat = RegisterClipboardFormat("PNG");
                if (pngFormat != 0 && IsClipboardFormatAvailable(pngFormat) && GetClipboardData(pngFormat) is { } pngHandle && pngHandle != IntPtr.Zero)
                {
                    var bytes = ReadHandle(pngHandle);
                    if (bytes.Length > 0)
                    {
                        var path = Path.Combine(directory, "clipboard-" + Guid.NewGuid().ToString("N") + ".png");
                        File.WriteAllBytes(path, bytes);
                        return path;
                    }
                }

                if (IsClipboardFormatAvailable(CfDib) && GetClipboardData(CfDib) is { } dibHandle && dibHandle != IntPtr.Zero)
                {
                    var dib = ReadHandle(dibHandle);
                    if (dib.Length > 40)
                    {
                        var headerSize = BitConverter.ToInt32(dib, 0);
                        var bitCount = BitConverter.ToInt16(dib, 14);
                        var compression = BitConverter.ToInt32(dib, 16);
                        var colorsUsed = headerSize >= 40 ? BitConverter.ToInt32(dib, 32) : 0;
                        var paletteBytes = bitCount <= 8 ? (colorsUsed != 0 ? colorsUsed : 1 << bitCount) * 4 : 0;
                        var masksBytes = compression == 3 && headerSize == 40 ? 12 : 0;
                        var pixelOffset = 14 + headerSize + paletteBytes + masksBytes;
                        var fileSize = pixelOffset + dib.Length;
                        using var bmp = new MemoryStream();
                        bmp.WriteByte((byte)'B');
                        bmp.WriteByte((byte)'M');
                        bmp.Write(BitConverter.GetBytes(fileSize));
                        bmp.Write(BitConverter.GetBytes(0));
                        bmp.Write(BitConverter.GetBytes(pixelOffset));
                        bmp.Write(dib, 0, dib.Length);
                        bmp.Position = 0;
                        using var image = System.Drawing.Image.FromStream(bmp);
                        var path = Path.Combine(directory, "clipboard-" + Guid.NewGuid().ToString("N") + ".png");
                        image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                        return path;
                    }
                }

                return null;
            }
            catch (ExternalException)
            {
                // The clipboard may be locked by another application; retry shortly.
            }
            catch (Exception)
            {
                // Fall through to retry / return null below.
            }
            finally
            {
                CloseClipboard();
            }

            Thread.Sleep(80);
        }

        return null;
    }

    private static byte[] ReadHandle(IntPtr handle)
    {
        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            return [];
        }

        try
        {
            var size = (long)GlobalSize(handle);
            if (size <= 0 || size > int.MaxValue)
            {
                return [];
            }

            var length = (int)size;
            var bytes = new byte[length];
            Marshal.Copy(pointer, bytes, 0, length);
            return bytes;
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll")]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string lpszFormat);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern UIntPtr GlobalSize(IntPtr hMem);
}
