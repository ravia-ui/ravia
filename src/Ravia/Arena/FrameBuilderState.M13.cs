using Ravia.Bridge;

namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal readonly RenderCapabilities ActiveCapabilities =>
        _arena is not null ? _arena.ActiveCapabilities : RenderCapabilities.AllGpu;

    internal readonly bool IsHtmlFallback => _isHtmlFallback;

    internal void SetHtmlFallback(bool isHtmlFallback) => _isHtmlFallback = isHtmlFallback;

    internal readonly ColorToken ResolveFallbackFill(
        ColorToken explicitFallback,
        ColorToken baseBackground,
        ColorToken defaultSurface) =>
        _arena is not null
            ? FxFallbackPolicy.ResolveFallbackFill(explicitFallback, baseBackground, defaultSurface, in _arena.ActivePalette)
            : FxFallbackPolicy.ResolveFallbackFill(explicitFallback, baseBackground, defaultSurface);

    internal void AttachFxDescriptor(uint nodeIndex, in GpuFxDescriptor descriptor)
    {
        EnsureActive();
        if (nodeIndex == ElementNode.NoneIndex || nodeIndex >= _nodeCount || !descriptor.IsActive)
        {
            return;
        }

        GpuFxDescriptor sanitized = descriptor.Sanitize();
        if (!sanitized.IsActive)
        {
            return;
        }

        Span<GpuFxDescriptor> existing = stackalloc GpuFxDescriptor[NodeEffectExt.MaxFxDescriptorsPerNode];
        int count = CopyExistingFxDescriptors(nodeIndex, existing, out NodeEffectExt current, out ushort existingSlot);
        int newCount = count + 1;
        bool isTailSlice = current.FxDescriptorCount > 0 &&
                           (uint)current.FxDescriptorStart + current.FxDescriptorCount == _fxDescriptorCount;
        uint neededSlots = isTailSlice
            ? (uint)(newCount - current.FxDescriptorCount)
            : (uint)newCount;
        if (count >= NodeEffectExt.MaxFxDescriptorsPerNode ||
            (existingSlot == 0 && _nodeEffectCount >= FrameArena.MaxNodeEffects) ||
            _fxDescriptorCount + neededSlots > FrameArena.MaxFxDescriptors)
        {
            return;
        }

        existing[count++] = sanitized;
        if (sanitized.LayerMode == GpuFxLayerMode.Backdrop &&
            sanitized.Kind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass)
        {
            current.Flags |= NodeEffectFlags.BackdropActive;
        }

        CommitNodeFxDescriptors(nodeIndex, ref current, existingSlot, existing[..count]);
    }

    internal void AttachInnerShadows(uint nodeIndex, scoped ReadOnlySpan<InnerShadow> innerShadows)
    {
        EnsureActive();
        if (nodeIndex == ElementNode.NoneIndex || nodeIndex >= _nodeCount)
        {
            return;
        }

        NodeEffectExt current = GetOrDefaultNodeEffect(nodeIndex, out ushort existingSlot);
        if (innerShadows.IsEmpty)
        {
            current.InnerShadowStart = 0;
            current.InnerShadowCount = 0;
            CommitNodeEffectPreservingRing(nodeIndex, in current, existingSlot);
            return;
        }

        int count = Math.Min(innerShadows.Length, NodeEffectExt.MaxInnerShadowsPerNode);
        bool canOverwriteInPlace = current.InnerShadowCount > 0 &&
                                   count <= current.InnerShadowCount &&
                                   (uint)current.InnerShadowStart + current.InnerShadowCount <= _innerShadowCount;
        bool canGrowAtTail = !canOverwriteInPlace &&
                             current.InnerShadowCount > 0 &&
                             (uint)current.InnerShadowStart + current.InnerShadowCount == _innerShadowCount &&
                             (uint)current.InnerShadowStart + (uint)count <= FrameArena.MaxInnerShadows;
        if ((existingSlot == 0 && _nodeEffectCount >= FrameArena.MaxNodeEffects) ||
            (!canOverwriteInPlace && !canGrowAtTail && _innerShadowCount + (uint)count > FrameArena.MaxInnerShadows))
        {
            return;
        }

        ushort start;
        if (canOverwriteInPlace || canGrowAtTail)
        {
            start = current.InnerShadowStart;
            for (int i = 0; i < count; i++)
            {
                _innerShadows[start + i] = innerShadows[i];
            }

            if (canGrowAtTail)
            {
                _innerShadowCount = (uint)start + (uint)count;
            }
        }
        else
        {
            start = (ushort)_innerShadowCount;
            for (int i = 0; i < count; i++)
            {
                _innerShadows[_innerShadowCount++] = innerShadows[i];
            }
        }

        current.InnerShadowStart = start;
        current.InnerShadowCount = (byte)count;
        CommitNodeEffectPreservingRing(nodeIndex, in current, existingSlot);
        _arena.SyncM13Counts(_fxDescriptorCount, _innerShadowCount, _lightSceneCount, _lightSourceCount, _lightOccluderCount);
    }

    internal void AttachLightScene(
        uint nodeIndex,
        in LightSceneDesc scene,
        scoped ReadOnlySpan<LightSource> lights,
        scoped ReadOnlySpan<LightOccluder> occluders)
    {
        EnsureActive();
        if (nodeIndex == ElementNode.NoneIndex || nodeIndex >= _nodeCount)
        {
            return;
        }

        NodeEffectExt current = GetOrDefaultNodeEffect(nodeIndex, out ushort existingSlot);
        if ((existingSlot == 0 && _nodeEffectCount >= FrameArena.MaxNodeEffects) ||
            _lightSceneCount >= FrameArena.MaxLightScenes)
        {
            return;
        }

        int lightCount = Math.Min(lights.Length, LightSceneDesc.MaxLightsPerScene);
        int occluderCount = Math.Min(occluders.Length, LightSceneDesc.MaxOccludersPerScene);
        if (_lightSourceCount + (uint)lightCount > FrameArena.MaxLightSources ||
            _lightOccluderCount + (uint)occluderCount > FrameArena.MaxLightOccluders)
        {
            return;
        }

        ushort lightStart = lightCount > 0 ? (ushort)_lightSourceCount : (ushort)0;
        for (int i = 0; i < lightCount; i++)
        {
            LightSource src = lights[i];
            src.Flags &= (LightSourceFlags)0x03;
            src.Reserved = 0;
            if ((byte)src.Kind > (byte)LightKind.Directional)
            {
                src.Kind = LightKind.Point;
            }

            _lightSources[_lightSourceCount++] = src;
        }

        ushort occStart = occluderCount > 0 ? (ushort)_lightOccluderCount : (ushort)0;
        for (int i = 0; i < occluderCount; i++)
        {
            LightOccluder occ = occluders[i];
            if (occ.TargetNodeIndex != ElementNode.NoneIndex && occ.TargetNodeIndex >= _nodeCount)
            {
                occ.TargetNodeIndex = ElementNode.NoneIndex;
            }

            _lightOccluders[_lightOccluderCount++] = occ;
        }

        LightSceneDesc sanitized = scene;
        sanitized.LightStart = lightStart;
        sanitized.LightCount = (ushort)lightCount;
        sanitized.OccluderStart = occStart;
        sanitized.OccluderCount = (ushort)occluderCount;
        sanitized.MaxSteps = sanitized.MaxSteps == 0
            ? LightSceneDesc.DefaultTraceSteps
            : Math.Min(sanitized.MaxSteps, LightSceneDesc.MaxTraceSteps);
        sanitized.Flags &= (LightSceneFlags)0x000F;
        sanitized.AmbientIntensity = float.IsFinite(sanitized.AmbientIntensity)
            ? Math.Clamp(sanitized.AmbientIntensity, 0f, 2f)
            : 0f;
        sanitized.ShadowSoftness = float.IsFinite(sanitized.ShadowSoftness) && sanitized.ShadowSoftness >= 0f
            ? sanitized.ShadowSoftness
            : 0f;
        sanitized.ElevationScale = float.IsFinite(sanitized.ElevationScale) && sanitized.ElevationScale >= 0f
            ? sanitized.ElevationScale
            : 1f;

        _lightScenes[_lightSceneCount] = sanitized;
        _lightSceneCount++;
        byte sceneOneBased = (byte)_lightSceneCount;

        current.LightSceneIndex = sceneOneBased;
        CommitNodeEffectPreservingRing(nodeIndex, in current, existingSlot);
        _arena.SyncM13Counts(_fxDescriptorCount, _innerShadowCount, _lightSceneCount, _lightSourceCount, _lightOccluderCount);
    }

    internal void ApplyNodeFxPatch(uint nodeIndex, in NodeFxPatch patch, bool preserveDiagnosticsOverride = true)
    {
        EnsureActive();
        if (!patch.HasAny || nodeIndex == ElementNode.NoneIndex || nodeIndex >= _nodeCount)
        {
            return;
        }

        Span<GpuFxDescriptor> fxs = stackalloc GpuFxDescriptor[NodeEffectExt.MaxFxDescriptorsPerNode];
        int fxCount = CopyExistingFxDescriptors(nodeIndex, fxs, out NodeEffectExt current, out ushort existingSlot);
        if (existingSlot == 0 && _nodeEffectCount >= FrameArena.MaxNodeEffects)
        {
            return;
        }

        bool descriptorsModified = false;
        bool innerShadowModified = false;
        bool addedBackdropGlass = false;

        // 1. Backdrop Liquid / Fluted Glass
        if ((patch.Mask & NodeFxPatchMask.ClearBackdropGlass) != 0)
        {
            RemoveBackdropGlassDescriptors(fxs, ref fxCount);
            bool hasActiveSat = (current.Flags & NodeEffectFlags.HasBackdropSaturation) != 0 &&
                                MathF.Abs(current.BackdropSaturation - 1f) > 1e-4f;
            if (current.BackdropBlurPx <= 0f && !hasActiveSat)
            {
                current.Flags &= ~NodeEffectFlags.BackdropActive;
            }

            descriptorsModified = true;
        }
        else if ((patch.Mask & NodeFxPatchMask.BackdropGlass) != 0 &&
                 patch.BackdropFxKind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass)
        {
            RemoveBackdropGlassDescriptors(fxs, ref fxCount);
            if (fxCount < NodeEffectExt.MaxFxDescriptorsPerNode)
            {
                fxs[fxCount++] = new GpuFxDescriptor
                {
                    Kind = patch.BackdropFxKind,
                    LayerMode = GpuFxLayerMode.Backdrop,
                    Flags = patch.BackdropFxFlags | GpuFxFlags.ThemeAwareFallback,
                    Intensity = 1f,
                    Param0 = patch.GlassParam0,
                    Param1 = patch.GlassParam1,
                    Param2 = patch.GlassParam2,
                    Param3 = patch.GlassParam3,
                    Color0 = ColorToken.FromHexRgba(0xFFFFFF66u),
                    Color1 = ColorToken.Transparent,
                    Color2 = ColorToken.Transparent,
                    Color3 = ColorToken.Transparent,
                }.Sanitize();
                addedBackdropGlass = true;
            }

            descriptorsModified = true;
        }

        // 2. Dither / Grain modifiers (clear phase sweeps all descriptors; set phase targets DitherGrain first)
        bool setDither = (patch.Mask & NodeFxPatchMask.Dither) != 0;
        bool clearDither = (patch.Mask & NodeFxPatchMask.ClearDither) != 0;
        bool setGrain = (patch.Mask & NodeFxPatchMask.Grain) != 0;
        bool clearGrain = (patch.Mask & NodeFxPatchMask.ClearGrain) != 0;
        if (setDither || clearDither || setGrain || clearGrain)
        {
            if (clearDither || clearGrain || setGrain)
            {
                int write = 0;
                for (int i = 0; i < fxCount; i++)
                {
                    GpuFxDescriptor desc = fxs[i];
                    if (clearDither)
                    {
                        desc.Flags &= ~GpuFxFlags.Dither;
                    }

                    if (clearGrain)
                    {
                        desc.Flags &= ~GpuFxFlags.Grain;
                        if (desc.Kind == GpuFxKind.DitherGrain)
                        {
                            desc.Param3 = 0f;
                        }
                        else if (desc.Kind == GpuFxKind.LiquidGlass)
                        {
                            desc.Seed = 0f;
                        }
                    }
                    else if (setGrain && desc.Kind == GpuFxKind.LiquidGlass)
                    {
                        // Avoid double-applying film grain when a dedicated DitherGrain overlay is attached.
                        desc.Flags &= ~GpuFxFlags.Grain;
                        desc.Seed = 0f;
                    }

                    if (desc.Kind == GpuFxKind.DitherGrain &&
                        (desc.Flags & (GpuFxFlags.Dither | GpuFxFlags.Grain)) == 0)
                    {
                        continue;
                    }

                    fxs[write++] = desc.Sanitize();
                }

                fxCount = write;
            }

            if (setDither || setGrain)
            {
                int targetIdx = FindDitherGrainHost(fxs, fxCount, requireGrainSlot: setGrain);
                if (targetIdx >= 0)
                {
                    GpuFxDescriptor host = fxs[targetIdx];
                    if (setDither)
                    {
                        host.Flags |= GpuFxFlags.Dither;
                    }

                    if (setGrain)
                    {
                        host.Flags |= GpuFxFlags.Grain;
                        host.Param3 = patch.GrainIntensity;
                    }

                    fxs[targetIdx] = host.Sanitize();
                }
                else if (fxCount < NodeEffectExt.MaxFxDescriptorsPerNode)
                {
                    GpuFxFlags dgFlags = (setDither ? GpuFxFlags.Dither : GpuFxFlags.None) |
                                         (setGrain ? GpuFxFlags.Grain : GpuFxFlags.None);
                    fxs[fxCount++] = new GpuFxDescriptor
                    {
                        Kind = GpuFxKind.DitherGrain,
                        LayerMode = GpuFxLayerMode.Overlay,
                        Flags = dgFlags,
                        Intensity = 1f,
                        Param3 = setGrain ? patch.GrainIntensity : 0f,
                        Color0 = ColorToken.Transparent,
                        Color1 = ColorToken.Transparent,
                        Color2 = ColorToken.Transparent,
                        Color3 = ColorToken.Transparent,
                    }.Sanitize();
                }
            }

            descriptorsModified = true;
        }

        // 3. Shimmer overlay
        bool shimmerExplicitColor = (patch.Mask & NodeFxPatchMask.ShimmerColor) != 0;
        bool shimmerFallbackColor = (patch.Mask & NodeFxPatchMask.ShimmerColorFallback) != 0;
        if ((patch.Mask & NodeFxPatchMask.ClearShimmer) != 0)
        {
            RemoveFxKind(fxs, ref fxCount, GpuFxKind.Shimmer);
            descriptorsModified = true;
        }
        else if ((patch.Mask & NodeFxPatchMask.Shimmer) != 0)
        {
            int existingShimmerIdx = FindFxKindIndex(fxs, fxCount, GpuFxKind.Shimmer);
            bool hasExistingShimmer = existingShimmerIdx >= 0;
            ColorToken existingShimmerColor = hasExistingShimmer ? fxs[existingShimmerIdx].Color0 : default;
            RemoveFxKind(fxs, ref fxCount, GpuFxKind.Shimmer);
            if (fxCount < NodeEffectExt.MaxFxDescriptorsPerNode)
            {
                fxs[fxCount++] = new GpuFxDescriptor
                {
                    Kind = GpuFxKind.Shimmer,
                    LayerMode = GpuFxLayerMode.Overlay,
                    Flags = GpuFxFlags.TimeAnimated,
                    Intensity = 1f,
                    Param0 = patch.ShimmerAngleRad,
                    Param1 = 0.25f,
                    Param2 = patch.ShimmerSpeed,
                    Color0 = ResolveDirectFxColor(
                        hasExistingShimmer,
                        existingShimmerColor,
                        patch.ShimmerColor,
                        shimmerExplicitColor,
                        shimmerFallbackColor,
                        ColorToken.FromHexRgba(0xFFFFFF44u)),
                    Color1 = ColorToken.Transparent,
                    Color2 = ColorToken.Transparent,
                    Color3 = ColorToken.Transparent,
                }.Sanitize();
            }

            descriptorsModified = true;
        }
        else if (shimmerExplicitColor || shimmerFallbackColor)
        {
            int existingShimmerIdx = FindFxKindIndex(fxs, fxCount, GpuFxKind.Shimmer);
            if (existingShimmerIdx >= 0)
            {
                GpuFxDescriptor updated = fxs[existingShimmerIdx];
                updated.Color0 = ResolveDirectFxColor(
                    hasExisting: true,
                    updated.Color0,
                    patch.ShimmerColor,
                    shimmerExplicitColor,
                    shimmerFallbackColor,
                    ColorToken.FromHexRgba(0xFFFFFF44u));
                fxs[existingShimmerIdx] = updated.Sanitize();
                descriptorsModified = true;
            }
        }

        // 4. Outer SDF Ring Glow
        bool glowExplicitColor = (patch.Mask & NodeFxPatchMask.RingGlowColor) != 0;
        bool glowFallbackColor = (patch.Mask & NodeFxPatchMask.RingGlowColorFallback) != 0;
        if ((patch.Mask & NodeFxPatchMask.ClearRingGlow) != 0)
        {
            RemoveFxKind(fxs, ref fxCount, GpuFxKind.RingGlow);
            descriptorsModified = true;
        }
        else if ((patch.Mask & NodeFxPatchMask.RingGlow) != 0)
        {
            int existingGlowIdx = FindFxKindIndex(fxs, fxCount, GpuFxKind.RingGlow);
            bool hasExistingGlow = existingGlowIdx >= 0;
            ColorToken existingGlowColor = hasExistingGlow ? fxs[existingGlowIdx].Color0 : default;
            RemoveFxKind(fxs, ref fxCount, GpuFxKind.RingGlow);
            if (fxCount < NodeEffectExt.MaxFxDescriptorsPerNode)
            {
                fxs[fxCount++] = new GpuFxDescriptor
                {
                    Kind = GpuFxKind.RingGlow,
                    LayerMode = GpuFxLayerMode.Overlay,
                    Flags = GpuFxFlags.None,
                    Intensity = patch.RingGlowIntensity,
                    Param0 = patch.RingGlowRadiusPx,
                    Color0 = ResolveDirectFxColor(
                        hasExistingGlow,
                        existingGlowColor,
                        patch.RingGlowColor,
                        glowExplicitColor,
                        glowFallbackColor,
                        ColorToken.FromTheme(ThemeColorId.FocusRing)),
                    Color1 = ColorToken.Transparent,
                    Color2 = ColorToken.Transparent,
                    Color3 = ColorToken.Transparent,
                }.Sanitize();
            }

            descriptorsModified = true;
        }
        else if (glowExplicitColor || glowFallbackColor)
        {
            int existingGlowIdx = FindFxKindIndex(fxs, fxCount, GpuFxKind.RingGlow);
            if (existingGlowIdx >= 0)
            {
                GpuFxDescriptor updated = fxs[existingGlowIdx];
                updated.Color0 = ResolveDirectFxColor(
                    hasExisting: true,
                    updated.Color0,
                    patch.RingGlowColor,
                    glowExplicitColor,
                    glowFallbackColor,
                    ColorToken.FromTheme(ThemeColorId.FocusRing));
                fxs[existingGlowIdx] = updated.Sanitize();
                descriptorsModified = true;
            }
        }

        // 5. Inner Shadow
        bool innerExplicitColor = (patch.Mask & NodeFxPatchMask.InnerShadowColor) != 0;
        bool innerFallbackColor = (patch.Mask & NodeFxPatchMask.InnerShadowColorFallback) != 0;
        bool hasExistingInner = current.InnerShadowCount > 0 &&
                                (uint)current.InnerShadowStart + current.InnerShadowCount <= _innerShadowCount;
        if ((patch.Mask & NodeFxPatchMask.ClearInnerShadow) != 0)
        {
            current.InnerShadowStart = 0;
            current.InnerShadowCount = 0;
            innerShadowModified = true;
        }
        else if ((patch.Mask & NodeFxPatchMask.InnerShadow) != 0)
        {
            ColorToken existingInnerColor = hasExistingInner ? _innerShadows[current.InnerShadowStart].Color : default;
            ColorToken nextInnerColor = ResolveDirectFxColor(
                hasExistingInner,
                existingInnerColor,
                patch.InnerShadow.Color,
                innerExplicitColor,
                innerFallbackColor,
                patch.InnerShadow.Color);
            var nextInner = new InnerShadow(
                patch.InnerShadow.OffsetX,
                patch.InnerShadow.OffsetY,
                patch.InnerShadow.BlurPx,
                patch.InnerShadow.SpreadPx,
                nextInnerColor);
            if (hasExistingInner)
            {
                _innerShadows[current.InnerShadowStart] = nextInner;
                current.InnerShadowCount = 1;
            }
            else if (_innerShadowCount < FrameArena.MaxInnerShadows)
            {
                current.InnerShadowStart = (ushort)_innerShadowCount;
                current.InnerShadowCount = 1;
                _innerShadows[_innerShadowCount++] = nextInner;
            }

            innerShadowModified = true;
        }
        else if ((innerExplicitColor || innerFallbackColor) && hasExistingInner)
        {
            InnerShadow cur = _innerShadows[current.InnerShadowStart];
            ColorToken nextInnerColor = ResolveDirectFxColor(
                hasExisting: true,
                cur.Color,
                patch.InnerShadow.Color,
                innerExplicitColor,
                innerFallbackColor,
                cur.Color);
            _innerShadows[current.InnerShadowStart] = new InnerShadow(
                cur.OffsetX,
                cur.OffsetY,
                cur.BlurPx,
                cur.SpreadPx,
                nextInnerColor);
            innerShadowModified = true;
        }

        if (descriptorsModified)
        {
            bool canOverwriteInPlace = current.FxDescriptorCount > 0 &&
                                       fxCount <= current.FxDescriptorCount &&
                                       (uint)current.FxDescriptorStart + current.FxDescriptorCount <= _fxDescriptorCount;
            bool canGrowAtTail = !canOverwriteInPlace &&
                                 current.FxDescriptorCount > 0 &&
                                 (uint)current.FxDescriptorStart + current.FxDescriptorCount == _fxDescriptorCount &&
                                 (uint)current.FxDescriptorStart + (uint)fxCount <= FrameArena.MaxFxDescriptors;
            if (addedBackdropGlass &&
                (canOverwriteInPlace || canGrowAtTail || _fxDescriptorCount + (uint)fxCount <= FrameArena.MaxFxDescriptors))
            {
                current.Flags |= NodeEffectFlags.BackdropActive;
            }

            CommitNodeFxDescriptors(nodeIndex, ref current, existingSlot, fxs[..fxCount]);
        }
        else if (innerShadowModified)
        {
            CommitNodeEffectPreservingRing(nodeIndex, in current, existingSlot);
            _arena.SyncM13Counts(_fxDescriptorCount, _innerShadowCount, _lightSceneCount, _lightSourceCount, _lightOccluderCount);
        }

        if (preserveDiagnosticsOverride && _componentHost is { HasDiagnosticsOverrides: true })
        {
            ref readonly ElementNode node = ref _nodes[nodeIndex];
            if (node.ComponentId != 0 &&
                node.StableKey != 0 &&
                _componentHost.TryGetDiagnosticsStyleOverride(node.ComponentId, node.StableKey, out StyleOverride diagPatch))
            {
                if (diagPatch.HasEffects)
                {
                    ApplyNodeEffectPatch(nodeIndex, in diagPatch.Effects, preserveDiagnosticsOverride: false);
                }

                if (diagPatch.HasFxPatch)
                {
                    ApplyNodeFxPatch(nodeIndex, in diagPatch.FxPatch, preserveDiagnosticsOverride: false);
                }
            }
        }
    }

    internal readonly bool HasBackdropGlassDescriptor(in NodeEffectExt effect)
    {
        if (effect.FxDescriptorCount == 0 ||
            (uint)effect.FxDescriptorStart + effect.FxDescriptorCount > _fxDescriptorCount)
        {
            return false;
        }

        int count = Math.Min((int)effect.FxDescriptorCount, NodeEffectExt.MaxFxDescriptorsPerNode);
        for (int i = 0; i < count; i++)
        {
            GpuFxDescriptor d = _fxDescriptors[effect.FxDescriptorStart + i];
            if (d.LayerMode == GpuFxLayerMode.Backdrop &&
                d.Kind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass)
            {
                return true;
            }
        }

        return false;
    }

    internal void ClearBackdropGlassForM6cClear(uint nodeIndex, ref NodeEffectExt current)
    {
        if (current.FxDescriptorCount == 0)
        {
            return;
        }

        Span<GpuFxDescriptor> fxs = stackalloc GpuFxDescriptor[NodeEffectExt.MaxFxDescriptorsPerNode];
        int count = Math.Min((int)current.FxDescriptorCount, NodeEffectExt.MaxFxDescriptorsPerNode);
        if ((uint)current.FxDescriptorStart + (uint)count > _fxDescriptorCount)
        {
            current.FxDescriptorStart = 0;
            current.FxDescriptorCount = 0;
            return;
        }

        int kept = 0;
        for (int i = 0; i < count; i++)
        {
            GpuFxDescriptor d = _fxDescriptors[current.FxDescriptorStart + i];
            if (d.LayerMode == GpuFxLayerMode.Backdrop &&
                d.Kind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass)
            {
                continue;
            }

            fxs[kept++] = d;
        }

        if (kept == count)
        {
            return;
        }

        if (kept == 0)
        {
            current.FxDescriptorStart = 0;
            current.FxDescriptorCount = 0;
        }
        else
        {
            // Overwrite in place within this node's exclusive active-frame slice (never fails even at MaxFxDescriptors).
            for (int i = 0; i < kept; i++)
            {
                _fxDescriptors[current.FxDescriptorStart + i] = fxs[i];
            }

            current.FxDescriptorCount = (byte)kept;
        }

        _ = nodeIndex;
    }

    internal uint OpenSystemMaterial(
        in Style style,
        WindowMaterial material,
        ColorToken fallbackColor,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        string? ariaLabel)
    {
        EnsureActive();
        bool degradeGlass = _arena.AccessibilityPreferences.ShouldDegradeGlass ||
                            (_componentHost is not null && _componentHost.AccessibilityPreferences.ShouldDegradeGlass);

        ref readonly ThemePalette palette = ref _arena.ActivePalette;
        bool backgroundOpaque = FxFallbackPolicy.IsOpaque(style.Background, in palette);

        if (material != WindowMaterial.None &&
            (_arena.ActiveCapabilities & RenderCapabilities.SystemMaterial) != 0 &&
            !degradeGlass &&
            componentId != 0 &&
            stableKey != 0 &&
            !backgroundOpaque &&
            _componentHost is { NativeHostSlots.HasActiveBackend: true, SystemMaterialProvider: { IsSupported: true } provider } &&
            provider.TryAcquireMaterialSurface(new ComponentId(componentId), stableKey, material, out INativeHostSurface? underlay))
        {
            return OpenNativeHost(in style, underlay, componentId, stableKey, interaction, eventSlotId, ariaLabel);
        }

        Style fallbackStyle = style;
        if (!backgroundOpaque)
        {
            fallbackStyle.Background = FxFallbackPolicy.ResolveFallbackFill(
                fallbackColor,
                style.Background,
                ColorToken.FromTheme(ThemeColorId.Surface),
                in palette);
        }

        uint nodeIdx = OpenContainer(in fallbackStyle, componentId, stableKey, interaction, eventSlotId);
        if (nodeIdx != ElementNode.NoneIndex && !string.IsNullOrEmpty(ariaLabel))
        {
            SetAccessibilityLabel(nodeIdx, componentId, stableKey, ariaLabel);
        }

        return nodeIdx;
    }

    internal void CloseSystemMaterial() => CloseContainer();

    private NodeEffectExt GetOrDefaultNodeEffect(uint nodeIndex, out ushort existingSlot)
    {
        existingSlot = _nodeEffectIndices[nodeIndex];
        return existingSlot != 0 && existingSlot <= _nodeEffectCount
            ? _nodeEffects[existingSlot - 1]
            : NodeEffectExt.Default;
    }

    private int CopyExistingFxDescriptors(
        uint nodeIndex,
        Span<GpuFxDescriptor> dest,
        out NodeEffectExt current,
        out ushort existingSlot)
    {
        current = GetOrDefaultNodeEffect(nodeIndex, out existingSlot);
        if (current.FxDescriptorCount == 0 ||
            (uint)current.FxDescriptorStart + current.FxDescriptorCount > _fxDescriptorCount)
        {
            current.FxDescriptorStart = 0;
            current.FxDescriptorCount = 0;
            return 0;
        }

        int count = Math.Min((int)current.FxDescriptorCount, dest.Length);
        for (int i = 0; i < count; i++)
        {
            dest[i] = _fxDescriptors[current.FxDescriptorStart + i];
        }

        return count;
    }

    private void CommitNodeFxDescriptors(
        uint nodeIndex,
        ref NodeEffectExt current,
        ushort existingSlot,
        ReadOnlySpan<GpuFxDescriptor> descriptors)
    {
        if (descriptors.IsEmpty)
        {
            current.FxDescriptorStart = 0;
            current.FxDescriptorCount = 0;
        }
        else if (current.FxDescriptorCount > 0 &&
                 descriptors.Length <= current.FxDescriptorCount &&
                 (uint)current.FxDescriptorStart + current.FxDescriptorCount <= _fxDescriptorCount)
        {
            // Overwrite in place within this node's exclusive active-frame slice so shrink/update never fails at capacity.
            for (int i = 0; i < descriptors.Length; i++)
            {
                _fxDescriptors[current.FxDescriptorStart + i] = descriptors[i];
            }

            current.FxDescriptorCount = (byte)descriptors.Length;
        }
        else if (current.FxDescriptorCount > 0 &&
                 (uint)current.FxDescriptorStart + current.FxDescriptorCount == _fxDescriptorCount &&
                 (uint)current.FxDescriptorStart + (uint)descriptors.Length <= FrameArena.MaxFxDescriptors)
        {
            // Grow the tail node's contiguous slice in place so sequential attachments consume O(N) instead of O(N^2) slots.
            for (int i = 0; i < descriptors.Length; i++)
            {
                _fxDescriptors[current.FxDescriptorStart + i] = descriptors[i];
            }

            _fxDescriptorCount = (uint)current.FxDescriptorStart + (uint)descriptors.Length;
            current.FxDescriptorCount = (byte)descriptors.Length;
        }
        else if (_fxDescriptorCount + (uint)descriptors.Length <= FrameArena.MaxFxDescriptors)
        {
            current.FxDescriptorStart = (ushort)_fxDescriptorCount;
            current.FxDescriptorCount = (byte)descriptors.Length;
            for (int i = 0; i < descriptors.Length; i++)
            {
                _fxDescriptors[_fxDescriptorCount++] = descriptors[i];
            }
        }

        CommitNodeEffectPreservingRing(nodeIndex, in current, existingSlot);
        _arena.SyncM13Counts(_fxDescriptorCount, _innerShadowCount, _lightSceneCount, _lightSourceCount, _lightOccluderCount);
    }

    private void CommitNodeEffectPreservingRing(uint nodeIndex, in NodeEffectExt effect, ushort existingSlot)
    {
        bool hadRing = existingSlot != 0 && _arena.GetActiveEffectHasRing(existingSlot);
        if (effect.IsEmpty)
        {
            _nodeEffectIndices[nodeIndex] = 0;
            _arena.SyncM6cCounts(_nodeEffectCount, _extraShadowCount);
            return;
        }

        if (existingSlot != 0 && existingSlot <= _nodeEffectCount)
        {
            _nodeEffects[existingSlot - 1] = effect;
            _arena.SetActiveEffectHasRing(existingSlot, hadRing);
            _arena.SyncM6cCounts(_nodeEffectCount, _extraShadowCount);
            return;
        }

        if (_nodeEffectCount >= FrameArena.MaxNodeEffects)
        {
            return;
        }

        _nodeEffects[_nodeEffectCount] = effect;
        _nodeEffectCount++;
        ushort newSlot = (ushort)_nodeEffectCount;
        _nodeEffectIndices[nodeIndex] = newSlot;
        _arena.SetActiveEffectHasRing(newSlot, false);
        _arena.SyncM6cCounts(_nodeEffectCount, _extraShadowCount);
    }

    private static void RemoveBackdropGlassDescriptors(Span<GpuFxDescriptor> fxs, ref int count)
    {
        int dst = 0;
        for (int i = 0; i < count; i++)
        {
            if (fxs[i].LayerMode == GpuFxLayerMode.Backdrop &&
                fxs[i].Kind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass)
            {
                continue;
            }

            fxs[dst++] = fxs[i];
        }

        count = dst;
    }

    private static int FindFxKindIndex(ReadOnlySpan<GpuFxDescriptor> fxs, int count, GpuFxKind kind)
    {
        for (int i = 0; i < count; i++)
        {
            if (fxs[i].Kind == kind)
            {
                return i;
            }
        }

        return -1;
    }

    private static ColorToken ResolveDirectFxColor(
        bool hasExisting,
        ColorToken existingColor,
        ColorToken patchColor,
        bool hasExplicitColor,
        bool hasFallbackColor,
        ColorToken defaultFallback)
    {
        if (hasExplicitColor)
        {
            return patchColor;
        }

        if (hasFallbackColor)
        {
            if (hasExisting && existingColor.IsVisible)
            {
                return existingColor;
            }

            return patchColor.IsVisible ? patchColor : defaultFallback;
        }

        return patchColor.IsVisible ? patchColor : defaultFallback;
    }

    private static void RemoveFxKind(Span<GpuFxDescriptor> fxs, ref int count, GpuFxKind kind)
    {
        int dst = 0;
        for (int i = 0; i < count; i++)
        {
            if (fxs[i].Kind == kind)
            {
                continue;
            }

            fxs[dst++] = fxs[i];
        }

        count = dst;
    }

    private static int FindDitherGrainHost(ReadOnlySpan<GpuFxDescriptor> fxs, int count, bool requireGrainSlot)
    {
        for (int i = 0; i < count; i++)
        {
            if (fxs[i].Kind == GpuFxKind.DitherGrain)
            {
                return i;
            }
        }

        if (requireGrainSlot)
        {
            return -1;
        }

        for (int i = 0; i < count; i++)
        {
            if (fxs[i].Kind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass or GpuFxKind.MeshGradient)
            {
                return i;
            }
        }

        return -1;
    }
}
