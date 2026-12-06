using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace BetterOneDrive.Desktop.Services;

internal static class UiTheme
{
    public static bool IsDark =>
        Application.Current?.RequestedThemeVariant == ThemeVariant.Dark;

    public static IBrush Background => Brush(IsDark ? "#131817" : "#F8F7F4");
    public static IBrush Surface => Brush(IsDark ? "#1C2220" : "#FFFFFF");
    public static IBrush SurfaceAlt => Brush(IsDark ? "#232A28" : "#F3F2EE");
    public static IBrush SurfaceHover => Brush(IsDark ? "#2C3532" : "#ECEAE4");
    public static IBrush Text => Brush(IsDark ? "#F4F4EF" : "#1B2120");
    public static IBrush SecondaryText => Brush(IsDark ? "#BFC7C3" : "#5B6462");
    public static IBrush Muted => Brush(IsDark ? "#8F9995" : "#87918F");
    public static IBrush Border => Brush(IsDark ? "#303A36" : "#E6E3DC");
    public static IBrush BorderStrong => Brush(IsDark ? "#44504B" : "#D7D3CA");
    public static IBrush Accent => Brush(IsDark ? "#68B9B2" : "#155E60");
    public static IBrush AccentHover => Brush(IsDark ? "#82CBC5" : "#104E50");
    public static IBrush AccentSoft => Brush(IsDark ? "#213C39" : "#E6EFEF");
    public static IBrush Danger => Brush(IsDark ? "#F08080" : "#B44242");
    public static IBrush DangerSoft => Brush(IsDark ? "#3B2424" : "#F7E8E6");
    public static IBrush Success => Brush(IsDark ? "#6BD39F" : "#227A57");
    public static IBrush Warning => Brush(IsDark ? "#E6B45C" : "#D49435");

    public static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
}