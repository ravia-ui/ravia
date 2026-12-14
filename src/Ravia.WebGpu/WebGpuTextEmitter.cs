namespace Ravia.WebGpu;

/// <summary>
/// Zero-GC glyph, premultiplied color-emoji, <c>&lt;RichText&gt;</c>, and monochrome <c>&lt;Icon&gt;</c>
/// instance emitter backing <see cref="WebGpuInstanceEmitter"/>. Uses integer texel coordinates from
/// <see cref="WebGpuGlyphCache"/> divided by live atlas dimensions so shelf growth never corrupts UVs.
/// </summary>
internal sealed unsafe class WebGpuTextEmitter
{
    private struct LineToken
    {
        public int ByteStart;
        public int ByteLength;
        public float AdvanceLogical;
        public float FontSize;
        public ushort FontWeight;
        public ushort FontFamilyId;
        public ColorToken Color;
        public WebGpuGlyphFlags Flags;
        public bool IsWhitespace;
        public bool IsUnderline;
        public bool IsStrikethrough;
    }

    private LineToken[] _lineTokens = new LineToken[256];

    /// <summary>
    /// Emits <see cref="WebGpuPrimitiveInstance.KindGlyph"/> quads (plus optional underline/strikethrough
    /// quads) for an <see cref="ElementKind.Text"/> or <see cref="ElementKind.RichText"/> node.
    /// Returns <c>true</c> if a max-dimension shelf overflow bumped an atlas generation mid-node.
    /// </summary>
    public bool EmitTextNode(
        WebGpuInstanceEmitter emitter,
        in FramePacket packet,
        uint nodeIndex,
        in LayoutBox box,
        in Transform2D world,
        bool useAffine,
        float dpi,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        uint roundedClipSlot,
        uint packedFx,
        bool ambientRtl,
        WebGpuGlyphCache glyphs,
        uint currentFrame)
    {
        ElementNode* node = packet.Nodes + nodeIndex;
        if (node->TextUtf8Length == 0 || packet.Utf8Bytes == null ||
            (ulong)node->TextUtf8Offset + node->TextUtf8Length > packet.Utf8ByteCount)
        {
            return false;
        }

        ReadOnlySpan<byte> utf8 = new(packet.Utf8Bytes + node->TextUtf8Offset, (int)node->TextUtf8Length);
        float osScale = packet.OsTextScale > 0f && float.IsFinite(packet.OsTextScale) ? packet.OsTextScale : 1f;
        bool hasExt = WebGpuTextMeasure.TryGetNodeExt(in packet, nodeIndex, out NodeExt ext);
        float textScale = hasExt && ext.IgnoreTextScale ? 1f : osScale;

        float baseFont = (node->Style.FontSize > 0f ? node->Style.FontSize : 14f) * textScale;
        float baseLineH = node->Style.LineHeight > 0f ? node->Style.LineHeight * textScale : baseFont * 1.35f;
        ushort baseWeight = node->Style.FontWeight > 0 ? node->Style.FontWeight : (ushort)400;
        ushort baseFamily = hasExt ? ext.FontFamilyId : (ushort)0;
        float letterSpacing = hasExt && float.IsFinite(ext.LetterSpacingPx) ? ext.LetterSpacingPx : 0f;
        bool noWrap = (node->Style.Flags & StyleFlags.TextNoWrap) != 0;
        bool ellipsis = (node->Style.Flags & StyleFlags.TextEllipsis) != 0 || (hasExt && ext.TextOverflow == TextOverflow.Ellipsis);
        bool fadeOverflow = hasExt && ext.TextOverflow == TextOverflow.Fade;
        bool baseUnderline = hasExt && ext.IsUnderline;
        bool baseStrike = hasExt && ext.IsStrikethrough;
        bool isRtl = WebGpuTextMeasure.ResolveEffectiveTextRtl(in packet, nodeIndex, utf8, ambientRtl);
        bool isPhysicalAlign = packet.NodeLayoutExts != null && nodeIndex < packet.NodeCount && packet.NodeLayoutExts[nodeIndex].IsTextAlignPhysical;
        TextAlign align = hasExt ? ext.TextAlign : TextAlign.Start;
        WebGpuGlyphFlags baseFlags = WebGpuTextMeasure.BuildGlyphFlags(hasExt && ext.IsItalic, hasExt && ext.IsTabularNums, isRtl);

        float fadeRx0 = 0f;
        float fadeRx1 = 0f;
        float fadeBy0 = 0f;
        float fadeBy1 = 0f;
        if (fadeOverflow)
        {
            WebGpuImageFit.MapPhysicalRectForGpu(in world, box.X, box.Y, box.Width, box.Height, dpi, snap: true, useAffine, out float bx, out float by, out float bw, out float bh);
            float fadeSpan = MathF.Min(24f * dpi, bw * 0.25f);
            if (isRtl)
            {
                fadeRx0 = bx + fadeSpan;
                fadeRx1 = bx;
            }
            else
            {
                fadeRx0 = bx + bw - fadeSpan;
                fadeRx1 = bx + bw;
            }

            float fadeVSpan = MathF.Min(16f * dpi, bh * 0.25f);
            fadeBy0 = by + bh - fadeVSpan;
            fadeBy1 = by + bh;
        }

        float wrapWidth = !noWrap && box.Width > 0f ? box.Width : float.PositiveInfinity;
        float lineY = box.Y;
        float lineW = 0f;
        int lineTokCount = 0;
        bool genChanged = false;

        if (node->Kind == ElementKind.RichText && hasExt && ext.RichSpanCount > 0 && packet.RichTextSpans != null)
        {
            uint endSpan = Math.Min(ext.RichSpanStart + ext.RichSpanCount, packet.RichTextSpanCount);
            for (uint s = ext.RichSpanStart; s < endSpan; s++)
            {
                RichTextSpan sp = packet.RichTextSpans[s];
                if (sp.ByteStart >= (uint)utf8.Length || sp.ByteLength == 0) continue;
                int sliceLen = (int)Math.Min(sp.ByteLength, (uint)utf8.Length - sp.ByteStart);
                float spFont = sp.FontSize > 0f ? sp.FontSize * textScale : baseFont;
                ushort spWeight = sp.FontWeight > 0 ? sp.FontWeight : baseWeight;
                ushort spFamily = sp.FontFamilyId == RichTextSpan.ForceSystemFontFamilyId
                    ? (ushort)0
                    : (sp.FontFamilyId != 0 ? sp.FontFamilyId : baseFamily);
                float spSpacing = float.IsNaN(sp.LetterSpacingPx) ? letterSpacing : sp.LetterSpacingPx;
                ColorToken spColor = sp.Color.IsVisible ? sp.Color : node->Style.TextColor;
                WebGpuGlyphFlags spFlags = WebGpuTextMeasure.ApplySpanFlags(baseFlags, sp.Flags);
                bool spUnder = (sp.Flags & RichTextSpanFlags.UnderlineSet) != 0 ? (sp.Flags & RichTextSpanFlags.UnderlineValue) != 0 : baseUnderline;
                bool spStrike = (sp.Flags & RichTextSpanFlags.StrikethroughSet) != 0 ? (sp.Flags & RichTextSpanFlags.StrikethroughValue) != 0 : baseStrike;

                if (ProcessSlice(
                    emitter,
                    utf8,
                    (int)sp.ByteStart,
                    sliceLen,
                    spFamily,
                    spFont,
                    spWeight,
                    spSpacing,
                    spColor,
                    spFlags,
                    spUnder,
                    spStrike,
                    in box,
                    baseLineH,
                    wrapWidth,
                    ellipsis,
                    align,
                    isPhysicalAlign,
                    isRtl,
                    in world,
                    useAffine,
                    dpi,
                    clipX,
                    clipY,
                    clipW,
                    clipH,
                    roundedClipSlot,
                    packedFx,
                    fadeRx0,
                    fadeRx1,
                    fadeBy0,
                    fadeBy1,
                    glyphs,
                    currentFrame,
                    ref lineY,
                    ref lineW,
                    ref lineTokCount))
                {
                    genChanged = true;
                }
            }
        }
        else
        {
            if (ProcessSlice(
                emitter,
                utf8,
                0,
                utf8.Length,
                baseFamily,
                baseFont,
                baseWeight,
                letterSpacing,
                node->Style.TextColor,
                baseFlags,
                baseUnderline,
                baseStrike,
                in box,
                baseLineH,
                wrapWidth,
                ellipsis,
                align,
                isPhysicalAlign,
                isRtl,
                in world,
                useAffine,
                dpi,
                clipX,
                clipY,
                clipW,
                clipH,
                roundedClipSlot,
                packedFx,
                fadeRx0,
                fadeRx1,
                fadeBy0,
                fadeBy1,
                glyphs,
                currentFrame,
                ref lineY,
                ref lineW,
                ref lineTokCount))
            {
                genChanged = true;
            }
        }

        if (lineTokCount > 0)
        {
            if (FlushLine(
                emitter,
                utf8,
                lineTokCount,
                lineW,
                lineY,
                baseLineH,
                in box,
                ellipsis,
                align,
                isPhysicalAlign,
                isRtl,
                in world,
                useAffine,
                dpi,
                clipX,
                clipY,
                clipW,
                clipH,
                roundedClipSlot,
                packedFx,
                fadeRx0,
                fadeRx1,
                fadeBy0,
                fadeBy1,
                glyphs,
                currentFrame))
            {
                genChanged = true;
            }
        }

        return genChanged;
    }

    /// <summary>
    /// Emits a single monochrome <see cref="ElementKind.Icon"/> quad rasterized into <c>binding(2)</c>
    /// (<c>r8unorm</c>) and tinted in O(1) via <see cref="Style.TextColor"/>.
    /// </summary>
    public bool EmitIconNode(
        WebGpuInstanceEmitter emitter,
        in FramePacket packet,
        uint nodeIndex,
        float px,
        float py,
        float pw,
        float ph,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        uint roundedClipSlot,
        uint packedFx,
        WebGpuGlyphCache glyphs,
        uint currentFrame)
    {
        ElementNode* node = packet.Nodes + nodeIndex;
        if (pw <= 0f || ph <= 0f) return false;

        ReadOnlySpan<byte> customPath = ReadOnlySpan<byte>.Empty;
        RaviaIcon iconId = RaviaIcon.None;
        if (node->TextUtf8Length > 0 && packet.Utf8Bytes != null &&
            (ulong)node->TextUtf8Offset + node->TextUtf8Length <= packet.Utf8ByteCount)
        {
            customPath = new ReadOnlySpan<byte>(packet.Utf8Bytes + node->TextUtf8Offset, (int)node->TextUtf8Length);
        }
        else
        {
            iconId = node->IconId;
        }

        float viewBox = node->Style.FontSize > 0f ? node->Style.FontSize : 24f;
        float strokeWidth = node->Style.LineHeight;
        if (!glyphs.TryGetOrRasterizeIcon(iconId, customPath, viewBox, strokeWidth, pw, ph, currentFrame, out WebGpuGlyphEntry entry, out bool genChanged))
        {
            return false;
        }

        glyphs.ComputeUv(in entry, out float u0, out float v0, out float u1, out float v1);
        emitter.EmitNonStandaloneInstance(new WebGpuPrimitiveInstance
        {
            RectX = px,
            RectY = py,
            RectWidth = pw,
            RectHeight = ph,
            RadiiOrUv0 = u0,
            RadiiOrUv1 = v0,
            RadiiOrUv2 = u1,
            RadiiOrUv3 = v1,
            ClipX = clipX,
            ClipY = clipY,
            ClipWidth = clipW,
            ClipHeight = clipH,
            PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                WebGpuPrimitiveInstance.KindGlyph,
                WebGpuInstanceEmitter.PaletteSlot(node->Style.TextColor),
                WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                tierOrGradSlot: 0u,
                roundedClipSlot: roundedClipSlot),
            PackedFillColor = node->Style.TextColor.LiteralRgba8,
            PackedBorderColor = 0u,
            PackedEffects = packedFx,
        });
        emitter.RecordIconEmitted();
        return genChanged;
    }

    private bool ProcessSlice(
        WebGpuInstanceEmitter emitter,
        ReadOnlySpan<byte> fullUtf8,
        int sliceOffset,
        int sliceLen,
        ushort familyId,
        float fontSize,
        ushort fontWeight,
        float letterSpacing,
        ColorToken color,
        WebGpuGlyphFlags baseFlags,
        bool isUnderline,
        bool isStrike,
        in LayoutBox box,
        float lineHeight,
        float wrapWidth,
        bool ellipsis,
        TextAlign align,
        bool isPhysicalAlign,
        bool isRtl,
        in Transform2D world,
        bool useAffine,
        float dpi,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        uint roundedClipSlot,
        uint packedFx,
        float fadeRx0,
        float fadeRx1,
        float fadeBy0,
        float fadeBy1,
        WebGpuGlyphCache glyphs,
        uint currentFrame,
        ref float lineY,
        ref float lineW,
        ref int lineTokCount)
    {
        bool genChanged = false;
        ReadOnlySpan<byte> slice = fullUtf8.Slice(sliceOffset, sliceLen);
        int cursor = 0;
        bool atWordStart = true;
        while (cursor < slice.Length)
        {
            int tokStartPos = cursor;
            WebGpuTextToken tok = WebGpuTextMeasure.NextToken(slice, ref cursor);
            if (tok.IsNewline)
            {
                if (FlushLine(
                    emitter, fullUtf8, lineTokCount, lineW, lineY, lineHeight, in box, ellipsis, align, isPhysicalAlign, isRtl,
                    in world, useAffine, dpi, clipX, clipY, clipW, clipH, roundedClipSlot, packedFx,
                    fadeRx0, fadeRx1, fadeBy0, fadeBy1, glyphs, currentFrame))
                {
                    genChanged = true;
                }

                lineTokCount = 0;
                lineW = 0f;
                lineY += lineHeight;
                atWordStart = true;
                continue;
            }

            WebGpuGlyphFlags tokFlags = tok.IsColorEmoji ? (baseFlags | WebGpuGlyphFlags.ColorEmoji) : baseFlags;
            if (!tok.IsWhitespace && atWordStart && lineTokCount > 0 && float.IsFinite(wrapWidth) && !tok.IsColorEmoji && !tok.IsComplexRun && WebGpuTextMeasure.IsWordWrapCandidate(slice.Slice(tok.Start, tok.Length)))
            {
                float wordW = MeasureWordAdvanceForEmit(slice, tokStartPos, familyId, fontSize, fontWeight, letterSpacing, baseFlags, dpi, glyphs, currentFrame, ref genChanged);
                if (lineW + wordW > wrapWidth + WebGpuTextMeasure.WrapEpsilon && wordW <= wrapWidth + WebGpuTextMeasure.WrapEpsilon)
                {
                    if (FlushLine(
                        emitter, fullUtf8, lineTokCount, lineW, lineY, lineHeight, in box, ellipsis: false, align, isPhysicalAlign, isRtl,
                        in world, useAffine, dpi, clipX, clipY, clipW, clipH, roundedClipSlot, packedFx,
                        fadeRx0, fadeRx1, fadeBy0, fadeBy1, glyphs, currentFrame))
                    {
                        genChanged = true;
                    }

                    lineTokCount = 0;
                    lineW = 0f;
                    lineY += lineHeight;
                }
            }

            atWordStart = tok.IsWhitespace;

            float adv;
            if (tok.IsWhitespace)
            {
                adv = (tok.Length == 1 && slice[tok.Start] == (byte)'\t' ? fontSize * 1.6f : fontSize * 0.32f) + letterSpacing;
            }
            else if (glyphs.TryGetOrRasterizeCluster(slice.Slice(tok.Start, tok.Length), familyId, fontSize, fontWeight, tokFlags, dpi, currentFrame, out WebGpuGlyphEntry ge, out bool changed))
            {
                if (changed) genChanged = true;
                adv = MathF.Max(0f, ge.AdvancePx) + letterSpacing;
            }
            else
            {
                adv = (fontSize * 0.56f) + letterSpacing;
            }

            if (lineTokCount > 0 && !tok.IsWhitespace && lineW + adv > wrapWidth + WebGpuTextMeasure.WrapEpsilon)
            {
                if (FlushLine(
                    emitter, fullUtf8, lineTokCount, lineW, lineY, lineHeight, in box, ellipsis: false, align, isPhysicalAlign, isRtl,
                    in world, useAffine, dpi, clipX, clipY, clipW, clipH, roundedClipSlot, packedFx,
                    fadeRx0, fadeRx1, fadeBy0, fadeBy1, glyphs, currentFrame))
                {
                    genChanged = true;
                }

                lineTokCount = 0;
                lineW = 0f;
                lineY += lineHeight;
            }

            if (lineTokCount == _lineTokens.Length)
            {
                Array.Resize(ref _lineTokens, _lineTokens.Length * 2);
            }

            _lineTokens[lineTokCount++] = new LineToken
            {
                ByteStart = sliceOffset + tok.Start,
                ByteLength = tok.Length,
                AdvanceLogical = adv,
                FontSize = fontSize,
                FontWeight = fontWeight,
                FontFamilyId = familyId,
                Color = color,
                Flags = tokFlags,
                IsWhitespace = tok.IsWhitespace,
                IsUnderline = isUnderline,
                IsStrikethrough = isStrike,
            };
            lineW += adv;
        }

        return genChanged;
    }

    private bool FlushLine(
        WebGpuInstanceEmitter emitter,
        ReadOnlySpan<byte> fullUtf8,
        int tokenCount,
        float lineWidth,
        float lineY,
        float lineHeight,
        in LayoutBox box,
        bool ellipsis,
        TextAlign align,
        bool isPhysicalAlign,
        bool isRtl,
        in Transform2D world,
        bool useAffine,
        float dpi,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        uint roundedClipSlot,
        uint packedFx,
        float fadeRx0,
        float fadeRx1,
        float fadeBy0,
        float fadeBy1,
        WebGpuGlyphCache glyphs,
        uint currentFrame)
    {
        if (tokenCount <= 0) return false;
        bool genChanged = false;

        bool truncated = ellipsis && box.Width > 0f && lineWidth > box.Width;
        int emitCount = tokenCount;
        float effectiveLineW = lineWidth;
        float ellipsisW = 0f;

        if (truncated)
        {
            ref readonly LineToken first = ref _lineTokens[0];
            if (glyphs.TryGetOrRasterizeCluster("…"u8, first.FontFamilyId, first.FontSize, first.FontWeight, first.Flags & ~WebGpuGlyphFlags.ColorEmoji, dpi, currentFrame, out WebGpuGlyphEntry ellEntry, out bool ch))
            {
                if (ch) genChanged = true;
                ellipsisW = ellEntry.AdvancePx;
            }
            else
            {
                ellipsisW = first.FontSize * 0.8f;
            }

            float budget = MathF.Max(0f, box.Width - ellipsisW);
            float acc = 0f;
            emitCount = 0;
            while (emitCount < tokenCount && acc + _lineTokens[emitCount].AdvanceLogical <= budget)
            {
                acc += _lineTokens[emitCount].AdvanceLogical;
                emitCount++;
            }

            effectiveLineW = acc + ellipsisW;
        }

        // Gate fade params on actual horizontal/vertical overflow so non-overflowing lines stay crisp.
        bool hOverflow = box.Width > 0f && lineWidth > box.Width + 0.5f;
        bool vOverflow = box.Height > 0f && (box.ContentHeight > box.Height + 0.5f || lineY + lineHeight > box.Y + box.Height + 0.5f);
        float effFadeRx0 = hOverflow ? fadeRx0 : 0f;
        float effFadeRx1 = hOverflow ? fadeRx1 : 0f;
        float effFadeBy0 = vOverflow ? fadeBy0 : 0f;
        float effFadeBy1 = vOverflow ? fadeBy1 : 0f;

        // Resolve horizontal start X respecting logical vs physical TextAlign and RTL.
        TextAlign effectiveAlign = align;
        if (isRtl && !isPhysicalAlign)
        {
            effectiveAlign = align switch
            {
                TextAlign.Start => TextAlign.End,
                TextAlign.End => TextAlign.Start,
                _ => TextAlign.Center,
            };
        }

        float startX = effectiveAlign switch
        {
            TextAlign.Center => box.X + MathF.Max(0f, (box.Width - effectiveLineW) * 0.5f),
            TextAlign.End => box.X + MathF.Max(0f, box.Width - effectiveLineW),
            _ => box.X,
        };

        float penX = startX;
        float baselineY = lineY + (lineHeight * 0.78f);

        // On RTL truncated lines, emit the ellipsis on the visual left before reversed tokens.
        if (truncated && isRtl)
        {
            ref readonly LineToken refTok = ref _lineTokens[0];
            if (glyphs.TryGetOrRasterizeCluster("…"u8, refTok.FontFamilyId, refTok.FontSize, refTok.FontWeight, refTok.Flags & ~WebGpuGlyphFlags.ColorEmoji, dpi, currentFrame, out WebGpuGlyphEntry ellEntry, out bool ch))
            {
                if (ch) genChanged = true;
                EmitGlyphQuad(
                    emitter, glyphs, in ellEntry, penX, baselineY, refTok.Color, in world, useAffine, dpi,
                    clipX, clipY, clipW, clipH, roundedClipSlot, packedFx, effFadeRx0, effFadeRx1, effFadeBy0, effFadeBy1);
            }

            penX += ellipsisW;
        }

        // On RTL lines, reverse visual token order so visual reading flows right-to-left cleanly.
        for (int idx = 0; idx < emitCount; idx++)
        {
            int ti = isRtl ? (emitCount - 1 - idx) : idx;
            ref readonly LineToken t = ref _lineTokens[ti];

            if (!t.IsWhitespace)
            {
                ReadOnlySpan<byte> tokUtf8 = fullUtf8.Slice(t.ByteStart, t.ByteLength);
                if (glyphs.TryGetOrRasterizeCluster(tokUtf8, t.FontFamilyId, t.FontSize, t.FontWeight, t.Flags, dpi, currentFrame, out WebGpuGlyphEntry entry, out bool changed))
                {
                    if (changed) genChanged = true;
                    EmitGlyphQuad(
                        emitter, glyphs, in entry, penX, baselineY, t.Color, in world, useAffine, dpi,
                        clipX, clipY, clipW, clipH, roundedClipSlot, packedFx, effFadeRx0, effFadeRx1, effFadeBy0, effFadeBy1);
                }
            }

            if (t.IsUnderline || t.IsStrikethrough)
            {
                EmitDecorations(emitter, penX, t.AdvanceLogical, baselineY, t.FontSize, t.Color, t.IsUnderline, t.IsStrikethrough, in world, useAffine, dpi, clipX, clipY, clipW, clipH, roundedClipSlot, packedFx);
            }

            penX += t.AdvanceLogical;
        }

        if (truncated && !isRtl)
        {
            ref readonly LineToken refTok = ref _lineTokens[0];
            if (glyphs.TryGetOrRasterizeCluster("…"u8, refTok.FontFamilyId, refTok.FontSize, refTok.FontWeight, refTok.Flags & ~WebGpuGlyphFlags.ColorEmoji, dpi, currentFrame, out WebGpuGlyphEntry ellEntry, out bool ch))
            {
                if (ch) genChanged = true;
                EmitGlyphQuad(
                    emitter, glyphs, in ellEntry, penX, baselineY, refTok.Color, in world, useAffine, dpi,
                    clipX, clipY, clipW, clipH, roundedClipSlot, packedFx, effFadeRx0, effFadeRx1, effFadeBy0, effFadeBy1);
            }
        }

        return genChanged;
    }

    private static void EmitGlyphQuad(
        WebGpuInstanceEmitter emitter,
        WebGpuGlyphCache glyphs,
        in WebGpuGlyphEntry entry,
        float penXLogical,
        float baselineYLogical,
        ColorToken color,
        in Transform2D world,
        bool useAffine,
        float dpi,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        uint roundedClipSlot,
        uint packedFx,
        float fadeRx0,
        float fadeRx1,
        float fadeBy0,
        float fadeBy1)
    {
        if (entry.WidthPx == 0 || entry.HeightPx == 0) return;
        float invDpi = 1f / dpi;
        float gx = penXLogical + (entry.BearingX * invDpi);
        float gy = baselineYLogical - (entry.BearingY * invDpi);
        float gw = entry.WidthPx * invDpi;
        float gh = entry.HeightPx * invDpi;

        WebGpuImageFit.MapPhysicalRectForGpu(in world, gx, gy, gw, gh, dpi, snap: true, useAffine, out float px, out float py, out float pw, out float ph);
        glyphs.ComputeUv(in entry, out float u0, out float v0, out float u1, out float v1);

        uint tier = entry.IsColorEmoji ? 1u : 0u;
        emitter.EmitNonStandaloneInstance(new WebGpuPrimitiveInstance
        {
            RectX = px,
            RectY = py,
            RectWidth = pw,
            RectHeight = ph,
            RadiiOrUv0 = u0,
            RadiiOrUv1 = v0,
            RadiiOrUv2 = u1,
            RadiiOrUv3 = v1,
            ClipX = clipX,
            ClipY = clipY,
            ClipWidth = clipW,
            ClipHeight = clipH,
            Param0 = fadeRx0,
            Param1 = fadeRx1,
            Param2 = fadeBy0,
            Param3 = fadeBy1,
            PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                WebGpuPrimitiveInstance.KindGlyph,
                WebGpuInstanceEmitter.PaletteSlot(color),
                WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                tierOrGradSlot: tier,
                roundedClipSlot: roundedClipSlot),
            PackedFillColor = color.LiteralRgba8,
            PackedBorderColor = 0u,
            PackedEffects = packedFx,
        });

        if (entry.IsColorEmoji)
        {
            emitter.RecordColorEmojiEmitted();
        }
        else
        {
            emitter.RecordGlyphEmitted();
        }
    }

    private static void EmitDecorations(
        WebGpuInstanceEmitter emitter,
        float penX,
        float adv,
        float baselineY,
        float fontSize,
        ColorToken color,
        bool underline,
        bool strike,
        in Transform2D world,
        bool useAffine,
        float dpi,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        uint roundedClipSlot,
        uint packedFx)
    {
        float thicknessLogical = MathF.Max(1f / dpi, MathF.Round(MathF.Max(1f, fontSize * 0.07f) * dpi) / dpi);
        if (underline)
        {
            WebGpuImageFit.MapPhysicalRectForGpu(in world, penX, baselineY + (fontSize * 0.12f), adv, thicknessLogical, dpi, snap: true, useAffine, out float lx, out float ly, out float lw, out float lh);
            EmitLineQuad(emitter, lx, ly, lw, MathF.Max(1f, lh), color, clipX, clipY, clipW, clipH, roundedClipSlot, packedFx);
        }

        if (strike)
        {
            WebGpuImageFit.MapPhysicalRectForGpu(in world, penX, baselineY - (fontSize * 0.30f), adv, thicknessLogical, dpi, snap: true, useAffine, out float lx, out float ly, out float lw, out float lh);
            EmitLineQuad(emitter, lx, ly, lw, MathF.Max(1f, lh), color, clipX, clipY, clipW, clipH, roundedClipSlot, packedFx);
        }
    }

    private static void EmitLineQuad(
        WebGpuInstanceEmitter emitter,
        float px, float py, float pw, float ph,
        ColorToken color,
        float clipX, float clipY, float clipW, float clipH,
        uint roundedClipSlot,
        uint packedFx)
    {
        emitter.EmitNonStandaloneInstance(new WebGpuPrimitiveInstance
        {
            RectX = px,
            RectY = py,
            RectWidth = pw,
            RectHeight = ph,
            ClipX = clipX,
            ClipY = clipY,
            ClipWidth = clipW,
            ClipHeight = clipH,
            PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                WebGpuPrimitiveInstance.KindQuad,
                WebGpuInstanceEmitter.PaletteSlot(color),
                WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                tierOrGradSlot: 0u,
                roundedClipSlot: roundedClipSlot),
            PackedFillColor = color.LiteralRgba8,
            PackedBorderColor = 0u,
            PackedEffects = packedFx,
        });
    }

    private static float MeasureWordAdvanceForEmit(
        ReadOnlySpan<byte> slice,
        int wordStart,
        ushort familyId,
        float fontSize,
        ushort fontWeight,
        float letterSpacing,
        WebGpuGlyphFlags baseFlags,
        float dpi,
        WebGpuGlyphCache glyphs,
        uint currentFrame,
        ref bool genChanged)
    {
        float sum = 0f;
        int probe = wordStart;
        while (probe < slice.Length)
        {
            WebGpuTextToken t = WebGpuTextMeasure.NextToken(slice, ref probe);
            if (t.IsNewline || t.IsWhitespace || t.IsColorEmoji || t.IsComplexRun)
            {
                break;
            }

            ReadOnlySpan<byte> tokUtf8 = slice.Slice(t.Start, t.Length);
            if (!WebGpuTextMeasure.IsWordWrapCandidate(tokUtf8))
            {
                break;
            }

            if (glyphs.TryGetOrRasterizeCluster(tokUtf8, familyId, fontSize, fontWeight, baseFlags, dpi, currentFrame, out WebGpuGlyphEntry ge, out bool changed))
            {
                if (changed) genChanged = true;
                sum += MathF.Max(0f, ge.AdvancePx) + letterSpacing;
            }
            else
            {
                sum += (fontSize * 0.56f) + letterSpacing;
            }
        }

        return sum;
    }
}
