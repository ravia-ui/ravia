namespace Ravia.Controls;

/// <summary>
/// Zero-GC <see cref="InputModality"/>-aware sizing helpers ensuring every interactive control meets
/// Apple HIG (<c>44 pt</c>) and Material (<c>48 dp</c>) touch target minimums under
/// <see cref="InputModality.Touch"/> while remaining crisp and compact under <see cref="InputModality.Pointer"/>.
/// </summary>
public static class ControlMetrics
{
    /// <summary>Minimum interactive hit target dimension under <see cref="InputModality.Touch"/> (<c>44 pt</c>).</summary>
    public const float MinTouchTargetPt = 44f;

    /// <summary>Comfortable primary touch target dimension for navigation bars and action buttons (<c>48 pt</c>).</summary>
    public const float ComfortableTouchTargetPt = 48f;

    /// <summary>Default desktop pointer row height (<c>36 pt</c>).</summary>
    public const float PointerRowHeightPt = 36f;

    /// <summary>Compact desktop pointer row height for menus and dense inspectors (<c>32 pt</c>).</summary>
    public const float PointerCompactRowHeightPt = 32f;

    /// <summary>Resolves minimum row/control height for <paramref name="modality"/> (0 B GC).</summary>
    public static float ResolveMinHeight(
        InputModality modality,
        float pointerHeight = PointerRowHeightPt,
        float touchHeight = MinTouchTargetPt) =>
        modality == InputModality.Touch
            ? MathF.Max(MinTouchTargetPt, touchHeight)
            : pointerHeight;

    /// <summary>Resolves minimum control width for <paramref name="modality"/> (0 B GC).</summary>
    public static float ResolveMinWidth(
        InputModality modality,
        float pointerWidth = PointerRowHeightPt,
        float touchWidth = MinTouchTargetPt) =>
        modality == InputModality.Touch
            ? MathF.Max(MinTouchTargetPt, touchWidth)
            : pointerWidth;

    /// <summary>Resolves symmetric interactive hit padding for <paramref name="modality"/> (0 B GC).</summary>
    public static float ResolveHitPadding(
        InputModality modality,
        float pointerPad = 6f,
        float touchPad = 10f) =>
        modality == InputModality.Touch ? touchPad : pointerPad;
}
