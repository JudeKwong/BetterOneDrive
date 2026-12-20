using System.Security.Cryptography;
using BetterOneDrive.Core.Glass;
using Xunit;

namespace BetterOneDrive.Core.Tests;

/// <summary>
/// 液态玻璃的逐像素基准（SPEC §6）与形状不变量。
/// 哈希对浮点实现敏感：任何运算顺序的“优化”都会改变最后一位。
/// </summary>
public sealed class GlassGoldenTests
{
    private const int Width = 200;
    private const int Height = 72;

    private const string GoldenHash = "09268A4DD95E087A65E4130C68B001BE6A427908A4B26D1144015B6F6B53B7FB";

    private static GlassBackdrop BuildGoldenBackdrop()
    {
        var backdrop = new GlassBackdrop();
        backdrop.EnsureSize(Width, Height);
        Buffer.BlockCopy(GlassCompositor.CreateGoldenBackdrop(Width, Height), 0, backdrop.Base, 0, Width * Height * 4);
        backdrop.BuildMips();
        return backdrop;
    }

    private static byte[] RenderGolden()
    {
        var backdrop = BuildGoldenBackdrop();
        var spec = GlassSpec.For(
            GlassMaterial.Liquid(), pixelsPerDip: 1, cornerRadiusDip: 36, insetDip: 0,
            channels: GlassChannelOrder.Spec);
        var pixels = new byte[Width * Height * 4];
        GlassCompositor.DrawOverlay(backdrop, pixels, 0, 0, Width, Height, spec);
        return pixels;
    }

    private static byte[] RenderFlat(int r, int g, int b, GlassChannelOrder channels)
    {
        var backdrop = new GlassBackdrop();
        backdrop.EnsureSize(Width, Height);
        var src = new byte[Width * Height * 4];
        for (int i = 0; i < src.Length; i += 4)
        {
            src[i] = (byte)b;
            src[i + 1] = (byte)g;
            src[i + 2] = (byte)r;
            src[i + 3] = 255;
        }

        Buffer.BlockCopy(src, 0, backdrop.Base, 0, src.Length);
        backdrop.BuildMips();

        var spec = GlassSpec.For(
            GlassMaterial.Liquid(), pixelsPerDip: 1, cornerRadiusDip: 36, insetDip: 0,
            channels: channels);
        var pixels = new byte[Width * Height * 4];
        GlassCompositor.DrawOverlay(backdrop, pixels, 0, 0, Width, Height, spec);
        return pixels;
    }

    [Fact]
    public void NaturalOrder_KeepsRedAndBlueInPlace()
    {
        // 参考实现在输出时把红蓝对调（见 GlassChannelOrder.Spec 的注释）。
        // 应用运行时必须用 Natural，玻璃后面的蓝色仍然是蓝色。
        var blue = new byte[] { 40, 40, 215 };

        var natural = RenderFlat(blue[0], blue[1], blue[2], GlassChannelOrder.Natural);
        var i = ((Height / 2) * Width + Width / 2) * 4;
        Assert.True(natural[i + 2] < natural[i], $"natural: R={natural[i + 2]} B={natural[i]}");

        var spec = RenderFlat(blue[0], blue[1], blue[2], GlassChannelOrder.Spec);
        Assert.True(spec[i + 2] > spec[i], $"spec: R={spec[i + 2]} B={spec[i]}");
    }

    [Fact]
    public void Golden_MatchesFrozenHash()
    {
        var pixels = RenderGolden();
        var hash = Convert.ToHexString(SHA256.HashData(pixels));
        Assert.Equal(GoldenHash, hash);
    }

    [Fact]
    public void Golden_CornersAreFullyTransparent()
    {
        var pixels = RenderGolden();
        Assert.Equal(0, Alpha(pixels, 0, 0));
        Assert.Equal(0, Alpha(pixels, Width - 1, 0));
        Assert.Equal(0, Alpha(pixels, 0, Height - 1));
        Assert.Equal(0, Alpha(pixels, Width - 1, Height - 1));
    }

    [Fact]
    public void Golden_CenterIsOpaque()
    {
        var pixels = RenderGolden();
        Assert.Equal(255, Alpha(pixels, Width / 2, Height / 2));
    }

    [Fact]
    public void Golden_IsMirroredLeftToRight()
    {
        var pixels = RenderGolden();
        var worst = 0;
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width / 2; x++)
            {
                worst = Math.Max(worst, Math.Abs(Alpha(pixels, x, y) - Alpha(pixels, Width - 1 - x, y)));
            }
        }

        Assert.True(worst <= 2, $"alpha mirror difference {worst} > 2");
    }

    [Fact]
    public void Subsurface_SamplesBackdropAtItsOffset()
    {
        // 一块截图出多块玻璃：形状始终按子矩形自己的尺寸算，背景采样则跟着 (winX, winY) 走。
        // 因此 alpha（只取决于几何）与偏移无关，颜色必须随偏移变化。
        var backdrop = BuildGoldenBackdrop();
        var spec = GlassSpec.For(GlassMaterial.Liquid(), pixelsPerDip: 1, cornerRadiusDip: 36, insetDip: 0,
            channels: GlassChannelOrder.Spec);

        const int subW = 60, subH = 30;
        var atOrigin = new byte[subW * subH * 4];
        var shifted = new byte[subW * subH * 4];
        GlassCompositor.DrawOverlay(backdrop, atOrigin, 0, 0, subW, subH, spec);
        GlassCompositor.DrawOverlay(backdrop, shifted, 61, 21, subW, subH, spec);

        var colourDiffers = false;
        for (int i = 0; i < subW * subH; i++)
        {
            Assert.Equal(atOrigin[i * 4 + 3], shifted[i * 4 + 3]);
            if (atOrigin[i * 4] != shifted[i * 4]) colourDiffers = true;
        }

        Assert.True(colourDiffers, "offset surface produced the same colours as the unshifted one");
    }

    private static byte Alpha(byte[] pixels, int x, int y) => pixels[(y * Width + x) * 4 + 3];
}