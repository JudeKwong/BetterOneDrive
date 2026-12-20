using Avalonia.Controls;
using BetterOneDrive.UI.Glass;

namespace BetterOneDrive.UI.Services;

/// <summary>
/// 把任意窗口变成一块液态玻璃。内容保持原样，玻璃是它背后多出来的一层材质；
/// 关掉玻璃或抓屏不可用时，窗口回到自己原来的底色，不留半透明残影。
/// </summary>
public static class GlassWindows
{
    /// <param name="window">目标窗口。</param>
    /// <param name="cornerRadius">
    /// 玻璃的圆角（DIP）。普通带系统边框的窗口用 0；自定义边框（ExtendClientArea）的窗口
    /// 与系统圆角对齐用 8。
    /// </param>
    public static void Enable(Window window, double cornerRadius = 0, GlassPreset preset = GlassPreset.Window)
    {
        // 内容在构造函数里最后才赋值，所以等窗口打开再包一层。
        window.Opened += (_, _) => GlassWindowHost.AttachTo(window, preset, cornerRadius);
    }
}