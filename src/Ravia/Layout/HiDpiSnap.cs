namespace Ravia;

/// <summary>
/// Physical pixel rectangle produced by global-edge HiDPI snapping.
/// </summary>
public readonly record struct PhysicalRect(float X, float Y, float Width, float Height)
{
    /// <summary>Right physical edge (<c>X + Width</c>).</summary>
    public float Right => X + Width;

    /// <summary>Bottom physical edge (<c>Y + Height</c>).</summary>
    public float Bottom => Y + Height;
}

/// <summary>
/// Global-edge HiDPI snapping and hairline clamping helpers matching <c>ravia_native</c>'s layout pass.
/// </summary>
public static class HiDpiSnap
{
    /// <summary>
    /// Snaps a single logical coordinate to the nearest physical pixel edge using away-from-zero
    /// rounding to match Rust's <c>f32::round</c> identically.
    /// </summary>
    public static float SnapEdge(float logicalCoord, float dpiScale) =>
        MathF.Round(logicalCoord * dpiScale, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Converts a logical rectangle into physical pixels by snapping global left/top/right/bottom
    /// edges independently so adjacent Flexbox siblings share exact edges with zero 1px seams.
    /// </summary>
    public static PhysicalRect SnapRect(
        float logicalX,
        float logicalY,
        float logicalWidth,
        float logicalHeight,
        float dpiScale,
        bool activeMotionNoSnap = false)
    {
        if (activeMotionNoSnap)
        {
            return new PhysicalRect(
                logicalX * dpiScale,
                logicalY * dpiScale,
                MathF.Max(0f, logicalWidth * dpiScale),
                MathF.Max(0f, logicalHeight * dpiScale));
        }

        float left = SnapEdge(logicalX, dpiScale);
        float top = SnapEdge(logicalY, dpiScale);
        float right = SnapEdge(logicalX + logicalWidth, dpiScale);
        float bottom = SnapEdge(logicalY + logicalHeight, dpiScale);
        return new PhysicalRect(
            left,
            top,
            MathF.Max(0f, right - left),
            MathF.Max(0f, bottom - top));
    }

    /// <summary>
    /// Converts a logical rectangle from a <see cref="LayoutBox"/> into physical pixels.
    /// </summary>
    public static PhysicalRect SnapRect(LayoutBox box, float dpiScale, bool activeMotionNoSnap = false) =>
        SnapRect(box.X, box.Y, box.Width, box.Height, dpiScale, activeMotionNoSnap);

    /// <summary>
    /// Clamps non-zero border thicknesses to at least 1 physical pixel unless active motion snapping
    /// relaxation is enabled.
    /// </summary>
    public static float SnapHairline(float logicalBorderWidth, float dpiScale, bool activeMotionNoSnap = false)
    {
        if (!float.IsFinite(logicalBorderWidth) || logicalBorderWidth <= 0f)
        {
            return 0f;
        }

        if (activeMotionNoSnap)
        {
            return logicalBorderWidth * dpiScale;
        }

        return MathF.Max(1f, SnapEdge(logicalBorderWidth, dpiScale));
    }
}
