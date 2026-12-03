namespace Ravia;

/// <summary>
/// Zero-GC proportional-font caret measurement and hit-testing seam implemented by
/// <c>Ravia.Gpu.RaviaGpuContext</c> (via <c>cosmic-text</c>) and mockable in pure unit tests.
/// </summary>
public interface ITextMetricsProvider
{
    /// <summary>
    /// Measures the logical X offset (in points) of a caret at UTF-8 <paramref name="byteIndex"/>
    /// inside single-line <paramref name="utf8Text"/> shaped at <paramref name="fontSize"/> ×
    /// <paramref name="dpiScale"/>.
    /// </summary>
    float MeasureCaretX(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale);

    /// <summary>
    /// Hit-tests <paramref name="logicalX"/> (in points) against single-line
    /// <paramref name="utf8Text"/> shaped at <paramref name="fontSize"/> ×
    /// <paramref name="dpiScale"/>, returning the nearest valid UTF-8 scalar boundary byte index.
    /// </summary>
    int HitTestX(
        ReadOnlySpan<byte> utf8Text,
        float logicalX,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale);

    /// <summary>
    /// Measures caret <c>(X, Y)</c>, visual line index, line count, and content height for
    /// <paramref name="byteIndex"/> inside wrapped multi-line <paramref name="utf8Text"/> (0 B GC).
    /// </summary>
    MultilineCaretMetrics MeasureMultilineCaret(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale)
    {
        float lh = float.IsFinite(lineHeight) && lineHeight > 0f ? lineHeight : MathF.Ceiling(fontSize * 1.35f);
        float x = MeasureCaretX(utf8Text, byteIndex, fontSize, lh, fontWeight, dpiScale);
        return new MultilineCaretMetrics(x, 0f, lh, 0u, 1u, lh);
    }

    /// <summary>
    /// Hit-tests logical <c>(logicalX, logicalY)</c> inside wrapped multi-line <paramref name="utf8Text"/>,
    /// returning the nearest valid UTF-8 scalar boundary byte index (0 B GC).
    /// </summary>
    int HitTestMultiline(
        ReadOnlySpan<byte> utf8Text,
        float logicalX,
        float logicalY,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale)
    {
        _ = logicalY;
        _ = maxWidthLogical;
        return HitTestX(utf8Text, logicalX, fontSize, lineHeight, fontWeight, dpiScale);
    }

    /// <summary>
    /// Writes per-visual-line selection highlight rectangles for <c>[startByte, endByte)</c> into
    /// <paramref name="outRects"/> and returns the number of rectangles written (0 B GC).
    /// </summary>
    int MeasureMultilineSelectionRects(
        ReadOnlySpan<byte> utf8Text,
        int startByte,
        int endByte,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        Span<SelectionRect> outRects)
    {
        if (outRects.IsEmpty || startByte == endByte)
        {
            return 0;
        }

        int s = Math.Min(startByte, endByte);
        int e = Math.Max(startByte, endByte);
        float lh = float.IsFinite(lineHeight) && lineHeight > 0f ? lineHeight : MathF.Ceiling(fontSize * 1.35f);
        float x0 = MeasureCaretX(utf8Text, s, fontSize, lh, fontWeight, dpiScale);
        float x1 = MeasureCaretX(utf8Text, e, fontSize, lh, fontWeight, dpiScale);
        if (x1 <= x0)
        {
            return 0;
        }

        outRects[0] = new SelectionRect(x0, 0f, x1 - x0, lh);
        return 1;
    }
}
