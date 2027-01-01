using BetterOneDrive.Core.Photos;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class PhotoZoomModelTests
{
    private const double StageWidth = 1000;
    private const double StageHeight = 800;
    private const double ContentWidth = 800;
    private const double ContentHeight = 600;

    [Fact]
    public void Fit_IsCentred_AndShortAxesStayCentredDuringSmallZoom()
    {
        var zoom = new PhotoZoomModel();

        AssertOrigin(zoom, 100, 100);

        // 800x600 fitted inside 1000x800. At 1.1x the whole 880x660 image still fits, so it
        // must grow from the centre (60, 70), not from the old fitted top-left (100, 100).
        zoom.ZoomAt(700, 500, 1.1, StageWidth, StageHeight, ContentWidth, ContentHeight);

        AssertClose(1.1, zoom.Scale);
        AssertClose(0.5, zoom.CenterX);
        AssertClose(0.5, zoom.CenterY);
        AssertOrigin(zoom, 60, 70);

        zoom.ZoomAt(100, 100, 1.1, StageWidth, StageHeight, ContentWidth, ContentHeight);
        AssertOrigin(zoom, 16, 37);
        AssertClose(0.5, zoom.CenterX);
        AssertClose(0.5, zoom.CenterY);
    }

    [Fact]
    public void Zoom_KeepsPointerAnchoredAcrossEveryStepUpToMaxZoom()
    {
        var zoom = new PhotoZoomModel();
        zoom.ZoomAt(500, 400, 2.0, StageWidth, StageHeight, ContentWidth, ContentHeight);
        AssertOrigin(zoom, -300, -200);

        // The image point under (650,500) at 2x. It is close enough to the centre that no
        // viewport edge clamps during the whole 2x -> 64x run.
        const double anchorX = 650;
        const double anchorY = 500;
        var normalizedX = (anchorX - (-300)) / (ContentWidth * 2.0);
        var normalizedY = (anchorY - (-200)) / (ContentHeight * 2.0);

        for (var i = 0; i < 55; i++)
        {
            zoom.ZoomAt(anchorX, anchorY, PhotoZoomModel.ZoomStep,
                StageWidth, StageHeight, ContentWidth, ContentHeight);
            var origin = zoom.GetContentOrigin(StageWidth, StageHeight, ContentWidth, ContentHeight);
            var screenX = origin.X + normalizedX * ContentWidth * zoom.Scale;
            var screenY = origin.Y + normalizedY * ContentHeight * zoom.Scale;
            AssertClose(anchorX, screenX, 1e-6);
            AssertClose(anchorY, screenY, 1e-6);
        }

        AssertClose(PhotoZoomModel.MaxZoom, zoom.Scale);
        Assert.InRange(zoom.CenterX, 0, 1);
        Assert.InRange(zoom.CenterY, 0, 1);
    }

    [Fact]
    public void Pan_ReachesAllFourEdges_AndNeverExposesAGap()
    {
        var zoom = new PhotoZoomModel();
        zoom.ZoomAt(500, 400, 2.0, StageWidth, StageHeight, ContentWidth, ContentHeight);
        AssertOrigin(zoom, -300, -200);

        zoom.PanBy(100_000, 100_000, StageWidth, StageHeight, ContentWidth, ContentHeight);
        AssertOrigin(zoom, 0, 0);
        AssertClose(0, zoom.GetScrollOffset(true, StageWidth, ContentWidth), 1e-6);
        AssertClose(0, zoom.GetScrollOffset(false, StageHeight, ContentHeight), 1e-6);

        zoom.PanBy(-100_000, -100_000, StageWidth, StageHeight, ContentWidth, ContentHeight);
        AssertOrigin(zoom, -600, -400);
        AssertClose(300, zoom.GetScrollOffset(true, StageWidth, ContentWidth), 1e-6);
        AssertClose(200, zoom.GetScrollOffset(false, StageHeight, ContentHeight), 1e-6);

        // Repeated over-drag at the edge must stay exactly at the image edge.
        zoom.PanBy(-5000, 5000, StageWidth, StageHeight, ContentWidth, ContentHeight);
        AssertOrigin(zoom, -600, 0);
    }

    [Fact]
    public void ScrollOffsets_AreSymmetricRoundTrips_AndReachBothEdges()
    {
        var zoom = new PhotoZoomModel();
        zoom.ZoomAt(500, 400, 2.0, StageWidth, StageHeight, ContentWidth, ContentHeight);

        Assert.True(zoom.TryGetScrollInfo(true, StageWidth, ContentWidth, out var viewportX, out var extentX));
        AssertClose(500, viewportX);
        AssertClose(800, extentX);
        AssertClose(150, zoom.GetScrollOffset(true, StageWidth, ContentWidth));

        zoom.SetScrollOffset(true, 0, StageWidth, ContentWidth);
        AssertOrigin(zoom, 0, -200);
        AssertClose(0, zoom.GetScrollOffset(true, StageWidth, ContentWidth));

        zoom.SetScrollOffset(true, extentX - viewportX, StageWidth, ContentWidth);
        AssertOrigin(zoom, -600, -200);
        AssertClose(300, zoom.GetScrollOffset(true, StageWidth, ContentWidth));

        zoom.SetScrollOffset(true, 9999, StageWidth, ContentWidth);
        AssertOrigin(zoom, -600, -200);

        zoom.SetScrollOffset(true, -9999, StageWidth, ContentWidth);
        AssertOrigin(zoom, 0, -200);

        Assert.True(zoom.TryGetScrollInfo(false, StageHeight, ContentHeight, out var viewportY, out var extentY));
        AssertClose(400, viewportY);
        AssertClose(600, extentY);
        zoom.SetScrollOffset(false, 0, StageHeight, ContentHeight);
        AssertOrigin(zoom, 0, 0);
        zoom.SetScrollOffset(false, extentY - viewportY, StageHeight, ContentHeight);
        AssertOrigin(zoom, 0, -400);

        Assert.False(zoom.TryGetScrollInfo(true, StageWidth, ContentWidth * 0.25, out _, out _));
    }

    [Fact]
    public void Scrollbar_AndPointerPan_ShareTheSameViewportState()
    {
        var zoom = new PhotoZoomModel();
        zoom.ZoomAt(500, 400, 4.0, StageWidth, StageHeight, ContentWidth, ContentHeight);

        // At 4x the horizontal viewport is 250 DIP wide in image coordinates.
        zoom.SetScrollOffset(true, 200, StageWidth, ContentWidth);
        AssertOrigin(zoom, -800, zoom.GetContentOrigin(StageWidth, StageHeight, ContentWidth, ContentHeight).Y);
        AssertClose(200, zoom.GetScrollOffset(true, StageWidth, ContentWidth));

        // Dragging the image 125 DIP to the right moves the viewport 31.25 image-DIP left.
        zoom.PanBy(125, 0, StageWidth, StageHeight, ContentWidth, ContentHeight);
        AssertClose(168.75, zoom.GetScrollOffset(true, StageWidth, ContentWidth), 1e-6);
        AssertOrigin(zoom, -675, zoom.GetContentOrigin(StageWidth, StageHeight, ContentWidth, ContentHeight).Y);
    }

    [Fact]
    public void ZoomAtRightEdge_ThenPanToLeftEdge_KeepsBothSidesReachable()
    {
        var zoom = new PhotoZoomModel();

        // Double-clicking the rightmost fitted pixel at 2x must put the right image edge on
        // the right stage edge. The left side is off-screen now but must remain reachable.
        zoom.ZoomAt(900, 500, 2.0, StageWidth, StageHeight, ContentWidth, ContentHeight);
        AssertClose(0.6875, zoom.CenterX);
        AssertOrigin(zoom, -600, -300);

        zoom.PanBy(100_000, 0, StageWidth, StageHeight, ContentWidth, ContentHeight);
        AssertOrigin(zoom, 0, -300);
        AssertClose(0, zoom.GetScrollOffset(true, StageWidth, ContentWidth), 1e-6);

        // Continue to 64x from the right region, then release the image and jump all the way
        // to the left: the full width is still available, not just the right-hand content.
        for (var i = 0; i < 40; i++)
        {
            zoom.ZoomAt(900, 500, PhotoZoomModel.ZoomStep,
                StageWidth, StageHeight, ContentWidth, ContentHeight);
        }

        AssertClose(PhotoZoomModel.MaxZoom, zoom.Scale);
        zoom.SetScrollOffset(true, 0, StageWidth, ContentWidth);
        var origin = zoom.GetContentOrigin(StageWidth, StageHeight, ContentWidth, ContentHeight);
        AssertClose(0, origin.X, 1e-6);
        AssertClose(0, zoom.GetScrollOffset(true, StageWidth, ContentWidth), 1e-6);

        zoom.SetScrollOffset(true, ContentWidth - StageWidth / zoom.Scale, StageWidth, ContentWidth);
        origin = zoom.GetContentOrigin(StageWidth, StageHeight, ContentWidth, ContentHeight);
        AssertClose(StageWidth - ContentWidth * zoom.Scale, origin.X, 1e-6);
    }

    [Fact]
    public void Resize_KeepsNormalizedCentre_AndReclampsAtViewportEdges()
    {
        var zoom = new PhotoZoomModel();
        zoom.ZoomAt(650, 500, 4.0, StageWidth, StageHeight, ContentWidth, ContentHeight);
        var centerX = zoom.CenterX;
        var centerY = zoom.CenterY;
        Assert.InRange(centerX, 0, 1);
        Assert.InRange(centerY, 0, 1);

        // Same scale, new fitted content dimensions for a smaller stage: the same part of the
        // photo remains in the middle.
        zoom.Clamp(600, 500, 600, 450);
        AssertClose(centerX, zoom.CenterX);
        AssertClose(centerY, zoom.CenterY);

        // Move to the rightmost edge, then widen the stage. The centre must be reclamped so
        // that no gap opens beyond the image's right edge.
        zoom.PanBy(-100_000, 0, 600, 500, 600, 450);
        AssertClose(0.875, zoom.CenterX);
        zoom.Clamp(1600, 500, 600, 450);
        AssertClose(2.0 / 3.0, zoom.CenterX);
        var origin = zoom.GetContentOrigin(1600, 500, 600, 450);
        AssertClose(1600 - 600 * zoom.Scale, origin.X, 1e-6);
    }

    [Fact]
    public void ZoomOutToFit_ResetsEverything_AndInvalidInputIsIgnored()
    {
        var zoom = new PhotoZoomModel();
        zoom.ZoomAt(650, 500, 4.0, StageWidth, StageHeight, ContentWidth, ContentHeight);
        zoom.PanBy(123, 45, StageWidth, StageHeight, ContentWidth, ContentHeight);
        var centerX = zoom.CenterX;
        var centerY = zoom.CenterY;
        var scale = zoom.Scale;

        zoom.ZoomAt(500, 400, double.NaN, StageWidth, StageHeight, ContentWidth, ContentHeight);
        zoom.ZoomAt(500, 400, 0, StageWidth, StageHeight, ContentWidth, ContentHeight);
        zoom.PanBy(double.NaN, 10, StageWidth, StageHeight, ContentWidth, ContentHeight);
        zoom.SetScrollOffset(true, double.NaN, StageWidth, ContentWidth);
        AssertClose(scale, zoom.Scale);
        AssertClose(centerX, zoom.CenterX);
        AssertClose(centerY, zoom.CenterY);

        zoom.ZoomAt(120, 90, 0.001, StageWidth, StageHeight, ContentWidth, ContentHeight);
        AssertClose(PhotoZoomModel.MinZoom, zoom.Scale);
        AssertClose(0.5, zoom.CenterX);
        AssertClose(0.5, zoom.CenterY);
        AssertOrigin(zoom, 100, 100);
    }

    private static void AssertOrigin(PhotoZoomModel zoom, double expectedX, double expectedY)
    {
        var origin = zoom.GetContentOrigin(StageWidth, StageHeight, ContentWidth, ContentHeight);
        AssertClose(expectedX, origin.X, 1e-6);
        AssertClose(expectedY, origin.Y, 1e-6);
    }

    private static void AssertClose(double expected, double actual, double tolerance = 1e-6)
    {
        Assert.InRange(actual, expected - tolerance, expected + tolerance);
    }
}
