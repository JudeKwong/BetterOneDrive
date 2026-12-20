using System.Numerics;

namespace BetterOneDrive.Core.Glass;

/// <summary>
/// 一份液态玻璃材质。字段与 Atrium Desktop 的 Material（native/core/settings.h）一一对应，
/// 移植自 wynter-yaxley/atrium-desktop（MIT）与 JudeKwong/LiquidGlass（MIT）的参考实现。
///
///   Transparency  0 = 全染色、1 = 全透明（越大越通透）
///   Blur          0 = 清晰背景、1 = 完全磨砂
///   Refraction    玻璃边缘最大采样位移（DIP）
///   Edge          发生折射的边沿宽度（DIP）
///   Dispersion    三条彩色通道位移的相对差（色散）
///   Highlight     边缘高光强度
///   Shadow        投影强度
///   Tint          染色（0xRRGGBB）
/// </summary>
public sealed class GlassMaterial
{
    public string Preset { get; set; } = "Liquid";

    public double Transparency { get; set; } = 0.95;

    public double Blur { get; set; } = 0.50;

    public double Refraction { get; set; } = 30;

    public double Edge { get; set; } = 24;

    public double Dispersion { get; set; } = 0.30;

    public double Highlight { get; set; } = 0.80;

    public double Shadow { get; set; } = 0.30;

    public uint Tint { get; set; } = 0xFFFFFF;

    /// <summary>SPEC 的 liquid 预设：几乎全透的中心、宽边沿强透镜、可见色散。</summary>
    public static GlassMaterial Liquid() => new()
    {
        Preset = "Liquid",
        Transparency = 0.95,
        Blur = 0.50,
        Refraction = 30,
        Edge = 24,
        Dispersion = 0.30,
        Highlight = 0.80,
        Shadow = 0.30,
        Tint = 0xFFFFFF,
    };

    /// <summary>SPEC 的 frosted 预设（唯一权威数值，逐字照抄）。</summary>
    public static GlassMaterial Frosted() => new()
    {
        Preset = "Frosted",
        Transparency = 0.72,
        Blur = 1.00,
        Refraction = 8,
        Edge = 10,
        Dispersion = 0.10,
        Highlight = 0.55,
        Shadow = 0.28,
        Tint = 0xF2F4FA,
    };

    /// <summary>
    /// 整窗玻璃（浅色）：桌面被厚磨砂压平后仍留有色彩，边沿保留可见的透镜带与色散。
    /// 染色比例较高，是为了让文件名的对比度不随桌面壁纸变化（黑壁纸下内区 L* 仍在 0.66 以上）。
    /// </summary>
    public static GlassMaterial WindowLight() => new()
    {
        Preset = "WindowLight",
        Transparency = 0.32,
        Blur = 0.88,
        Refraction = 26,
        Edge = 26,
        Dispersion = 0.22,
        Highlight = 0.72,
        Shadow = 0,
        Tint = 0xF2F3F7,
    };

    /// <summary>整窗玻璃（深色）：同一套几何，深底染色 + 略高的边沿高光。</summary>
    public static GlassMaterial WindowDark() => new()
    {
        Preset = "WindowDark",
        Transparency = 0.24,
        Blur = 0.90,
        Refraction = 26,
        Edge = 26,
        Dispersion = 0.24,
        Highlight = 0.82,
        Shadow = 0,
        Tint = 0x121318,
    };

    /// <summary>
    /// 窗口内部浮起的玻璃片（侧边栏、内容板）：更薄的边沿、更弱的折射，
    /// 因为它的边沿只隔着一层玻璃，不应对内部造成重复的强透镜。
    /// </summary>
    public static GlassMaterial PaneLight() => new()
    {
        Preset = "PaneLight",
        Transparency = 0.36,
        Blur = 0.84,
        Refraction = 18,
        Edge = 20,
        Dispersion = 0.18,
        Highlight = 0.68,
        Shadow = 0.16,
        Tint = 0xF7F8FB,
    };

    public static GlassMaterial PaneDark() => new()
    {
        Preset = "PaneDark",
        Transparency = 0.28,
        Blur = 0.86,
        Refraction = 18,
        Edge = 20,
        Dispersion = 0.20,
        Highlight = 0.74,
        Shadow = 0.18,
        Tint = 0x191A20,
    };

    public static GlassMaterial ForPreset(string? preset) => preset?.Trim().ToLowerInvariant() switch
    {
        "frosted" or "磨砂" => Frosted(),
        "windowlight" => WindowLight(),
        "windowdark" => WindowDark(),
        "panelight" => PaneLight(),
        "panedark" => PaneDark(),
        _ => Liquid(),
    };

    public GlassMaterial Clone() => new()
    {
        Preset = Preset,
        Transparency = Transparency,
        Blur = Blur,
        Refraction = Refraction,
        Edge = Edge,
        Dispersion = Dispersion,
        Highlight = Highlight,
        Shadow = Shadow,
        Tint = Tint,
    };

    /// <summary>把所有数值夹到有效范围（与 Atrium Settings::Clamp 的材质部分一致）。</summary>
    public void Normalize()
    {
        Transparency = Math.Clamp(Transparency, 0, 1);
        Blur = Math.Clamp(Blur, 0, 1);
        Refraction = Math.Clamp(Refraction, 0, 80);
        Edge = Math.Clamp(Edge, 1, 80);
        Dispersion = Math.Clamp(Dispersion, 0, 1);
        Highlight = Math.Clamp(Highlight, 0, 1.5);
        Shadow = Math.Clamp(Shadow, 0, 1);
        Tint &= 0xFFFFFF;
    }
}

/// <summary>
/// glass.hlsl 的 GlassParams 在 CPU 侧的投影，长度单位是目标位图的像素。
/// 移植来源：Atrium settings/Atrium.Settings/GlassPreview.cs 的 GlassSpec 与 SPEC §2。
/// </summary>
public readonly record struct GlassSpec(
    float Radius,
    float Edge,
    float Refract,
    float Dispersion,
    float BlurLod,
    float BlurMix,
    float TintMix,
    Vector3 Tint,
    float Highlight,
    float Shadow,
    float Inset,
    GlassChannelOrder Channels)
{
    /// <summary>投影留白（DIP）：玻璃形状离窗口边缘的距离，也就是投影的空间。</summary>
    public const double InsetDip = 14;

    /// <param name="material">材质参数。</param>
    /// <param name="pixelsPerDip">一个 DIP 对应多少物理像素（即屏幕缩放）。</param>
    /// <param name="cornerRadiusDip">形状圆角，DIP。</param>
    /// <param name="insetDip">形状离图层边缘的留白（投影空间），DIP。铺满窗口时传 0。</param>
    /// <param name="snapBlurLod">
    /// 把模糊档位取整到 mip 级上。取整后采样只落在单一 mip（一次双线性而不是两次），
    /// 合成开销约减半，代价是模糊半径不再随 DPI 连续变化。
    /// 逐像素基准（SPEC §6）必须保持 false。
    /// </param>
    /// <param name="channels">
    /// 颜色通道顺序。<see cref="GlassChannelOrder.Spec"/> 与参考实现逐像素一致（红蓝对调）；
    /// 界面运行时用 <see cref="GlassChannelOrder.Natural"/>。
    /// </param>
    public static GlassSpec For(
        GlassMaterial material,
        double pixelsPerDip,
        double cornerRadiusDip,
        double insetDip = InsetDip,
        bool snapBlurLod = false,
        GlassChannelOrder channels = GlassChannelOrder.Spec)
    {
        float scale = (float)Math.Max(0.1, pixelsPerDip);
        float tr = ((material.Tint >> 16) & 0xFF) / 255f;
        float tg = ((material.Tint >> 8) & 0xFF) / 255f;
        float tb = (material.Tint & 0xFF) / 255f;

        float blurLod = Math.Max(0f, (float)(1.0 + 4.5 * material.Blur + Math.Log2(scale)));
        if (snapBlurLod) blurLod = MathF.Round(blurLod);

        return new GlassSpec(
            Radius: (float)cornerRadiusDip * scale,
            Edge: (float)material.Edge * scale,
            Refract: (float)material.Refraction * scale,
            Dispersion: (float)material.Dispersion,
            // 模糊档位落在 mip 链上；屏幕缩放越大，同一 DIP 的模糊就要多上 log2(scale) 级。
            BlurLod: blurLod,
            BlurMix: (float)Math.Min(1.0, material.Blur * 4.0),
            TintMix: (float)(1.0 - material.Transparency),
            Tint: new Vector3(tr, tg, tb),
            Highlight: (float)material.Highlight,
            Shadow: (float)material.Shadow,
            Inset: (float)Math.Round(insetDip * scale),
            Channels: channels);
    }
}