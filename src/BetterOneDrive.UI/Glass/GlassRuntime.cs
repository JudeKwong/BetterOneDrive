using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using BetterOneDrive.Core.Glass;

namespace BetterOneDrive.UI.Glass;

/// <summary>玻璃用途：整窗玻璃（边沿在窗口外框上）与浮在窗口里的玻璃片（侧边栏、卡片）。</summary>
public enum GlassPreset
{
    Window,
    Pane,
}

/// <summary>
/// 全局的玻璃开关。液态玻璃需要把窗口排除出屏幕捕获才能看到背后的桌面，
/// 因此它在截图/录屏里会消失 —— 这个代价必须让用户能自己关掉。
/// </summary>
public static class GlassRuntime
{
    /// <summary>当前实现是否具备抓屏与排除能力（仅 Windows 10 2004+）。</summary>
    public static bool IsSupported => OperatingSystem.IsWindows() && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    private static readonly GlassActivationState State = new(IsSupported, defaultEnabled: true);

    /// <summary>当前实际生效的玻璃状态；不支持的平台永远为 false。</summary>
    public static bool Enabled
    {
        get => State.Enabled;
        set
        {
            if (State.SetEnabled(value))
            {
                Changed?.Invoke();
            }
        }
    }

    public static event Action? Changed;

    /// <summary>按当前主题解析材质。</summary>
    public static GlassMaterial MaterialFor(GlassPreset preset)
    {
        var dark = Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
        return preset == GlassPreset.Window
            ? dark ? GlassMaterial.WindowDark() : GlassMaterial.WindowLight()
            : dark ? GlassMaterial.PaneDark() : GlassMaterial.PaneLight();
    }
}
