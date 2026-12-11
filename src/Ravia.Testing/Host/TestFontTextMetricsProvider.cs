using System.Buffers;
using Ravia.Gpu;

namespace Ravia.Testing;

/// <summary>
/// Zero-GC <see cref="ITextMetricsProvider"/> adapter routing single-line, multi-line, selection,
/// and rich-text caret/hit-testing queries through <see cref="RaviaGpuContext.MeasureSelectionExt"/>
/// and <see cref="RaviaGpuContext.HitTestTextExt"/> with <see cref="RaviaGoldenFont"/> so
/// <c>&lt;TextInput&gt;</c>, <c>&lt;TextArea&gt;</c>, <c>&lt;SelectionArea&gt;</c>, and <see cref="VisualLinter"/>
/// stay 1:1 aligned with <c>Taffy</c> layout and GPU glyph shaping across all OSes.
/// </summary>
internal sealed class TestFontTextMetricsProvider(
    RaviaGpuContext gpuContext,
    ushort goldenFamilyId) : ITextMetricsProvider
{
    private const int StackSelectionCapacity = 128;

    private readonly RaviaGpuContext _gpu = gpuContext;
    private readonly ushort _goldenFamilyId = goldenFamilyId;
    private readonly NodeExt _goldenExt = new() { FontFamilyId = goldenFamilyId };

    public float MeasureCaretX(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale)
    {
        if (utf8Text.IsEmpty || byteIndex <= 0)
        {
            return 0f;
        }

        int clamped = ClampUtf8CharBoundary(utf8Text, byteIndex);
        if (clamped <= 0)
        {
            return 0f;
        }

        int lineStart = 0;
        for (int i = clamped - 1; i >= 0; i--)
        {
            if (utf8Text[i] == (byte)'\n')
            {
                lineStart = i + 1;
                break;
            }
        }

        int lastContent = FindLastNonLineBreakIndex(utf8Text, lineStart, clamped);
        if (lastContent < lineStart)
        {
            return 0f;
        }

        float safeDpi = SanitizeDpi(dpiScale);
        Span<SelectionRect> rects = stackalloc SelectionRect[4];
        int written = _gpu.MeasureSelectionExt(
            utf8Text,
            in _goldenExt,
            hasExt: true,
            ReadOnlySpan<RichTextSpan>.Empty,
            startByte: lineStart,
            endByte: lastContent + 1,
            maxWidthLogical: 0f,
            fontSize,
            lineHeight,
            fontWeight,
            noWrap: true,
            safeDpi,
            osTextScale: 1f,
            rects);

        return written > 0 ? rects[written - 1].X + rects[written - 1].Width : 0f;
    }

    public int HitTestX(
        ReadOnlySpan<byte> utf8Text,
        float logicalX,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale)
    {
        if (utf8Text.IsEmpty || !float.IsFinite(logicalX) || logicalX <= 0f)
        {
            return 0;
        }

        float safeDpi = SanitizeDpi(dpiScale);
        TextHitTestExtResult hit = _gpu.HitTestTextExt(
            utf8Text,
            in _goldenExt,
            hasExt: true,
            ReadOnlySpan<RichTextSpan>.Empty,
            logicalX,
            logicalY: 0f,
            maxWidthLogical: 0f,
            fontSize,
            lineHeight,
            fontWeight,
            noWrap: true,
            safeDpi,
            osTextScale: 1f);
        return hit.ByteIndex;
    }

    public MultilineCaretMetrics MeasureMultilineCaret(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale)
    {
        float safeDpi = SanitizeDpi(dpiScale);
        float emptyLineH = ResolveEmptyLineHeightLogical(fontSize, lineHeight, safeDpi);
        if (utf8Text.IsEmpty)
        {
            return new MultilineCaretMetrics(0f, 0f, emptyLineH, 0u, 1u, emptyLineH);
        }

        int clampedByte = ClampUtf8CharBoundary(utf8Text, byteIndex);
        int lastFullContent = FindLastNonLineBreakIndex(utf8Text, 0, utf8Text.Length);
        if (lastFullContent < 0)
        {
            uint totalEmptyLines = (uint)(CountNewlines(utf8Text) + 1);
            uint caretEmptyLine = (uint)CountNewlines(utf8Text[..clampedByte]);
            float allEmptyHeight = totalEmptyLines * emptyLineH;
            return new MultilineCaretMetrics(
                0f,
                caretEmptyLine * emptyLineH,
                emptyLineH,
                caretEmptyLine,
                totalEmptyLines,
                allEmptyHeight);
        }

        SelectionRect[]? rentedFull = null;
        Span<SelectionRect> stackFull = stackalloc SelectionRect[StackSelectionCapacity];
        Span<SelectionRect> fullBuf = stackFull;
        try
        {
            int fullCount = MeasureWrappedRangeWithOverflow(
                utf8Text,
                startByte: 0,
                endByte: lastFullContent + 1,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                safeDpi,
                ref fullBuf,
                ref rentedFull);

            if (fullCount <= 0)
            {
                uint fallbackLines = (uint)(CountNewlines(utf8Text) + 1);
                uint caretLine = (uint)CountNewlines(utf8Text[..clampedByte]);
                return new MultilineCaretMetrics(
                    0f,
                    caretLine * emptyLineH,
                    emptyLineH,
                    caretLine,
                    fallbackLines,
                    fallbackLines * emptyLineH);
            }

            ReadOnlySpan<SelectionRect> fullRects = fullBuf[..fullCount];
            int trailingEmptyLines = CountNewlines(utf8Text[(lastFullContent + 1)..]);
            SelectionRect lastFull = fullRects[fullCount - 1];
            float contentHeight = (lastFull.Y + lastFull.Height) + (trailingEmptyLines * emptyLineH);

            float caretX = 0f;
            float caretY = 0f;
            float caretLineH = emptyLineH;
            bool resolvedFromNextGlyph = false;

            if (clampedByte < utf8Text.Length &&
                utf8Text[clampedByte] != (byte)'\n' &&
                utf8Text[clampedByte] != (byte)'\r')
            {
                int nextEnd = AdvanceOneUtf8Scalar(utf8Text, clampedByte);
                Span<SelectionRect> charRect = stackalloc SelectionRect[1];
                int charWritten = _gpu.MeasureSelectionExt(
                    utf8Text,
                    in _goldenExt,
                    hasExt: true,
                    ReadOnlySpan<RichTextSpan>.Empty,
                    startByte: clampedByte,
                    endByte: nextEnd,
                    maxWidthLogical,
                    fontSize,
                    lineHeight,
                    fontWeight,
                    noWrap: false,
                    safeDpi,
                    osTextScale: 1f,
                    charRect);
                if (charWritten > 0)
                {
                    caretX = charRect[0].X;
                    caretY = charRect[0].Y;
                    caretLineH = charRect[0].Height;
                    resolvedFromNextGlyph = true;
                }
            }

            if (!resolvedFromNextGlyph)
            {
                int lastPrefixContent = FindLastNonLineBreakIndex(utf8Text, 0, clampedByte);
                if (lastPrefixContent < 0)
                {
                    int leadingNewlines = CountNewlines(utf8Text[..clampedByte]);
                    caretX = 0f;
                    caretY = leadingNewlines * emptyLineH;
                    caretLineH = leadingNewlines == 0 && fullRects[0].Y < 0.25f * emptyLineH
                        ? fullRects[0].Height
                        : emptyLineH;
                }
                else
                {
                    SelectionRect[]? rentedPrefix = null;
                    Span<SelectionRect> stackPrefix = stackalloc SelectionRect[StackSelectionCapacity];
                    Span<SelectionRect> prefixBuf = stackPrefix;
                    try
                    {
                        int prefixCount = MeasureWrappedRangeWithOverflow(
                            utf8Text,
                            startByte: 0,
                            endByte: lastPrefixContent + 1,
                            maxWidthLogical,
                            fontSize,
                            lineHeight,
                            fontWeight,
                            safeDpi,
                            ref prefixBuf,
                            ref rentedPrefix);

                        int newlinesAfterPrefix = CountNewlines(utf8Text[(lastPrefixContent + 1)..clampedByte]);
                        if (prefixCount > 0)
                        {
                            SelectionRect lastPre = prefixBuf[prefixCount - 1];
                            if (newlinesAfterPrefix > 0)
                            {
                                caretX = 0f;
                                caretY = (lastPre.Y + lastPre.Height) + ((newlinesAfterPrefix - 1) * emptyLineH);
                                caretLineH = emptyLineH;
                            }
                            else
                            {
                                caretX = lastPre.X + lastPre.Width;
                                caretY = lastPre.Y;
                                caretLineH = lastPre.Height;
                            }
                        }
                        else
                        {
                            caretX = 0f;
                            caretY = newlinesAfterPrefix * emptyLineH;
                            caretLineH = emptyLineH;
                        }
                    }
                    finally
                    {
                        if (rentedPrefix is not null)
                        {
                            ArrayPool<SelectionRect>.Shared.Return(rentedPrefix);
                        }
                    }
                }
            }

            float prevBottom = 0f;
            uint runningLines = 0;
            uint caretVisualLine = 0;
            bool caretLineMatched = false;
            float tol = 0.25f * emptyLineH;

            for (int i = 0; i < fullRects.Length; i++)
            {
                SelectionRect r = fullRects[i];
                int gapEmptyLines = emptyLineH > 0f
                    ? (int)MathF.Round(MathF.Max(0f, r.Y - prevBottom) / emptyLineH)
                    : 0;

                if (!caretLineMatched && caretY < r.Y - tol)
                {
                    uint offsetInGap = emptyLineH > 0f
                        ? (uint)MathF.Round(MathF.Max(0f, caretY - prevBottom) / emptyLineH)
                        : 0u;
                    caretVisualLine = runningLines + offsetInGap;
                    caretLineMatched = true;
                }

                runningLines += (uint)Math.Max(0, gapEmptyLines);
                if (!caretLineMatched && MathF.Abs(caretY - r.Y) <= tol)
                {
                    caretVisualLine = runningLines;
                    caretLineH = r.Height;
                    caretLineMatched = true;
                }

                runningLines++;
                prevBottom = r.Y + r.Height;
            }

            if (!caretLineMatched)
            {
                uint trailingOffset = emptyLineH > 0f
                    ? (uint)MathF.Round(MathF.Max(0f, caretY - prevBottom) / emptyLineH)
                    : 0u;
                caretVisualLine = runningLines + trailingOffset;
            }

            uint totalVisualLines = Math.Max(1u, runningLines + (uint)trailingEmptyLines);
            if (caretVisualLine >= totalVisualLines)
            {
                caretVisualLine = totalVisualLines - 1u;
            }

            return new MultilineCaretMetrics(
                caretX,
                caretY,
                caretLineH,
                caretVisualLine,
                totalVisualLines,
                MathF.Max(emptyLineH, contentHeight));
        }
        finally
        {
            if (rentedFull is not null)
            {
                ArrayPool<SelectionRect>.Shared.Return(rentedFull);
            }
        }
    }

    public int HitTestMultiline(
        ReadOnlySpan<byte> utf8Text,
        float logicalX,
        float logicalY,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale)
    {
        if (utf8Text.IsEmpty)
        {
            return 0;
        }

        float safeDpi = SanitizeDpi(dpiScale);
        TextHitTestExtResult hit = _gpu.HitTestTextExt(
            utf8Text,
            in _goldenExt,
            hasExt: true,
            ReadOnlySpan<RichTextSpan>.Empty,
            logicalX,
            logicalY,
            maxWidthLogical,
            fontSize,
            lineHeight,
            fontWeight,
            noWrap: false,
            safeDpi,
            osTextScale: 1f);
        return hit.ByteIndex;
    }

    public int MeasureMultilineSelectionRects(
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
        if (utf8Text.IsEmpty || outRects.IsEmpty || startByte == endByte)
        {
            return 0;
        }

        int selStart = ClampUtf8CharBoundary(utf8Text, Math.Min(startByte, endByte));
        int selEnd = ClampUtf8CharBoundary(utf8Text, Math.Max(startByte, endByte));
        if (selStart >= selEnd)
        {
            return 0;
        }

        float safeDpi = SanitizeDpi(dpiScale);
        float baseSize = float.IsFinite(fontSize) ? Math.Clamp(fontSize, 6f, 256f) : 14f;
        float newlineMarkerW = MathF.Max(4f, baseSize * 0.35f);
        float emptyLineH = ResolveEmptyLineHeightLogical(fontSize, lineHeight, safeDpi);

        int writtenTotal = 0;
        float yCursor = 0f;
        int hardStart = 0;
        Span<SelectionRect> stackLineRects = stackalloc SelectionRect[StackSelectionCapacity];

        while (hardStart <= utf8Text.Length && writtenTotal < outRects.Length)
        {
            int newlineIdx = hardStart;
            while (newlineIdx < utf8Text.Length && utf8Text[newlineIdx] != (byte)'\n')
            {
                newlineIdx++;
            }

            bool hasHardNewline = newlineIdx < utf8Text.Length;
            int contentEnd = newlineIdx > hardStart && utf8Text[newlineIdx - 1] == (byte)'\r'
                ? newlineIdx - 1
                : newlineIdx;

            if (contentEnd == hardStart)
            {
                // Empty hard line: emit selection marker band when enclosed in [selStart, selEnd).
                if (selStart <= hardStart && selEnd > hardStart)
                {
                    outRects[writtenTotal++] = new SelectionRect(0f, yCursor, newlineMarkerW, emptyLineH);
                }

                yCursor += emptyLineH;
            }
            else
            {
                SelectionRect[]? rentedLine = null;
                Span<SelectionRect> lineBuf = stackLineRects;
                try
                {
                    int lineCount = MeasureWrappedRangeWithOverflow(
                        utf8Text,
                        hardStart,
                        contentEnd,
                        maxWidthLogical,
                        fontSize,
                        lineHeight,
                        fontWeight,
                        safeDpi,
                        ref lineBuf,
                        ref rentedLine);

                    if (lineCount > 0)
                    {
                        SelectionRect lastLine = lineBuf[lineCount - 1];
                        yCursor = lastLine.Y + lastLine.Height;

                        if (selEnd > hardStart && selStart < contentEnd)
                        {
                            int segStart = Math.Max(selStart, hardStart);
                            int segEnd = Math.Min(selEnd, contentEnd);
                            int segWritten = _gpu.MeasureSelectionExt(
                                utf8Text,
                                in _goldenExt,
                                hasExt: true,
                                ReadOnlySpan<RichTextSpan>.Empty,
                                segStart,
                                segEnd,
                                maxWidthLogical,
                                fontSize,
                                lineHeight,
                                fontWeight,
                                noWrap: false,
                                safeDpi,
                                osTextScale: 1f,
                                outRects[writtenTotal..]);

                            if (segWritten > 0)
                            {
                                if (hasHardNewline && selEnd > newlineIdx)
                                {
                                    ref SelectionRect tail = ref outRects[writtenTotal + segWritten - 1];
                                    tail = new SelectionRect(tail.X, tail.Y, tail.Width + newlineMarkerW, tail.Height);
                                }

                                writtenTotal += segWritten;
                            }
                        }
                        else if (hasHardNewline && selStart >= contentEnd && selStart <= newlineIdx && selEnd > newlineIdx)
                        {
                            outRects[writtenTotal++] = new SelectionRect(
                                lastLine.X + lastLine.Width,
                                lastLine.Y,
                                newlineMarkerW,
                                lastLine.Height);
                        }
                    }
                    else
                    {
                        yCursor += emptyLineH;
                    }
                }
                finally
                {
                    if (rentedLine is not null)
                    {
                        ArrayPool<SelectionRect>.Shared.Return(rentedLine);
                    }
                }
            }

            if (!hasHardNewline)
            {
                break;
            }

            hardStart = newlineIdx + 1;
        }

        return writtenTotal;
    }

    public TextHitTestExtResult HitTestTextExt(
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
        NodeExt resolved = ResolveExt(in ext, hasExt);
        return _gpu.HitTestTextExt(
            utf8Text,
            in resolved,
            hasExt: true,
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

    public int MeasureSelectionExt(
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
        NodeExt resolved = ResolveExt(in ext, hasExt);
        return _gpu.MeasureSelectionExt(
            utf8Text,
            in resolved,
            hasExt: true,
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

    public float MeasureCaretX(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        TextDirection direction) =>
        direction is TextDirection.Inherit or TextDirection.Ltr
            ? MeasureCaretX(utf8Text, byteIndex, fontSize, lineHeight, fontWeight, dpiScale)
            : ((ITextMetricsProvider)_gpu).MeasureCaretX(utf8Text, byteIndex, fontSize, lineHeight, fontWeight, dpiScale, direction);

    public int HitTestX(
        ReadOnlySpan<byte> utf8Text,
        float logicalX,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        TextDirection direction)
    {
        if (utf8Text.IsEmpty || !float.IsFinite(logicalX))
        {
            return 0;
        }

        if (direction is TextDirection.Inherit or TextDirection.Ltr && logicalX <= 0f)
        {
            return 0;
        }

        NodeLayoutExt layoutExt = new() { TextDirection = direction };
        TextHitTestExtResult hit = HitTestTextExt(
            utf8Text,
            in _goldenExt,
            hasExt: true,
            ReadOnlySpan<RichTextSpan>.Empty,
            logicalX,
            logicalY: 0f,
            maxWidthLogical: 0f,
            fontSize,
            lineHeight,
            fontWeight,
            noWrap: true,
            SanitizeDpi(dpiScale),
            osTextScale: 1f,
            in layoutExt,
            ambientRtl: direction == TextDirection.Rtl);
        return hit.ByteIndex;
    }

    public MultilineCaretMetrics MeasureMultilineCaret(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        TextDirection direction) =>
        direction is TextDirection.Inherit or TextDirection.Ltr
            ? MeasureMultilineCaret(utf8Text, byteIndex, maxWidthLogical, fontSize, lineHeight, fontWeight, dpiScale)
            : ((ITextMetricsProvider)_gpu).MeasureMultilineCaret(
                utf8Text,
                byteIndex,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                dpiScale,
                direction);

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
        if (utf8Text.IsEmpty)
        {
            return 0;
        }

        NodeLayoutExt layoutExt = new() { TextDirection = direction };
        TextHitTestExtResult hit = HitTestTextExt(
            utf8Text,
            in _goldenExt,
            hasExt: true,
            ReadOnlySpan<RichTextSpan>.Empty,
            logicalX,
            logicalY,
            maxWidthLogical,
            fontSize,
            lineHeight,
            fontWeight,
            noWrap: false,
            SanitizeDpi(dpiScale),
            osTextScale: 1f,
            in layoutExt,
            ambientRtl: direction == TextDirection.Rtl);
        return hit.ByteIndex;
    }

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
        Span<SelectionRect> outRects) =>
        direction is TextDirection.Inherit or TextDirection.Ltr
            ? MeasureMultilineSelectionRects(
                utf8Text,
                startByte,
                endByte,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                dpiScale,
                outRects)
            : ((ITextMetricsProvider)_gpu).MeasureMultilineSelectionRects(
                utf8Text,
                startByte,
                endByte,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                dpiScale,
                direction,
                outRects);

    public TextHitTestExtResult HitTestTextExt(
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
        NodeExt resolved = ResolveExt(in ext, hasExt);
        return ((ITextMetricsProvider)_gpu).HitTestTextExt(
            utf8Text,
            in resolved,
            hasExt: true,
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
    }

    public int MeasureSelectionExt(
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
        NodeExt resolved = ResolveExt(in ext, hasExt);
        return ((ITextMetricsProvider)_gpu).MeasureSelectionExt(
            utf8Text,
            in resolved,
            hasExt: true,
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
    }

    private NodeExt ResolveExt(in NodeExt ext, bool hasExt)
    {
        if (!hasExt)
        {
            return _goldenExt;
        }

        return ext.FontFamilyId == RaviaFontRegistry.InheritFamilyId
            ? ext with { FontFamilyId = _goldenFamilyId }
            : ext;
    }

    private int MeasureWrappedRangeWithOverflow(
        ReadOnlySpan<byte> utf8Text,
        int startByte,
        int endByte,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float safeDpi,
        ref Span<SelectionRect> buffer,
        ref SelectionRect[]? rented)
    {
        int written = _gpu.MeasureSelectionExt(
            utf8Text,
            in _goldenExt,
            hasExt: true,
            ReadOnlySpan<RichTextSpan>.Empty,
            startByte,
            endByte,
            maxWidthLogical,
            fontSize,
            lineHeight,
            fontWeight,
            noWrap: false,
            safeDpi,
            osTextScale: 1f,
            buffer);

        if (written < buffer.Length)
        {
            return written;
        }

        int capacity = Math.Max(256, Math.Min(16_384, (utf8Text.Length / 4) + 256));
        while (true)
        {
            if (rented is not null)
            {
                ArrayPool<SelectionRect>.Shared.Return(rented);
                rented = null;
            }

            rented = ArrayPool<SelectionRect>.Shared.Rent(capacity);
            buffer = rented;
            written = _gpu.MeasureSelectionExt(
                utf8Text,
                in _goldenExt,
                hasExt: true,
                ReadOnlySpan<RichTextSpan>.Empty,
                startByte,
                endByte,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                noWrap: false,
                safeDpi,
                osTextScale: 1f,
                buffer);

            if (written < buffer.Length || capacity >= 65_536)
            {
                return written;
            }

            capacity *= 2;
        }
    }

    private static float SanitizeDpi(float dpiScale) =>
        float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;

    private static float ResolveEmptyLineHeightLogical(float fontSize, float lineHeight, float safeDpi)
    {
        float baseSize = float.IsFinite(fontSize) ? Math.Clamp(fontSize, 6f, 256f) : 14f;
        float effLogical = float.IsFinite(lineHeight) && lineHeight > 0f
            ? Math.Clamp(lineHeight, 1f, 1024f)
            : MathF.Ceiling(baseSize * 1.35f);
        return Math.Clamp(effLogical * safeDpi, 1f, 2048f) / safeDpi;
    }

    private static int ClampUtf8CharBoundary(ReadOnlySpan<byte> utf8, int index)
    {
        int clamped = Math.Clamp(index, 0, utf8.Length);
        while (clamped > 0 && clamped < utf8.Length && (utf8[clamped] & 0xC0) == 0x80)
        {
            clamped--;
        }

        return clamped;
    }

    private static int AdvanceOneUtf8Scalar(ReadOnlySpan<byte> utf8, int index)
    {
        int next = Math.Min(utf8.Length, index + 1);
        while (next < utf8.Length && (utf8[next] & 0xC0) == 0x80)
        {
            next++;
        }

        return next;
    }

    private static int FindLastNonLineBreakIndex(ReadOnlySpan<byte> utf8, int startInclusive, int endExclusive)
    {
        for (int i = Math.Min(endExclusive, utf8.Length) - 1; i >= startInclusive; i--)
        {
            byte b = utf8[i];
            if (b != (byte)'\n' && b != (byte)'\r')
            {
                return i;
            }
        }

        return -1;
    }

    private static int CountNewlines(ReadOnlySpan<byte> utf8)
    {
        int count = 0;
        for (int i = 0; i < utf8.Length; i++)
        {
            if (utf8[i] == (byte)'\n')
            {
                count++;
            }
        }

        return count;
    }
}
