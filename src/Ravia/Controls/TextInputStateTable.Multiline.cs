namespace Ravia;

public sealed partial class TextInputStateTable
{
    /// <summary>
    /// Reads the current normalized UTF-8 byte selection range (<c>[selectionStartByte, selectionEndByte)</c>)
    /// and active caret offset for (<paramref name="componentId"/>, <paramref name="stableKey"/>) with 0 B GC.
    /// </summary>
    public bool TryGetSelection(
        uint componentId,
        uint stableKey,
        out int selectionStartByte,
        out int selectionEndByte,
        out int caretByte)
    {
        TextInputSlot? slot = FindByStableKey(componentId, stableKey);
        if (slot is null)
        {
            selectionStartByte = 0;
            selectionEndByte = 0;
            caretByte = 0;
            return false;
        }

        selectionStartByte = slot.Buffer.SelectionStart;
        selectionEndByte = slot.Buffer.SelectionEnd;
        caretByte = slot.Buffer.CaretByteIndex;
        return true;
    }

    /// <summary>
    /// Programmatically sets the UTF-8 byte selection anchor and caret for
    /// (<paramref name="ownerId"/>, <paramref name="stableKey"/>), clamping <paramref name="anchorByte"/>
    /// and <paramref name="caretByte"/> independently to valid UTF-8 scalar boundaries (preserving backward
    /// selection direction) and marking <paramref name="ownerId"/> dirty on <paramref name="host"/> when changed (0 B GC).
    /// </summary>
    public bool SetSelection(
        ComponentId ownerId,
        uint stableKey,
        int anchorByte,
        int caretByte,
        IComponentHost? host)
    {
        if (!ownerId.IsValid || stableKey == 0)
        {
            return false;
        }

        TextInputSlot? slot = FindByStableKey(ownerId.Value, stableKey);
        if (slot is null)
        {
            return false;
        }

        int prevAnchor = slot.Buffer.SelectionAnchorByteIndex;
        int prevCaret = slot.Buffer.CaretByteIndex;
        _ = slot.Buffer.SetCaret(anchorByte, extendSelection: false);
        if (caretByte != anchorByte)
        {
            _ = slot.Buffer.SetCaret(caretByte, extendSelection: true);
        }

        if (slot.Buffer.SelectionAnchorByteIndex != prevAnchor || slot.Buffer.CaretByteIndex != prevCaret)
        {
            slot.Buffer.PreferredCaretX = -1f;
            if (slot.IsMultiline)
            {
                EnsureMultilineCaretVisible(slot, host?.TextMetrics);
            }

            host?.MarkComponentDirty(ownerId);
        }

        return true;
    }

    /// <summary>
    /// Measures wrapped multi-line caret geometry for <paramref name="byteIndex"/> inside <paramref name="slot"/>
    /// (uses <see cref="ITextMetricsProvider.MeasureMultilineCaret"/> when attached, or a deterministic
    /// fallback for headless unit tests without a GPU context).
    /// </summary>
    internal static MultilineCaretMetrics MeasureMultilineCaret(
        TextInputSlot slot,
        int byteIndex,
        ITextMetricsProvider? metrics) =>
        MeasureMultilineCaret(slot, byteIndex, ResolveWrapWidth(slot), metrics);

    internal static MultilineCaretMetrics MeasureMultilineCaret(
        TextInputSlot slot,
        int byteIndex,
        float maxWidthOverride,
        ITextMetricsProvider? metrics)
    {
        float lineHeight = ResolveLineHeight(slot);
        float maxWidth = float.IsFinite(maxWidthOverride) && maxWidthOverride > 1f
            ? maxWidthOverride
            : ResolveWrapWidth(slot);
        ReadOnlySpan<byte> utf8 = slot.Buffer.Utf8Span;
        int clampedByte = Math.Clamp(byteIndex, 0, utf8.Length);

        if (metrics is not null)
        {
            MultilineCaretMetrics result = metrics.MeasureMultilineCaret(
                utf8,
                clampedByte,
                maxWidth,
                slot.FontSize,
                slot.LineHeight,
                slot.FontWeight,
                slot.DpiScale);
            if (result.LineHeight > 0f && float.IsFinite(result.LineHeight))
            {
                return result;
            }
        }

        return FallbackMeasureMultilineCaret(utf8, clampedByte, maxWidth, slot.FontSize, lineHeight);
    }

    /// <summary>
    /// Hit-tests logical <c>(textLocalX, textLocalY)</c> inside a wrapped multi-line <paramref name="slot"/>,
    /// returning a valid UTF-8 scalar boundary byte offset.
    /// </summary>
    internal static int HitTestMultiline(
        TextInputSlot slot,
        float textLocalX,
        float textLocalY,
        ITextMetricsProvider? metrics)
    {
        ReadOnlySpan<byte> utf8 = slot.Buffer.Utf8Span;
        if (utf8.IsEmpty)
        {
            return 0;
        }

        float maxWidth = ResolveWrapWidth(slot);
        float safeX = float.IsFinite(textLocalX) ? textLocalX : 0f;
        float safeY = float.IsFinite(textLocalY) ? textLocalY : 0f;

        if (metrics is not null)
        {
            return metrics.HitTestMultiline(
                utf8,
                safeX,
                safeY,
                maxWidth,
                slot.FontSize,
                slot.LineHeight,
                slot.FontWeight,
                slot.DpiScale);
        }

        return FallbackHitTestMultiline(utf8, safeX, safeY, maxWidth, slot.FontSize, ResolveLineHeight(slot));
    }

    /// <summary>
    /// Computes per-visual-line selection highlight rectangles for <c>[startByte, endByte)</c> into
    /// <paramref name="outRects"/> with 0 B GC.
    /// </summary>
    internal static int MeasureMultilineSelectionRects(
        TextInputSlot slot,
        int startByte,
        int endByte,
        ITextMetricsProvider? metrics,
        Span<SelectionRect> outRects) =>
        MeasureMultilineSelectionRects(slot, startByte, endByte, ResolveWrapWidth(slot), metrics, outRects);

    internal static int MeasureMultilineSelectionRects(
        TextInputSlot slot,
        int startByte,
        int endByte,
        float maxWidthOverride,
        ITextMetricsProvider? metrics,
        Span<SelectionRect> outRects)
    {
        ReadOnlySpan<byte> utf8 = slot.Buffer.Utf8Span;
        if (utf8.IsEmpty || outRects.IsEmpty)
        {
            return 0;
        }

        int s = Math.Clamp(Math.Min(startByte, endByte), 0, utf8.Length);
        int e = Math.Clamp(Math.Max(startByte, endByte), s, utf8.Length);
        if (s == e)
        {
            return 0;
        }

        float maxWidth = float.IsFinite(maxWidthOverride) && maxWidthOverride > 1f
            ? maxWidthOverride
            : ResolveWrapWidth(slot);
        if (metrics is not null)
        {
            return metrics.MeasureMultilineSelectionRects(
                utf8,
                s,
                e,
                maxWidth,
                slot.FontSize,
                slot.LineHeight,
                slot.FontWeight,
                slot.DpiScale,
                outRects);
        }

        return FallbackMeasureSelectionRects(utf8, s, e, maxWidth, slot.FontSize, ResolveLineHeight(slot), outRects);
    }

    /// <summary>
    /// Adjusts <see cref="TextInputBuffer.VerticalScrollY"/> so the active caret stays visible inside
    /// a multi-line <c>&lt;TextArea&gt;</c> viewport (0 B GC).
    /// </summary>
    internal static void EnsureMultilineCaretVisible(TextInputSlot slot, ITextMetricsProvider? metrics)
    {
        MultilineCaretMetrics caret = MeasureMultilineCaret(slot, slot.Buffer.CaretByteIndex, metrics);
        slot.MultilineContentHeight = caret.ContentHeight;

        float innerH = slot.InnerHeight;
        if (innerH <= 4f)
        {
            slot.Buffer.VerticalScrollY = 0f;
            return;
        }

        float scrollY = slot.Buffer.VerticalScrollY;
        float caretTop = caret.Y;
        float caretBottom = caret.Y + caret.LineHeight;
        if (caretTop < scrollY)
        {
            scrollY = caretTop;
        }
        else if (caretBottom > scrollY + innerH)
        {
            scrollY = caretBottom - innerH;
        }

        float maxScroll = MathF.Max(0f, caret.ContentHeight - innerH);
        slot.Buffer.VerticalScrollY = Math.Clamp(scrollY, 0f, maxScroll);
    }

    /// <summary>
    /// Attempts to apply a vertical scroll wheel delta to a mounted multi-line <c>&lt;TextArea&gt;</c>.
    /// Returns <c>true</c> if (<paramref name="componentId"/>, <paramref name="stableKey"/>) identifies a
    /// multi-line slot; <paramref name="consumed"/> is <c>true</c> iff the scroll offset actually moved
    /// (allowing unconsumed scroll deltas to chain outward to enclosing <c>&lt;ScrollView&gt;</c> containers).
    /// </summary>
    internal bool ApplyMultilineWheelDelta(
        uint componentId,
        uint stableKey,
        float deltaY,
        ComponentHost? host,
        out bool consumed)
    {
        consumed = false;
        TextInputSlot? slot = FindByStableKey(componentId, stableKey);
        if (slot is null || !slot.IsMultiline)
        {
            return false;
        }

        if (!float.IsFinite(deltaY) || deltaY == 0f || slot.InnerHeight <= 1f)
        {
            return true;
        }

        float maxScroll = MathF.Max(0f, slot.MultilineContentHeight - slot.InnerHeight);
        if (maxScroll <= 0.001f)
        {
            slot.Buffer.VerticalScrollY = 0f;
            return true;
        }

        float prev = slot.Buffer.VerticalScrollY;
        float next = Math.Clamp(prev - deltaY, 0f, maxScroll);
        if (MathF.Abs(next - prev) > 0.001f)
        {
            slot.Buffer.VerticalScrollY = next;
            consumed = true;
            host?.MarkComponentDirty(slot.OwnerId);
        }

        return true;
    }

    private static float ResolveLineHeight(TextInputSlot slot) =>
        float.IsFinite(slot.LineHeight) && slot.LineHeight > 0f
            ? slot.LineHeight
            : MathF.Ceiling(slot.FontSize * 1.35f);

    private static float ResolveWrapWidth(TextInputSlot slot) =>
        slot.InnerWidth > 1f ? slot.InnerWidth : 240f;

    private static MultilineCaretMetrics FallbackMeasureMultilineCaret(
        ReadOnlySpan<byte> utf8,
        int byteIndex,
        float maxWidth,
        float fontSize,
        float lineHeight)
    {
        float charW = MathF.Max(1f, fontSize * 0.6f);
        int maxCols = Math.Max(1, (int)MathF.Floor(maxWidth / charW));

        int line = 0;
        int col = 0;
        int caretLine = 0;
        int caretCol = 0;
        bool foundCaret = byteIndex == 0;

        int i = 0;
        while (i < utf8.Length)
        {
            if (i == byteIndex && !foundCaret)
            {
                caretLine = line;
                caretCol = col;
                foundCaret = true;
            }

            byte b = utf8[i];
            if (b == (byte)'\n')
            {
                line++;
                col = 0;
                i++;
                continue;
            }

            int next = i + 1;
            while (next < utf8.Length && (utf8[next] & 0xC0) == 0x80)
            {
                next++;
            }

            if (col >= maxCols)
            {
                line++;
                col = 0;
                if (i == byteIndex && !foundCaret)
                {
                    caretLine = line;
                    caretCol = col;
                    foundCaret = true;
                }
            }

            col++;
            i = next;
        }

        if (!foundCaret)
        {
            caretLine = line;
            caretCol = col;
        }

        int lineCount = Math.Max(1, line + 1);
        return new MultilineCaretMetrics(
            x: caretCol * charW,
            y: caretLine * lineHeight,
            lineHeight: lineHeight,
            visualLineIndex: (uint)caretLine,
            lineCount: (uint)lineCount,
            contentHeight: lineCount * lineHeight);
    }

    private static int FallbackHitTestMultiline(
        ReadOnlySpan<byte> utf8,
        float logicalX,
        float logicalY,
        float maxWidth,
        float fontSize,
        float lineHeight)
    {
        float charW = MathF.Max(1f, fontSize * 0.6f);
        int maxCols = Math.Max(1, (int)MathF.Floor(maxWidth / charW));
        int targetLine = Math.Max(0, (int)MathF.Floor(logicalY / MathF.Max(1f, lineHeight)));

        int line = 0;
        int col = 0;
        int bestByte = utf8.Length;
        float bestDist = float.PositiveInfinity;
        bool matchedLine = false;

        int i = 0;
        while (i <= utf8.Length)
        {
            if (line == targetLine)
            {
                matchedLine = true;
                float dist = MathF.Abs((col * charW) - MathF.Max(0f, logicalX));
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestByte = i;
                }
            }
            else if (matchedLine)
            {
                break;
            }

            if (i == utf8.Length)
            {
                break;
            }

            if (utf8[i] == (byte)'\n')
            {
                line++;
                col = 0;
                i++;
                continue;
            }

            int next = i + 1;
            while (next < utf8.Length && (utf8[next] & 0xC0) == 0x80)
            {
                next++;
            }

            if (col >= maxCols)
            {
                line++;
                col = 0;
                if (line == targetLine)
                {
                    matchedLine = true;
                    float dist = MathF.Abs(MathF.Max(0f, logicalX));
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestByte = i;
                    }
                }
            }

            col++;
            i = next;
        }

        return bestByte;
    }

    private static int FallbackMeasureSelectionRects(
        ReadOnlySpan<byte> utf8,
        int startByte,
        int endByte,
        float maxWidth,
        float fontSize,
        float lineHeight,
        Span<SelectionRect> outRects)
    {
        float charW = MathF.Max(1f, fontSize * 0.6f);
        int maxCols = Math.Max(1, (int)MathF.Floor(maxWidth / charW));

        int line = 0;
        int col = 0;
        int written = 0;
        int curLine = -1;
        float curMinX = 0f;
        float curMaxX = 0f;

        int i = 0;
        while (i < utf8.Length && i < endByte)
        {
            byte b = utf8[i];
            int next = i + 1;
            if (b != (byte)'\n')
            {
                while (next < utf8.Length && (utf8[next] & 0xC0) == 0x80)
                {
                    next++;
                }

                if (col >= maxCols)
                {
                    line++;
                    col = 0;
                }
            }

            if (i >= startByte)
            {
                float x0 = col * charW;
                float x1 = x0 + (b == (byte)'\n' ? MathF.Max(4f, charW * 0.5f) : charW);
                if (curLine != line)
                {
                    if (curLine >= 0 && written < outRects.Length)
                    {
                        outRects[written++] = new SelectionRect(curMinX, curLine * lineHeight, MathF.Max(1f, curMaxX - curMinX), lineHeight);
                    }

                    curLine = line;
                    curMinX = x0;
                    curMaxX = x1;
                }
                else
                {
                    curMaxX = MathF.Max(curMaxX, x1);
                }
            }

            if (b == (byte)'\n')
            {
                line++;
                col = 0;
            }
            else
            {
                col++;
            }

            i = next;
        }

        if (curLine >= 0 && written < outRects.Length)
        {
            outRects[written++] = new SelectionRect(curMinX, curLine * lineHeight, MathF.Max(1f, curMaxX - curMinX), lineHeight);
        }

        return written;
    }
}
