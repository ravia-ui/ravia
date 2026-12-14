namespace Ravia.WebGpu;

public sealed unsafe partial class WebGpuInstanceEmitter
{
    private void EmitShadow(
        float px, float py, float pw, float ph,
        float rTL, float rTR, float rBR, float rBL,
        float offX, float offY, float blur, float spread,
        ColorToken color,
        float clipX, float clipY, float clipW, float clipH,
        uint roundedClipSlot,
        uint packedFx)
    {
        EmitInstance(new WebGpuPrimitiveInstance
        {
            RectX = px,
            RectY = py,
            RectWidth = pw,
            RectHeight = ph,
            RadiiOrUv0 = rTL,
            RadiiOrUv1 = rTR,
            RadiiOrUv2 = rBR,
            RadiiOrUv3 = rBL,
            ClipX = clipX,
            ClipY = clipY,
            ClipWidth = clipW,
            ClipHeight = clipH,
            Param0 = offX,
            Param1 = offY,
            Param2 = blur,
            Param3 = spread,
            PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                WebGpuPrimitiveInstance.KindShadow,
                PaletteSlot(color),
                WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                tierOrGradSlot: 0u,
                roundedClipSlot: roundedClipSlot),
            PackedFillColor = color.LiteralRgba8,
            PackedBorderColor = 0u,
            PackedEffects = packedFx,
        }, standaloneImageId: 0u);
    }

    private void EmitQuadChrome(
        float px, float py, float pw, float ph,
        float rTL, float rTR, float rBR, float rBL,
        ColorToken fill,
        ColorToken border,
        uint gradientSlot,
        float bTop, float bRight, float bBottom, float bLeft,
        bool isAsymmetric,
        float clipX, float clipY, float clipW, float clipH,
        uint roundedClipSlot,
        uint packedFx)
    {
        uint kind = isAsymmetric ? WebGpuPrimitiveInstance.KindQuadAsymmetric : WebGpuPrimitiveInstance.KindQuad;
        EmitInstance(new WebGpuPrimitiveInstance
        {
            RectX = px,
            RectY = py,
            RectWidth = pw,
            RectHeight = ph,
            RadiiOrUv0 = rTL,
            RadiiOrUv1 = rTR,
            RadiiOrUv2 = rBR,
            RadiiOrUv3 = rBL,
            ClipX = clipX,
            ClipY = clipY,
            ClipWidth = clipW,
            ClipHeight = clipH,
            Param0 = bTop,
            Param1 = isAsymmetric ? bRight : 0f,
            Param2 = isAsymmetric ? bBottom : 0f,
            Param3 = isAsymmetric ? bLeft : 0f,
            PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                kind,
                PaletteSlot(fill),
                PaletteSlot(border),
                tierOrGradSlot: gradientSlot,
                roundedClipSlot: roundedClipSlot),
            PackedFillColor = fill.LiteralRgba8,
            PackedBorderColor = border.LiteralRgba8,
            PackedEffects = packedFx,
        }, standaloneImageId: 0u);
    }

    private void EmitCanvasCommands(
        in FramePacket packet,
        uint cmdStart,
        uint cmdCount,
        float originX,
        float originY,
        float dpi,
        float baseClipX,
        float baseClipY,
        float baseClipW,
        float baseClipH,
        uint baseRoundedClipSlot,
        uint packedFx)
    {
        float curClipX = baseClipX;
        float curClipY = baseClipY;
        float curClipW = baseClipW;
        float curClipH = baseClipH;
        uint curRoundedClipSlot = baseRoundedClipSlot;
        int clipDepth = 0;

        uint end = Math.Min(cmdStart + cmdCount, packet.CanvasCommandCount);
        for (uint i = cmdStart; i < end; i++)
        {
            CanvasCommand* cmd = packet.CanvasCommands + i;
            float packedClipParam = curRoundedClipSlot;
            switch (cmd->Op)
            {
                case CanvasOp.Rect:
                case CanvasOp.Oval:
                    {
                        SnapBox(originX + cmd->P0, originY + cmd->P1, cmd->P2, cmd->P3, dpi, snap: true, out float rx, out float ry, out float rw, out float rh);
                        float radius = cmd->Op == CanvasOp.Oval ? MathF.Min(rw, rh) * 0.5f : cmd->P4 * dpi;
                        float strokePx = (cmd->Flags & CanvasFlags.StrokeActive) != 0 ? MathF.Max(1f, MathF.Round(cmd->P5 * dpi)) : 0f;
                        EmitInstance(new WebGpuPrimitiveInstance
                        {
                            RectX = rx,
                            RectY = ry,
                            RectWidth = rw,
                            RectHeight = rh,
                            RadiiOrUv0 = radius,
                            RadiiOrUv1 = radius,
                            RadiiOrUv2 = radius,
                            RadiiOrUv3 = radius,
                            ClipX = curClipX,
                            ClipY = curClipY,
                            ClipWidth = curClipW,
                            ClipHeight = curClipH,
                            Param0 = strokePx,
                            Param3 = packedClipParam,
                            PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                                WebGpuPrimitiveInstance.KindQuad,
                                PaletteSlot(cmd->Color),
                                PaletteSlot(cmd->StrokeColor),
                                tierOrGradSlot: 0u,
                                roundedClipSlot: curRoundedClipSlot),
                            PackedFillColor = cmd->Color.LiteralRgba8,
                            PackedBorderColor = cmd->StrokeColor.LiteralRgba8,
                            PackedEffects = packedFx,
                        }, standaloneImageId: 0u);
                        _canvasCommandInstanceCount++;
                        break;
                    }

                case CanvasOp.Line:
                case CanvasOp.DashedLine:
                    {
                        float x0 = (originX + cmd->P0) * dpi;
                        float y0 = (originY + cmd->P1) * dpi;
                        float x1 = (originX + cmd->P2) * dpi;
                        float y1 = (originY + cmd->P3) * dpi;
                        float dx = x1 - x0;
                        float dy = y1 - y0;
                        float len = MathF.Sqrt((dx * dx) + (dy * dy));
                        float thick = MathF.Max(1f, MathF.Round(MathF.Max(1f, cmd->P4) * dpi));
                        if (len > 0.01f)
                        {
                            float cx = ((x0 + x1) * 0.5f) - (len * 0.5f);
                            float cy = ((y0 + y1) * 0.5f) - (thick * 0.5f);
                            float angle = MathF.Atan2(dy, dx);
                            EmitInstance(new WebGpuPrimitiveInstance
                            {
                                RectX = cx,
                                RectY = cy,
                                RectWidth = len,
                                RectHeight = thick,
                                ClipX = curClipX,
                                ClipY = curClipY,
                                ClipWidth = curClipW,
                                ClipHeight = curClipH,
                                Param3 = packedClipParam,
                                PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                                    WebGpuPrimitiveInstance.KindQuad,
                                    PaletteSlot(cmd->Color),
                                    WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                                    tierOrGradSlot: 0u,
                                    roundedClipSlot: curRoundedClipSlot),
                                PackedFillColor = cmd->Color.LiteralRgba8,
                                PackedEffects = WebGpuPrimitiveInstance.PackEffects(1f, angle),
                            }, standaloneImageId: 0u);
                            _canvasCommandInstanceCount++;
                        }

                        break;
                    }

                case CanvasOp.ImageRect:
                    {
                        SnapBox(originX + cmd->P0, originY + cmd->P1, cmd->P2, cmd->P3, dpi, snap: true, out float ix, out float iy, out float iw, out float ih);
                        EmitInstance(new WebGpuPrimitiveInstance
                        {
                            RectX = ix,
                            RectY = iy,
                            RectWidth = iw,
                            RectHeight = ih,
                            RadiiOrUv0 = cmd->P4,
                            RadiiOrUv1 = cmd->P5,
                            RadiiOrUv2 = cmd->P6,
                            RadiiOrUv3 = cmd->P7,
                            ClipX = curClipX,
                            ClipY = curClipY,
                            ClipWidth = curClipW,
                            ClipHeight = curClipH,
                            Param0 = 0f,
                            Param1 = 0f,
                            Param2 = 0f,
                            Param3 = 0f,
                            PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                                WebGpuPrimitiveInstance.KindImage,
                                WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                                WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                                tierOrGradSlot: 0u,
                                roundedClipSlot: curRoundedClipSlot),
                            PackedFillColor = 0xFFFFFFFFu,
                            PackedEffects = packedFx,
                        }, standaloneImageId: 0u);
                        _canvasCommandInstanceCount++;
                        break;
                    }

                case CanvasOp.PushClipRect:
                    {
                        if (clipDepth < _clipStack.Length)
                        {
                            _clipStack[clipDepth++] = new ClipFrame { X = curClipX, Y = curClipY, W = curClipW, H = curClipH, RoundedClipSlot = curRoundedClipSlot };
                        }

                        SnapBox(originX + cmd->P0, originY + cmd->P1, cmd->P2, cmd->P3, dpi, snap: true, out float cx, out float cy, out float cw, out float ch);
                        IntersectClip(curClipX, curClipY, curClipW, curClipH, cx, cy, cw, ch, out curClipX, out curClipY, out curClipW, out curClipH);
                        break;
                    }

                case CanvasOp.PushClipRoundedRect:
                    {
                        if (clipDepth < _clipStack.Length)
                        {
                            _clipStack[clipDepth++] = new ClipFrame { X = curClipX, Y = curClipY, W = curClipW, H = curClipH, RoundedClipSlot = curRoundedClipSlot };
                        }

                        SnapBox(originX + cmd->P0, originY + cmd->P1, cmd->P2, cmd->P3, dpi, snap: true, out float cx, out float cy, out float cw, out float ch);
                        IntersectClip(curClipX, curClipY, curClipW, curClipH, cx, cy, cw, ch, out curClipX, out curClipY, out curClipW, out curClipH);
                        if (_canvasClipCount < CanvasClipUniform.MaxClips)
                        {
                            Transform2D identity = Transform2D.Identity;
                            curRoundedClipSlot = RegisterRoundedClip(
                                cx, cy, cw, ch,
                                cmd->P4 * dpi, cmd->P5 * dpi, cmd->P6 * dpi, cmd->P7 * dpi,
                                in identity,
                                curRoundedClipSlot);
                        }

                        break;
                    }

                case CanvasOp.PopClip:
                    if (clipDepth > 0)
                    {
                        ClipFrame prev = _clipStack[--clipDepth];
                        curClipX = prev.X;
                        curClipY = prev.Y;
                        curClipW = prev.W;
                        curClipH = prev.H;
                        curRoundedClipSlot = prev.RoundedClipSlot;
                    }
                    else
                    {
                        curClipX = baseClipX;
                        curClipY = baseClipY;
                        curClipW = baseClipW;
                        curClipH = baseClipH;
                        curRoundedClipSlot = baseRoundedClipSlot;
                    }

                    break;
            }
        }
    }

    private uint RegisterRoundedClip(
        float cx, float cy, float cw, float ch,
        float rTL, float rTR, float rBR, float rBL,
        in Transform2D world,
        uint parentSlot)
    {
        float invA = 1f;
        float invB = 0f;
        float invC = 0f;
        float invD = 1f;
        if (!world.IsAxisAligned)
        {
            float det = (world.A * world.D) - (world.B * world.C);
            if (float.IsFinite(det) && MathF.Abs(det) > 1e-6f)
            {
                float inv = 1f / det;
                invA = world.D * inv;
                invB = -world.B * inv;
                invC = -world.C * inv;
                invD = world.A * inv;
            }
        }

        var clip = new GpuRoundedClip
        {
            CenterX = cx + (cw * 0.5f),
            CenterY = cy + (ch * 0.5f),
            HalfWidth = cw * 0.5f,
            HalfHeight = ch * 0.5f,
            RadiusTL = rTL,
            RadiusTR = rTR,
            RadiusBR = rBR,
            RadiusBL = rBL,
            InvA = invA,
            InvB = invB,
            InvC = invC,
            InvD = invD,
            ParentSlot = parentSlot,
        };
        _canvasClips.SetClip(_canvasClipCount, in clip);
        _canvasClipCount++;
        return (uint)_canvasClipCount;
    }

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
    }

    /// <summary>
    /// Resolves O(1) theme-palette-preserving degraded background when a <c>BackdropFilter</c>
    /// degrades under <see cref="FramePacketFlags.ReducedTransparency"/> or
    /// <see cref="NodeEffectFlags.BackdropFallbackSolid"/> (matches <c>emit_m6c.rs</c>).
    /// </summary>
    internal static ColorToken ResolveDegradedBackdropBackground(in NodeEffectExt fx, ColorToken baseBg)
    {
        if (fx.BackdropFallbackColor.IsVisible)
        {
            return fx.BackdropFallbackColor;
        }

        if (!baseBg.IsVisible)
        {
            return ColorToken.FromTheme(ThemeColorId.SurfaceElevated);
        }

        if (baseBg.IsLiteral)
        {
            uint curA = baseBg.LiteralRgba8 & 0xFFu;
            uint boostedA = Math.Max(curA, ReducedTransparencyMinAlphaU8);
            return ColorToken.FromHexRgba((baseBg.LiteralRgba8 & 0xFFFF_FF00u) | boostedA);
        }

        if ((baseBg.LiteralRgba8 & 0x100u) != 0u)
        {
            uint curA = baseBg.LiteralRgba8 & 0xFFu;
            byte boostedA = (byte)Math.Max(curA, ReducedTransparencyMinAlphaU8);
            return ColorToken.FromThemeSlot(baseBg.PaletteIndex, boostedA);
        }

        return baseBg;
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
}
