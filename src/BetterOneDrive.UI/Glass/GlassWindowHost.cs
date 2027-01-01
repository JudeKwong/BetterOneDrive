using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using BetterOneDrive.Core.Glass;
using BetterOneDrive.Core.Services;

namespace BetterOneDrive.UI.Glass;

/// <summary>
/// 一个窗口的玻璃宿主：负责这块窗口的抓屏、mip 链与逐像素合成，并把结果交给窗口里的
/// 每块 <see cref="LiquidGlassLayer"/>。
///
/// 一个窗口只抓一次屏、只建一条 mip 链，喂给它里面所有玻璃 —— 侧边栏、内容板、浮动卡片
/// 因此共用同一帧背景，边沿的折射互相连续。
///
/// 线程模型：UI 线程每 <see cref="FrameIntervalIdleMs"/> 毫秒量一次几何（圆角、尺寸、主题），
/// 抓屏与合成放到后台线程（一个窗口一帧要十几毫秒，不能压在 UI 线程上），
/// 合成完再回到 UI 线程把位图搬进 WriteableBitmap。
/// </summary>
public sealed class GlassWindowHost : IDisposable
{
    private const int FrameIntervalIdleMs = 80;
    private const int FrameIntervalLiveMs = 34;
    private const int FrameIntervalBackgroundMs = 220;
    /// <summary>
    /// 每帧最多合成多少像素。超过就整窗降采样再放大 —— 玻璃本来就是一整片模糊，
    /// 分辨率减半换来四分之一的开销，边沿的透镜带只是略微软一点。
    /// </summary>
    private const int MaxPixelsPerFrame = 400_000;

    private static readonly Dictionary<Window, GlassWindowHost> Hosts = [];

    private readonly Window _window;
    private readonly List<LiquidGlassLayer> _layers = [];
    private readonly DesktopBackdropCapture _capture = new();
    private readonly GlassBackdrop _backdrop = new();
    private readonly DispatcherTimer _timer;

    private bool _disposed;
    private bool _busy;
    private bool _failed;
    private bool _excluded;
    private bool _loggedFirstFrame;
    private byte[] _samples = [];
    private long _fastUntilTicks;
    private List<FrameLayer> _lastFrames = [];
    private int _renderEpoch;
    private int _lastComposedEpoch = -1;

    private sealed record FrameLayer(LiquidGlassLayer Layer, int X, int Y, int Width, int Height, GlassSpec Spec);

    /// <summary>
    /// 诊断钩子：每块玻璃合成完一帧后在工作线程回调一次（预乘 BGRA 缓冲、宽、高）。
    /// 宿主程序可以据此落盘核对材质，默认没人订阅。
    /// </summary>
    public static Action<LiquidGlassLayer, byte[], int, int>? FrameComposed { get; set; }

    private GlassWindowHost(Window window)
    {
        _window = window;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(FrameIntervalIdleMs) };
        _timer.Tick += (_, _) => Tick();

        _window.Opened += (_, _) => Start();
        _window.Closed += (_, _) => Dispose();
        _window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty || e.Property == Visual.IsVisibleProperty)
            {
                Kick();
            }
        };
        _window.SizeChanged += (_, _) => Kick();
        _window.PositionChanged += (_, _) => Kick();

        GlassRuntime.Changed += OnRuntimeChanged;
    }

    /// <summary>取（必要时创建）一个窗口的玻璃宿主。</summary>
    public static GlassWindowHost? For(Window? window)
    {
        if (window is null) return null;
        if (Hosts.TryGetValue(window, out var existing)) return existing;
        if (!GlassRuntime.IsSupported) return null;
        var host = new GlassWindowHost(window);
        Hosts[window] = host;
        return host;
    }

    /// <summary>
    /// 把窗口整体变成一块玻璃：现有的内容被包进一个 Panel，玻璃作为它背后的一层。
    /// 内容自己画的半透明板层会浮在玻璃上，窗口自带的底色只在玻璃关闭时可见。
    /// </summary>
    public static LiquidGlassLayer? AttachTo(Window window, GlassPreset preset = GlassPreset.Window, double cornerRadius = 12)
    {
        if (window.Content is not Control content) return null;
        if (content is Panel panel && panel.Children.Count > 0 && panel.Children[0] is LiquidGlassLayer existing)
        {
            return existing;
        }

        var layer = new LiquidGlassLayer { Preset = preset, CornerRadius = cornerRadius };
        window.Content = null;
        var root = new Panel();
        root.Children.Add(layer);
        root.Children.Add(content);
        window.Content = root;
        return layer;
    }

    internal void Register(LiquidGlassLayer layer)
    {
        if (!_layers.Contains(layer)) _layers.Add(layer);
        Start();
    }

    internal void Unregister(LiquidGlassLayer layer) => _layers.Remove(layer);

    private void OnRuntimeChanged()
    {
        if (_disposed) return;
        if (GlassRuntime.Enabled)
        {
            // 用户重新开启时从干净状态开始：清掉旧的失败标记与缓存，确保下一帧真正重绘。
            _failed = false;
            Start();
        }
        else
        {
            InvalidateComposition();
            _timer.Stop();
            SetExcluded(false);
            foreach (var layer in _layers) layer.Clear();
        }
    }

    private void Start()
    {
        if (_disposed || _failed || !GlassRuntime.Enabled) return;
        // 图层可能在窗口拿到平台句柄之前就挂上可视树；那时候什么都做不了，
        // 等 Opened 里的这一次再启动。
        if ((_window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero) == IntPtr.Zero) return;
        if (!_excluded && !SetExcluded(true))
        {
            Fail("无法把窗口排除出屏幕捕获");
            return;
        }

        // 每次启动（首次打开、重新开启、失败重试、增加图层）都要求下一帧重新合成，
        // 不能沿用关闭前“桌面没变”的缓存结论。
        InvalidateComposition();
        _fastUntilTicks = Environment.TickCount64 + 400;
        if (!_timer.IsEnabled) _timer.Start();
        Kick();
    }

    /// <summary>
    /// Marks every cached backdrop/frame as stale and invalidates an in-flight compose. Safe to
    /// call on the UI thread while a background compose is still running.
    /// </summary>
    private void InvalidateComposition()
    {
        Interlocked.Increment(ref _renderEpoch);
    }

    private void Kick()
    {
        if (_disposed || _failed || !_timer.IsEnabled) return;
        _fastUntilTicks = Environment.TickCount64 + 600;
        _timer.Interval = TimeSpan.FromMilliseconds(FrameIntervalLiveMs);
        Dispatcher.UIThread.Post(Tick, DispatcherPriority.Background);
    }

    private void Tick()
    {
        if (_disposed || _busy || _failed || !GlassRuntime.Enabled) return;
        if (!_window.IsVisible || _window.WindowState == WindowState.Minimized) return;

        double scaling = _window.RenderScaling;
        if (scaling <= 0.1) return;

        double widthDip = _window.ClientSize.Width, heightDip = _window.ClientSize.Height;
        if (widthDip < 8 || heightDip < 8) return;

        int width = (int)Math.Round(widthDip * scaling);
        int height = (int)Math.Round(heightDip * scaling);
        if (width < 8 || height < 8 || width > 10000 || height > 10000) return;

        var origin = _window.PointToScreen(new Point(0, 0));

        int area = width * height;
        int downscale = area <= MaxPixelsPerFrame ? 1 : area <= MaxPixelsPerFrame * 4 ? 2 : 3;

        var frames = new List<FrameLayer>(_layers.Count);
        foreach (var layer in _layers)
        {
            if (!layer.IsActive || !layer.IsEffectivelyVisible) continue;
            if (layer.Bounds.Width < 4 || layer.Bounds.Height < 4) continue;

            var topLeft = layer.TranslatePoint(new Point(0, 0), _window);
            if (topLeft is null) continue;
            if (topLeft.Value.X < -1 || topLeft.Value.Y < -1) continue;

            int x = (int)Math.Round(topLeft.Value.X * scaling);
            int y = (int)Math.Round(topLeft.Value.Y * scaling);
            int w = Math.Min(width - x, (int)Math.Round(layer.Bounds.Width * scaling));
            int h = Math.Min(height - y, (int)Math.Round(layer.Bounds.Height * scaling));
            if (w < 4 || h < 4 || x < 0 || y < 0) continue;

            frames.Add(new FrameLayer(layer, x, y, w, h, layer.BuildSpec(scaling / downscale)));
        }

        if (frames.Count == 0) return;

        // 拖动/缩放后的 0.6 秒内跟住动画，其余时间按窗口是否在前台决定刷新节奏。
        int interval = Environment.TickCount64 < _fastUntilTicks
            ? FrameIntervalLiveMs
            : _window.IsActive ? FrameIntervalIdleMs : FrameIntervalBackgroundMs;
        if (Math.Abs(_timer.Interval.TotalMilliseconds - interval) > 0.5)
        {
            _timer.Interval = TimeSpan.FromMilliseconds(interval);
        }

        _busy = true;
        var jobOrigin = origin;
        int jobWidth = width, jobHeight = height, jobDownscale = downscale;
        var epoch = Volatile.Read(ref _renderEpoch);
        Task.Run(() => Compose(jobOrigin, jobWidth, jobHeight, jobDownscale, frames, epoch));
    }

    private void Compose(
        PixelPoint origin,
        int width,
        int height,
        int downscale,
        List<FrameLayer> frames,
        int epoch)
    {
        long startedAt = Environment.TickCount64;
        try
        {
            if (IsStale(epoch))
            {
                UiThread(() => _busy = false);
                return;
            }

            if (!_capture.TryCapture(origin.X, origin.Y, width, height, out var pixels))
            {
                UiThread(() =>
                {
                    if (IsStale(epoch))
                    {
                        _busy = false;
                        return;
                    }

                    Fail("抓屏失败", retry: true);
                });
                return;
            }

            if (IsStale(epoch))
            {
                UiThread(() => _busy = false);
                return;
            }

            // 启停/重试后 epoch 会变化，此时即使桌面没变也必须重新合成并呈现，
            // 否则图层的旧位图已被清除，界面会看起来“开关没生效”。
            bool force = epoch != Volatile.Read(ref _lastComposedEpoch);
            bool backdropSame = !force && BackdropUnchanged(pixels, downscale);
            if (!force && backdropSame && FramesEqual(frames, _lastFrames))
            {
                UiThread(() =>
                {
                    _busy = false;
                });
                return;
            }

            if (downscale == 1)
            {
                _backdrop.EnsureSize(width, height);
                Buffer.BlockCopy(pixels, 0, _backdrop.Base, 0, width * height * 4);
            }
            else
            {
                _backdrop.SetFromDownsampled(pixels, width, height, downscale);
            }

            _backdrop.BuildMips();

            if (IsStale(epoch))
            {
                UiThread(() => _busy = false);
                return;
            }

            foreach (var frame in frames)
            {
                if (IsStale(epoch))
                {
                    UiThread(() => _busy = false);
                    return;
                }

                int bx = frame.X / downscale, by = frame.Y / downscale;
                int bw = Math.Max(1, frame.Width / downscale), bh = Math.Max(1, frame.Height / downscale);
                if (bx + bw > _backdrop.Width) bw = Math.Max(1, _backdrop.Width - bx);
                if (by + bh > _backdrop.Height) bh = Math.Max(1, _backdrop.Height - by);

                var buffer = frame.Layer.FrameBuffer(bw * bh * 4);
                GlassCompositor.DrawOverlay(_backdrop, buffer, bx, by, bw, bh, frame.Spec);
                frame.Layer.SetFrameSize(bw, bh);
                FrameComposed?.Invoke(frame.Layer, buffer, bw, bh);
            }

            if (!_loggedFirstFrame)
            {
                _loggedFirstFrame = true;
                AppLog.Info(
                    $"Liquid glass frame {width}x{height} for {frames.Count} layer(s), downscale {downscale}, " +
                    $"composed in {Environment.TickCount64 - startedAt} ms.");
            }

            UiThread(() =>
            {
                if (IsStale(epoch))
                {
                    _busy = false;
                    return;
                }

                _lastFrames = frames;
                _lastComposedEpoch = epoch;
                foreach (var frame in frames) frame.Layer.Present();
                _busy = false;
            });
        }
        catch (Exception ex)
        {
            AppLog.Error("Liquid glass frame failed.", ex);
            UiThread(() =>
            {
                _busy = false;
                if (!IsStale(epoch))
                {
                    Fail("合成失败", retry: true);
                }
            });
        }
    }

    private bool IsStale(int epoch)
    {
        return _disposed
            || !GlassRuntime.Enabled
            || epoch != Volatile.Read(ref _renderEpoch);
    }

    private static void UiThread(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }

    private static bool FramesEqual(List<FrameLayer> a, List<FrameLayer> b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!ReferenceEquals(a[i].Layer, b[i].Layer)) return false;
            if (a[i].X != b[i].X || a[i].Y != b[i].Y || a[i].Width != b[i].Width || a[i].Height != b[i].Height) return false;
            if (a[i].Spec != b[i].Spec) return false;
        }

        return true;
    }

    /// <summary>
    /// 稀疏采样判断桌面是否真的变了：桌面静止时省掉 mip 与逐像素合成。
    ///
    /// 不能只比哈希 —— 桌面上的光标闪烁、时钟、亚像素抖动都会让整幅哈希每帧都变，
    /// 于是玻璃永远在重算。这里只看采样点有没有“看得出来”的变化。
    /// </summary>
    private bool BackdropUnchanged(byte[] pixels, int downscale)
    {
        int step = Math.Max(4 * downscale, pixels.Length / 512);
        step -= step % 4;
        if (step < 4) step = 4;

        int count = (pixels.Length + step - 1) / step;
        if (_samples.Length != count * 3)
        {
            _samples = new byte[count * 3];
            return false;
        }

        int changed = 0, big = 0;
        for (int s = 0, i = 0; s < count; s++, i += step)
        {
            int offset = Math.Min(i, pixels.Length - 4);
            int target = s * 3;
            for (int c = 0; c < 3; c++)
            {
                int diff = pixels[offset + c] - _samples[target + c];
                if (diff < 0) diff = -diff;
                if (diff > 3) changed++;
                if (diff > 40) big++;
                _samples[target + c] = pixels[offset + c];
            }
        }

        // 少量采样点小幅变化 = 光标闪烁或抖动；明显变化才值得重算。
        return changed <= 4 && big == 0;
    }

    private bool SetExcluded(bool exclude)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var handle = _window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero) return false;
        bool ok = DesktopBackdropCapture.ExcludeFromCapture(handle, exclude);
        if (ok && exclude) _excluded = true;
        if (ok && !exclude) _excluded = false;
        return ok;
    }

    /// <summary>抓屏或合成连续失败：停掉玻璃，窗口回到自己的外观（也重新出现在截图里）。</summary>
    private void Fail(string reason, bool retry = false)
    {
        if (_failed || _disposed) return;
        _failed = true;
        InvalidateComposition();
        _timer.Stop();
        SetExcluded(false);
        foreach (var layer in _layers) layer.Clear();
        AppLog.Info($"Liquid glass disabled for a window: {reason}.");

        // 抓屏短暂失败（锁屏、显示器切换、远程桌面接管）后还要能恢复，所以过一会儿重试一次。
        if (retry)
        {
            DispatcherTimer.RunOnce(
                () =>
                {
                    if (_disposed) return;
                    _failed = false;
                    Start();
                },
                TimeSpan.FromSeconds(10));
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        GlassRuntime.Changed -= OnRuntimeChanged;
        SetExcluded(false);
        _capture.Dispose();
        foreach (var layer in _layers) layer.Clear();
        _layers.Clear();
        if (Hosts.TryGetValue(_window, out var host) && ReferenceEquals(host, this)) Hosts.Remove(_window);
    }
}
