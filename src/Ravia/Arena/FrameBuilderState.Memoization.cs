namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal bool TryCopySubtreeFromPreviousHalf(
        uint expectedPrevGeneration,
        uint prevNodeStart,
        uint prevNodeCount,
        uint prevUtf8Start,
        uint prevUtf8Length,
        out uint dstNodeStart,
        out uint dstUtf8Start)
    {
        EnsureActive();
        dstNodeStart = _nodeCount;
        dstUtf8Start = _utf8ByteCount;

        if (_skippedDepth > 0 ||
            expectedPrevGeneration == 0 ||
            _arena.PreviousGeneration != expectedPrevGeneration)
        {
            return false;
        }

        if (prevNodeCount == 0)
        {
            return true;
        }

        if ((ulong)prevNodeStart + prevNodeCount > _arena.PreviousNodeCount ||
            (ulong)prevUtf8Start + prevUtf8Length > _arena.PreviousUtf8ByteCount)
        {
            return false;
        }

        if ((ulong)_nodeCount + prevNodeCount > FrameArena.MaxNodes ||
            (ulong)_utf8ByteCount + prevUtf8Length > FrameArena.Utf8CapacityBytes)
        {
            return false;
        }

        uint prevNodeEnd = prevNodeStart + prevNodeCount;
        uint prevUtf8End = prevUtf8Start + prevUtf8Length;
        ElementNode* prevNodes = _arena.GetPreviousNodesPointer();

        // Pre-scan top-level root chain in [prevNodeStart, prevNodeEnd) before mutating destination state.
        uint rootCount = 0;
        uint lastPrevRoot = prevNodeStart;
        uint cursor = prevNodeStart;
        while (cursor != ElementNode.NoneIndex && cursor >= prevNodeStart && cursor < prevNodeEnd)
        {
            rootCount++;
            if (rootCount > prevNodeCount)
            {
                return false;
            }

            lastPrevRoot = cursor;
            uint next = (prevNodes + cursor)->NextSiblingIndex;
            if (next == ElementNode.NoneIndex || next < prevNodeStart || next >= prevNodeEnd)
            {
                break;
            }

            cursor = next;
        }

        if (rootCount == 0 || (_depth == 0 && (rootCount > 1 || _rootNodeIndex != ElementNode.NoneIndex)))
        {
            return false;
        }

        // Pre-validate all VisualEffect, NodeExt, RichTextSpan, ImageCrop, GradientSpec, CanvasCommand, and CanvasPoint side-table references and capacity before mutating destination state.
        uint prevVisualEffectCount = _arena.PreviousVisualEffectCount;
        uint prevNodeExtCount = _arena.PreviousNodeExtCount;
        uint prevRichTextSpanCount = _arena.PreviousRichTextSpanCount;
        uint prevImageCropCount = _arena.PreviousImageCropCount;
        uint prevGradientCount = _arena.PreviousGradientCount;
        uint prevCanvasCommandCount = _arena.PreviousCanvasCommandCount;
        uint prevCanvasPointCount = _arena.PreviousCanvasPointCount;
        uint prevNodeEffectCount = _arena.PreviousNodeEffectCount;
        uint prevExtraShadowCount = _arena.PreviousExtraShadowCount;
        uint prevFxDescriptorCount = _arena.PreviousFxDescriptorCount;
        uint prevInnerShadowCount = _arena.PreviousInnerShadowCount;
        uint prevLightSceneCount = _arena.PreviousLightSceneCount;
        uint prevLightSourceCount = _arena.PreviousLightSourceCount;
        uint prevLightOccluderCount = _arena.PreviousLightOccluderCount;
        ushort* prevNodeExtIndices = prevNodeExtCount > 0 ? _arena.GetPreviousNodeExtIndicesPointer() : null;
        NodeExt* prevNodeExts = prevNodeExtCount > 0 ? _arena.GetPreviousNodeExtsPointer() : null;
        RichTextSpan* prevRichTextSpans = prevRichTextSpanCount > 0 ? _arena.GetPreviousRichTextSpansPointer() : null;
        ImageCrop* prevImageCrops = prevImageCropCount > 0 ? _arena.GetPreviousImageCropsPointer() : null;
        GradientSpec* prevGradients = prevGradientCount > 0 ? _arena.GetPreviousGradientsPointer() : null;
        CanvasCommand* prevCanvasCommands = prevCanvasCommandCount > 0 ? _arena.GetPreviousCanvasCommandsPointer() : null;
        CanvasPoint* prevCanvasPoints = prevCanvasPointCount > 0 ? _arena.GetPreviousCanvasPointsPointer() : null;
        ushort* prevNodeEffectIndices = prevNodeEffectCount > 0 ? _arena.GetPreviousNodeEffectIndicesPointer() : null;
        NodeEffectExt* prevNodeEffects = prevNodeEffectCount > 0 ? _arena.GetPreviousNodeEffectsPointer() : null;
        ExtraShadow* prevExtraShadows = prevExtraShadowCount > 0 ? _arena.GetPreviousExtraShadowsPointer() : null;
        GpuFxDescriptor* prevFxDescriptors = prevFxDescriptorCount > 0 ? _arena.GetPreviousFxDescriptorsPointer() : null;
        InnerShadow* prevInnerShadows = prevInnerShadowCount > 0 ? _arena.GetPreviousInnerShadowsPointer() : null;
        LightSceneDesc* prevLightScenes = prevLightSceneCount > 0 ? _arena.GetPreviousLightScenesPointer() : null;
        LightSource* prevLightSources = prevLightSourceCount > 0 ? _arena.GetPreviousLightSourcesPointer() : null;
        LightOccluder* prevLightOccluders = prevLightOccluderCount > 0 ? _arena.GetPreviousLightOccludersPointer() : null;
        uint neededVisualEffects = 0;
        uint neededNodeExts = 0;
        uint neededRichSpans = 0;
        uint neededImageCrops = 0;
        uint neededGradients = 0;
        uint neededCanvasCommands = 0;
        uint neededCanvasPoints = 0;
        uint neededNodeEffects = 0;
        uint neededExtraShadows = 0;
        uint neededFxDescriptors = 0;
        uint neededInnerShadows = 0;
        uint neededLightScenes = 0;
        uint neededLightSources = 0;
        uint neededLightOccluders = 0;
        for (uint i = 0; i < prevNodeCount; i++)
        {
            uint srcIdx = prevNodeStart + i;
            uint fxIdx = (prevNodes + srcIdx)->Style.VisualEffectIndex;
            if (fxIdx != 0)
            {
                if (fxIdx > prevVisualEffectCount)
                {
                    return false;
                }

                neededVisualEffects++;
            }

            if (prevNodeExtIndices != null)
            {
                ushort extIdx = prevNodeExtIndices[srcIdx];
                if (extIdx != 0)
                {
                    if (extIdx > prevNodeExtCount)
                    {
                        return false;
                    }

                    neededNodeExts++;
                    ElementKind srcKind = (prevNodes + srcIdx)->Kind;
                    NodeExt prevExt = prevNodeExts[extIdx - 1];
                    if (srcKind == ElementKind.Image
                        && prevExt.ImagePlaceholderHandle.IsValid
                        && prevExt.ImageIsSyntheticPlaceholder
                        && _componentHost?.Images is { } images
                        && !images.TouchPlaceholderHandle(prevExt.ImagePlaceholderHandle, _componentHost.CurrentFrame))
                    {
                        return false;
                    }

                    if (srcKind == ElementKind.RichText && prevExt.RichSpanCount > 0)
                    {
                        if ((ulong)prevExt.RichSpanStart + prevExt.RichSpanCount > prevRichTextSpanCount)
                        {
                            return false;
                        }

                        neededRichSpans += prevExt.RichSpanCount;
                    }

                    ushort cropIdx = prevExt.ImageCropIndex;
                    if (cropIdx != 0)
                    {
                        if (cropIdx > prevImageCropCount)
                        {
                            return false;
                        }

                        neededImageCrops++;
                    }

                    ushort gradIdx = prevExt.GradientIndex;
                    if (gradIdx != 0)
                    {
                        if (gradIdx > prevGradientCount)
                        {
                            return false;
                        }

                        neededGradients++;
                    }

                    if (srcKind == ElementKind.Canvas && prevExt.CanvasCmdCount > 0)
                    {
                        if ((ulong)prevExt.CanvasCmdStart + prevExt.CanvasCmdCount > prevCanvasCommandCount)
                        {
                            return false;
                        }

                        neededCanvasCommands += prevExt.CanvasCmdCount;
                        for (uint c = 0; c < prevExt.CanvasCmdCount; c++)
                        {
                            ref readonly CanvasCommand cmd = ref prevCanvasCommands[prevExt.CanvasCmdStart + c];
                            if ((cmd.Op is CanvasOp.Polyline or CanvasOp.Path) && cmd.U1 > 0)
                            {
                                if ((ulong)cmd.U0 + cmd.U1 > prevCanvasPointCount)
                                {
                                    return false;
                                }

                                neededCanvasPoints += cmd.U1;
                            }

                            if (cmd.Op is CanvasOp.Rect or CanvasOp.Oval or CanvasOp.Path)
                            {
                                ushort cmdFillGrad = CanvasCommand.DecodeFillGradientIndex(cmd.Aux);
                                if (cmdFillGrad != 0)
                                {
                                    if (cmdFillGrad > prevGradientCount)
                                    {
                                        return false;
                                    }

                                    neededGradients++;
                                }

                                if (cmd.Op == CanvasOp.Path)
                                {
                                    ushort cmdStrokeGrad = CanvasCommand.DecodePathStrokeGradientIndex(cmd.P7);
                                    if (cmdStrokeGrad != 0)
                                    {
                                        if (cmdStrokeGrad > prevGradientCount)
                                        {
                                            return false;
                                        }

                                        neededGradients++;
                                    }
                                }
                            }
                            else if (cmd.Op == CanvasOp.Text && cmd.U1 > 0)
                            {
                                if (cmd.U0 < prevUtf8Start || (ulong)cmd.U0 + cmd.U1 > prevUtf8End)
                                {
                                    return false;
                                }
                            }
                        }
                    }
                }
            }

            if (prevNodeEffectIndices != null)
            {
                ushort effIdx = prevNodeEffectIndices[srcIdx];
                if (effIdx != 0)
                {
                    if (effIdx > prevNodeEffectCount)
                    {
                        return false;
                    }

                    neededNodeEffects++;
                    NodeEffectExt prevEff = prevNodeEffects[effIdx - 1];
                    if (prevEff.ExtraShadowCount > 0)
                    {
                        if ((ulong)prevEff.ExtraShadowStart + prevEff.ExtraShadowCount > prevExtraShadowCount)
                        {
                            return false;
                        }

                        neededExtraShadows += prevEff.ExtraShadowCount;
                    }

                    if (prevEff.InnerShadowCount > 0)
                    {
                        if ((ulong)prevEff.InnerShadowStart + prevEff.InnerShadowCount > prevInnerShadowCount)
                        {
                            return false;
                        }

                        neededInnerShadows += prevEff.InnerShadowCount;
                    }

                    if (prevEff.FxDescriptorCount > 0)
                    {
                        if ((ulong)prevEff.FxDescriptorStart + prevEff.FxDescriptorCount > prevFxDescriptorCount)
                        {
                            return false;
                        }

                        neededFxDescriptors += prevEff.FxDescriptorCount;
                    }

                    if (prevEff.LightSceneIndex != 0)
                    {
                        if (prevEff.LightSceneIndex > prevLightSceneCount)
                        {
                            return false;
                        }

                        LightSceneDesc prevScene = prevLightScenes[prevEff.LightSceneIndex - 1];
                        if (prevScene.LightCount > 0 &&
                            (ulong)prevScene.LightStart + prevScene.LightCount > prevLightSourceCount)
                        {
                            return false;
                        }

                        if (prevScene.OccluderCount > 0)
                        {
                            if ((ulong)prevScene.OccluderStart + prevScene.OccluderCount > prevLightOccluderCount)
                            {
                                return false;
                            }

                            for (uint o = 0; o < prevScene.OccluderCount; o++)
                            {
                                uint target = prevLightOccluders[prevScene.OccluderStart + o].TargetNodeIndex;
                                if (target != ElementNode.NoneIndex &&
                                    (target < prevNodeStart || target >= prevNodeEnd))
                                {
                                    return false;
                                }
                            }
                        }

                        neededLightScenes++;
                        neededLightSources += prevScene.LightCount;
                        neededLightOccluders += prevScene.OccluderCount;
                    }
                }
            }
        }

        if ((ulong)_visualEffectCount + neededVisualEffects > FrameArena.MaxVisualEffects ||
            (ulong)_nodeExtCount + neededNodeExts > FrameArena.MaxNodeExts ||
            (ulong)_richTextSpanCount + neededRichSpans > FrameArena.MaxRichTextSpans ||
            (ulong)_imageCropCount + neededImageCrops > FrameArena.MaxImageCrops ||
            (ulong)_gradientCount + neededGradients > FrameArena.MaxGradients ||
            (ulong)_canvasCommandCount + neededCanvasCommands > FrameArena.MaxCanvasCommands ||
            (ulong)_canvasPointCount + neededCanvasPoints > FrameArena.MaxCanvasPoints ||
            (ulong)_nodeEffectCount + neededNodeEffects > FrameArena.MaxNodeEffects ||
            (ulong)_extraShadowCount + neededExtraShadows > FrameArena.MaxExtraShadows ||
            (ulong)_fxDescriptorCount + neededFxDescriptors > FrameArena.MaxFxDescriptors ||
            (ulong)_innerShadowCount + neededInnerShadows > FrameArena.MaxInnerShadows ||
            (ulong)_lightSceneCount + neededLightScenes > FrameArena.MaxLightScenes ||
            (ulong)_lightSourceCount + neededLightSources > FrameArena.MaxLightSources ||
            (ulong)_lightOccluderCount + neededLightOccluders > FrameArena.MaxLightOccluders)
        {
            return false;
        }

        long nodeBytes = (long)prevNodeCount * sizeof(ElementNode);
        Buffer.MemoryCopy(prevNodes + prevNodeStart, _nodes + dstNodeStart, nodeBytes, nodeBytes);

        if (prevUtf8Length > 0)
        {
            byte* prevUtf8 = _arena.GetPreviousUtf8Pointer();
            Buffer.MemoryCopy(prevUtf8 + prevUtf8Start, _utf8Base + dstUtf8Start, prevUtf8Length, prevUtf8Length);
        }

        long nodeDelta = (long)dstNodeStart - prevNodeStart;
        long utf8Delta = (long)dstUtf8Start - prevUtf8Start;
        VisualEffect* prevVisualEffects = neededVisualEffects > 0 ? _arena.GetPreviousVisualEffectsPointer() : null;
        uint nextVisualEffectCount = _visualEffectCount;
        uint nextNodeExtCount = _nodeExtCount;
        uint nextRichTextSpanCount = _richTextSpanCount;
        uint nextImageCropCount = _imageCropCount;
        uint nextGradientCount = _gradientCount;
        uint nextCanvasCommandCount = _canvasCommandCount;
        uint nextCanvasPointCount = _canvasPointCount;
        uint nextNodeEffectCount = _nodeEffectCount;
        uint nextExtraShadowCount = _extraShadowCount;
        uint nextFxDescriptorCount = _fxDescriptorCount;
        uint nextInnerShadowCount = _innerShadowCount;
        uint nextLightSceneCount = _lightSceneCount;
        uint nextLightSourceCount = _lightSourceCount;
        uint nextLightOccluderCount = _lightOccluderCount;

        bool copiedHasOverlays = false;
        for (uint i = 0; i < prevNodeCount; i++)
        {
            uint srcIdx = prevNodeStart + i;
            uint dstIdx = dstNodeStart + i;
            ElementNode* dst = _nodes + dstIdx;
            _nodeExtIndices[dstIdx] = 0;
            _nodeEffectIndices[dstIdx] = 0;
            if (dst->FirstChildIndex != ElementNode.NoneIndex)
            {
                if (dst->FirstChildIndex < prevNodeStart || dst->FirstChildIndex >= prevNodeEnd)
                {
                    return false;
                }

                dst->FirstChildIndex = (uint)((long)dst->FirstChildIndex + nodeDelta);
            }

            if (dst->NextSiblingIndex != ElementNode.NoneIndex)
            {
                if (dst->NextSiblingIndex >= prevNodeStart && dst->NextSiblingIndex < prevNodeEnd)
                {
                    dst->NextSiblingIndex = (uint)((long)dst->NextSiblingIndex + nodeDelta);
                }
                else
                {
                    // Former external sibling pointer from previous parent — detach cleanly.
                    dst->NextSiblingIndex = ElementNode.NoneIndex;
                }
            }

            if (dst->OverlayAnchorIndex != ElementNode.NoneIndex)
            {
                if (dst->OverlayAnchorIndex < prevNodeStart || dst->OverlayAnchorIndex >= prevNodeEnd)
                {
                    // Overlay anchored outside the copied component slice — fall back cleanly to full render.
                    return false;
                }

                dst->OverlayAnchorIndex = (uint)((long)dst->OverlayAnchorIndex + nodeDelta);
            }

            if ((dst->Style.Flags & StyleFlags.OverlayPortal) != 0)
            {
                copiedHasOverlays = true;
            }

            uint prevFxIdx = dst->Style.VisualEffectIndex;
            if (prevFxIdx != 0)
            {
                _visualEffects[nextVisualEffectCount] = prevVisualEffects[prevFxIdx - 1];
                nextVisualEffectCount++;
                dst->Style.VisualEffectIndex = nextVisualEffectCount;
            }

            if (prevNodeExtIndices != null)
            {
                ushort prevExtIdx = prevNodeExtIndices[srcIdx];
                if (prevExtIdx != 0)
                {
                    NodeExt copiedExt = prevNodeExts[prevExtIdx - 1];
                    if (dst->Kind == ElementKind.RichText && copiedExt.RichSpanCount > 0)
                    {
                        uint dstSpanStart = nextRichTextSpanCount;
                        long spanBytes = (long)copiedExt.RichSpanCount * sizeof(RichTextSpan);
                        Buffer.MemoryCopy(
                            prevRichTextSpans + copiedExt.RichSpanStart,
                            _richTextSpans + dstSpanStart,
                            spanBytes,
                            spanBytes);
                        copiedExt.RichSpanStart = dstSpanStart;
                        nextRichTextSpanCount += copiedExt.RichSpanCount;
                    }

                    ushort prevCropIdx = copiedExt.ImageCropIndex;
                    if (prevCropIdx != 0)
                    {
                        _imageCrops[nextImageCropCount] = prevImageCrops[prevCropIdx - 1];
                        nextImageCropCount++;
                        copiedExt.ImageCropIndex = (ushort)nextImageCropCount;
                    }

                    ushort prevGradIdx = copiedExt.GradientIndex;
                    if (prevGradIdx != 0)
                    {
                        _gradients[nextGradientCount] = prevGradients[prevGradIdx - 1];
                        nextGradientCount++;
                        copiedExt.GradientIndex = (ushort)nextGradientCount;
                    }

                    if (dst->Kind == ElementKind.Canvas && copiedExt.CanvasCmdCount > 0)
                    {
                        uint dstCmdStart = nextCanvasCommandCount;
                        for (uint c = 0; c < copiedExt.CanvasCmdCount; c++)
                        {
                            CanvasCommand cmd = prevCanvasCommands[copiedExt.CanvasCmdStart + c];
                            if ((cmd.Op is CanvasOp.Polyline or CanvasOp.Path) && cmd.U1 > 0)
                            {
                                uint dstPtStart = nextCanvasPointCount;
                                long ptBytes = (long)cmd.U1 * sizeof(CanvasPoint);
                                Buffer.MemoryCopy(
                                    prevCanvasPoints + cmd.U0,
                                    _canvasPoints + dstPtStart,
                                    ptBytes,
                                    ptBytes);
                                cmd.U0 = dstPtStart;
                                nextCanvasPointCount += cmd.U1;
                            }

                            if (cmd.Op is CanvasOp.Rect or CanvasOp.Oval or CanvasOp.Path)
                            {
                                ushort prevFillGrad = CanvasCommand.DecodeFillGradientIndex(cmd.Aux);
                                if (prevFillGrad != 0)
                                {
                                    _gradients[nextGradientCount] = prevGradients[prevFillGrad - 1];
                                    nextGradientCount++;
                                    cmd.Aux = CanvasCommand.WithFillGradientIndex(cmd.Aux, (ushort)nextGradientCount);
                                }

                                if (cmd.Op == CanvasOp.Path)
                                {
                                    ushort prevStrokeGrad = CanvasCommand.DecodePathStrokeGradientIndex(cmd.P7);
                                    if (prevStrokeGrad != 0)
                                    {
                                        _gradients[nextGradientCount] = prevGradients[prevStrokeGrad - 1];
                                        nextGradientCount++;
                                        cmd.P7 = nextGradientCount;
                                    }
                                }
                            }
                            else if (cmd.Op == CanvasOp.Text)
                            {
                                cmd.U0 = cmd.U1 == 0
                                    ? dstUtf8Start
                                    : (uint)((long)cmd.U0 + utf8Delta);
                            }

                            _canvasCommands[nextCanvasCommandCount++] = cmd;
                        }

                        copiedExt.CanvasCmdStart = dstCmdStart;
                    }

                    _nodeExts[nextNodeExtCount] = copiedExt;
                    nextNodeExtCount++;
                    _nodeExtIndices[dstIdx] = (ushort)nextNodeExtCount;
                }
            }

            if (prevNodeEffectIndices != null)
            {
                ushort prevEffIdx = prevNodeEffectIndices[srcIdx];
                if (prevEffIdx != 0)
                {
                    NodeEffectExt copiedEff = prevNodeEffects[prevEffIdx - 1];
                    copiedEff.Flags &= ~NodeEffectFlags.HeroOverlay;
                    if (copiedEff.ExtraShadowCount > 0)
                    {
                        uint dstShadowStart = nextExtraShadowCount;
                        long shadowBytes = (long)copiedEff.ExtraShadowCount * sizeof(ExtraShadow);
                        Buffer.MemoryCopy(
                            prevExtraShadows + copiedEff.ExtraShadowStart,
                            _extraShadows + dstShadowStart,
                            shadowBytes,
                            shadowBytes);
                        copiedEff.ExtraShadowStart = (ushort)dstShadowStart;
                        nextExtraShadowCount += copiedEff.ExtraShadowCount;
                    }

                    if (copiedEff.InnerShadowCount > 0)
                    {
                        uint dstInnerStart = nextInnerShadowCount;
                        long innerBytes = (long)copiedEff.InnerShadowCount * sizeof(InnerShadow);
                        Buffer.MemoryCopy(
                            prevInnerShadows + copiedEff.InnerShadowStart,
                            _innerShadows + dstInnerStart,
                            innerBytes,
                            innerBytes);
                        copiedEff.InnerShadowStart = (ushort)dstInnerStart;
                        nextInnerShadowCount += copiedEff.InnerShadowCount;
                    }

                    if (copiedEff.FxDescriptorCount > 0)
                    {
                        uint dstFxStart = nextFxDescriptorCount;
                        long fxBytes = (long)copiedEff.FxDescriptorCount * sizeof(GpuFxDescriptor);
                        Buffer.MemoryCopy(
                            prevFxDescriptors + copiedEff.FxDescriptorStart,
                            _fxDescriptors + dstFxStart,
                            fxBytes,
                            fxBytes);
                        copiedEff.FxDescriptorStart = (ushort)dstFxStart;
                        nextFxDescriptorCount += copiedEff.FxDescriptorCount;
                    }

                    if (copiedEff.LightSceneIndex != 0)
                    {
                        LightSceneDesc copiedScene = prevLightScenes[copiedEff.LightSceneIndex - 1];
                        if (copiedScene.LightCount > 0)
                        {
                            uint dstLightStart = nextLightSourceCount;
                            long lightBytes = (long)copiedScene.LightCount * sizeof(LightSource);
                            Buffer.MemoryCopy(
                                prevLightSources + copiedScene.LightStart,
                                _lightSources + dstLightStart,
                                lightBytes,
                                lightBytes);
                            copiedScene.LightStart = (ushort)dstLightStart;
                            nextLightSourceCount += copiedScene.LightCount;
                        }

                        if (copiedScene.OccluderCount > 0)
                        {
                            uint dstOccStart = nextLightOccluderCount;
                            for (uint o = 0; o < copiedScene.OccluderCount; o++)
                            {
                                LightOccluder occ = prevLightOccluders[copiedScene.OccluderStart + o];
                                if (occ.TargetNodeIndex != ElementNode.NoneIndex)
                                {
                                    occ.TargetNodeIndex = (uint)((long)occ.TargetNodeIndex + nodeDelta);
                                }

                                _lightOccluders[dstOccStart + o] = occ;
                            }

                            copiedScene.OccluderStart = (ushort)dstOccStart;
                            nextLightOccluderCount += copiedScene.OccluderCount;
                        }

                        _lightScenes[nextLightSceneCount] = copiedScene;
                        nextLightSceneCount++;
                        copiedEff.LightSceneIndex = (byte)nextLightSceneCount;
                    }

                    _nodeEffects[nextNodeEffectCount] = copiedEff;
                    nextNodeEffectCount++;
                    _nodeEffectIndices[dstIdx] = (ushort)nextNodeEffectCount;
                    if (_arena.GetPreviousEffectHasRing(prevEffIdx))
                    {
                        _arena.SetActiveEffectHasRing((ushort)nextNodeEffectCount, true);
                    }
                }
            }

            if (dst->Kind is ElementKind.Text or ElementKind.RichText ||
                (dst->Kind == ElementKind.Icon && dst->TextUtf8Length > 0))
            {
                if (dst->TextUtf8Length == 0)
                {
                    dst->TextUtf8Offset = dstUtf8Start;
                }
                else
                {
                    if (dst->TextUtf8Offset < prevUtf8Start ||
                        (ulong)dst->TextUtf8Offset + dst->TextUtf8Length > prevUtf8End)
                    {
                        return false;
                    }

                    dst->TextUtf8Offset = (uint)((long)dst->TextUtf8Offset + utf8Delta);
                }
            }
        }

        long layoutExtBytes = (long)prevNodeCount * sizeof(NodeLayoutExt);
        NodeLayoutExt* prevNodeLayoutExts = _arena.GetPreviousNodeLayoutExtsPointer();
        Buffer.MemoryCopy(
            prevNodeLayoutExts + prevNodeStart,
            _nodeLayoutExts + dstNodeStart,
            layoutExtBytes,
            layoutExtBytes);

        uint lastDstRoot = (uint)((long)lastPrevRoot + nodeDelta);
        if (_depth == 0)
        {
            _rootNodeIndex = dstNodeStart;
        }
        else
        {
            ref ContainerStackEntry parentEntry = ref _stack[_depth - 1];
            ElementNode* parentNode = _nodes + parentEntry.NodeIndex;
            if (parentEntry.LastChildIndex == ElementNode.NoneIndex)
            {
                parentNode->FirstChildIndex = dstNodeStart;
            }
            else
            {
                (_nodes + parentEntry.LastChildIndex)->NextSiblingIndex = dstNodeStart;
            }

            parentEntry.LastChildIndex = lastDstRoot;
            parentNode->ChildCount += rootCount;
        }

        _nodeCount = dstNodeStart + prevNodeCount;
        _utf8ByteCount = dstUtf8Start + prevUtf8Length;
        _visualEffectCount = nextVisualEffectCount;
        _nodeExtCount = nextNodeExtCount;
        _richTextSpanCount = nextRichTextSpanCount;
        _imageCropCount = nextImageCropCount;
        _gradientCount = nextGradientCount;
        _canvasCommandCount = nextCanvasCommandCount;
        _canvasPointCount = nextCanvasPointCount;
        _nodeEffectCount = nextNodeEffectCount;
        _extraShadowCount = nextExtraShadowCount;
        _fxDescriptorCount = nextFxDescriptorCount;
        _innerShadowCount = nextInnerShadowCount;
        _lightSceneCount = nextLightSceneCount;
        _lightSourceCount = nextLightSourceCount;
        _lightOccluderCount = nextLightOccluderCount;
        if (copiedHasOverlays)
        {
            _hasOverlays = true;
        }

        _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex, _hasOverlays);
        _arena.SyncVisualEffectCount(_visualEffectCount);
        _arena.SyncNodeExtCounts(_nodeExtCount, _richTextSpanCount);
        _arena.SyncM5a2Counts(_imageCropCount, _gradientCount);
        _arena.SyncM5b1Counts(_canvasCommandCount, _canvasPointCount);
        _arena.SyncM6cCounts(_nodeEffectCount, _extraShadowCount);
        _arena.SyncM13Counts(
            _fxDescriptorCount,
            _innerShadowCount,
            _lightSceneCount,
            _lightSourceCount,
            _lightOccluderCount);
        _arena.CopyPreserveFocusBitsFromPreviousHalf(prevNodeStart, dstNodeStart, prevNodeCount);

        uint prevCompHighlights = _arena.PreviousComponentSelectionHighlightCount;
        if (prevCompHighlights > 0)
        {
            SelectionHighlight* prevHls = _arena.GetPreviousSelectionHighlightsPointer();
            for (uint i = 0; i < prevCompHighlights; i++)
            {
                SelectionHighlight hl = prevHls[i];
                if (hl.TargetNodeIndex >= prevNodeStart && hl.TargetNodeIndex < prevNodeEnd)
                {
                    uint dstTarget = (uint)((long)hl.TargetNodeIndex + nodeDelta);
                    _ = _arena.TryAddComponentSelectionHighlight(dstTarget, _nodeCount, hl.StartByte, hl.EndByte, hl.Color);
                }
            }
        }

        return true;
    }
}
