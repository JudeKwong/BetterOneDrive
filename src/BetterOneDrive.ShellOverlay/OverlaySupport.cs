using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace BetterOneDrive.ShellOverlay;

[ComImport]
[Guid("000214F9-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellIconOverlayIdentifier
{
    [PreserveSig]
    int IsMemberOf([MarshalAs(UnmanagedType.LPWStr)] string pwszPath, uint dwAttrib);

    [PreserveSig]
    int GetOverlayInfo([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszIconFile, int cchMax, out int pIndex, out uint pdwFlags);

    [PreserveSig]
    int GetPriority(out int pPriority);

    [PreserveSig]
    int GetOverlayIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pwszName);
}

/// <summary>
/// Shared logic for the optional Explorer overlay handlers. The sync state is read from the
/// local shell-overlay.json written by the desktop app; icons are generated once into the
/// local application data folder so no extra icon assets need to be deployed.
/// </summary>
internal static class OverlaySupport
{
    public const string Synced = "synced";
    public const string Conflict = "conflict";
    public const string Error = "error";
    private const uint IsioiIconFile = 1;
    private static readonly object IconLock = new();
    private static readonly object StateLock = new();
    private static Dictionary<string, string>? _states;
    private static DateTime _statesStamp;

    private static string StateFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BetterOneDrive",
        "shell-overlay.json");

    public static bool IsMember(string state, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            if (Directory.Exists(path))
            {
                return false;
            }

            if (!File.Exists(path))
            {
                return false;
            }

            var actual = LookupState(path);
            return actual is not null && string.Equals(actual, state, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    private static string? LookupState(string path)
    {
        lock (StateLock)
        {
            var stamp = File.Exists(StateFile) ? File.GetLastWriteTimeUtc(StateFile) : DateTime.MinValue;
            if (_states is null || stamp != _statesStamp)
            {
                _states = LoadStates();
                _statesStamp = stamp;
            }

            return _states.TryGetValue(path, out var value) ? value : null;
        }
    }

    private static Dictionary<string, string> LoadStates()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(StateFile))
            {
                return map;
            }

            var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(StateFile));
            if (loaded is not null)
            {
                foreach (var pair in loaded)
                {
                    map[pair.Key] = pair.Value;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Treat an unreadable state file as empty; the next lookup retries after it changes.
        }

        return map;
    }

    public static int FillOverlayInfo(string state, StringBuilder buffer, int capacity, out int index, out uint flags)
    {
        index = 0;
        flags = 0;
        try
        {
            var path = EnsureIcon(state);
            if (path.Length >= capacity)
            {
                return unchecked((int)0x8007007A);
            }

            buffer.Clear();
            buffer.Append(path);
            flags = IsioiIconFile;
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ExternalException or PlatformNotSupportedException or TypeInitializationException)
        {
            return unchecked((int)0x80004005);
        }
    }

    public static string EnsureIcon(string state)
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BetterOneDrive",
            "ShellOverlay");
        var path = Path.Combine(directory, state + ".ico");
        lock (IconLock)
        {
            if (File.Exists(path))
            {
                return path;
            }

            Directory.CreateDirectory(directory);
            var png = RenderPng(state);
            using var ico = new MemoryStream();
            using (var writer = new BinaryWriter(ico, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write((ushort)0);   // reserved
                writer.Write((ushort)1);   // type: icon
                writer.Write((ushort)1);   // one image
                writer.Write((byte)32);    // width
                writer.Write((byte)32);    // height
                writer.Write((byte)0);     // palette
                writer.Write((byte)0);     // reserved
                writer.Write((ushort)1);   // color planes
                writer.Write((ushort)32);  // bits per pixel
                writer.Write((uint)png.Length);
                writer.Write((uint)22);    // 6 byte header + 16 byte directory entry
                writer.Write(png);
            }

            var temp = path + ".tmp";
            File.WriteAllBytes(temp, ico.ToArray());
            File.Move(temp, path, true);
            return path;
        }
    }

    private static byte[] RenderPng(string state)
    {
        using var bitmap = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);
            var background = state switch
            {
                Synced => Color.FromArgb(255, 31, 146, 84),
                Conflict => Color.FromArgb(255, 201, 106, 0),
                _ => Color.FromArgb(255, 217, 58, 82)
            };
            using var fill = new SolidBrush(background);
            graphics.FillEllipse(fill, 2f, 2f, 28f, 28f);
            using var white = new SolidBrush(Color.White);
            using var pen = new Pen(Color.White, 3.2f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            if (state == Synced)
            {
                graphics.DrawLines(pen, [new PointF(9f, 16.5f), new PointF(14f, 21.5f), new PointF(23f, 10.5f)]);
            }
            else if (state == Conflict)
            {
                graphics.FillRectangle(white, 14.5f, 8f, 3f, 11f);
                graphics.FillEllipse(white, 14.5f, 21f, 3f, 3f);
            }
            else
            {
                graphics.DrawLine(pen, 10f, 10f, 22f, 22f);
                graphics.DrawLine(pen, 22f, 10f, 10f, 22f);
            }
        }

        using var png = new MemoryStream();
        bitmap.Save(png, ImageFormat.Png);
        return png.ToArray();
    }
}

[ComVisible(true)]
[Guid("7C3D1A21-5B4E-4F0A-9D11-2B6E8A9C0001")]
[ClassInterface(ClassInterfaceType.None)]
public sealed class SyncedOverlay : IShellIconOverlayIdentifier
{
    public int IsMemberOf(string pwszPath, uint dwAttrib) =>
        OverlaySupport.IsMember(OverlaySupport.Synced, pwszPath) ? 0 : 1;

    public int GetOverlayInfo(StringBuilder pwszIconFile, int cchMax, out int pIndex, out uint pdwFlags) =>
        OverlaySupport.FillOverlayInfo(OverlaySupport.Synced, pwszIconFile, cchMax, out pIndex, out pdwFlags);

    public int GetPriority(out int pPriority)
    {
        pPriority = 0;
        return 0;
    }

    public int GetOverlayIdentifier(out string pwszName)
    {
        pwszName = "BetterOneDrive.Synced";
        return 0;
    }
}

[ComVisible(true)]
[Guid("7C3D1A21-5B4E-4F0A-9D11-2B6E8A9C0002")]
[ClassInterface(ClassInterfaceType.None)]
public sealed class ConflictOverlay : IShellIconOverlayIdentifier
{
    public int IsMemberOf(string pwszPath, uint dwAttrib) =>
        OverlaySupport.IsMember(OverlaySupport.Conflict, pwszPath) ? 0 : 1;

    public int GetOverlayInfo(StringBuilder pwszIconFile, int cchMax, out int pIndex, out uint pdwFlags) =>
        OverlaySupport.FillOverlayInfo(OverlaySupport.Conflict, pwszIconFile, cchMax, out pIndex, out pdwFlags);

    public int GetPriority(out int pPriority)
    {
        pPriority = 1;
        return 0;
    }

    public int GetOverlayIdentifier(out string pwszName)
    {
        pwszName = "BetterOneDrive.Conflict";
        return 0;
    }
}

[ComVisible(true)]
[Guid("7C3D1A21-5B4E-4F0A-9D11-2B6E8A9C0003")]
[ClassInterface(ClassInterfaceType.None)]
public sealed class ErrorOverlay : IShellIconOverlayIdentifier
{
    public int IsMemberOf(string pwszPath, uint dwAttrib) =>
        OverlaySupport.IsMember(OverlaySupport.Error, pwszPath) ? 0 : 1;

    public int GetOverlayInfo(StringBuilder pwszIconFile, int cchMax, out int pIndex, out uint pdwFlags) =>
        OverlaySupport.FillOverlayInfo(OverlaySupport.Error, pwszIconFile, cchMax, out pIndex, out pdwFlags);

    public int GetPriority(out int pPriority)
    {
        pPriority = 2;
        return 0;
    }

    public int GetOverlayIdentifier(out string pwszName)
    {
        pwszName = "BetterOneDrive.Error";
        return 0;
    }
}
