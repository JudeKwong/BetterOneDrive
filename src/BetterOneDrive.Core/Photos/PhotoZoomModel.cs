namespace BetterOneDrive.Core.Photos;

/// <summary>
/// Pure zoom/pan state for the photo viewer. Coordinates are in DIPs relative to the stage.
/// <para>
/// The single source of truth is the zoom factor plus the image point at the centre of the
/// viewport, stored as normalized coordinates (0..1) of the fitted image. This makes pointer
/// anchoring, drag panning, scrollbar offsets and stage resizes independent of letterboxing:
/// the renderer only has to map <c>imageNormalized -> stage</c>.
/// </para>
/// </summary>
public sealed class PhotoZoomModel
{
    public const double MinZoom = 1.0;
    public const double MaxZoom = 64.0;
    public const double ZoomStep = 1.12;

    private const double Epsilon = 0.0001;
    private const double OverflowTolerance = 0.5;

    /// <summary>Scale relative to the fitted image. 1 means the whole image is visible.</summary>
    public double Scale { get; private set; } = MinZoom;

    /// <summary>Normalized horizontal position (0..1) of the image point at the stage centre.</summary>
    public double CenterX { get; private set; } = 0.5;

    /// <summary>Normalized vertical position (0..1) of the image point at the stage centre.</summary>
    public double CenterY { get; private set; } = 0.5;

    public void Reset()
    {
        Scale = MinZoom;
        CenterX = 0.5;
        CenterY = 0.5;
    }

    /// <summary>
    /// Zooms by <paramref name="factor"/> while keeping the image point below the stage point
    /// (<paramref name="anchorX"/>, <paramref name="anchorY"/>) stationary. When an axis is
    /// still smaller than the stage it stays centred; once it overflows, the centre is clamped
    /// so the viewport never leaves the image.
    /// </summary>
    public void ZoomAt(
        double anchorX,
        double anchorY,
        double factor,
        double stageWidth,
        double stageHeight,
        double contentWidth,
        double contentHeight)
    {
        if (!double.IsFinite(factor) || factor <= 0)
        {
            return;
        }

        var next = Math.Clamp(Scale * factor, MinZoom, MaxZoom);
        if (Math.Abs(next - Scale) < Epsilon)
        {
            return;
        }

        if (next <= MinZoom + Epsilon)
        {
            Reset();
            return;
        }

        if (!IsValid(stageWidth, stageHeight, contentWidth, contentHeight))
        {
            Scale = next;
            CenterX = 0.5;
            CenterY = 0.5;
            return;
        }

        if (!double.IsFinite(anchorX) || !double.IsFinite(anchorY))
        {
            anchorX = stageWidth / 2;
            anchorY = stageHeight / 2;
        }

        // Image point currently under the pointer, in fitted-image pixels. Using the current
        // normalized centre (rather than a fixed fitted top-left) keeps every zoom step exact.
        var anchorImageX = CenterX * contentWidth + (anchorX - stageWidth / 2) / Scale;
        var anchorImageY = CenterY * contentHeight + (anchorY - stageHeight / 2) / Scale;

        // Put that same image point under the pointer at the new scale.
        var nextCenterX = anchorImageX - (anchorX - stageWidth / 2) / next;
        var nextCenterY = anchorImageY - (anchorY - stageHeight / 2) / next;

        Scale = next;
        CenterX = ClampCenter(nextCenterX, stageWidth, contentWidth, next);
        CenterY = ClampCenter(nextCenterY, stageHeight, contentHeight, next);
    }

    /// <summary>
    /// Pans by a pointer delta in stage DIPs. Dragging the image to the right moves the
    /// viewport centre left, which is the direct-manipulation direction people expect.
    /// </summary>
    public void PanBy(
        double deltaX,
        double deltaY,
        double stageWidth,
        double stageHeight,
        double contentWidth,
        double contentHeight)
    {
        if (!double.IsFinite(deltaX) || !double.IsFinite(deltaY)
            || !IsValid(stageWidth, stageHeight, contentWidth, contentHeight))
        {
            return;
        }

        CenterX -= deltaX / (contentWidth * Scale);
        CenterY -= deltaY / (contentHeight * Scale);
        CenterX = ClampCenter(CenterX * contentWidth, stageWidth, contentWidth, Scale);
        CenterY = ClampCenter(CenterY * contentHeight, stageHeight, contentHeight, Scale);
    }

    /// <summary>Clamps both axes after the stage or fitted image dimensions change.</summary>
    public void Clamp(
        double stageWidth,
        double stageHeight,
        double contentWidth,
        double contentHeight)
    {
        if (!IsValid(stageWidth, stageHeight, contentWidth, contentHeight))
        {
            CenterX = 0.5;
            CenterY = 0.5;
            return;
        }

        CenterX = ClampCenter(CenterX * contentWidth, stageWidth, contentWidth, Scale);
        CenterY = ClampCenter(CenterY * contentHeight, stageHeight, contentHeight, Scale);
    }

    /// <summary>
    /// Returns the scrollbar viewport/extent in fitted-image coordinates when this axis is
    /// larger than the stage. Scrollbars are a second view onto the same centre state, not a
    /// separate transform, so dragging a thumb and dragging the image cannot disagree.
    /// </summary>
    public bool TryGetScrollInfo(
        bool horizontal,
        double stageSize,
        double contentSize,
        out double viewport,
        out double extent)
    {
        viewport = 0;
        extent = 0;
        if (stageSize <= 0 || contentSize <= 0
            || !double.IsFinite(stageSize) || !double.IsFinite(contentSize)
            || contentSize * Scale <= stageSize + OverflowTolerance)
        {
            return false;
        }

        viewport = stageSize / Scale;
        extent = contentSize;
        return true;
    }

    public double GetScrollOffset(bool horizontal, double stageSize, double contentSize)
    {
        if (!TryGetScrollInfo(horizontal, stageSize, contentSize, out var viewport, out var extent))
        {
            return 0;
        }

        var center = (horizontal ? CenterX : CenterY) * contentSize;
        var maximum = Math.Max(0, extent - viewport);
        return Math.Clamp(center - viewport / 2, 0, maximum);
    }

    public void SetScrollOffset(
        bool horizontal,
        double offset,
        double stageSize,
        double contentSize)
    {
        if (!double.IsFinite(offset)
            || !TryGetScrollInfo(horizontal, stageSize, contentSize, out var viewport, out var extent))
        {
            return;
        }

        var maximum = Math.Max(0, extent - viewport);
        offset = Math.Clamp(offset, 0, maximum);
        var normalized = (offset + viewport / 2) / extent;
        if (horizontal)
        {
            CenterX = normalized;
        }
        else
        {
            CenterY = normalized;
        }
    }

    /// <summary>
    /// Top-left of the scaled image on the stage. The Image control draws the fitted bitmap
    /// inside the stage; applying <c>scale</c> then translating by this origin maps local
    /// image coordinates back to stage DIPs. The origin already includes letterbox centring.
    /// </summary>
    public (double X, double Y) GetContentOrigin(
        double stageWidth,
        double stageHeight,
        double contentWidth,
        double contentHeight)
    {
        if (!IsValid(stageWidth, stageHeight, contentWidth, contentHeight))
        {
            return (0, 0);
        }

        return (
            stageWidth / 2 - contentWidth * Scale * CenterX,
            stageHeight / 2 - contentHeight * Scale * CenterY);
    }

    private static double ClampCenter(double centerPixels, double stage, double content, double scale)
    {
        if (content <= 0 || !double.IsFinite(centerPixels))
        {
            return 0.5;
        }

        if (content * scale <= stage + OverflowTolerance)
        {
            // A short axis stays centred instead of exposing a one-sided gap.
            return 0.5;
        }

        var halfViewport = stage / (2 * scale);
        var halfNormalized = halfViewport / content;
        return Math.Clamp(centerPixels / content, halfNormalized, 1 - halfNormalized);
    }

    private static bool IsValid(double stageWidth, double stageHeight, double contentWidth, double contentHeight)
    {
        return double.IsFinite(stageWidth) && double.IsFinite(stageHeight)
            && double.IsFinite(contentWidth) && double.IsFinite(contentHeight)
            && stageWidth > 0 && stageHeight > 0 && contentWidth > 0 && contentHeight > 0;
    }
}
