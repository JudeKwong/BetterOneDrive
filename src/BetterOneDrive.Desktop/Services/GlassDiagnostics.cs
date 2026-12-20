#if DEBUG
using System;
using System.IO;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using BetterOneDrive.Core.Services;
using BetterOneDrive.UI.Glass;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// 开发期诊断（只编进 Debug 版）。液态玻璃会把窗口排除出系统捕获，普通截图看不到窗口，
/// 所以这里提供三条自绘/落盘的核对通道：
///   BOD_SCREENSHOT=路径        窗口打开 BOD_SCREENSHOT_DELAY 毫秒后渲染成 PNG 并退出
///   BOD_GLASS_DUMP=目录        每块玻璃合成后的预乘 BGRA 缓冲写进目录（核对材质本身）
///   BOD_GLASS_TRACE=文件       每合成一帧追加一行时间戳与尺寸（核对刷新节奏与开销）
///   BOD_SETTINGS_WINDOW=1      同时打开设置窗口，截图改成渲染它（核对设置窗的材质）
/// </summary>
internal static class GlassDiagnostics
{
    private static Window? _screenshotTarget;

    /// <summary>不需要登录就能打开设置窗口，用来核对它的玻璃；只在设置了 BOD_SETTINGS_WINDOW 时生效。</summary>
    public static void OpenSettingsForDiagnostics(Window owner, Func<Window> factory)
    {
        if (Environment.GetEnvironmentVariable("BOD_SETTINGS_WINDOW") is not { Length: > 0 })
        {
            return;
        }

        DispatcherTimer.RunOnce(
            () =>
            {
                try
                {
                    var settings = factory();
                    settings.Show(owner);
                    _screenshotTarget = settings;
                }
                catch (Exception ex)
                {
                    AppLog.Error("Could not open the settings window for diagnostics.", ex);
                }
            },
            TimeSpan.FromMilliseconds(400));
    }

    public static void Attach(Application app, Window window)
    {
        _screenshotTarget = window;
        var path = Environment.GetEnvironmentVariable("BOD_SCREENSHOT");
        var dumpDirectory = Environment.GetEnvironmentVariable("BOD_GLASS_DUMP");
        var traceFile = Environment.GetEnvironmentVariable("BOD_GLASS_TRACE");
        if (string.IsNullOrWhiteSpace(path)
            && string.IsNullOrWhiteSpace(dumpDirectory)
            && string.IsNullOrWhiteSpace(traceFile))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(traceFile))
        {
            var stream = new StreamWriter(traceFile, append: false) { AutoFlush = true };
            GlassWindowHost.FrameComposed = (_, _, width, height) =>
                stream.WriteLine($"{Environment.TickCount64} {width}x{height}");
        }

        if (!string.IsNullOrWhiteSpace(dumpDirectory))
        {
            Directory.CreateDirectory(dumpDirectory);
            int index = 0;
            GlassWindowHost.FrameComposed = (_, pixels, width, height) =>
            {
                try
                {
                    int slot = Interlocked.Increment(ref index) - 1;
                    File.WriteAllBytes(
                        Path.Combine(dumpDirectory, $"layer{slot % 8}-{width}x{height}.bgra"),
                        pixels);
                }
                catch (Exception ex)
                {
                    AppLog.Error("Glass dump failed.", ex);
                }
            };
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var delay = int.TryParse(Environment.GetEnvironmentVariable("BOD_SCREENSHOT_DELAY"), out var milliseconds)
            ? Math.Clamp(milliseconds, 500, 60000)
            : 3500;

        DispatcherTimer.RunOnce(
            () =>
            {
                try
                {
                    var target = _screenshotTarget ?? window;
                    double scaling = target.RenderScaling <= 0 ? 1 : target.RenderScaling;
                    var size = new PixelSize(
                        Math.Max(1, (int)Math.Round(target.ClientSize.Width * scaling)),
                        Math.Max(1, (int)Math.Round(target.ClientSize.Height * scaling)));
                    using var bitmap = new RenderTargetBitmap(size, new Vector(96 * scaling, 96 * scaling));
                    bitmap.Render(target);
                    bitmap.Save(path);
                    AppLog.Info($"Diagnostic screenshot saved: {path} ({size.Width}x{size.Height})");
                }
                catch (Exception ex)
                {
                    AppLog.Error("Diagnostic screenshot failed.", ex);
                }

                if (app.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                {
                    desktop.Shutdown();
                }
            },
            TimeSpan.FromMilliseconds(delay));
    }
}
#endif
