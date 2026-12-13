namespace Ravia.Host;

/// <summary>
/// Clip-view and child-view frames (in container points) for one interactive native overlay, produced by
/// <see cref="NativeOverlayFrameMath.Compute"/>.
/// </summary>
public readonly struct OverlayFrames
{
    /// <summary>True when the overlay must be hidden (empty clip or invisible placement).</summary>
    public readonly bool Hidden;

    /// <summary>Clip view X in container coordinates.</summary>
    public readonly float ClipX;

    /// <summary>Clip view Y in container coordinates (already flipped when the container is not flipped).</summary>
    public readonly float ClipY;

    /// <summary>Clip view width.</summary>
    public readonly float ClipWidth;

    /// <summary>Clip view height.</summary>
    public readonly float ClipHeight;

    /// <summary>Child (native view) X relative to the clip view.</summary>
    public readonly float ChildX;

    /// <summary>Child Y relative to the clip view (already flipped when the container is not flipped).</summary>
    public readonly float ChildY;

    /// <summary>Child width.</summary>
    public readonly float ChildWidth;

    /// <summary>Child height.</summary>
    public readonly float ChildHeight;

    /// <summary>Creates an <see cref="OverlayFrames"/> value.</summary>
    public OverlayFrames(
        bool hidden,
        float clipX,
        float clipY,
        float clipWidth,
        float clipHeight,
        float childX,
        float childY,
        float childWidth,
        float childHeight)
    {
        Hidden = hidden;
        ClipX = clipX;
        ClipY = clipY;
        ClipWidth = clipWidth;
        ClipHeight = clipHeight;
        ChildX = childX;
        ChildY = childY;
        ChildWidth = childWidth;
        ChildHeight = childHeight;
    }
}

/// <summary>Integer-pixel overlay frames for Android <c>FrameLayout</c> layout params (see <see cref="NativeOverlayFrameMath.ComputePixels"/>).</summary>
public readonly struct OverlayPixelFrames
{
    /// <summary>True when the overlay must be hidden.</summary>
    public readonly bool Hidden;

    /// <summary>Clip view left margin in px.</summary>
    public readonly int ClipLeft;

    /// <summary>Clip view top margin in px.</summary>
    public readonly int ClipTop;

    /// <summary>Clip view width in px.</summary>
    public readonly int ClipWidth;

    /// <summary>Clip view height in px.</summary>
    public readonly int ClipHeight;

    /// <summary>Child left margin relative to the clip view in px.</summary>
    public readonly int ChildLeft;

    /// <summary>Child top margin relative to the clip view in px.</summary>
    public readonly int ChildTop;

    /// <summary>Child width in px.</summary>
    public readonly int ChildWidth;

    /// <summary>Child height in px.</summary>
    public readonly int ChildHeight;

    /// <summary>Creates an <see cref="OverlayPixelFrames"/> value.</summary>
    public OverlayPixelFrames(
        bool hidden,
        int clipLeft,
        int clipTop,
        int clipWidth,
        int clipHeight,
        int childLeft,
        int childTop,
        int childWidth,
        int childHeight)
    {
        Hidden = hidden;
        ClipLeft = clipLeft;
        ClipTop = clipTop;
        ClipWidth = clipWidth;
        ClipHeight = clipHeight;
        ChildLeft = childLeft;
        ChildTop = childTop;
        ChildWidth = childWidth;
        ChildHeight = childHeight;
    }
}

/// <summary>
/// Pure, allocation-free frame math mapping a <see cref="NativeHostPlacement"/> to a rectangular clip view plus a
/// clip-relative child view, snapped to device pixels. Corner radii are intentionally ignored (rectangular clip).
/// </summary>
public static class NativeOverlayFrameMath
{
    /// <summary>
    /// Computes snapped clip and child frames in container points (0 B GC).
    /// </summary>
    /// <param name="p">Placement produced by <c>NativeHostManager.SyncFromLayout</c>.</param>
    /// <param name="containerHeightPt">Container height in points (used only when <paramref name="containerFlipped"/> is <c>false</c>).</param>
    /// <param name="containerFlipped"><c>true</c> for top-left origin containers (UIKit, flipped <c>NSView</c>); <c>false</c> for AppKit bottom-left.</param>
    /// <param name="backingScale">Device pixels per point used for edge snapping (<c>MathF.Round(v * s) / s</c>).</param>
    /// <param name="f">Resulting frames.</param>
    public static void Compute(
        in NativeHostPlacement p,
        float containerHeightPt,
        bool containerFlipped,
        float backingScale,
        out OverlayFrames f)
    {
        float s = backingScale > 0f && float.IsFinite(backingScale) ? backingScale : 1f;

        float bL = p.X;
        float bT = p.Y;
        float bR = p.X + p.Width;
        float bB = p.Y + p.Height;
        float cL = MathF.Max(p.ClipX, bL);
        float cT = MathF.Max(p.ClipY, bT);
        float cR = MathF.Min(p.ClipX + p.ClipWidth, bR);
        float cB = MathF.Min(p.ClipY + p.ClipHeight, bB);

        cL = Snap(cL, s);
        cT = Snap(cT, s);
        cR = Snap(cR, s);
        cB = Snap(cB, s);
        bL = Snap(bL, s);
        bT = Snap(bT, s);
        bR = Snap(bR, s);
        bB = Snap(bB, s);

        float cw = cR - cL;
        float ch = cB - cT;
        float w = bR - bL;
        float h = bB - bT;
        if (!p.IsVisible || !(cw > 0f) || !(ch > 0f) || !(w > 0f) || !(h > 0f))
        {
            f = new OverlayFrames(true, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
            return;
        }

        float childX = bL - cL;
        float childY = bT - cT;
        float clipY = cT;
        if (!containerFlipped)
        {
            clipY = containerHeightPt - (cT + ch);
            childY = ch - (childY + h);
        }

        f = new OverlayFrames(false, cL, clipY, cw, ch, childX, childY, w, h);
    }

    /// <summary>
    /// Computes integer-pixel frames for top-left-origin pixel containers such as Android <c>FrameLayout</c> (0 B GC).
    /// </summary>
    /// <param name="p">Placement produced by <c>NativeHostManager.SyncFromLayout</c>.</param>
    /// <param name="dpi">Pixels per logical point.</param>
    /// <param name="f">Resulting pixel frames.</param>
    public static void ComputePixels(in NativeHostPlacement p, float dpi, out OverlayPixelFrames f)
    {
        float s = dpi > 0f && float.IsFinite(dpi) ? dpi : 1f;
        int bL = (int)MathF.Round(p.X * s);
        int bT = (int)MathF.Round(p.Y * s);
        int bR = (int)MathF.Round((p.X + p.Width) * s);
        int bB = (int)MathF.Round((p.Y + p.Height) * s);
        int cL = Math.Max((int)MathF.Round(p.ClipX * s), bL);
        int cT = Math.Max((int)MathF.Round(p.ClipY * s), bT);
        int cR = Math.Min((int)MathF.Round((p.ClipX + p.ClipWidth) * s), bR);
        int cB = Math.Min((int)MathF.Round((p.ClipY + p.ClipHeight) * s), bB);
        int cw = cR - cL;
        int ch = cB - cT;
        int w = bR - bL;
        int h = bB - bT;
        if (!p.IsVisible || cw <= 0 || ch <= 0 || w <= 0 || h <= 0)
        {
            f = new OverlayPixelFrames(true, 0, 0, 0, 0, 0, 0, 0, 0);
            return;
        }

        f = new OverlayPixelFrames(false, cL, cT, cw, ch, bL - cL, bT - cT, w, h);
    }

    /// <summary>Returns <c>true</c> when the placement clip is strictly smaller than its bounds (diagnostic aid for D28).</summary>
    public static bool IsClipped(in NativeHostPlacement p) =>
        p.ClipX > p.X + 0.5f ||
        p.ClipY > p.Y + 0.5f ||
        p.ClipX + p.ClipWidth < p.X + p.Width - 0.5f ||
        p.ClipY + p.ClipHeight < p.Y + p.Height - 0.5f;

    private static float Snap(float v, float s) => MathF.Round(v * s) / s;
}
