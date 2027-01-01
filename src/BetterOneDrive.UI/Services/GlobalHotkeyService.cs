using System;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia.Threading;
using BetterOneDrive.Core.Utilities;

namespace BetterOneDrive.UI.Services;

/// <summary>
/// Registers system-wide hotkeys on a dedicated message-loop thread. On non-Windows platforms
/// and when registration fails (for example the shortcut is already taken) it silently does nothing.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint WmQuit = 0x0012;

    private Thread? _thread;
    private uint _threadId;
    private string _screenshotText = string.Empty;
    private string _clipboardText = string.Empty;
    private Action? _onScreenshot;
    private Action? _onClipboard;
    private bool _disposed;

    public bool ScreenshotRegistered { get; private set; }

    public bool ClipboardRegistered { get; private set; }

    public void Apply(bool enabled, string? screenshotHotkey, Action onScreenshot, string? clipboardHotkey, Action onClipboard)
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        if (!enabled || !OperatingSystem.IsWindows())
        {
            return;
        }

        _screenshotText = screenshotHotkey ?? string.Empty;
        _clipboardText = clipboardHotkey ?? string.Empty;
        _onScreenshot = onScreenshot;
        _onClipboard = onClipboard;
        using var ready = new ManualResetEventSlim(false);
        _thread = new Thread(() => Run(ready))
        {
            IsBackground = true,
            Name = "BetterOneDrive global hotkeys"
        };
        _thread.Start();
        ready.Wait(TimeSpan.FromSeconds(1));
    }

    private void Run(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        var screenshotId = 1u;
        var clipboardId = 2u;
        ScreenshotRegistered = false;
        ClipboardRegistered = false;
        try
        {
            if (HotkeyParser.TryParse(_screenshotText, out var screenshot))
            {
                ScreenshotRegistered = RegisterHotKey(IntPtr.Zero, screenshotId, (uint)screenshot.Modifiers, VirtualKey(screenshot.Key));
            }

            if (HotkeyParser.TryParse(_clipboardText, out var clipboard))
            {
                ClipboardRegistered = RegisterHotKey(IntPtr.Zero, clipboardId, (uint)clipboard.Modifiers, VirtualKey(clipboard.Key));
            }

            ready.Set();
            while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                if (message.Code != WmHotkey)
                {
                    continue;
                }

                var action = message.WParam.ToUInt32() switch
                {
                    1 => _onScreenshot,
                    2 => _onClipboard,
                    _ => null
                };
                if (action is not null)
                {
                    Dispatcher.UIThread.Post(action);
                }
            }
        }
        finally
        {
            if (ScreenshotRegistered)
            {
                UnregisterHotKey(IntPtr.Zero, screenshotId);
            }

            if (ClipboardRegistered)
            {
                UnregisterHotKey(IntPtr.Zero, clipboardId);
            }

            ScreenshotRegistered = false;
            ClipboardRegistered = false;
            _threadId = 0;
            ready.Set();
        }
    }

    private void Stop()
    {
        var thread = _thread;
        if (thread is null)
        {
            return;
        }

        var id = _threadId;
        if (id != 0)
        {
            PostThreadMessage(id, WmQuit, IntPtr.Zero, IntPtr.Zero);
        }

        thread.Join(TimeSpan.FromSeconds(1));
        _thread = null;
        _threadId = 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }

    private static uint VirtualKey(string key)
    {
        if (key.Length == 1)
        {
            return key[0];
        }

        if (key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key[1..], out var function))
        {
            return (uint)(0x70 + Math.Clamp(function, 1, 24) - 1);
        }

        return key switch
        {
            "Space" => 0x20,
            "PrintScreen" => 0x2C,
            "Insert" => 0x2D,
            "Home" => 0x24,
            "End" => 0x23,
            "PageUp" => 0x21,
            "PageDown" => 0x22,
            _ => 0
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public IntPtr Hwnd;
        public uint Code;
        public UIntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int PointX;
        public int PointY;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, uint id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, uint id);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Message message, IntPtr hWnd, uint filterMin, uint filterMax);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out Message message, IntPtr hWnd, uint filterMin, uint filterMax, uint removeMessage);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint threadId, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
