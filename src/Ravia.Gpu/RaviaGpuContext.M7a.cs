using System.Text;

namespace Ravia.Gpu;

public sealed unsafe partial class RaviaGpuContext
{
    /// <inheritdoc />
    public float MeasureCaretX(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        TextDirection direction)
    {
        nint handle = Handle;
        if (utf8Text.IsEmpty)
        {
            return 0f;
        }

        if (byteIndex <= 0 &&
            direction is TextDirection.Ltr or TextDirection.Inherit &&
            Ascii.IsValid(utf8Text))
        {
            return 0f;
        }

        uint clampedIndex = (uint)Math.Clamp(byteIndex, 0, utf8Text.Length);
        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        float caretX = 0f;
        fixed (byte* ptr = utf8Text)
        {
            RaviaStatus status = NativeMethods.TextMeasureCaretXBidi(
                handle,
                ptr,
                (uint)utf8Text.Length,
                clampedIndex,
                fontSize,
                lineHeight,
                fontWeight,
                safeDpi,
                (byte)direction,
                &caretX);
            RaviaNativeException.ThrowIfFailed("ravia_text_measure_caret_x_bidi", status);
        }

        return caretX;
    }

    /// <inheritdoc />
    public int HitTestX(
        ReadOnlySpan<byte> utf8Text,
        float logicalX,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        TextDirection direction)
    {
        nint handle = Handle;
        if (utf8Text.IsEmpty || !float.IsFinite(logicalX))
        {
            return 0;
        }

        if (logicalX <= 0f &&
            direction is TextDirection.Ltr or TextDirection.Inherit &&
            Ascii.IsValid(utf8Text))
        {
            return 0;
        }

        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        uint byteIndex = 0;
        fixed (byte* ptr = utf8Text)
        {
            RaviaStatus status = NativeMethods.TextHitTestXBidi(
                handle,
                ptr,
                (uint)utf8Text.Length,
                logicalX,
                fontSize,
                lineHeight,
                fontWeight,
                safeDpi,
                (byte)direction,
                &byteIndex);
            RaviaNativeException.ThrowIfFailed("ravia_text_hit_test_x_bidi", status);
        }

        return (int)Math.Min(byteIndex, (uint)utf8Text.Length);
    }

    /// <inheritdoc />
    public MultilineCaretMetrics MeasureMultilineCaret(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        TextDirection direction)
    {
        nint handle = Handle;
        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        uint clampedByte = (uint)Math.Clamp(byteIndex, 0, utf8Text.Length);
        MultilineCaretMetrics metrics = default;
        fixed (byte* ptr = utf8Text)
        {
            RaviaStatus status = NativeMethods.TextMeasureMultilineCaretBidi(
                handle,
                ptr,
                (uint)utf8Text.Length,
                clampedByte,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                safeDpi,
                (byte)direction,
                &metrics);
            RaviaNativeException.ThrowIfFailed("ravia_text_measure_multiline_caret_bidi", status);
        }

        return metrics;
    }

    /// <inheritdoc />
    public int HitTestMultiline(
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
        nint handle = Handle;
        if (utf8Text.IsEmpty)
        {
            return 0;
        }

        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        uint byteIndex = 0;
        fixed (byte* ptr = utf8Text)
        {
            RaviaStatus status = NativeMethods.TextHitTestMultilineBidi(
                handle,
                ptr,
                (uint)utf8Text.Length,
                logicalX,
                logicalY,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                safeDpi,
                (byte)direction,
                &byteIndex);
            RaviaNativeException.ThrowIfFailed("ravia_text_hit_test_multiline_bidi", status);
        }

        return (int)Math.Min(byteIndex, (uint)utf8Text.Length);
    }

    /// <inheritdoc />
    public int MeasureMultilineSelectionRects(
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
        nint handle = Handle;
        if (utf8Text.IsEmpty || outRects.IsEmpty)
        {
            return 0;
        }

        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        uint clampedStart = (uint)Math.Clamp(startByte, 0, utf8Text.Length);
        uint clampedEnd = (uint)Math.Clamp(endByte, 0, utf8Text.Length);
        uint count = 0;
        fixed (byte* ptr = utf8Text)
        fixed (SelectionRect* rectPtr = outRects)
        {
            RaviaStatus status = NativeMethods.TextMeasureMultilineSelectionBidi(
                handle,
                ptr,
                (uint)utf8Text.Length,
                clampedStart,
                clampedEnd,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                safeDpi,
                (byte)direction,
                rectPtr,
                (uint)outRects.Length,
                &count);
            RaviaNativeException.ThrowIfFailed("ravia_text_measure_multiline_selection_bidi", status);
        }

        return (int)Math.Min(count, (uint)outRects.Length);
    }

    /// <inheritdoc />
    TextHitTestExtResult ITextMetricsProvider.HitTestTextExt(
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
        bool ambientRtl) =>
        HitTestTextExtBidi(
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
            osTextScale,
            in layoutExt,
            ambientRtl);

    /// <summary>
    /// Direction-aware extended <c>&lt;Text&gt;</c> / <c>&lt;RichText&gt;</c> hit-test forwarding
    /// <see cref="NodeLayoutExt"/> and resolved <paramref name="ambientRtl"/> (<c>0 B</c> GC).
    /// </summary>
    public TextHitTestExtResult HitTestTextExtBidi(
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
        if (hasExt || !spans.IsEmpty)
        {
            SyncRegisteredFontsIfNeeded();
        }

        nint handle = Handle;
        if (utf8Text.IsEmpty)
        {
            return new TextHitTestExtResult(0, -1, 0);
        }

        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        float safeOs = float.IsFinite(osTextScale) && osTextScale > 0f ? osTextScale : 1f;
        NodeExt localExt = ext;
        NodeLayoutExt localLayoutExt = layoutExt;
        uint byteIndex = 0;
        uint spanIndex = uint.MaxValue;
        ushort linkId = 0;
        fixed (byte* ptr = utf8Text)
        fixed (RichTextSpan* spansPtr = spans)
        {
            RaviaStatus status = NativeMethods.TextHitTestExtBidi(
                handle,
                ptr,
                (uint)utf8Text.Length,
                hasExt ? &localExt : null,
                spans.IsEmpty ? null : spansPtr,
                (uint)spans.Length,
                logicalX,
                logicalY,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                noWrap ? (byte)1 : (byte)0,
                safeDpi,
                safeOs,
                &localLayoutExt,
                ambientRtl ? (byte)1 : (byte)0,
                &byteIndex,
                &spanIndex,
                &linkId);
            RaviaNativeException.ThrowIfFailed("ravia_text_hit_test_ext_bidi", status);
        }

        int clampedByte = (int)Math.Min(byteIndex, (uint)utf8Text.Length);
        int resolvedSpan = spanIndex == uint.MaxValue ? -1 : (int)spanIndex;
        return new TextHitTestExtResult(clampedByte, resolvedSpan, linkId);
    }

    /// <inheritdoc />
    int ITextMetricsProvider.MeasureSelectionExt(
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
        Span<SelectionRect> outRects) =>
        MeasureSelectionExtBidi(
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
            in layoutExt,
            ambientRtl,
            outRects);

    /// <summary>
    /// Direction-aware extended <c>&lt;Text&gt;</c> / <c>&lt;RichText&gt;</c> selection rectangle
    /// measurement forwarding <see cref="NodeLayoutExt"/> and resolved <paramref name="ambientRtl"/> (<c>0 B</c> GC).
    /// </summary>
    public int MeasureSelectionExtBidi(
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
        if (hasExt || !spans.IsEmpty)
        {
            SyncRegisteredFontsIfNeeded();
        }

        nint handle = Handle;
        if (utf8Text.IsEmpty || outRects.IsEmpty)
        {
            return 0;
        }

        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        float safeOs = float.IsFinite(osTextScale) && osTextScale > 0f ? osTextScale : 1f;
        uint clampedStart = (uint)Math.Clamp(startByte, 0, utf8Text.Length);
        uint clampedEnd = (uint)Math.Clamp(endByte, 0, utf8Text.Length);
        NodeExt localExt = ext;
        NodeLayoutExt localLayoutExt = layoutExt;
        uint count = 0;
        fixed (byte* ptr = utf8Text)
        fixed (RichTextSpan* spansPtr = spans)
        fixed (SelectionRect* rectPtr = outRects)
        {
            RaviaStatus status = NativeMethods.TextMeasureSelectionExtBidi(
                handle,
                ptr,
                (uint)utf8Text.Length,
                hasExt ? &localExt : null,
                spans.IsEmpty ? null : spansPtr,
                (uint)spans.Length,
                clampedStart,
                clampedEnd,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                noWrap ? (byte)1 : (byte)0,
                safeDpi,
                safeOs,
                &localLayoutExt,
                ambientRtl ? (byte)1 : (byte)0,
                rectPtr,
                (uint)outRects.Length,
                &count);
            RaviaNativeException.ThrowIfFailed("ravia_text_measure_selection_ext_bidi", status);
        }

        return (int)Math.Min(count, (uint)outRects.Length);
    }
}
