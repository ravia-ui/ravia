using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;

namespace Ravia.WebGpu;

/// <summary>Zero-GC token produced by <see cref="WebGpuTextMeasure.NextToken"/>.</summary>
internal readonly struct WebGpuTextToken
{
    public readonly int Start;
    public readonly int Length;
    public readonly bool IsColorEmoji;
    public readonly bool IsComplexRun;
    public readonly bool IsWhitespace;
    public readonly bool IsNewline;

    public WebGpuTextToken(int start, int length, bool isColorEmoji, bool isComplexRun, bool isWhitespace, bool isNewline)
    {
        Start = start;
        Length = length;
        IsColorEmoji = isColorEmoji;
        IsComplexRun = isComplexRun;
        IsWhitespace = isWhitespace;
        IsNewline = isNewline;
    }
}

/// <summary>
/// Zero-GC UTF-8 grapheme/word breaker, wrapped multi-line text measurer, and
/// <see cref="ITextMetricsProvider"/> backed by <see cref="WebGpuGlyphCache"/>.
/// Shared by <see cref="WebGpuFlexLayout"/>, <see cref="WebGpuTextEmitter"/>, and Wave 5B text input.
/// </summary>
public sealed unsafe class WebGpuTextMeasure : ITextMetricsProvider
{
    /// <summary>Sub-pixel float32 rounding tolerance so <c>(estW + pad) - pad</c> never triggers a spurious wrap.</summary>
    internal const float WrapEpsilon = 0.01f;

    private readonly WebGpuGlyphCache _glyphs;
    private uint _currentFrame = 1u;

    /// <summary>Creates a <see cref="WebGpuTextMeasure"/> backed by <paramref name="glyphs"/>.</summary>
    public WebGpuTextMeasure(WebGpuGlyphCache glyphs)
    {
        ArgumentNullException.ThrowIfNull(glyphs);
        _glyphs = glyphs;
    }

    /// <summary>Sets the active frame number for glyph cache LRU timestamps.</summary>
    internal void SetCurrentFrame(uint frame) => _currentFrame = frame > 0u ? frame : 1u;

    /// <summary>
    /// Measures logical <paramref name="measuredW"/> and <paramref name="measuredH"/> for an
    /// <see cref="ElementKind.Text"/> or <see cref="ElementKind.RichText"/> node (0 B GC).
    /// </summary>
    internal void MeasureNode(
        in FramePacket packet,
        uint nodeIndex,
        float availW,
        uint currentFrame,
        bool ambientRtl,
        out float measuredW,
        out float measuredH)
    {
        ElementNode* node = packet.Nodes + nodeIndex;
        float dpi = packet.DpiScale > 0f && float.IsFinite(packet.DpiScale) ? packet.DpiScale : 1f;
        float osScale = packet.OsTextScale > 0f && float.IsFinite(packet.OsTextScale) ? packet.OsTextScale : 1f;

        NodeExt ext = default;
        bool hasExt = TryGetNodeExt(in packet, nodeIndex, out ext);
        float textScale = hasExt && ext.IgnoreTextScale ? 1f : osScale;

        float baseFont = (node->Style.FontSize > 0f ? node->Style.FontSize : 14f) * textScale;
        float baseLineH = node->Style.LineHeight > 0f ? node->Style.LineHeight * textScale : baseFont * 1.35f;
        ushort baseWeight = node->Style.FontWeight > 0 ? node->Style.FontWeight : (ushort)400;
        ushort baseFamily = hasExt ? ext.FontFamilyId : (ushort)0;
        float letterSpacing = hasExt && float.IsFinite(ext.LetterSpacingPx) ? ext.LetterSpacingPx : 0f;
        bool noWrap = (node->Style.Flags & StyleFlags.TextNoWrap) != 0;

        if (node->TextUtf8Length == 0 || packet.Utf8Bytes == null ||
            (ulong)node->TextUtf8Offset + node->TextUtf8Length > packet.Utf8ByteCount)
        {
            measuredW = 0f;
            measuredH = baseLineH;
            return;
        }

        ReadOnlySpan<byte> utf8 = new(packet.Utf8Bytes + node->TextUtf8Offset, (int)node->TextUtf8Length);
        bool isRtl = ResolveEffectiveTextRtl(in packet, nodeIndex, utf8, ambientRtl);
        WebGpuGlyphFlags baseFlags = BuildGlyphFlags(hasExt && ext.IsItalic, hasExt && ext.IsTabularNums, isRtl);

        float wrapWidth = !noWrap && float.IsFinite(availW) && availW > 0f ? availW : float.PositiveInfinity;

        if (node->Kind == ElementKind.RichText && hasExt && ext.RichSpanCount > 0 && packet.RichTextSpans != null)
        {
            MeasureRichText(
                utf8,
                packet.RichTextSpans,
                ext.RichSpanStart,
                ext.RichSpanCount,
                packet.RichTextSpanCount,
                baseFamily,
                baseFont,
                baseLineH,
                baseWeight,
                letterSpacing,
                baseFlags,
                textScale,
                dpi,
                wrapWidth,
                currentFrame,
                out measuredW,
                out measuredH);
            return;
        }

        MeasurePlainText(
            utf8,
            baseFamily,
            baseFont,
            baseLineH,
            baseWeight,
            letterSpacing,
            baseFlags,
            dpi,
            wrapWidth,
            currentFrame,
            out measuredW,
            out measuredH);
    }

    private void MeasurePlainText(
        ReadOnlySpan<byte> utf8,
        ushort familyId,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float letterSpacing,
        WebGpuGlyphFlags baseFlags,
        float dpi,
        float wrapWidth,
        uint currentFrame,
        out float maxLineW,
        out float totalH)
    {
        maxLineW = 0f;
        float lineW = 0f;
        int lineCount = 1;
        int cursor = 0;
        bool atWordStart = true;

        while (cursor < utf8.Length)
        {
            int tokStartPos = cursor;
            WebGpuTextToken tok = NextToken(utf8, ref cursor);
            if (tok.IsNewline)
            {
                if (lineW > maxLineW) maxLineW = lineW;
                lineW = 0f;
                lineCount++;
                atWordStart = true;
                continue;
            }

            if (tok.IsWhitespace)
            {
                float wsW = MeasureTokenAdvance(
                    utf8.Slice(tok.Start, tok.Length),
                    false,
                    true,
                    familyId,
                    fontSize,
                    fontWeight,
                    letterSpacing,
                    baseFlags,
                    dpi,
                    currentFrame);
                lineW += wsW;
                atWordStart = true;
                continue;
            }

            // Word-boundary wrap: before starting a non-whitespace word on a non-empty line,
            // wrap the whole word if it fits on a fresh line but overflows the current line.
            if (atWordStart && lineW > 0f && float.IsFinite(wrapWidth) && !tok.IsColorEmoji && !tok.IsComplexRun && IsWordWrapCandidate(utf8.Slice(tok.Start, tok.Length)))
            {
                float wordW = MeasureWordAdvance(
                    utf8,
                    tokStartPos,
                    familyId,
                    fontSize,
                    fontWeight,
                    letterSpacing,
                    baseFlags,
                    dpi,
                    currentFrame);
                if (lineW + wordW > wrapWidth + WrapEpsilon && wordW <= wrapWidth + WrapEpsilon)
                {
                    if (lineW > maxLineW) maxLineW = lineW;
                    lineW = 0f;
                    lineCount++;
                }
            }

            atWordStart = false;

            float tokW = MeasureTokenAdvance(
                utf8.Slice(tok.Start, tok.Length),
                tok.IsColorEmoji,
                false,
                familyId,
                fontSize,
                fontWeight,
                letterSpacing,
                baseFlags,
                dpi,
                currentFrame);

            if (lineW > 0f && lineW + tokW > wrapWidth + WrapEpsilon)
            {
                if (lineW > maxLineW) maxLineW = lineW;
                lineW = tokW;
                lineCount++;
            }
            else
            {
                lineW += tokW;
            }
        }

        if (lineW > maxLineW) maxLineW = lineW;
        maxLineW = MathF.Ceiling(maxLineW);
        if (float.IsFinite(wrapWidth))
        {
            maxLineW = MathF.Min(maxLineW, wrapWidth);
        }

        totalH = lineCount * lineHeight;
    }

    internal static bool IsWordWrapCandidate(ReadOnlySpan<byte> tokenUtf8)
    {
        if (tokenUtf8.IsEmpty) return false;
        byte b0 = tokenUtf8[0];
        if (b0 < 0x80) return true;
        int pos = 0;
        if (!TryDecodeRune(tokenUtf8, ref pos, out Rune r)) return false;
        int cp = r.Value;
        // Keep CJK ideographs/kana breakable per character (standard CSS line-breaking).
        return !(cp is (>= 0x3040 and <= 0x30FF) or (>= 0x4E00 and <= 0x9FFF) or (>= 0x3400 and <= 0x4DBF) or (>= 0xAC00 and <= 0xD7AF));
    }

    internal float MeasureWordAdvance(
        ReadOnlySpan<byte> utf8,
        int wordStart,
        ushort familyId,
        float fontSize,
        ushort fontWeight,
        float letterSpacing,
        WebGpuGlyphFlags baseFlags,
        float dpi,
        uint currentFrame)
    {
        float sum = 0f;
        int probe = wordStart;
        while (probe < utf8.Length)
        {
            WebGpuTextToken t = NextToken(utf8, ref probe);
            if (t.IsNewline || t.IsWhitespace || t.IsColorEmoji || t.IsComplexRun)
            {
                break;
            }

            ReadOnlySpan<byte> slice = utf8.Slice(t.Start, t.Length);
            if (!IsWordWrapCandidate(slice))
            {
                break;
            }

            sum += MeasureTokenAdvance(slice, false, false, familyId, fontSize, fontWeight, letterSpacing, baseFlags, dpi, currentFrame);
        }

        return sum;
    }

    private void MeasureRichText(
        ReadOnlySpan<byte> utf8,
        RichTextSpan* spans,
        uint spanStart,
        uint spanCount,
        uint totalSpanCount,
        ushort baseFamily,
        float baseFont,
        float baseLineH,
        ushort baseWeight,
        float baseLetterSpacing,
        WebGpuGlyphFlags baseFlags,
        float textScale,
        float dpi,
        float wrapWidth,
        uint currentFrame,
        out float maxLineW,
        out float totalH)
    {
        maxLineW = 0f;
        float lineW = 0f;
        float curLineH = baseLineH;
        totalH = 0f;
        uint end = Math.Min(spanStart + spanCount, totalSpanCount);

        for (uint s = spanStart; s < end; s++)
        {
            RichTextSpan sp = spans[s];
            if (sp.ByteStart >= (uint)utf8.Length || sp.ByteLength == 0)
            {
                continue;
            }

            int sliceLen = (int)Math.Min(sp.ByteLength, (uint)utf8.Length - sp.ByteStart);
            ReadOnlySpan<byte> slice = utf8.Slice((int)sp.ByteStart, sliceLen);

            float fontSize = sp.FontSize > 0f ? sp.FontSize * textScale : baseFont;
            float spanLineH = MathF.Max(baseLineH, fontSize * 1.35f);
            ushort weight = sp.FontWeight > 0 ? sp.FontWeight : baseWeight;
            ushort family = sp.FontFamilyId == RichTextSpan.ForceSystemFontFamilyId
                ? (ushort)0
                : (sp.FontFamilyId != 0 ? sp.FontFamilyId : baseFamily);
            float spacing = float.IsNaN(sp.LetterSpacingPx) ? baseLetterSpacing : sp.LetterSpacingPx;
            WebGpuGlyphFlags flags = ApplySpanFlags(baseFlags, sp.Flags);

            int cursor = 0;
            while (cursor < slice.Length)
            {
                WebGpuTextToken tok = NextToken(slice, ref cursor);
                if (tok.IsNewline)
                {
                    if (lineW > maxLineW) maxLineW = lineW;
                    totalH += curLineH;
                    lineW = 0f;
                    curLineH = baseLineH;
                    continue;
                }

                float tokW = MeasureTokenAdvance(
                    slice.Slice(tok.Start, tok.Length),
                    tok.IsColorEmoji,
                    tok.IsWhitespace,
                    family,
                    fontSize,
                    weight,
                    spacing,
                    flags,
                    dpi,
                    currentFrame);

                if (lineW > 0f && !tok.IsWhitespace && lineW + tokW > wrapWidth + WrapEpsilon)
                {
                    if (lineW > maxLineW) maxLineW = lineW;
                    totalH += curLineH;
                    lineW = tokW;
                    curLineH = spanLineH;
                }
                else
                {
                    lineW += tokW;
                    if (spanLineH > curLineH) curLineH = spanLineH;
                }
            }
        }

        if (lineW > maxLineW) maxLineW = lineW;
        maxLineW = MathF.Ceiling(maxLineW);
        totalH += curLineH;
        if (float.IsFinite(wrapWidth))
        {
            maxLineW = MathF.Min(maxLineW, wrapWidth);
        }
    }

    internal float MeasureTokenAdvance(
        ReadOnlySpan<byte> tokenUtf8,
        bool isColorEmoji,
        bool isWhitespace,
        ushort familyId,
        float fontSize,
        ushort fontWeight,
        float letterSpacing,
        WebGpuGlyphFlags baseFlags,
        float dpi,
        uint currentFrame)
    {
        if (isWhitespace)
        {
            return (tokenUtf8.Length == 1 && tokenUtf8[0] == (byte)'\t' ? fontSize * 1.6f : fontSize * 0.32f) + letterSpacing;
        }

        WebGpuGlyphFlags flags = isColorEmoji ? (baseFlags | WebGpuGlyphFlags.ColorEmoji) : baseFlags;
        if (_glyphs.TryGetOrRasterizeCluster(tokenUtf8, familyId, fontSize, fontWeight, flags, dpi, currentFrame, out WebGpuGlyphEntry entry, out _))
        {
            return MathF.Max(0f, entry.AdvancePx) + letterSpacing;
        }

        return (fontSize * 0.56f) + letterSpacing;
    }

    /// <inheritdoc />
    public float MeasureCaretX(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale)
    {
        _ = lineHeight;
        int clamped = Math.Clamp(byteIndex, 0, utf8Text.Length);
        float x = 0f;
        int cursor = 0;
        float safeFont = fontSize > 0f && float.IsFinite(fontSize) ? fontSize : 14f;
        float safeDpi = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        ushort safeWeight = fontWeight > 0 ? fontWeight : (ushort)400;

        while (cursor < clamped)
        {
            WebGpuTextToken tok = NextToken(utf8Text, ref cursor);
            if (tok.Start >= clamped) break;
            if (tok.IsNewline) break;
            x += MeasureTokenAdvance(
                utf8Text.Slice(tok.Start, tok.Length),
                tok.IsColorEmoji,
                tok.IsWhitespace,
                0,
                safeFont,
                safeWeight,
                0f,
                WebGpuGlyphFlags.None,
                safeDpi,
                _currentFrame);
        }

        return x;
    }

    /// <inheritdoc />
    public int HitTestX(
        ReadOnlySpan<byte> utf8Text,
        float logicalX,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale)
    {
        _ = lineHeight;
        if (utf8Text.IsEmpty || logicalX <= 0f)
        {
            return 0;
        }

        float safeFont = fontSize > 0f && float.IsFinite(fontSize) ? fontSize : 14f;
        float safeDpi = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        ushort safeWeight = fontWeight > 0 ? fontWeight : (ushort)400;

        float x = 0f;
        int cursor = 0;
        while (cursor < utf8Text.Length)
        {
            WebGpuTextToken tok = NextToken(utf8Text, ref cursor);
            if (tok.IsNewline) return tok.Start;
            float adv = MeasureTokenAdvance(
                utf8Text.Slice(tok.Start, tok.Length),
                tok.IsColorEmoji,
                tok.IsWhitespace,
                0,
                safeFont,
                safeWeight,
                0f,
                WebGpuGlyphFlags.None,
                safeDpi,
                _currentFrame);
            if (logicalX < x + (adv * 0.5f))
            {
                return tok.Start;
            }

            x += adv;
        }

        return utf8Text.Length;
    }

    /// <inheritdoc />
    public MultilineCaretMetrics MeasureMultilineCaret(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale)
    {
        float safeFont = fontSize > 0f && float.IsFinite(fontSize) ? fontSize : 14f;
        float lh = float.IsFinite(lineHeight) && lineHeight > 0f ? lineHeight : MathF.Ceiling(safeFont * 1.35f);
        float safeDpi = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        ushort safeWeight = fontWeight > 0 ? fontWeight : (ushort)400;
        float wrapW = float.IsFinite(maxWidthLogical) && maxWidthLogical > 0f ? maxWidthLogical : float.PositiveInfinity;
        int clamped = Math.Clamp(byteIndex, 0, utf8Text.Length);

        uint lineIdx = 0u;
        float curX = 0f;
        uint caretLine = 0u;
        float caretX = 0f;
        bool foundCaret = clamped == 0;

        int cursor = 0;
        while (cursor < utf8Text.Length)
        {
            WebGpuTextToken tok = NextToken(utf8Text, ref cursor);
            if (!foundCaret && tok.Start >= clamped)
            {
                caretLine = lineIdx;
                caretX = curX;
                foundCaret = true;
            }

            if (tok.IsNewline)
            {
                lineIdx++;
                curX = 0f;
                if (!foundCaret && cursor == clamped)
                {
                    caretLine = lineIdx;
                    caretX = 0f;
                    foundCaret = true;
                }

                continue;
            }

            float adv = MeasureTokenAdvance(
                utf8Text.Slice(tok.Start, tok.Length),
                tok.IsColorEmoji,
                tok.IsWhitespace,
                0,
                safeFont,
                safeWeight,
                0f,
                WebGpuGlyphFlags.None,
                safeDpi,
                _currentFrame);

            if (curX > 0f && !tok.IsWhitespace && curX + adv > wrapW + WrapEpsilon)
            {
                lineIdx++;
                curX = 0f;
            }

            curX += adv;
            if (!foundCaret && cursor >= clamped)
            {
                caretLine = lineIdx;
                caretX = curX;
                foundCaret = true;
            }
        }

        if (!foundCaret)
        {
            caretLine = lineIdx;
            caretX = curX;
        }

        uint lineCount = lineIdx + 1u;
        return new MultilineCaretMetrics(caretX, caretLine * lh, lh, caretLine, lineCount, lineCount * lh);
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
        float dpiScale)
    {
        if (utf8Text.IsEmpty)
        {
            return 0;
        }

        float safeFont = fontSize > 0f && float.IsFinite(fontSize) ? fontSize : 14f;
        float lh = float.IsFinite(lineHeight) && lineHeight > 0f ? lineHeight : MathF.Ceiling(safeFont * 1.35f);
        float safeDpi = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        ushort safeWeight = fontWeight > 0 ? fontWeight : (ushort)400;
        float wrapW = float.IsFinite(maxWidthLogical) && maxWidthLogical > 0f ? maxWidthLogical : float.PositiveInfinity;

        int targetLine = logicalY <= 0f ? 0 : (int)MathF.Floor(logicalY / lh);
        int curLine = 0;
        float curX = 0f;
        int cursor = 0;
        int lastByteOnTarget = 0;

        while (cursor < utf8Text.Length)
        {
            WebGpuTextToken tok = NextToken(utf8Text, ref cursor);
            if (tok.IsNewline)
            {
                if (curLine == targetLine)
                {
                    return tok.Start;
                }

                curLine++;
                curX = 0f;
                lastByteOnTarget = cursor;
                continue;
            }

            float adv = MeasureTokenAdvance(
                utf8Text.Slice(tok.Start, tok.Length),
                tok.IsColorEmoji,
                tok.IsWhitespace,
                0,
                safeFont,
                safeWeight,
                0f,
                WebGpuGlyphFlags.None,
                safeDpi,
                _currentFrame);

            if (curX > 0f && !tok.IsWhitespace && curX + adv > wrapW + WrapEpsilon)
            {
                if (curLine == targetLine)
                {
                    return tok.Start;
                }

                curLine++;
                curX = 0f;
                lastByteOnTarget = tok.Start;
            }

            if (curLine == targetLine)
            {
                if (logicalX < curX + (adv * 0.5f))
                {
                    return tok.Start;
                }

                lastByteOnTarget = cursor;
            }

            curX += adv;
        }

        return curLine >= targetLine ? lastByteOnTarget : utf8Text.Length;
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
        Span<SelectionRect> outRects)
    {
        if (outRects.IsEmpty || startByte == endByte || utf8Text.IsEmpty)
        {
            return 0;
        }

        int s = Math.Clamp(Math.Min(startByte, endByte), 0, utf8Text.Length);
        int e = Math.Clamp(Math.Max(startByte, endByte), 0, utf8Text.Length);
        float safeFont = fontSize > 0f && float.IsFinite(fontSize) ? fontSize : 14f;
        float lh = float.IsFinite(lineHeight) && lineHeight > 0f ? lineHeight : MathF.Ceiling(safeFont * 1.35f);
        float safeDpi = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        ushort safeWeight = fontWeight > 0 ? fontWeight : (ushort)400;
        float wrapW = float.IsFinite(maxWidthLogical) && maxWidthLogical > 0f ? maxWidthLogical : float.PositiveInfinity;

        int written = 0;
        int curLine = 0;
        float curX = 0f;
        bool lineHasSel = false;
        float lineSelX0 = 0f;
        float lineSelX1 = 0f;

        int cursor = 0;
        while (cursor < utf8Text.Length)
        {
            WebGpuTextToken tok = NextToken(utf8Text, ref cursor);
            if (tok.IsNewline)
            {
                if (lineHasSel && lineSelX1 > lineSelX0 && written < outRects.Length)
                {
                    outRects[written++] = new SelectionRect(lineSelX0, curLine * lh, lineSelX1 - lineSelX0, lh);
                }

                lineHasSel = false;
                curLine++;
                curX = 0f;
                continue;
            }

            float adv = MeasureTokenAdvance(
                utf8Text.Slice(tok.Start, tok.Length),
                tok.IsColorEmoji,
                tok.IsWhitespace,
                0,
                safeFont,
                safeWeight,
                0f,
                WebGpuGlyphFlags.None,
                safeDpi,
                _currentFrame);

            if (curX > 0f && !tok.IsWhitespace && curX + adv > wrapW + WrapEpsilon)
            {
                if (lineHasSel && lineSelX1 > lineSelX0 && written < outRects.Length)
                {
                    outRects[written++] = new SelectionRect(lineSelX0, curLine * lh, lineSelX1 - lineSelX0, lh);
                }

                lineHasSel = false;
                curLine++;
                curX = 0f;
            }

            if (tok.Start < e && cursor > s)
            {
                if (!lineHasSel)
                {
                    lineHasSel = true;
                    lineSelX0 = curX;
                }

                lineSelX1 = curX + adv;
            }

            curX += adv;
        }

        if (lineHasSel && lineSelX1 > lineSelX0 && written < outRects.Length)
        {
            outRects[written++] = new SelectionRect(lineSelX0, curLine * lh, lineSelX1 - lineSelX0, lh);
        }

        return written;
    }

    /// <summary>
    /// Reads the next UTF-8 grapheme cluster, color-emoji sequence, whitespace/newline, or
    /// complex-script word run (Arabic/Hebrew/Indic/SE-Asian) with 0 B GC.
    /// </summary>
    internal static WebGpuTextToken NextToken(ReadOnlySpan<byte> utf8, ref int cursor)
    {
        int start = cursor;
        if (start >= utf8.Length)
        {
            return default;
        }

        byte first = utf8[start];
        if (first == (byte)'\n')
        {
            cursor = start + 1;
            return new WebGpuTextToken(start, 1, false, false, true, true);
        }

        if (first == (byte)'\r')
        {
            cursor = (start + 1 < utf8.Length && utf8[start + 1] == (byte)'\n') ? start + 2 : start + 1;
            return new WebGpuTextToken(start, cursor - start, false, false, true, true);
        }

        if (first is (byte)' ' or (byte)'\t')
        {
            cursor = start + 1;
            return new WebGpuTextToken(start, 1, false, false, true, false);
        }

        if (!TryDecodeRune(utf8, ref cursor, out Rune baseRune))
        {
            return new WebGpuTextToken(start, cursor - start, false, false, false, false);
        }

        int cp = baseRune.Value;

        // Complex shaping scripts (Arabic, Hebrew, Syriac, Indic, Thai/Lao/Khmer): group word run.
        if (IsComplexScript(cp))
        {
            while (cursor < utf8.Length)
            {
                int probe = cursor;
                if (utf8[probe] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') break;
                if (!TryDecodeRune(utf8, ref probe, out Rune next)) break;
                if (!IsComplexScript(next.Value) && !IsCombiningOrJoiner(next.Value)) break;
                cursor = probe;
            }

            return new WebGpuTextToken(start, cursor - start, isColorEmoji: false, isComplexRun: true, isWhitespace: false, isNewline: false);
        }

        bool isEmoji = IsEmojiBase(cp);

        // Regional indicator pair (country flags e.g. 🇵🇱).
        if (IsRegionalIndicator(cp) && cursor < utf8.Length)
        {
            int probe = cursor;
            if (TryDecodeRune(utf8, ref probe, out Rune second) && IsRegionalIndicator(second.Value))
            {
                cursor = probe;
                isEmoji = true;
            }
        }

        // Consume combining marks, VS16, skin-tone modifiers, keycap, and ZWJ chains (👨‍👩‍👧‍👦).
        while (cursor < utf8.Length)
        {
            int probe = cursor;
            if (!TryDecodeRune(utf8, ref probe, out Rune next)) break;
            int ncp = next.Value;
            if (ncp == 0xFE0F)
            {
                isEmoji = true;
                cursor = probe;
            }
            else if (ncp == 0x20E3 || IsSkinToneModifier(ncp))
            {
                isEmoji = true;
                cursor = probe;
            }
            else if (ncp == 0x200D) // ZWJ: join next emoji rune if present.
            {
                cursor = probe;
                if (cursor < utf8.Length)
                {
                    int afterZwj = cursor;
                    if (TryDecodeRune(utf8, ref afterZwj, out Rune joined))
                    {
                        cursor = afterZwj;
                        if (IsEmojiBase(joined.Value)) isEmoji = true;
                    }
                }
            }
            else if (IsCombiningMark(ncp))
            {
                cursor = probe;
            }
            else
            {
                break;
            }
        }

        return new WebGpuTextToken(start, cursor - start, isEmoji, isComplexRun: false, isWhitespace: false, isNewline: false);
    }

    internal static bool ResolveEffectiveTextRtl(in FramePacket packet, uint nodeIndex, ReadOnlySpan<byte> utf8, bool ambientRtl)
    {
        if (packet.NodeLayoutExts != null && nodeIndex < packet.NodeCount)
        {
            TextDirection dir = packet.NodeLayoutExts[nodeIndex].TextDirection;
            if (dir == TextDirection.Rtl) return true;
            if (dir == TextDirection.Ltr) return false;
            if (dir == TextDirection.Auto) return DetectFirstStrongRtl(utf8, ambientRtl);
        }

        return ambientRtl;
    }

    internal static bool DetectFirstStrongRtl(ReadOnlySpan<byte> utf8, bool fallbackRtl)
    {
        int cursor = 0;
        while (cursor < utf8.Length)
        {
            if (!TryDecodeRune(utf8, ref cursor, out Rune r)) continue;
            int cp = r.Value;
            if (IsRtlStrong(cp)) return true;
            if (IsLtrStrong(cp)) return false;
        }

        return fallbackRtl;
    }

    internal static WebGpuGlyphFlags BuildGlyphFlags(bool isItalic, bool isTabularNums, bool isRtl)
    {
        WebGpuGlyphFlags flags = WebGpuGlyphFlags.None;
        if (isItalic) flags |= WebGpuGlyphFlags.Italic;
        if (isTabularNums) flags |= WebGpuGlyphFlags.TabularNums;
        if (isRtl) flags |= WebGpuGlyphFlags.Rtl;
        return flags;
    }

    internal static WebGpuGlyphFlags ApplySpanFlags(WebGpuGlyphFlags baseFlags, RichTextSpanFlags spanFlags)
    {
        WebGpuGlyphFlags flags = baseFlags;
        if ((spanFlags & RichTextSpanFlags.ItalicSet) != 0)
        {
            flags = (spanFlags & RichTextSpanFlags.ItalicValue) != 0
                ? (flags | WebGpuGlyphFlags.Italic)
                : (flags & ~WebGpuGlyphFlags.Italic);
        }

        if ((spanFlags & RichTextSpanFlags.TabularNumsSet) != 0)
        {
            flags = (spanFlags & RichTextSpanFlags.TabularNumsValue) != 0
                ? (flags | WebGpuGlyphFlags.TabularNums)
                : (flags & ~WebGpuGlyphFlags.TabularNums);
        }

        return flags;
    }

    internal static bool TryGetNodeExt(in FramePacket packet, uint nodeIndex, out NodeExt ext)
    {
        if (packet.NodeExtIndices != null && packet.NodeExts != null && nodeIndex < packet.NodeCount)
        {
            ushort extIdx = packet.NodeExtIndices[nodeIndex];
            if (extIdx > 0 && extIdx <= packet.NodeExtCount)
            {
                ext = packet.NodeExts[extIdx - 1];
                return true;
            }
        }

        ext = default;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryDecodeRune(ReadOnlySpan<byte> utf8, ref int cursor, out Rune rune)
    {
        if (Rune.DecodeFromUtf8(utf8[cursor..], out rune, out int consumed) == OperationStatus.Done && consumed > 0)
        {
            cursor += consumed;
            return true;
        }

        cursor++;
        rune = Rune.ReplacementChar;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsComplexScript(int cp) =>
        (cp >= 0x0590 && cp <= 0x08FF) ||
        (cp >= 0x0900 && cp <= 0x0EFF) ||
        (cp >= 0x1780 && cp <= 0x17FF) ||
        (cp >= 0xFB1D && cp <= 0xFDFF) ||
        (cp >= 0xFE70 && cp <= 0xFEFF);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsRtlStrong(int cp) =>
        (cp >= 0x0590 && cp <= 0x08FF) ||
        (cp >= 0xFB1D && cp <= 0xFDFF) ||
        (cp >= 0xFE70 && cp <= 0xFEFF);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsLtrStrong(int cp) =>
        (cp >= 'A' && cp <= 'Z') ||
        (cp >= 'a' && cp <= 'z') ||
        (cp >= 0x00C0 && cp <= 0x02AF) ||
        (cp >= 0x0370 && cp <= 0x052F) ||
        (cp >= 0x3040 && cp <= 0x9FFF);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsRegionalIndicator(int cp) => cp >= 0x1F1E6 && cp <= 0x1F1FF;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsSkinToneModifier(int cp) => cp >= 0x1F3FB && cp <= 0x1F3FF;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsCombiningMark(int cp) =>
        (cp >= 0x0300 && cp <= 0x036F) ||
        (cp >= 0x1AB0 && cp <= 0x1AFF) ||
        (cp >= 0xFE00 && cp <= 0xFE0E);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsCombiningOrJoiner(int cp) => cp == 0x200D || cp == 0x200C || IsCombiningMark(cp);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsEmojiBase(int cp) =>
        (cp >= 0x1F000 && cp <= 0x1FAFF) ||
        (cp >= 0x2600 && cp <= 0x27BF) ||
        (cp >= 0x231A && cp <= 0x23FF);
}
