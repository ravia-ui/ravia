namespace Ravia.WebGpu;

public sealed unsafe partial class WebGpuInstanceEmitter
{
    private void EmitShadow(
        float px, float py, float pw, float ph, float rTL, float rTR, float rBR, float rBL,
        float offX, float offY, float blur, float spread, ColorToken color,
        float clipX, float clipY, float clipW, float clipH, uint roundedClipSlot, uint packedFx)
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
            PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(WebGpuPrimitiveInstance.KindShadow, PaletteSlot(color), WebGpuPrimitiveInstance.LiteralPaletteSentinel, 0u, roundedClipSlot),
            PackedFillColor = color.LiteralRgba8,
            PackedEffects = packedFx,
        }, standaloneImageId: 0u);
    }

    private void EmitQuadChrome(
        float px, float py, float pw, float ph, float rTL, float rTR, float rBR, float rBL,
        ColorToken fill, ColorToken border, uint gradientSlot,
        float bTop, float bRight, float bBottom, float bLeft, bool isAsymmetric,
        float clipX, float clipY, float clipW, float clipH, uint roundedClipSlot, uint packedFx)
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
            PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(kind, PaletteSlot(fill), PaletteSlot(border), gradientSlot, roundedClipSlot),
            PackedFillColor = fill.LiteralRgba8,
            PackedBorderColor = border.LiteralRgba8,
            PackedEffects = packedFx,
        }, standaloneImageId: 0u);
    }

    private void EmitCanvasCommands(
        in FramePacket packet,
        in ThemePalette palette,
        ElementNode* node,
        in LayoutBox box,
        in Transform2D world,
        uint cmdStart,
        uint cmdCount,
        bool isRichCanvas,
        bool seedSolidBg,
        ColorToken seededBgToken,
        float nodePx, float nodePy, float nodePw, float nodePh,
        float nodeRtl, float nodeRtr, float nodeRbr, float nodeRbl,
        float dpi,
        float baseClipX,
        float baseClipY,
        float baseClipW,
        float baseClipH,
        uint baseRoundedClipSlot,
        uint packedFx,
        WebGpuImageTable? images,
        WebGpuCanvasSurfaceCache? canvasSurfaces,
        uint currentFrame)
    {
        if (isRichCanvas && canvasSurfaces is not null && nodePw > 0f && nodePh > 0f)
        {
            EmitRichCanvasHybrid(
                in packet,
                in palette,
                node,
                in box,
                in world,
                cmdStart,
                cmdCount,
                seedSolidBg,
                seededBgToken,
                nodePx, nodePy, nodePw, nodePh,
                nodeRtl, nodeRtr, nodeRbr, nodeRbl,
                dpi,
                baseClipX, baseClipY, baseClipW, baseClipH,
                baseRoundedClipSlot,
                packedFx,
                images,
                canvasSurfaces,
                currentFrame);
            return;
        }

        EmitCanvasDirectFastPath(
            in packet,
            in box,
            in world,
            cmdStart,
            cmdCount,
            dpi,
            baseClipX, baseClipY, baseClipW, baseClipH,
            baseRoundedClipSlot,
            packedFx,
            images,
            currentFrame);
    }

    private void EmitRichCanvasHybrid(
        in FramePacket packet,
        in ThemePalette palette,
        ElementNode* node,
        in LayoutBox box,
        in Transform2D world,
        uint cmdStart,
        uint cmdCount,
        bool seedSolidBg,
        ColorToken seededBgToken,
        float nodePx, float nodePy, float nodePw, float nodePh,
        float nodeRtl, float nodeRtr, float nodeRbr, float nodeRbl,
        float dpi,
        float baseClipX, float baseClipY, float baseClipW, float baseClipH,
        uint baseRoundedClipSlot,
        uint packedFx,
        WebGpuImageTable? images,
        WebGpuCanvasSurfaceCache canvasSurfaces,
        uint currentFrame)
    {
        uint occurrenceOrdinal = NextCanvasOccurrenceOrdinal(node->ComponentId, node->StableKey);
        uint surfacePhysW = (uint)Math.Clamp((int)MathF.Round(box.Width * dpi), 1, 4096);
        uint surfacePhysH = (uint)Math.Clamp((int)MathF.Round(box.Height * dpi), 1, 4096);

        int stateDepth = 0;
        ushort layerIndex = 0;
        uint end = Math.Min(cmdStart + cmdCount, packet.CanvasCommandCount);
        uint cursor = cmdStart;

        while (cursor < end || (layerIndex == 0 && seedSolidBg))
        {
            uint runStart = cursor;
            int preambleCount = stateDepth;
            for (int i = 0; i < preambleCount; i++)
            {
                _canvasPreambleStates[i] = _canvasStateStack[i];
            }

            bool hasDrawableInRun = layerIndex == 0 && seedSolidBg;
            while (cursor < end)
            {
                CanvasCommand* cmd = packet.CanvasCommands + cursor;
                if (cmd->Op == CanvasOp.ImageRect)
                {
                    break;
                }

                switch (cmd->Op)
                {
                    case CanvasOp.PushTransform:
                        if (stateDepth < _canvasStateStack.Length)
                        {
                            _canvasStateStack[stateDepth++] = new CanvasStateEntry
                            {
                                IsClip = false,
                                Transform = new CanvasTransform(cmd->P0, cmd->P1, cmd->P2, cmd->P3, cmd->P4, cmd->P5),
                            };
                        }

                        break;

                    case CanvasOp.PopTransform:
                        PopCanvasState(ref stateDepth, popClip: false);
                        break;

                    case CanvasOp.PushClipRect:
                        if (stateDepth < _canvasStateStack.Length)
                        {
                            CanvasTransform activeLocal = WebGpuCanvas2DEncoder.ComposeLocalCanvasTransforms(_canvasStateStack.AsSpan(0, stateDepth));
                            _canvasStateStack[stateDepth++] = new CanvasStateEntry
                            {
                                IsClip = true,
                                Transform = activeLocal,
                                Clip = new CanvasClipRecord
                                {
                                    IsRounded = false,
                                    X = cmd->P0,
                                    Y = cmd->P1,
                                    W = cmd->P2,
                                    H = cmd->P3,
                                },
                            };
                        }

                        break;

                    case CanvasOp.PushClipRoundedRect:
                        if (stateDepth < _canvasStateStack.Length)
                        {
                            CanvasTransform activeLocal = WebGpuCanvas2DEncoder.ComposeLocalCanvasTransforms(_canvasStateStack.AsSpan(0, stateDepth));
                            _canvasStateStack[stateDepth++] = new CanvasStateEntry
                            {
                                IsClip = true,
                                Transform = activeLocal,
                                Clip = new CanvasClipRecord
                                {
                                    IsRounded = true,
                                    X = cmd->P0,
                                    Y = cmd->P1,
                                    W = cmd->P2,
                                    H = cmd->P3,
                                    Rtl = cmd->P4,
                                    Rtr = cmd->P5,
                                    Rbr = cmd->P6,
                                    Rbl = cmd->P7,
                                },
                            };
                        }

                        break;

                    case CanvasOp.PopClip:
                        PopCanvasState(ref stateDepth, popClip: true);
                        break;

                    case CanvasOp.None:
                        break;

                    default:
                        hasDrawableInRun = true;
                        break;
                }

                cursor++;
            }

            uint runEnd = cursor;
            if (hasDrawableInRun)
            {
                bool seedThisLayer = layerIndex == 0 && seedSolidBg;
                ReadOnlySpan<byte> encoded = _canvas2DEncoder.EncodeLayer(
                    in packet,
                    runStart,
                    runEnd,
                    in palette,
                    seedThisLayer,
                    seededBgToken,
                    _canvasPreambleStates.AsSpan(0, preambleCount),
                    _canvasStateStack.AsSpan(0, stateDepth),
                    out bool usedThemeColor);
                if (usedThemeColor)
                {
                    _hasThemeDependentRasterizedCanvas = true;
                }

                WebGpuCanvas2DEncoder.ComputeContentHash(surfacePhysW, surfacePhysH, dpi, encoded, out ulong hashLo, out ulong hashHi);
                if (canvasSurfaces.TryResolveOrRasterize(
                    node->ComponentId,
                    node->StableKey,
                    occurrenceOrdinal,
                    layerIndex,
                    surfacePhysW,
                    surfacePhysH,
                    dpi,
                    encoded,
                    hashLo,
                    hashHi,
                    currentFrame,
                    out uint surfaceTexId))
                {
                    EmitInstance(new WebGpuPrimitiveInstance
                    {
                        RectX = nodePx,
                        RectY = nodePy,
                        RectWidth = nodePw,
                        RectHeight = nodePh,
                        RadiiOrUv0 = 0f,
                        RadiiOrUv1 = 0f,
                        RadiiOrUv2 = 1f,
                        RadiiOrUv3 = 1f,
                        ClipX = baseClipX,
                        ClipY = baseClipY,
                        ClipWidth = baseClipW,
                        ClipHeight = baseClipH,
                        Param0 = nodeRtl,
                        Param1 = nodeRtr,
                        Param2 = nodeRbr,
                        Param3 = nodeRbl,
                        PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                            WebGpuPrimitiveInstance.KindImage,
                            WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                            WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                            tierOrGradSlot: 1u, // WebGpuImageTier.Standalone (straight-alpha)
                            roundedClipSlot: baseRoundedClipSlot),
                        PackedFillColor = 0xFFFFFFFFu,
                        PackedBorderColor = 0u,
                        PackedEffects = packedFx,
                    }, standaloneImageId: surfaceTexId);
                    _canvasCommandInstanceCount++;
                    _canvasSurfaceInstanceCount++;
                }

                layerIndex++;
            }

            if (cursor < end && packet.CanvasCommands[cursor].Op == CanvasOp.ImageRect)
            {
                CanvasCommand* imgCmd = packet.CanvasCommands + cursor;
                ReadOnlySpan<CanvasStateEntry> activeStates = _canvasStateStack.AsSpan(0, stateDepth);
                Transform2D composedWorld = WebGpuCanvas2DEncoder.ComposeCanvasTransform(in world, in box, activeStates);
                ResolveCanvasClipForImageRect(
                    in box,
                    in world,
                    dpi,
                    baseClipX, baseClipY, baseClipW, baseClipH,
                    baseRoundedClipSlot,
                    activeStates,
                    out float imgClipX, out float imgClipY, out float imgClipW, out float imgClipH,
                    out uint imgRoundedClip);
                uint imgFx = ResolveTransformFx(in composedWorld, out bool imgAffine);
                EmitCanvasImageRect(
                    imgCmd,
                    box.X,
                    box.Y,
                    in composedWorld,
                    imgAffine,
                    dpi,
                    imgClipX, imgClipY, imgClipW, imgClipH,
                    imgRoundedClip,
                    imgFx,
                    images,
                    currentFrame);
                cursor++;
            }
            else if (cursor >= end)
            {
                break;
            }
        }
    }

    private void EmitCanvasDirectFastPath(
        in FramePacket packet,
        in LayoutBox box,
        in Transform2D world,
        uint cmdStart,
        uint cmdCount,
        float dpi,
        float baseClipX,
        float baseClipY,
        float baseClipW,
        float baseClipH,
        uint baseRoundedClipSlot,
        uint packedFx,
        WebGpuImageTable? images,
        uint currentFrame)
    {
        float originX = box.X;
        float originY = box.Y;
        float curClipX = baseClipX;
        float curClipY = baseClipY;
        float curClipW = baseClipW;
        float curClipH = baseClipH;
        uint curRoundedClipSlot = baseRoundedClipSlot;
        int clipDepth = 0;

        bool useAffine = (packedFx & 0x8000_0000u) != 0u;
        float rectScale = useAffine ? 1f : MathF.Sqrt(MathF.Max(1e-6f, MathF.Abs((world.A * world.D) - (world.B * world.C))));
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
                        WebGpuImageFit.MapPhysicalRectForGpu(in world, originX + cmd->P0, originY + cmd->P1, cmd->P2, cmd->P3, dpi, snap: true, useAffine, out float rx, out float ry, out float rw, out float rh);
                        float radius = cmd->Op == CanvasOp.Oval ? MathF.Min(rw, rh) * 0.5f : cmd->P4 * dpi * rectScale;
                        float rawStroke = cmd->Op == CanvasOp.Oval ? cmd->P4 : cmd->P8;
                        float strokePx = (cmd->Flags & CanvasFlags.StrokeActive) != 0 && rawStroke > 0f
                            ? MathF.Max(1f, MathF.Round(rawStroke * dpi * rectScale))
                            : 0f;
                        ColorToken fillToken = (cmd->Flags & CanvasFlags.FillActive) != 0 ? cmd->Color : ColorToken.Transparent;
                        ColorToken strokeToken = strokePx > 0f ? cmd->StrokeColor : ColorToken.Transparent;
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
                                PaletteSlot(fillToken),
                                PaletteSlot(strokeToken),
                                tierOrGradSlot: 0u,
                                roundedClipSlot: curRoundedClipSlot),
                            PackedFillColor = fillToken.LiteralRgba8,
                            PackedBorderColor = strokeToken.LiteralRgba8,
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
                            bool roundCaps = (cmd->Flags & CanvasFlags.RoundCapsAndJoins) != 0;
                            float extLen = roundCaps ? len + thick : len;
                            float capRadius = roundCaps ? thick * 0.5f : 0f;
                            float cx = ((x0 + x1) * 0.5f) - (extLen * 0.5f);
                            float cy = ((y0 + y1) * 0.5f) - (thick * 0.5f);
                            float angle = MathF.Atan2(dy, dx);
                            EmitInstance(new WebGpuPrimitiveInstance
                            {
                                RectX = cx,
                                RectY = cy,
                                RectWidth = extLen,
                                RectHeight = thick,
                                RadiiOrUv0 = capRadius,
                                RadiiOrUv1 = capRadius,
                                RadiiOrUv2 = capRadius,
                                RadiiOrUv3 = capRadius,
                                ClipX = curClipX,
                                ClipY = curClipY,
                                ClipWidth = curClipW,
                                ClipHeight = curClipH,
                                Param0 = 0f,
                                Param3 = packedClipParam,
                                PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                                    WebGpuPrimitiveInstance.KindQuad,
                                    PaletteSlot(cmd->Color),
                                    WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                                    tierOrGradSlot: 0u,
                                    roundedClipSlot: curRoundedClipSlot),
                                PackedFillColor = cmd->Color.LiteralRgba8,
                                PackedEffects = WebGpuPrimitiveInstance.PackEffects(world.Opacity, angle),
                            }, standaloneImageId: 0u);
                            _canvasCommandInstanceCount++;
                        }

                        break;
                    }

                case CanvasOp.ImageRect:
                    EmitCanvasImageRect(
                        cmd,
                        originX,
                        originY,
                        in world,
                        useAffine,
                        dpi,
                        curClipX, curClipY, curClipW, curClipH,
                        curRoundedClipSlot,
                        packedFx,
                        images,
                        currentFrame);
                    break;

                case CanvasOp.PushClipRect:
                    {
                        if (clipDepth < _clipStack.Length)
                        {
                            _clipStack[clipDepth++] = new ClipFrame { X = curClipX, Y = curClipY, W = curClipW, H = curClipH, RoundedClipSlot = curRoundedClipSlot };
                        }

                        WebGpuImageFit.MapPhysicalRectForGpu(in world, originX + cmd->P0, originY + cmd->P1, cmd->P2, cmd->P3, dpi, snap: true, useAffine: !world.IsAxisAligned, out float cx, out float cy, out float cw, out float ch);
                        if (world.IsAxisAligned)
                        {
                            IntersectClip(curClipX, curClipY, curClipW, curClipH, cx, cy, cw, ch, out curClipX, out curClipY, out curClipW, out curClipH);
                        }
                        else if (_canvasClipCount < CanvasClipUniform.MaxClips)
                        {
                            curRoundedClipSlot = RegisterRoundedClip(cx, cy, cw, ch, 0f, 0f, 0f, 0f, in world, curRoundedClipSlot);
                        }

                        break;
                    }

                case CanvasOp.PushClipRoundedRect:
                    {
                        if (clipDepth < _clipStack.Length)
                        {
                            _clipStack[clipDepth++] = new ClipFrame { X = curClipX, Y = curClipY, W = curClipW, H = curClipH, RoundedClipSlot = curRoundedClipSlot };
                        }

                        WebGpuImageFit.MapPhysicalRectForGpu(in world, originX + cmd->P0, originY + cmd->P1, cmd->P2, cmd->P3, dpi, snap: true, useAffine: !world.IsAxisAligned, out float cx, out float cy, out float cw, out float ch);
                        if (world.IsAxisAligned)
                        {
                            IntersectClip(curClipX, curClipY, curClipW, curClipH, cx, cy, cw, ch, out curClipX, out curClipY, out curClipW, out curClipH);
                        }

                        if (_canvasClipCount < CanvasClipUniform.MaxClips)
                        {
                            float rScale = world.IsAxisAligned ? dpi * MathF.Min(world.ScaleX, world.ScaleY) : dpi;
                            curRoundedClipSlot = RegisterRoundedClip(
                                cx, cy, cw, ch,
                                cmd->P4 * rScale, cmd->P5 * rScale, cmd->P6 * rScale, cmd->P7 * rScale,
                                in world,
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

    private void EmitCanvasImageRect(
        CanvasCommand* cmd,
        float originX,
        float originY,
        in Transform2D world,
        bool useAffine,
        float dpi,
        float clipX, float clipY, float clipW, float clipH,
        uint roundedClipSlot,
        uint packedFx,
        WebGpuImageTable? images,
        uint currentFrame)
    {
        var handle = new ImageHandle(cmd->U0, cmd->U1);
        float u0 = cmd->P4;
        float v0 = cmd->P5;
        float u1 = cmd->P6;
        float v1 = cmd->P7;
        uint texTier = 0u;
        uint standaloneId = 0u;

        if (images is not null && handle.IsValid)
        {
            if (images.TryResolveForRender(handle, currentFrame, out WebGpuImageRenderInfo info) && info.IsValid)
            {
                u0 = info.U0 + ((info.U1 - info.U0) * cmd->P4);
                v0 = info.V0 + ((info.V1 - info.V0) * cmd->P5);
                u1 = info.U0 + ((info.U1 - info.U0) * (cmd->P4 + cmd->P6));
                v1 = info.V0 + ((info.V1 - info.V0) * (cmd->P5 + cmd->P7));
                texTier = info.Tier switch
                {
                    WebGpuImageTier.Standalone => 1u,
                    WebGpuImageTier.PremultipliedStandalone => 2u,
                    _ => 0u,
                };
                standaloneId = texTier != 0u ? info.ImageId : 0u;
            }
            else if (images.ContainsHandle(handle))
            {
                // Tracked pending async handle: skip cleanly until decode completes.
                return;
            }
        }

        WebGpuImageFit.MapPhysicalRectForGpu(in world, originX + cmd->P0, originY + cmd->P1, cmd->P2, cmd->P3, dpi, snap: true, useAffine, out float ix, out float iy, out float iw, out float ih);
        if (iw <= 0f || ih <= 0f)
        {
            return;
        }

        float cornerRad = cmd->P8 * dpi;
        float imgOpacity = Math.Clamp(1f - (cmd->Aux / 65535f), 0f, 1f);
        uint finalFx = imgOpacity < 0.999f ? ReplacePackedOpacity(packedFx, world.Opacity * imgOpacity) : packedFx;

        EmitInstance(new WebGpuPrimitiveInstance
        {
            RectX = ix,
            RectY = iy,
            RectWidth = iw,
            RectHeight = ih,
            RadiiOrUv0 = u0,
            RadiiOrUv1 = v0,
            RadiiOrUv2 = u1,
            RadiiOrUv3 = v1,
            ClipX = clipX,
            ClipY = clipY,
            ClipWidth = clipW,
            ClipHeight = clipH,
            Param0 = cornerRad,
            Param1 = cornerRad,
            Param2 = cornerRad,
            Param3 = cornerRad,
            PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                WebGpuPrimitiveInstance.KindImage,
                WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                tierOrGradSlot: texTier,
                roundedClipSlot: roundedClipSlot),
            PackedFillColor = 0xFFFFFFFFu,
            PackedBorderColor = 0u,
            PackedEffects = finalFx,
        }, standaloneImageId: standaloneId);
        _canvasCommandInstanceCount++;
    }

    private uint NextCanvasOccurrenceOrdinal(uint componentId, uint stableKey)
    {
        for (int i = 0; i < _canvasOccurrenceCount; i++)
        {
            if (_canvasOccurrences[i].ComponentId == componentId && _canvasOccurrences[i].StableKey == stableKey)
            {
                return _canvasOccurrences[i].Count++;
            }
        }

        if (_canvasOccurrenceCount == _canvasOccurrences.Length)
        {
            Array.Resize(ref _canvasOccurrences, _canvasOccurrences.Length * 2);
        }

        _canvasOccurrences[_canvasOccurrenceCount++] = new CanvasOccurrenceKey
        {
            ComponentId = componentId,
            StableKey = stableKey,
            Count = 1u,
        };
        return 0u;
    }

    private void PopCanvasState(ref int stateDepth, bool popClip)
    {
        for (int i = stateDepth - 1; i >= 0; i--)
        {
            if (_canvasStateStack[i].IsClip == popClip)
            {
                for (int j = i; j < stateDepth - 1; j++)
                {
                    _canvasStateStack[j] = _canvasStateStack[j + 1];
                }

                stateDepth--;
                return;
            }
        }
    }

    private void ResolveCanvasClipForImageRect(
        in LayoutBox box,
        in Transform2D nodeWorld,
        float dpi,
        float baseClipX, float baseClipY, float baseClipW, float baseClipH,
        uint baseRoundedClipSlot,
        ReadOnlySpan<CanvasStateEntry> states,
        out float clipX, out float clipY, out float clipW, out float clipH,
        out uint roundedClipSlot)
    {
        clipX = baseClipX;
        clipY = baseClipY;
        clipW = baseClipW;
        clipH = baseClipH;
        roundedClipSlot = baseRoundedClipSlot;

        for (int i = 0; i < states.Length; i++)
        {
            if (!states[i].IsClip) continue;
            ref readonly CanvasClipRecord rec = ref states[i].Clip;
            Transform2D clipWorld = WebGpuCanvas2DEncoder.ComposeCanvasSingleTransform(in nodeWorld, in box, in states[i].Transform);
            WebGpuImageFit.MapPhysicalRectForGpu(in clipWorld, box.X + rec.X, box.Y + rec.Y, rec.W, rec.H, dpi, snap: true, useAffine: !clipWorld.IsAxisAligned, out float cx, out float cy, out float cw, out float ch);
            if (clipWorld.IsAxisAligned)
            {
                IntersectClip(clipX, clipY, clipW, clipH, cx, cy, cw, ch, out clipX, out clipY, out clipW, out clipH);
            }
            else if (!rec.IsRounded && _canvasClipCount < CanvasClipUniform.MaxClips)
            {
                roundedClipSlot = RegisterRoundedClip(cx, cy, cw, ch, 0f, 0f, 0f, 0f, in clipWorld, roundedClipSlot);
            }

            if (rec.IsRounded && _canvasClipCount < CanvasClipUniform.MaxClips)
            {
                float rScale = clipWorld.IsAxisAligned ? dpi * MathF.Min(clipWorld.ScaleX, clipWorld.ScaleY) : dpi;
                roundedClipSlot = RegisterRoundedClip(
                    cx, cy, cw, ch,
                    rec.Rtl * rScale, rec.Rtr * rScale, rec.Rbr * rScale, rec.Rbl * rScale,
                    in clipWorld,
                    roundedClipSlot);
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

    internal DragSessionManager? ActiveDragSession { get; set; }

    /// <summary>Number of GPU instances emitted for active drag-and-drop visuals (dashed drop-target outline + drag ghost) in the last frame.</summary>
    public int DragOverlayInstanceCount { get; private set; }

    private void EmitDragSessionOverlay(in FramePacket packet, float dpi, float physW, float physH)
    {
        DragOverlayInstanceCount = 0;
        DragSessionManager? drag = ActiveDragSession;
        if (drag is null || !drag.IsDragging)
        {
            return;
        }

        int startCount = _instanceCount;

        // 1. 2px dashed outline at 2px offset around hovered <DropTarget> (matches Ravia.Web [data-ravia-drop-active="1"]).
        uint targetIdx = drag.CurrentDropArgs.TargetNodeIndex;
        if (targetIdx != ElementNode.NoneIndex && targetIdx < packet.NodeCount && packet.LayoutBoxesOut != null)
        {
            LayoutBox box = packet.LayoutBoxesOut[targetIdx];
            if (box.Width > 0f && box.Height > 0f)
            {
                ColorToken outlineColor = drag.IsHoveredTargetRejected
                    ? ColorToken.FromTheme(ThemeColorId.Danger)
                    : ColorToken.FromTheme(ThemeColorId.Accent);
                float pad = 2f * dpi;
                float ox = (box.X * dpi) - pad;
                float oy = (box.Y * dpi) - pad;
                float ow = (box.Width * dpi) + (pad * 2f);
                float oh = (box.Height * dpi) + (pad * 2f);
                float t = MathF.Max(1f, MathF.Round(2f * dpi));
                float dash = MathF.Max(2f, 6f * dpi);
                float gap = MathF.Max(2f, 4f * dpi);
                float step = dash + gap;

                // Top & bottom dashed edges
                for (float x = 0f; x < ow; x += step)
                {
                    float segW = MathF.Min(dash, ow - x);
                    EmitQuadChrome(ox + x, oy, segW, t, 0f, 0f, 0f, 0f, outlineColor, ColorToken.Transparent, 0u, 0f, 0f, 0f, 0f, false, 0f, 0f, physW, physH, 0u, 0u);
                    EmitQuadChrome(ox + x, oy + oh - t, segW, t, 0f, 0f, 0f, 0f, outlineColor, ColorToken.Transparent, 0u, 0f, 0f, 0f, 0f, false, 0f, 0f, physW, physH, 0u, 0u);
                }

                // Left & right dashed edges
                for (float y = t; y < oh - t; y += step)
                {
                    float segH = MathF.Min(dash, (oh - t) - y);
                    EmitQuadChrome(ox, oy + y, t, segH, 0f, 0f, 0f, 0f, outlineColor, ColorToken.Transparent, 0u, 0f, 0f, 0f, 0f, false, 0f, 0f, physW, physH, 0u, 0u);
                    EmitQuadChrome(ox + ow - t, oy + y, t, segH, 0f, 0f, 0f, 0f, outlineColor, ColorToken.Transparent, 0u, 0f, 0f, 0f, 0f, false, 0f, 0f, physW, physH, 0u, 0u);
                }
            }
        }

        // 2. Translucent drag ghost following the pointer.
        if (drag.SourceWidth > 1f && drag.SourceHeight > 1f)
        {
            float gx = drag.FeedbackX * dpi;
            float gy = drag.FeedbackY * dpi;
            float gw = drag.SourceWidth * dpi;
            float gh = drag.SourceHeight * dpi;
            float r = 6f * dpi;
            ColorToken ghostFill = ColorToken.FromThemeSlot((ushort)ThemeColorId.Accent, alphaScale: 56);
            ColorToken ghostBorder = ColorToken.FromTheme(ThemeColorId.Accent);
            EmitQuadChrome(gx, gy, gw, gh, r, r, r, r, ghostFill, ghostBorder, 0u, MathF.Max(1f, 1.5f * dpi), 0f, 0f, 0f, false, 0f, 0f, physW, physH, 0u, 0u);
        }

        DragOverlayInstanceCount = _instanceCount - startCount;
    }
}
