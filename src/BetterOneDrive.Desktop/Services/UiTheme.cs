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

    // 自然融合 Liquid Glass 语义色：冷调环境光 + 高染色玻璃 + 清晰纸面墨色。
    public static IBrush Background => Brush(IsDark ? "#0E1320" : "#EAF1FB");
    public static IBrush Backdrop => IsDark ? DarkBackdrop : LightBackdrop;
    public static IBrush Glass => Brush(IsDark ? "#F5202636" : "#F5FFFFFF");
    public static IBrush GlassInset => Brush(IsDark ? "#9920283A" : "#99FFFFFF");
    public static IBrush GlassBorder => Brush(IsDark ? "#59E6F2FF" : "#E6FFFFFF");

    /// <summary>设置内容与模态选择器的高染色玻璃膜：保留边沿折射，同时托住正文。</summary>
    public static IBrush GlassPane => Brush(IsDark ? "#D91B2131" : "#D9FFFFFF");

    /// <summary>侧边栏薄膜（对应 AppStyles 的 GlassSidebarBrush）。</summary>
    public static IBrush GlassPaneSoft => Brush(IsDark ? "#591B2335" : "#52FFFFFF");

    public static IBrush Surface => Brush(IsDark ? "#F2181E2C" : "#F2FFFFFF");
    public static IBrush SurfaceAlt => Brush(IsDark ? "#252D40" : "#E8EEF9");
    /// <summary>Neutral opaque backdrop for the photo viewer stage; photos are never tinted.</summary>
    public static IBrush PhotoStage => Brush("#101012");
    public static IBrush SurfaceHover => Brush(IsDark ? "#C23A4560" : "#F2FFFFFF");
    public static IBrush Text => Brush(IsDark ? "#F5F7FB" : "#111827");
    public static IBrush SecondaryText => Brush(IsDark ? "#C4CCDB" : "#465266");
    public static IBrush Muted => Brush(IsDark ? "#ADB7C9" : "#5E6A7E");
    public static IBrush Border => Brush(IsDark ? "#2F384E" : "#D5DEEA");
    public static IBrush BorderStrong => Brush(IsDark ? "#47546E" : "#BDCADD");
    public static IBrush Accent => Brush(IsDark ? "#0A6FDB" : "#0071EC");
    public static IBrush AccentHover => Brush(IsDark ? "#0E75DD" : "#005FCC");
    public static IBrush AccentSoft => Brush(IsDark ? "#330A84FF" : "#260071EC");
    public static IBrush AccentText => Brush(IsDark ? "#6BB5FF" : "#0062CE");
    public static IBrush Danger => Brush(IsDark ? "#FF453A" : "#D70015");
    public static IBrush DangerFill => Brush(IsDark ? "#C9342C" : "#D70015");
    public static IBrush DangerFillHover => Brush(IsDark ? "#B92D26" : "#B80012");
    public static IBrush DangerSoft => Brush(IsDark ? "#34191B" : "#FFEBEA");
    public static IBrush Success => Brush(IsDark ? "#30D158" : "#1E7A34");
    public static IBrush Warning => Brush(IsDark ? "#FF9F0A" : "#C93400");
    public static IBrush PrimaryText => Brushes.White;

    /// <summary>Dialog and utility-window heading. One size across every native window.</summary>
    public static TextBlock WindowTitle(string text) => new()
    {
        Text = text,
        FontSize = 22,
        FontWeight = FontWeight.SemiBold,
        Foreground = Text,
        TextWrapping = TextWrapping.Wrap
    };

    /// <summary>One-line explanation under a window heading; wraps rather than truncates.</summary>
    public static TextBlock WindowSubtitle(string text) => new()
    {
        Text = text,
        FontSize = 12.5,
        Foreground = Muted,
        TextWrapping = TextWrapping.Wrap,
        LineHeight = 19
    };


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

    private static readonly IBrush LightBackdrop = BackdropGradient(
        ("#E5EFFF", 0), ("#EEE8FF", 0.26), ("#F8F1FB", 0.50), ("#E8F5FF", 0.74), ("#E6F7F2", 1));
    private static readonly IBrush DarkBackdrop = BackdropGradient(
        ("#07101F", 0), ("#0E1830", 0.28), ("#161A36", 0.52), ("#0E2231", 0.76), ("#08131F", 1));

    private static IBrush BackdropGradient(params (string Hex, double Offset)[] stops)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative)
        };
        foreach (var (hex, offset) in stops)
        {
            brush.GradientStops.Add(new GradientStop(Color.Parse(hex), offset));
        }
        return brush;
    }
}
