using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace BetterOneDrive.Desktop.Services;

internal static class UiTheme
{
    // Follows the resolved appearance (system or the explicit preference), not the request alone.
    public static bool IsDark =>
        Application.Current?.ActualThemeVariant == ThemeVariant.Dark;

    // Apple system palette. One name per role; the views never carry literal colours.
    public static IBrush Background => Brush(IsDark ? "#161618" : "#F2F2F7");
    public static IBrush Backdrop => IsDark ? DarkBackdrop : LightBackdrop;
    public static IBrush Glass => Brush(IsDark ? "#F2181A20" : "#F2FFFFFF");
    public static IBrush GlassInset => Brush(IsDark ? "#1AFFFFFF" : "#66FFFFFF");
    public static IBrush GlassBorder => Brush(IsDark ? "#33FFFFFF" : "#99FFFFFF");

    /// <summary>
    /// 浮在液态玻璃上的纸膜：比 Glass 薄得多，让边沿折射和桌面色彩透得上来。
    /// 与 AppStyles 里 GlassContentBrush 的取值一致。
    /// </summary>
    public static IBrush GlassPane => Brush(IsDark ? "#8C1A1B21" : "#8CFFFFFF");

    /// <summary>侧边栏那种更薄的膜（对应 AppStyles 的 GlassSidebarBrush）。</summary>
    public static IBrush GlassPaneSoft => Brush(IsDark ? "#591D1E24" : "#3DFFFFFF");

    public static IBrush Surface => Brush(IsDark ? "#1E1E20" : "#FFFFFF");
    public static IBrush SurfaceAlt => Brush(IsDark ? "#2A2A2C" : "#F2F2F7");
    public static IBrush SurfaceHover => Brush(IsDark ? "#303033" : "#E9E9EE");
    public static IBrush Text => Brush(IsDark ? "#F5F5F7" : "#1D1D1F");
    public static IBrush SecondaryText => Brush(IsDark ? "#A6A6AD" : "#5A5A60");
    public static IBrush Muted => Brush(IsDark ? "#8E8E93" : "#6E6E73");
    public static IBrush Border => Brush(IsDark ? "#2A2A2D" : "#DCDCE2");
    public static IBrush BorderStrong => Brush(IsDark ? "#3A3A3D" : "#C7C7CF");
    public static IBrush Accent => Brush(IsDark ? "#0A6FDB" : "#0071EC");
    public static IBrush AccentHover => Brush(IsDark ? "#1A7DE8" : "#005FCC");
    public static IBrush AccentSoft => Brush(IsDark ? "#1C2836" : "#E8F1FE");
    public static IBrush AccentText => Brush(IsDark ? "#4DA3FF" : "#0062CE");
    public static IBrush Danger => Brush(IsDark ? "#FF453A" : "#D70015");
    public static IBrush DangerSoft => Brush(IsDark ? "#3A1D1E" : "#FFEBEA");
    public static IBrush Success => Brush(IsDark ? "#30D158" : "#1E7A34");
    public static IBrush Warning => Brush(IsDark ? "#FF9F0A" : "#C93400");
    public static IBrush PrimaryText => Brushes.White;


    public static Avalonia.Controls.Shapes.Path Glyph(Geometry data, IBrush? brush = null, double size = 16) => new()
    {
        Data = data,
        Stroke = brush ?? SecondaryText,
        StrokeThickness = 1.5,
        Width = size,
        Height = size,
        Stretch = Stretch.Uniform,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    public static Button IconButton(Geometry icon, string toolTip, IBrush? brush = null)
    {
        var button = new Button
        {
            Content = Glyph(icon, brush ?? SecondaryText),
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(6)
        };
        ToolTip.SetTip(button, toolTip);
        return button;
    }

    public static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));

    private static readonly IBrush LightBackdrop = BackdropGradient("#F3F5FA", "#F8F4F9", "#EDF5F5");
    private static readonly IBrush DarkBackdrop = BackdropGradient("#0B0D12", "#151827", "#0C1117");

    private static IBrush BackdropGradient(string start, string middle, string end)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative)
        };
        brush.GradientStops.Add(new GradientStop(Color.Parse(start), 0));
        brush.GradientStops.Add(new GradientStop(Color.Parse(middle), 0.52));
        brush.GradientStops.Add(new GradientStop(Color.Parse(end), 1));
        return brush;
    }
}
