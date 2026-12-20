using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace BetterOneDrive.Core.Glass;

/// <summary>
/// 液态玻璃的颜色通道顺序。
///
/// 参考实现（JudeKwong/LiquidGlass 与 Atrium）在采样时把位图分量重排成 (B, G, R)，写回时又按
/// (Z, Y, X) 落到 BGRA 上 —— 净效果是输出把红蓝两色对调，提亮（vibrancy）用的 luma 权重与染色
/// 也都落在了相反的通道上。SPEC §6 的基准哈希冻结的就是这个结果。
/// </summary>
public enum GlassChannelOrder
{
    /// <summary>与参考实现逐像素一致（红蓝对调）。只用于基准校验。</summary>
    Spec,

    /// <summary>修正后的通道顺序：玻璃里的红还是红。应用运行时用这个。</summary>
    Natural,
}

/// <summary>
/// 液态玻璃的 CPU 合成器：把 Atrium 的片元着色器（native/core/render/shaders/glass.hlsl）
/// 逐像素移植到托管代码，直接产出一张预乘 BGRA 的玻璃图层，交给 Avalonia 按位图画出来即可。
///
/// 移植来源：wynter-yaxley/atrium-desktop（MIT）、JudeKwong/LiquidGlass（MIT）的参考实现，
/// 逐像素数学与运算顺序与它完全一致，基准哈希见 SPEC §6。相对参考实现有以下不改变输出的改动：
///   - 三个颜色通道用标量 float 展开而不是 Vector3/Vector4（元素级运算结果逐位相同，
///     但省掉了 12/16 字节结构的复制，热路径快数倍）；
///   - dst 可以是背景里的任意子矩形（winX/winY 为它在背景纹理中的位置），一块截图出多块玻璃；
///   - 形状深处（depth ≥ Edge*1.6）走等价的快速路径，跳过 4 次有符号距离与法线求解；
///   - Shadow = 0 时跳过投影用的距离采样；
///   - 通道顺序可选（见 <see cref="GlassChannelOrder"/>），应用用修正版。
/// </summary>
public static class GlassCompositor
{
    // 光源方向，与 Atrium 相同：左上。
    private const float LightX = -0.6f;
    private const float LightY = -0.8f;

    /// <summary>超过这个像素数的图层才值得并行分行。</summary>
    public const int ParallelThreshold = 32768;

    /// <summary>
    /// 把玻璃画进 dst（winW × winH，BGRA8，预乘 alpha，调用前需清零）。
    /// (winX, winY) 是这块玻璃左上角在背景纹理里的位置；铺满窗口时是 0。
    /// </summary>
    public static void DrawOverlay(GlassBackdrop bg, byte[] dst, int winX, int winY, int winW, int winH, GlassSpec p) =>
        DrawOverlay(bg, dst, winW, winX, winY, winW, winH, p);

    /// <param name="stride">dst 一行的像素数（通常等于 winW）。</param>
    public static void DrawOverlay(GlassBackdrop bg, byte[] dst, int stride, int winX, int winY, int winW, int winH, GlassSpec p)
    {
        if (winW <= 0 || winH <= 0 || bg.Width <= 0 || bg.Height <= 0) return;

        int y0 = Math.Max(0, -winY), y1 = Math.Min(winH, bg.Height - winY);
        if (y1 <= y0) return;

        void Row(int ly) => RowCore(bg, dst, stride, winX, winY, winW, winH, p, ly);

        if (winW * (y1 - y0) > ParallelThreshold) Parallel.For(y0, y1, Row);
        else for (int ly = y0; ly < y1; ly++) Row(ly);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void RowCore(GlassBackdrop bg, byte[] dst, int stride, int winX, int winY, int winW, int winH, GlassSpec p, int ly)
    {
        float w = winW, h = winH, inset = p.Inset;
        float bx = w * 0.5f - inset, by = h * 0.5f - inset;
        float r = MathF.Min(p.Radius, MathF.Min(bx, by));
        var corner = CornerProfile.For(bx * 2, by * 2, r);
        float py = ly + 0.5f, cy = py - h * 0.5f;
        float shadowK = 1f / MathF.Max(inset * 0.35f, 1f);
        float edge = MathF.Max(p.Edge, 1f);
        float blurStep = MathF.Pow(2f, p.BlurLod) * 0.75f;
        float sheenT = Sat(1 - (py - inset) / MathF.Max(2 * by, 1f));
        float sheen = p.Highlight * 0.045f * sheenT * sheenT;

        int xs = Math.Max(0, -winX), xe = Math.Min(winW, bg.Width - winX);
        int rowBase = ly * stride;
        bool needSharp = p.BlurMix < 1f, needSoft = p.BlurMix > 0f;
        bool hasShadow = p.Shadow > 0f;
        bool natural = p.Channels == GlassChannelOrder.Natural;
        // depth ≥ glowEdge 时：边沿高光、内侧柔光、暗带三项都严格等于 0，只剩着色本身。
        float glowEdge = edge * 1.6f;

        for (int lx = xs; lx < xe; lx++)
        {
            float px = lx + 0.5f, cx = px - w * 0.5f;
            float d = Sd(cx, cy, bx, by, corner);
            int di = (rowBase + lx) * 4;

            float shadowA = 0;
            if (d >= 0 && hasShadow)
            {
                float ds = Sd(cx, cy - inset * 0.25f, bx, by, corner);
                shadowA = p.Shadow * MathF.Exp(-MathF.Max(ds, 0) * shadowK);
            }

            // 形状外：只有投影，预乘成黑色 + alpha。
            if (d > 1.5f)
            {
                if (shadowA > 0.002f) dst[di + 3] = To8(shadowA);
                continue;
            }

            float depth = MathF.Max(-d, 0);
            float ix = px + winX, iy = py + winY; // 在背景纹理里的位置

            // 形状深处：cov = 1、位移 = 0、三项光照为 0，与下面的通用路径逐位等价。
            if (depth >= glowEdge)
            {
                float p0 = 0, p1 = 0, p2 = 0, q0 = 0, q1 = 0, q2 = 0;
                if (needSharp) Sample(bg, ix, iy, 0, natural, out p0, out p1, out p2);
                if (needSoft) SoftSample(bg, ix, iy, blurStep, p.BlurLod, natural, out q0, out q1, out q2);

                float t0 = p0 + (q0 - p0) * p.BlurMix;
                float t1 = p1 + (q1 - p1) * p.BlurMix;
                float t2 = p2 + (q2 - p2) * p.BlurMix;
                Shade(ref t0, ref t1, ref t2, p);

                t0 += sheen; t1 += sheen; t2 += sheen;
                dst[di] = To8(t2);
                dst[di + 1] = To8(t1);
                dst[di + 2] = To8(t0);
                dst[di + 3] = 255;
                continue;
            }

            const float Eps = 1f;
            float gx = Sd(cx + Eps, cy, bx, by, corner) - Sd(cx - Eps, cy, bx, by, corner);
            float gy = Sd(cx, cy + Eps, bx, by, corner) - Sd(cx, cy - Eps, bx, by, corner);
            float gl = MathF.Sqrt(gx * gx + gy * gy);
            float nx = 0, ny = 0;
            if (gl > 1e-5f) { nx = gx / gl; ny = gy / gl; }

            float aa = MathF.Max(MathF.Abs(nx) + MathF.Abs(ny), 1e-3f); // 解析梯度代替 fwidth(d)
            float edgeDistance = corner.Edge(MathF.Abs(cx) - bx + corner.Reach, MathF.Abs(cy) - by + corner.Reach);
            float cov = Sat(0.5f - edgeDistance / aa);
            if (cov <= 0)
            {
                if (shadowA > 0.002f) dst[di + 3] = To8(shadowA);
                continue;
            }

            // 圆形透镜截面：越靠近边沿位移越大，中心完全清晰。
            float t = Sat(1 - depth / edge);
            float profile = 1 - MathF.Sqrt(Sat(1 - t * t));
            float ox = -nx * p.Refract * profile, oy = -ny * p.Refract * profile;

            float s0 = 0, s1 = 0, s2 = 0, m0 = 0, m1 = 0, m2 = 0;
            if (needSharp)
            {
                if (ox == 0 && oy == 0)
                {
                    Sample(bg, ix, iy, 0, natural, out s0, out s1, out s2);
                }
                else
                {
                    // 三条彩色通道的位移略有差异，形成色散。
                    Sample(bg, ix + ox * (1 + p.Dispersion), iy + oy * (1 + p.Dispersion), 0, natural, out s0, out _, out _);
                    Sample(bg, ix + ox, iy + oy, 0, natural, out _, out s1, out _);
                    Sample(bg, ix + ox * (1 - p.Dispersion), iy + oy * (1 - p.Dispersion), 0, natural, out _, out _, out s2);
                }
            }

            if (needSoft)
            {
                // 粗糙 mip 的盒式滤波会留下方形纹理，五次采样把它抹平。
                SoftSample(bg, ix + ox, iy + oy, blurStep, p.BlurLod, natural, out m0, out m1, out m2);
            }

            float c0 = s0 + (m0 - s0) * p.BlurMix;
            float c1 = s1 + (m1 - s1) * p.BlurMix;
            float c2 = s2 + (m2 - s2) * p.BlurMix;
            Shade(ref c0, ref c1, ref c2, p);

            // 光照：边沿高光线、内侧柔光、顶部微弱反光。
            float lit = Sat(nx * LightX + ny * LightY);
            float back = Sat(-(nx * LightX + ny * LightY));
            float rimLine = 1 - Smoothstep(0f, 1.6f, depth);
            float glow = Sat(1 - depth / glowEdge);
            float add = p.Highlight * rimLine * (0.22f + 0.78f * lit + 0.35f * back)
                      + p.Highlight * glow * glow * lit * 0.16f + sheen;
            c0 += add; c1 += add; c2 += add;

            // 深度：透镜弯曲最厉害的一圈压暗一点，避免边缘发腻。
            float band = Smoothstep(0f, edge * 0.5f, depth) * (1 - Smoothstep(edge * 0.5f, edge * 1.3f, depth));
            float shading = 1 - 0.05f * band * (1 - lit);
            c0 *= shading; c1 *= shading; c2 *= shading;

            float a = cov + (1 - cov) * shadowA;
            dst[di] = To8(Math.Clamp(c2, 0f, 1f) * cov);
            dst[di + 1] = To8(Math.Clamp(c1, 0f, 1f) * cov);
            dst[di + 2] = To8(Math.Clamp(c0, 0f, 1f) * cov);
            dst[di + 3] = To8(a);
        }
    }

    /// <summary>提亮（vibrancy）与染色：两条路径共用，运算顺序与参考实现一致。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Shade(ref float c0, ref float c1, ref float c2, in GlassSpec p)
    {
        float luma = c0 * 0.2126f + c1 * 0.7152f + c2 * 0.0722f;
        float lift = 1f + 0.22f * p.Highlight, gain = 1f + 0.04f * p.Highlight;
        c0 = (luma + (c0 - luma) * lift) * gain;
        c1 = (luma + (c1 - luma) * lift) * gain;
        c2 = (luma + (c2 - luma) * lift) * gain;
        c0 += (p.Tint.X - c0) * p.TintMix;
        c1 += (p.Tint.Y - c1) * p.TintMix;
        c2 += (p.Tint.Z - c2) * p.TintMix;
    }

    /// <summary>五次采样的模糊：中心 0.40，四邻各 0.15。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SoftSample(
        GlassBackdrop bg, float x, float y, float step, float lod, bool natural,
        out float c0, out float c1, out float c2)
    {
        Sample(bg, x, y, lod, natural, out c0, out c1, out c2);
        Sample(bg, x + step, y, lod, natural, out float r1, out float g1, out float b1);
        Sample(bg, x - step, y, lod, natural, out float r2, out float g2, out float b2);
        Sample(bg, x, y + step, lod, natural, out float r3, out float g3, out float b3);
        Sample(bg, x, y - step, lod, natural, out float r4, out float g4, out float b4);

        c0 = c0 * 0.4f + (r1 + r2 + r3 + r4) * 0.15f;
        c1 = c1 * 0.4f + (g1 + g2 + g3 + g4) * 0.15f;
        c2 = c2 * 0.4f + (b1 + b2 + b3 + b4) * 0.15f;
    }

    /// <summary>
    /// 到形状边界的有符号距离。圆角剖面对一行像素是常量，提到循环外算（原实现每个采样点都重算一次）。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Sd(float x, float y, float bx, float by, in CornerProfile corner)
    {
        float reach = corner.Reach;
        float qx = MathF.Abs(x) - bx + reach, qy = MathF.Abs(y) - by + reach;
        if (MathF.Min(qx, qy) <= 0) return MathF.Max(qx, qy) - reach;
        if (reach <= 0) return MathF.Sqrt(qx * qx + qy * qy);
        float n = MathF.Sqrt(qx * qx + qy * qy), vx = 0, vy = 0, fx = 0, fy = 0;
        for (int i = 0; i < 2; i++)
        {
            vx = qx / n; vy = qy / n;
            float a = corner.A;
            float xx = vx * vx, yy = vy * vy, dx = a + (1 - a) * xx, dy = a + (1 - a) * yy;
            fx = 2 * vx * xx * (2 * a + (1 - a) * xx) / (dx * dx);
            fy = 2 * vy * yy * (2 * a + (1 - a) * yy) / (dy * dy);
            n *= 1 + (xx * xx / dx + yy * yy / dy - 1) / (vx * fx + vy * fy);
        }
        return (n - reach) * (vx * fx + vy * fy) / MathF.Sqrt(fx * fx + fy * fy);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Sat(float v) => v < 0 ? 0 : v > 1 ? 1 : v;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Smoothstep(float a, float b, float x)
    {
        float t = Sat((x - a) / (b - a));
        return t * t * (3 - 2 * t);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte To8(float v) => (byte)(Sat(v) * 255f + 0.5f);

    /// <summary>Bg.SampleLevel(Linear, ...)：三线性 + 边缘钳制。</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Sample(
        GlassBackdrop bg, float x, float y, float lod, bool natural,
        out float c0, out float c1, out float c2)
    {
        int maxL = bg.Mips.Length - 1;
        if (lod < 0) lod = 0;
        if (lod >= maxL)
        {
            Bilerp(bg, maxL, x, y, natural, out c0, out c1, out c2);
            return;
        }

        int l0 = (int)lod;
        float f = lod - l0;
        Bilerp(bg, l0, x, y, natural, out c0, out c1, out c2);
        if (f < 1e-3f) return;

        Bilerp(bg, l0 + 1, x, y, natural, out float r1, out float g1, out float b1);
        c0 += (r1 - c0) * f;
        c1 += (g1 - c1) * f;
        c2 += (b1 - c2) * f;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Bilerp(
        GlassBackdrop bg, int level, float x, float y, bool natural,
        out float c0, out float c1, out float c2)
    {
        byte[] m = bg.Mips[level];
        int w = bg.MipW[level], h = bg.MipH[level];
        float s = 1f / (1 << level);
        x = x * s - 0.5f; y = y * s - 0.5f;
        float fx = MathF.Floor(x), fy = MathF.Floor(y);
        float tx = x - fx, ty = y - fy;
        int x0 = (int)fx, y0 = (int)fy;
        int x1 = Math.Clamp(x0 + 1, 0, w - 1), y1 = Math.Clamp(y0 + 1, 0, h - 1);
        x0 = Math.Clamp(x0, 0, w - 1); y0 = Math.Clamp(y0, 0, h - 1);

        ref byte baseRef = ref MemoryMarshal.GetArrayDataReference(m);
        int i00 = (y0 * w + x0) * 4, i10 = (y0 * w + x1) * 4, i01 = (y1 * w + x0) * 4, i11 = (y1 * w + x1) * 4;

        // 参考实现把位图分量重排成 (B, G, R)；Natural 模式保持 (R, G, B)。
        int o0 = natural ? 2 : 0, o2 = natural ? 0 : 2;
        float a0 = Unsafe.Add(ref baseRef, i00 + o0), a1 = Unsafe.Add(ref baseRef, i00 + 1), a2 = Unsafe.Add(ref baseRef, i00 + o2);
        float b0 = Unsafe.Add(ref baseRef, i10 + o0), b1 = Unsafe.Add(ref baseRef, i10 + 1), b2 = Unsafe.Add(ref baseRef, i10 + o2);
        float e0 = Unsafe.Add(ref baseRef, i01 + o0), e1 = Unsafe.Add(ref baseRef, i01 + 1), e2 = Unsafe.Add(ref baseRef, i01 + o2);
        float d0 = Unsafe.Add(ref baseRef, i11 + o0), d1 = Unsafe.Add(ref baseRef, i11 + 1), d2 = Unsafe.Add(ref baseRef, i11 + o2);

        a0 += (b0 - a0) * tx; e0 += (d0 - e0) * tx;
        a1 += (b1 - a1) * tx; e1 += (d1 - e1) * tx;
        a2 += (b2 - a2) * tx; e2 += (d2 - e2) * tx;
        const float Inv = 1f / 255f;
        c0 = (a0 + (e0 - a0) * ty) * Inv;
        c1 = (a1 + (e1 - a1) * ty) * Inv;
        c2 = (a2 + (e2 - a2) * ty) * Inv;
    }

    /// <summary>SPEC §6 的基准背景（200×72 用例与自检共用）。</summary>
    public static byte[] CreateGoldenBackdrop(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int mx = Math.Min(x, width - 1 - x);
                int v = 40 + ((mx / 6) % 2) * 180;
                if (y < height / 3) v = Math.Min(255, v + 40);
                if (y > 2 * height / 3) v = Math.Max(0, v - 30);
                int i = (y * width + x) * 4;
                pixels[i] = (byte)(255 - v);
                pixels[i + 1] = (byte)v;
                pixels[i + 2] = (byte)v;
                pixels[i + 3] = 255;
            }
        }

        return pixels;
    }
}