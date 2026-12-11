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

    /// <summary>
    /// Hit-tests logical <c>(logicalX, logicalY)</c> inside an extended <c>&lt;Text&gt;</c> or
    /// <c>&lt;RichText&gt;</c> node, returning the UTF-8 byte boundary, hit span index (<c>-1</c> if none),
    /// and clickable link event slot ID (<c>0</c> if none) with <c>0 B</c> GC.
    /// </summary>
    TextHitTestExtResult HitTestTextExt(
        ReadOnlySpan<byte> utf8Text,
        in NodeExt ext,
        bool hasExt,
        ReadOnlySpan<RichTextSpan> spans,
        float logicalX,
        float logicalY,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        bool noWrap,
        float dpiScale,
        float osTextScale)
    {
        _ = ext;
        _ = hasExt;
        _ = noWrap;
        _ = osTextScale;
        int byteIdx = HitTestMultiline(
            utf8Text,
            logicalX,
            logicalY,
            maxWidthLogical,
            fontSize,
            lineHeight,
            fontWeight,
            dpiScale);
        int spanIdx = -1;
        ushort linkId = 0;
        for (int i = 0; i < spans.Length; i++)
        {
            uint start = spans[i].ByteStart;
            uint end = start + spans[i].ByteLength;
            if ((uint)byteIdx >= start && (uint)byteIdx < end)
            {
                spanIdx = i;
                linkId = spans[i].LinkId;
                break;
            }
        }

        return new TextHitTestExtResult(byteIdx, spanIdx, linkId);
    }

    /// <summary>
    /// Writes per-visual-line logical selection rectangles for <c>[startByte, endByte)</c> inside
    /// an extended <c>&lt;Text&gt;</c> or <c>&lt;RichText&gt;</c> node into <paramref name="outRects"/> (<c>0 B</c> GC).
    /// </summary>
    int MeasureSelectionExt(
        ReadOnlySpan<byte> utf8Text,
        in NodeExt ext,
        bool hasExt,
        ReadOnlySpan<RichTextSpan> spans,
        int startByte,
        int endByte,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        bool noWrap,
        float dpiScale,
        float osTextScale,
        Span<SelectionRect> outRects)
    {
        _ = ext;
        _ = hasExt;
        _ = spans;
        _ = noWrap;
        _ = osTextScale;
        return MeasureMultilineSelectionRects(
            utf8Text,
            startByte,
            endByte,
            maxWidthLogical,
            fontSize,
            lineHeight,
            fontWeight,
            dpiScale,
            outRects);
    }

    /// <summary>
    /// Direction-aware single-line caret X measurement for BiDi <c>&lt;TextInput&gt;</c> (default forwards to
    /// <see cref="MeasureCaretX(ReadOnlySpan{byte}, int, float, float, ushort, float)"/>).
    /// </summary>
    float MeasureCaretX(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        TextDirection direction)
    {
        _ = direction;
        return MeasureCaretX(utf8Text, byteIndex, fontSize, lineHeight, fontWeight, dpiScale);
    }

    /// <summary>
    /// Direction-aware single-line hit-test for BiDi <c>&lt;TextInput&gt;</c> (default forwards to
    /// <see cref="HitTestX(ReadOnlySpan{byte}, float, float, float, ushort, float)"/>).
    /// </summary>
    int HitTestX(
        ReadOnlySpan<byte> utf8Text,
        float logicalX,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        TextDirection direction)
    {
        _ = direction;
        return HitTestX(utf8Text, logicalX, fontSize, lineHeight, fontWeight, dpiScale);
    }

    /// <summary>
    /// Direction-aware multi-line caret measurement for BiDi <c>&lt;TextArea&gt;</c> (default forwards to
    /// <see cref="MeasureMultilineCaret(ReadOnlySpan{byte}, int, float, float, float, ushort, float)"/>).
    /// </summary>
    MultilineCaretMetrics MeasureMultilineCaret(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        TextDirection direction)
    {
        _ = direction;
        return MeasureMultilineCaret(utf8Text, byteIndex, maxWidthLogical, fontSize, lineHeight, fontWeight, dpiScale);
    }

    /// <summary>
    /// Direction-aware multi-line hit-test for BiDi <c>&lt;TextArea&gt;</c> (default forwards to
    /// <see cref="HitTestMultiline(ReadOnlySpan{byte}, float, float, float, float, float, ushort, float)"/>).
    /// </summary>
    int HitTestMultiline(
        ReadOnlySpan<byte> utf8Text,
        float logicalX,
        float logicalY,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        TextDirection direction)
    {
        _ = direction;
        return HitTestMultiline(utf8Text, logicalX, logicalY, maxWidthLogical, fontSize, lineHeight, fontWeight, dpiScale);
    }

    /// <summary>
    /// Direction-aware multi-line selection rectangle measurement for BiDi <c>&lt;TextArea&gt;</c> (default forwards to
    /// <see cref="MeasureMultilineSelectionRects(ReadOnlySpan{byte}, int, int, float, float, float, ushort, float, Span{SelectionRect})"/>).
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
        TextDirection direction,
        Span<SelectionRect> outRects)
    {
        _ = direction;
        return MeasureMultilineSelectionRects(
            utf8Text,
            startByte,
            endByte,
            maxWidthLogical,
            fontSize,
            lineHeight,
            fontWeight,
            dpiScale,
            outRects);
    }

    /// <summary>
    /// Direction-aware extended <c>&lt;Text&gt;</c> / <c>&lt;RichText&gt;</c> hit-test forwarding
    /// <see cref="NodeLayoutExt"/> and resolved <paramref name="ambientRtl"/> (<c>0 B</c> GC).
    /// </summary>
    TextHitTestExtResult HitTestTextExt(
        ReadOnlySpan<byte> utf8Text,
        in NodeExt ext,
        bool hasExt,
        ReadOnlySpan<RichTextSpan> spans,
        float logicalX,
        float logicalY,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        bool noWrap,
        float dpiScale,
        float osTextScale,
        in NodeLayoutExt layoutExt,
        bool ambientRtl)
    {
        _ = layoutExt;
        _ = ambientRtl;
        return HitTestTextExt(
            utf8Text,
            in ext,
            hasExt,
            spans,
            logicalX,
            logicalY,
            maxWidthLogical,
            fontSize,
            lineHeight,
            fontWeight,
            noWrap,
            dpiScale,
            osTextScale);
    }

    /// <summary>
    /// Direction-aware extended <c>&lt;Text&gt;</c> / <c>&lt;RichText&gt;</c> selection rectangle measurement
    /// forwarding <see cref="NodeLayoutExt"/> and resolved <paramref name="ambientRtl"/> (<c>0 B</c> GC).
    /// </summary>
    int MeasureSelectionExt(
        ReadOnlySpan<byte> utf8Text,
        in NodeExt ext,
        bool hasExt,
        ReadOnlySpan<RichTextSpan> spans,
        int startByte,
        int endByte,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        bool noWrap,
        float dpiScale,
        float osTextScale,
        in NodeLayoutExt layoutExt,
        bool ambientRtl,
        Span<SelectionRect> outRects)
    {
        _ = layoutExt;
        _ = ambientRtl;
        return MeasureSelectionExt(
            utf8Text,
            in ext,
            hasExt,
            spans,
            startByte,
            endByte,
            maxWidthLogical,
            fontSize,
            lineHeight,
            fontWeight,
            noWrap,
            dpiScale,
            osTextScale,
            outRects);
    }
}

/// <summary>
/// Result of extended <c>&lt;Text&gt;</c> / <c>&lt;RichText&gt;</c> hit-testing (<c>0 B</c> GC).
/// </summary>
public readonly record struct TextHitTestExtResult(int ByteIndex, int SpanIndex, ushort LinkId);
