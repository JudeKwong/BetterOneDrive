using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using BetterOneDrive.Core.Glass;

namespace BetterOneDrive.UI.Glass;

/// <summary>
/// 液态玻璃图层：一块按圆角裁好、逐像素合成好的玻璃位图，铺满自己在版面里的位置。
///
/// 它自己不做任何计算 —— 抓屏、mip 链与合成由同一个窗口里的 <see cref="GlassWindowHost"/>
/// 统一负责（一块截图可以喂多块玻璃），图层只负责在 UI 线程上把结果画出来。
///
/// 用法：直接放进版面里，<c>IsHitTestVisible=false</c>，内容放在它上面；
/// 它必须在窗口创建后 <see cref="GlassWindowHost"/> 能发现自己（放进可视树即可）。
/// </summary>
public sealed class LiquidGlassLayer : Control
{
    public static readonly StyledProperty<double> CornerRadiusProperty =
        AvaloniaProperty.Register<LiquidGlassLayer, double>(nameof(CornerRadius), 12d);

    public static readonly StyledProperty<GlassPreset> PresetProperty =
        AvaloniaProperty.Register<LiquidGlassLayer, GlassPreset>(nameof(Preset), GlassPreset.Window);

    public static readonly StyledProperty<bool> IsActiveProperty =
        AvaloniaProperty.Register<LiquidGlassLayer, bool>(nameof(IsActive), true);

    public static readonly StyledProperty<double> InsetProperty =
        AvaloniaProperty.Register<LiquidGlassLayer, double>(nameof(Inset), 0d);

    private GlassWindowHost? _host;
    private WriteableBitmap? _bitmap;
    private PixelSize _bitmapSize;
    private PixelSize _frameSize;
    private byte[] _pixels = [];

    static LiquidGlassLayer()
    {
        AffectsRender<LiquidGlassLayer>(IsActiveProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<LiquidGlassLayer>(false);
        ClipToBoundsProperty.OverrideDefaultValue<LiquidGlassLayer>(true);
    }

    /// <summary>形状圆角（DIP），与承载它的卡片圆角一致。</summary>
    public double CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public GlassPreset Preset
    {
        get => GetValue(PresetProperty);
        set => SetValue(PresetProperty, value);
    }

    /// <summary>是否启用玻璃（关闭时停止抓屏，窗口回到自己的不透明外观）。</summary>
    public bool IsActive
    {
        get => GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    /// <summary>形状离图层边缘的留白（DIP），投影空间；铺满窗口时是 0。</summary>
    public double Inset
    {
        get => GetValue(InsetProperty);
        set => SetValue(InsetProperty, value);
    }

    internal GlassSpec BuildSpec(double pixelsPerDip) => GlassSpec.For(
        GlassRuntime.MaterialFor(Preset),
        pixelsPerDip,
        CornerRadius,
        Inset,
        snapBlurLod: true,
        channels: GlassChannelOrder.Natural);

    /// <summary>合成用的后台缓冲（由宿主在工作线程写）。</summary>
    internal byte[] FrameBuffer(int length)
    {
        if (_pixels.Length != length) _pixels = new byte[length];
        else Array.Clear(_pixels);
        return _pixels;
    }

    /// <summary>工作线程：记录本帧合成的像素尺寸。</summary>
    internal void SetFrameSize(int width, int height) => _frameSize = new PixelSize(Math.Max(1, width), Math.Max(1, height));

    /// <summary>UI 线程：把后台缓冲搬进 WriteableBitmap 并重绘。</summary>
    internal void Present()
    {
        var size = _frameSize;
        if (size.Width < 1 || size.Height < 1) return;
        if (_pixels.Length < size.Width * size.Height * 4) return;

        if (_bitmap is null || _bitmapSize != size)
        {
            _bitmap = new WriteableBitmap(size, new Vector(96, 96), PixelFormats.Bgra8888, AlphaFormat.Premul);
            _bitmapSize = size;
        }

        using (var locked = _bitmap.Lock())
        {
            int rowBytes = size.Width * 4;
            if (locked.RowBytes == rowBytes)
            {
                Marshal.Copy(_pixels, 0, locked.Address, rowBytes * size.Height);
            }
            else
            {
                for (int y = 0; y < size.Height; y++)
                {
                    Marshal.Copy(_pixels, y * rowBytes, locked.Address + y * locked.RowBytes, rowBytes);
                }
            }
        }

        InvalidateVisual();
    }

    /// <summary>抓屏或合成不可用：清掉位图，宿主恢复自己的底色。</summary>
    internal void Clear()
    {
        _bitmap = null;
        _bitmapSize = default;
        _frameSize = default;
        _pixels = [];
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _host = GlassWindowHost.For(TopLevel.GetTopLevel(this) as Window);
        _host?.Register(this);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _host?.Unregister(this);
        _host = null;
        base.OnDetachedFromVisualTree(e);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (!IsActive || _bitmap is null || Bounds.Width < 1 || Bounds.Height < 1) return;
        context.DrawImage(_bitmap, new Rect(0, 0, Bounds.Width, Bounds.Height));
    }
}