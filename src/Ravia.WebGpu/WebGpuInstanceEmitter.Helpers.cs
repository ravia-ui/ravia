namespace Ravia.WebGpu;

public sealed unsafe partial class WebGpuInstanceEmitter
{
    private uint ResolveTransformFx(in Transform2D world, out bool useAffine)
    {
        if (WebGpuImageFit.IsShearedOrFlipped(in world) && _affineCount < FrameExtrasUniform.MaxAffines)
        {
            int slot = _affineCount++;
            _frameExtras.SetAffine(slot, world.A, world.B, world.C, world.D);
            useAffine = true;
            return WebGpuPrimitiveInstance.PackAffineEffects(world.Opacity, (uint)(slot + 1));
        }

        useAffine = false;
        return WebGpuPrimitiveInstance.PackEffects(world.Opacity, world.RotationRadians);
    }

    private uint RegisterGradient(in GradientSpec spec)
    {
        if (!spec.IsActive || _gradientCount >= FrameExtrasUniform.MaxGradients)
        {
            return 0u;
        }

        int slot = _gradientCount++;
        uint pal0 = spec.Stop0.IsLiteral ? 0xFFu : (uint)(spec.Stop0.PaletteIndex & 0xFFu);
        uint pal1 = spec.Stop1.IsLiteral ? 0xFFu : (uint)(spec.Stop1.PaletteIndex & 0xFFu);
        uint pal2 = spec.Stop2.IsLiteral ? 0xFFu : (uint)(spec.Stop2.PaletteIndex & 0xFFu);
        uint meta = pal0 |
                    (pal1 << 8) |
                    (pal2 << 16) |
                    (((uint)spec.Kind & 0x0Fu) << 24) |
                    (((uint)spec.StopCount & 0x0Fu) << 28);

        float gx = spec.Kind == GradientKind.Linear ? MathF.Sin(spec.Param0) : spec.Param0;
        float gy = spec.Kind == GradientKind.Linear ? -MathF.Cos(spec.Param0) : spec.Param1;

        var entry = new GpuGradientEntry
        {
            PackedMeta = meta,
            Literal0 = spec.Stop0.LiteralRgba8,
            Literal1 = spec.Stop1.LiteralRgba8,
            Literal2 = spec.Stop2.LiteralRgba8,
            GeomX = gx,
            GeomY = gy,
            GeomZ = spec.Param2,
            GeomW = spec.Param3,
            Pos0 = spec.Stop0PosU16 / 65535f,
            Pos1 = spec.Stop1PosU16 / 65535f,
            Pos2 = spec.Stop2PosU16 / 65535f,
        };
        _frameExtras.SetGradient(slot, in entry);
        return (uint)(slot + 1);
    }

    private void EmitInstance(in WebGpuPrimitiveInstance inst, uint standaloneImageId)
    {
        if (_instanceCount == _instances.Length)
        {
            Array.Resize(ref _instances, _instances.Length * 2);
        }

        uint instIdx = (uint)_instanceCount;
        _instances[_instanceCount++] = inst;

        if (_batchCount > 0 && _batches[_batchCount - 1].StandaloneImageId == standaloneImageId)
        {
            _batches[_batchCount - 1].InstanceCount++;
        }
        else
        {
            if (_batchCount == _batches.Length)
            {
                Array.Resize(ref _batches, _batches.Length * 2);
            }

            _batches[_batchCount++] = new WebGpuDrawBatch(instIdx, 1u, standaloneImageId);
        }

        if (_usesExtendedCommands)
        {
            WebGpuRenderCommandKind cmdKind = standaloneImageId == 0u
                ? WebGpuRenderCommandKind.PrimaryPrimitives
                : WebGpuRenderCommandKind.StandaloneImage;
            PushRenderCommand(cmdKind, instIdx, 1u, standaloneImageId);
        }
    }

    /// <summary>
    /// Resolves O(1) theme-palette-preserving degraded background when a <c>BackdropFilter</c>
    /// degrades under <see cref="FramePacketFlags.ReducedTransparency"/>,
    /// <see cref="FramePacketFlags.HighContrast"/>, or <see cref="NodeEffectFlags.BackdropFallbackSolid"/>
    /// (matches <c>emit_m6c.rs</c> under reduced transparency and <c>software/effects.rs</c> 100% opaque boost under high contrast).
    /// </summary>
    internal static ColorToken ResolveDegradedBackdropBackground(
        in NodeEffectExt fx,
        ColorToken baseBg,
        bool useSurfaceFallback = false,
        bool highContrast = false)
    {
        ColorToken resolved;
        if (fx.BackdropFallbackColor.IsVisible)
        {
            resolved = fx.BackdropFallbackColor;
        }
        else if (!baseBg.IsVisible)
        {
            resolved = ColorToken.FromTheme(useSurfaceFallback ? ThemeColorId.Surface : ThemeColorId.SurfaceElevated);
        }
        else if (baseBg.IsLiteral)
        {
            uint curA = baseBg.LiteralRgba8 & 0xFFu;
            uint boostedA = Math.Max(curA, ReducedTransparencyMinAlphaU8);
            resolved = ColorToken.FromHexRgba((baseBg.LiteralRgba8 & 0xFFFF_FF00u) | boostedA);
        }
        else if ((baseBg.LiteralRgba8 & ColorToken.ThemeAlphaScaleFlag) != 0u)
        {
            uint curA = baseBg.LiteralRgba8 & ColorToken.ThemeAlphaMask;
            byte boostedA = (byte)Math.Max(curA, ReducedTransparencyMinAlphaU8);
            resolved = ColorToken.FromThemeSlot(baseBg.PaletteIndex, boostedA);
        }
        else
        {
            resolved = baseBg;
        }

        return highContrast ? ForceTokenOpaque(resolved) : resolved;
    }

    private static ColorToken ForceTokenOpaque(ColorToken token)
    {
        if (token.IsLiteral)
        {
            return ColorToken.FromHexRgba((token.LiteralRgba8 & 0xFFFF_FF00u) | 0xFFu);
        }

        if ((token.LiteralRgba8 & ColorToken.ThemeAlphaScaleFlag) != 0u)
        {
            return ColorToken.FromThemeSlot(token.PaletteIndex, 255);
        }

        return token;
    }

    private static void ResolveBordersPx(
        in FramePacket packet,
        uint nodeIndex,
        float uniformBorderWidth,
        bool borderVisible,
        float dpi,
        out float topPx,
        out float rightPx,
        out float bottomPx,
        out float leftPx,
        out bool hasBorder,
        out bool isAsymmetric,
        ref bool isRtl)
    {
        float t = uniformBorderWidth;
        float r = uniformBorderWidth;
        float b = uniformBorderWidth;
        float l = uniformBorderWidth;

        if (packet.NodeLayoutExts != null && nodeIndex < packet.NodeCount)
        {
            ref readonly NodeLayoutExt layoutExt = ref packet.NodeLayoutExts[nodeIndex];
            TextDirection dir = layoutExt.TextDirection;
            if (dir == TextDirection.Rtl) isRtl = true;
            else if (dir == TextDirection.Ltr) isRtl = false;

            if (layoutExt.HasPerSideBorders)
            {
                layoutExt.ResolveBorderWidths(uniformBorderWidth, out t, out r, out b, out l);
            }
        }

        if (!borderVisible)
        {
            topPx = rightPx = bottomPx = leftPx = 0f;
            hasBorder = false;
            isAsymmetric = false;
            return;
        }

        topPx = t > 0f ? MathF.Max(1f, MathF.Round(t * dpi)) : 0f;
        rightPx = r > 0f ? MathF.Max(1f, MathF.Round(r * dpi)) : 0f;
        bottomPx = b > 0f ? MathF.Max(1f, MathF.Round(b * dpi)) : 0f;
        leftPx = l > 0f ? MathF.Max(1f, MathF.Round(l * dpi)) : 0f;
        hasBorder = topPx > 0f || rightPx > 0f || bottomPx > 0f || leftPx > 0f;
        isAsymmetric = hasBorder && !(topPx == rightPx && rightPx == bottomPx && bottomPx == leftPx);
    }

    /// <summary>
    /// Global-edge HiDPI physical pixel snapping (<c>physRight - physLeft</c>) guaranteeing zero 1px seams
    /// across fractional DPI scales (1.25×, 1.5×, 2.0×).
    /// </summary>
    public static void SnapBox(
        float x,
        float y,
        float width,
        float height,
        float dpiScale,
        bool snap,
        out float physX,
        out float physY,
        out float physWidth,
        out float physHeight)
    {
        if (!snap)
        {
            physX = x * dpiScale;
            physY = y * dpiScale;
            physWidth = MathF.Max(0f, width * dpiScale);
            physHeight = MathF.Max(0f, height * dpiScale);
            return;
        }

        float left = MathF.Round(x * dpiScale);
        float top = MathF.Round(y * dpiScale);
        float right = MathF.Round((x + width) * dpiScale);
        float bottom = MathF.Round((y + height) * dpiScale);
        physX = left;
        physY = top;
        physWidth = MathF.Max(0f, right - left);
        physHeight = MathF.Max(0f, bottom - top);
    }

    /// <summary>Returns the 7-bit palette slot (<c>0..63</c>) or <see cref="WebGpuPrimitiveInstance.LiteralPaletteSentinel"/> (<c>0x7F</c>).</summary>
    internal static uint PaletteSlot(ColorToken token) =>
        token.IsLiteral ? WebGpuPrimitiveInstance.LiteralPaletteSentinel : (uint)(token.PaletteIndex & 0x7Fu);

    private static uint ReplacePackedOpacity(uint packedFx, float opacity)
    {
        float clamped = float.IsFinite(opacity) ? Math.Clamp(opacity, 0f, 1f) : 1f;
        uint invOpacity = (uint)MathF.Round((1f - clamped) * 65535f);
        return (packedFx & 0xFFFF_0000u) | (invOpacity & 0xFFFFu);
    }

    private static void IntersectClip(
        float ax, float ay, float aw, float ah,
        float bx, float by, float bw, float bh,
        out float ox, out float oy, out float ow, out float oh)
    {
        float x0 = MathF.Max(ax, bx);
        float y0 = MathF.Max(ay, by);
        float x1 = MathF.Min(ax + aw, bx + bw);
        float y1 = MathF.Min(ay + ah, by + bh);
        ox = x0;
        oy = y0;
        ow = MathF.Max(0f, x1 - x0);
        oh = MathF.Max(0f, y1 - y0);
    }

    private static void ComputeInnerRadiiPerSide(
        float rTL, float rTR, float rBR, float rBL,
        float bTop, float bRight, float bBottom, float bLeft,
        out float irTL, out float irTR, out float irBR, out float irBL)
    {
        irTL = MathF.Max(0f, rTL - MathF.Min(bLeft, bTop));
        irTR = MathF.Max(0f, rTR - MathF.Min(bRight, bTop));
        irBR = MathF.Max(0f, rBR - MathF.Min(bRight, bBottom));
        irBL = MathF.Max(0f, rBL - MathF.Min(bLeft, bBottom));
    }

    private static void ComputeInverseLinearMatrix(
        in Transform2D world,
        bool useAffine,
        out float invA,
        out float invB,
        out float invC,
        out float invD)
    {
        if (useAffine)
        {
            float det = (world.A * world.D) - (world.B * world.C);
            if (MathF.Abs(det) <= 1e-8f)
            {
                invA = 1f;
                invB = 0f;
                invC = 0f;
                invD = 1f;
                return;
            }

            float invDet = 1f / det;
            invA = world.D * invDet;
            invB = -world.B * invDet;
            invC = -world.C * invDet;
            invD = world.A * invDet;
            return;
        }

        (float sinR, float cosR) = MathF.SinCos(world.RotationRadians);
        invA = cosR;
        invB = sinR;
        invC = -sinR;
        invD = cosR;
    }

    private static float ComputeMinAxisScale(in Transform2D world)
    {
        float sx = MathF.Sqrt((world.A * world.A) + (world.C * world.C));
        float sy = MathF.Sqrt((world.B * world.B) + (world.D * world.D));
        return MathF.Max(MathF.Min(sx, sy), 1e-3f);
    }

    private static void ComputePhysicalAabb(
        in Transform2D world,
        in LayoutBox box,
        float dpi,
        float px,
        float py,
        float pw,
        float ph,
        out float minX,
        out float minY,
        out float maxX,
        out float maxY)
    {
        if (world.IsAxisAligned)
        {
            minX = px;
            minY = py;
            maxX = px + pw;
            maxY = py + ph;
            return;
        }

        world.TransformPoint(box.X, box.Y, out float x0, out float y0);
        world.TransformPoint(box.X + box.Width, box.Y, out float x1, out float y1);
        world.TransformPoint(box.X + box.Width, box.Y + box.Height, out float x2, out float y2);
        world.TransformPoint(box.X, box.Y + box.Height, out float x3, out float y3);
        minX = MathF.Min(MathF.Min(x0, x1), MathF.Min(x2, x3)) * dpi;
        minY = MathF.Min(MathF.Min(y0, y1), MathF.Min(y2, y3)) * dpi;
        maxX = MathF.Max(MathF.Max(x0, x1), MathF.Max(x2, x3)) * dpi;
        maxY = MathF.Max(MathF.Max(y0, y1), MathF.Max(y2, y3)) * dpi;
    }

    private void EmitNodeRipples(
        in FramePacket packet, uint nodeIndex, in LayoutBox box, in Transform2D world,
        float px, float py, float pw, float ph, float rTL, float rTR, float rBR, float rBL,
        float dpi, bool useAffine, float clipX, float clipY, float clipW, float clipH, uint parentRoundedClipSlot)
    {
        uint rippleRoundedClip = parentRoundedClipSlot;
        bool registeredRippleClip = false;
        float rClipX = clipX, rClipY = clipY, rClipW = clipW, rClipH = clipH;
        if (world.IsAxisAligned) IntersectClip(clipX, clipY, clipW, clipH, px, py, pw, ph, out rClipX, out rClipY, out rClipW, out rClipH);
        if (rClipW <= 0f || rClipH <= 0f) return;

        float scaleForRadius = useAffine ? dpi : dpi * MathF.Min(world.ScaleX, world.ScaleY);
        for (uint i = 0; i < packet.RippleCount; i++)
        {
            RippleEffect r = packet.Ripples[i];
            if (r.TargetNodeIndex != nodeIndex || !r.Color.IsVisible) continue;
            float combinedOpacity = (float.IsFinite(r.Alpha) ? Math.Clamp(r.Alpha, 0f, 1f) : 0f) * world.Opacity;
            float radiusPx = float.IsFinite(r.RadiusPt) && r.RadiusPt > 0f ? r.RadiusPt * scaleForRadius : 0f;
            if (combinedOpacity <= 0.001f || radiusPx <= 0.01f) continue;

            if (!registeredRippleClip && (rTL > 0.5f || rTR > 0.5f || rBR > 0.5f || rBL > 0.5f) && _canvasClipCount < CanvasClipUniform.MaxClips)
            {
                if (world.IsAxisAligned)
                {
                    rippleRoundedClip = RegisterRoundedClip(px, py, pw, ph, rTL, rTR, rBR, rBL, in world, parentRoundedClipSlot);
                }
                else
                {
                    world.TransformPoint(box.X + (box.Width * 0.5f), box.Y + (box.Height * 0.5f), out float rcx, out float rcy);
                    float uw = MathF.Max(0f, box.Width * dpi), uh = MathF.Max(0f, box.Height * dpi);
                    ElementNode* targetNode = packet.Nodes + nodeIndex;
                    rippleRoundedClip = RegisterRoundedClip(
                        (rcx * dpi) - (uw * 0.5f), (rcy * dpi) - (uh * 0.5f), uw, uh,
                        targetNode->Style.BorderRadius.TopLeft * dpi, targetNode->Style.BorderRadius.TopRight * dpi,
                        targetNode->Style.BorderRadius.BottomRight * dpi, targetNode->Style.BorderRadius.BottomLeft * dpi,
                        in world, parentRoundedClipSlot);
                }

                registeredRippleClip = true;
            }

            float u = float.IsFinite(r.OriginU) ? Math.Clamp(r.OriginU, 0f, 1f) : 0.5f;
            float v = float.IsFinite(r.OriginV) ? Math.Clamp(r.OriginV, 0f, 1f) : 0.5f;
            world.TransformPoint(box.X + (u * box.Width), box.Y + (v * box.Height), out float gx, out float gy);
            float cxPx = gx * dpi, cyPx = gy * dpi, diamPx = radiusPx * 2f;
            EmitInstance(new WebGpuPrimitiveInstance
            {
                RectX = cxPx - radiusPx,
                RectY = cyPx - radiusPx,
                RectWidth = diamPx,
                RectHeight = diamPx,
                RadiiOrUv0 = radiusPx,
                RadiiOrUv1 = radiusPx,
                RadiiOrUv2 = radiusPx,
                RadiiOrUv3 = radiusPx,
                ClipX = rClipX,
                ClipY = rClipY,
                ClipWidth = rClipW,
                ClipHeight = rClipH,
                PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(WebGpuPrimitiveInstance.KindQuad, PaletteSlot(r.Color), WebGpuPrimitiveInstance.LiteralPaletteSentinel, 0u, rippleRoundedClip),
                PackedFillColor = r.Color.LiteralRgba8,
                PackedEffects = WebGpuPrimitiveInstance.PackEffects(combinedOpacity, 0f),
            }, standaloneImageId: 0u);
            _rippleInstanceCount++;
        }
    }

    private void EmitNodeSelectionHighlights(
        in FramePacket packet, uint nodeIndex, in LayoutBox box, in Transform2D world, bool useAffine, float dpi,
        float clipX, float clipY, float clipW, float clipH, uint roundedClipSlot, uint packedFx, bool ambientRtl,
        WebGpuGlyphCache? glyphs, uint currentFrame, ref bool atlasGenChanged)
    {
        ElementNode* node = packet.Nodes + nodeIndex;
        if (packet.Utf8Bytes == null || node->TextUtf8Length == 0 || (ulong)node->TextUtf8Offset + node->TextUtf8Length > packet.Utf8ByteCount) return;

        ReadOnlySpan<byte> utf8 = new(packet.Utf8Bytes + node->TextUtf8Offset, (int)node->TextUtf8Length);
        float osScale = packet.OsTextScale > 0f && float.IsFinite(packet.OsTextScale) ? packet.OsTextScale : 1f;
        bool hasExt = WebGpuTextMeasure.TryGetNodeExt(in packet, nodeIndex, out NodeExt ext);
        float textScale = hasExt && ext.IgnoreTextScale ? 1f : osScale;
        float fontSize = (node->Style.FontSize > 0f ? node->Style.FontSize : 14f) * textScale;
        float lineHeight = node->Style.LineHeight > 0f ? node->Style.LineHeight * textScale : fontSize * 1.35f;
        ushort fontWeight = node->Style.FontWeight > 0 ? node->Style.FontWeight : (ushort)400;
        ushort fontFamily = hasExt ? ext.FontFamilyId : (ushort)0;
        bool isRtl = WebGpuTextMeasure.ResolveEffectiveTextRtl(in packet, nodeIndex, utf8, ambientRtl);
        bool isPhysicalAlign = packet.NodeLayoutExts != null && nodeIndex < packet.NodeCount && packet.NodeLayoutExts[nodeIndex].IsTextAlignPhysical;
        TextAlign align = hasExt ? ext.TextAlign : TextAlign.Start;
        bool noWrap = (node->Style.Flags & StyleFlags.TextNoWrap) != 0;
        float wrapW = !noWrap && box.Width > 0f ? box.Width : float.PositiveInfinity;
        WebGpuGlyphFlags glyphFlags = WebGpuTextMeasure.BuildGlyphFlags(hasExt && ext.IsItalic, hasExt && ext.IsTabularNums, isRtl);

        for (uint i = 0; i < packet.SelectionHighlightCount; i++)
        {
            SelectionHighlight hl = packet.SelectionHighlights[i];
            if (hl.TargetNodeIndex != nodeIndex || hl.StartByte >= hl.EndByte || !hl.Color.IsVisible) continue;
            int selStart = (int)Math.Min(hl.StartByte, (uint)utf8.Length);
            int selEnd = (int)Math.Min(hl.EndByte, (uint)utf8.Length);
            if (selEnd <= selStart) continue;

            int cursor = 0, lineStart = 0, lineIdx = 0;
            float lineW = 0f;
            while (cursor <= utf8.Length)
            {
                bool atEnd = cursor == utf8.Length;
                int prevCursor = cursor;
                WebGpuTextToken tok = atEnd ? default : WebGpuTextMeasure.NextToken(utf8, ref cursor);
                float tokW = 0f;
                if (!atEnd && !tok.IsNewline && tok.Length > 0)
                {
                    tokW = WebGpuCanvas2DEncoder.MeasureSelectionPrefixAdvance(
                        utf8.Slice(tok.Start, tok.Length), fontFamily, fontSize, fontWeight, glyphFlags, dpi, glyphs, currentFrame, ref atlasGenChanged);
                }

                bool wrapBreak = !atEnd && !tok.IsNewline && lineW > 0f && lineW + tokW > wrapW;
                if (atEnd || tok.IsNewline || wrapBreak)
                {
                    int lineEnd = wrapBreak ? prevCursor : (atEnd ? utf8.Length : tok.Start);
                    EmitLineHighlightRect(
                        utf8, lineStart, lineEnd, lineW, selStart, selEnd, lineIdx, lineHeight, fontSize,
                        fontFamily, fontWeight, glyphFlags, align, isPhysicalAlign, isRtl, hl.Color,
                        in box, in world, useAffine, dpi, clipX, clipY, clipW, clipH, roundedClipSlot, packedFx,
                        glyphs, currentFrame, ref atlasGenChanged);
                    lineIdx++;
                    if (atEnd) break;
                    lineStart = wrapBreak ? prevCursor : cursor;
                    lineW = wrapBreak ? tokW : 0f;
                    continue;
                }

                lineW += tokW;
            }
        }
    }

    private void EmitLineHighlightRect(
        ReadOnlySpan<byte> utf8, int lineStart, int lineEnd, float lineW, int selStart, int selEnd,
        int lineIdx, float lineHeight, float fontSize, ushort fontFamily, ushort fontWeight, WebGpuGlyphFlags glyphFlags,
        TextAlign align, bool isPhysicalAlign, bool isRtl, ColorToken color,
        in LayoutBox box, in Transform2D world, bool useAffine, float dpi,
        float clipX, float clipY, float clipW, float clipH, uint roundedClipSlot, uint packedFx,
        WebGpuGlyphCache? glyphs, uint currentFrame, ref bool atlasGenChanged)
    {
        int ovStart = Math.Max(selStart, lineStart);
        int ovEnd = Math.Min(selEnd, lineEnd);
        if (ovEnd <= ovStart) return;
        float startX = WebGpuCanvas2DEncoder.MeasureSelectionPrefixAdvance(
            utf8.Slice(lineStart, ovStart - lineStart), fontFamily, fontSize, fontWeight, glyphFlags, dpi, glyphs, currentFrame, ref atlasGenChanged);
        float endX = startX + WebGpuCanvas2DEncoder.MeasureSelectionPrefixAdvance(
            utf8.Slice(ovStart, ovEnd - ovStart), fontFamily, fontSize, fontWeight, glyphFlags, dpi, glyphs, currentFrame, ref atlasGenChanged);
        bool rightAligned = align == TextAlign.End ? (!isRtl || isPhysicalAlign) : (align == TextAlign.Start && isRtl && !isPhysicalAlign);
        float alignOff = align == TextAlign.Center
            ? MathF.Max(0f, (box.Width - lineW) * 0.5f)
            : (rightAligned ? MathF.Max(0f, box.Width - lineW) : 0f);
        float hlX = box.X + alignOff + MathF.Min(startX, box.Width);
        float hlY = box.Y + (lineIdx * lineHeight);
        float hlW = MathF.Max(2f, MathF.Min(MathF.Max(endX - startX, 2f), MathF.Max(0f, (box.X + box.Width) - hlX)));
        float hlH = MathF.Max(lineHeight, fontSize);
        WebGpuImageFit.MapPhysicalRectForGpu(in world, hlX, hlY, hlW, hlH, dpi, snap: true, useAffine, out float hx, out float hy, out float hw, out float hh);
        if (hw <= 0f || hh <= 0f) return;

        float rad = 2f * dpi;
        EmitInstance(new WebGpuPrimitiveInstance
        {
            RectX = hx,
            RectY = hy,
            RectWidth = hw,
            RectHeight = hh,
            RadiiOrUv0 = rad,
            RadiiOrUv1 = rad,
            RadiiOrUv2 = rad,
            RadiiOrUv3 = rad,
            ClipX = clipX,
            ClipY = clipY,
            ClipWidth = clipW,
            ClipHeight = clipH,
            PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(WebGpuPrimitiveInstance.KindQuad, PaletteSlot(color), WebGpuPrimitiveInstance.LiteralPaletteSentinel, 0u, roundedClipSlot),
            PackedFillColor = color.LiteralRgba8,
            PackedEffects = packedFx,
        }, standaloneImageId: 0u);
        _selectionHighlightInstanceCount++;
    }
}
