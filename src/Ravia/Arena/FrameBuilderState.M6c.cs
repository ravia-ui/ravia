namespace Ravia;

/// <summary>Active route layer context tracked on <see cref="FrameBuilderState"/> for cross-route <see cref="HeroKey"/> flights.</summary>
internal readonly struct HeroRouteContext
{
    public readonly uint TransitionGeneration;
    public readonly uint RouteLayerKey;
    public readonly bool IsOutgoing;
    public readonly float Progress;
    public readonly bool TransitionActive;
    public readonly bool IsValid;

    public HeroRouteContext(
        uint transitionGeneration,
        uint routeLayerKey,
        bool isOutgoing,
        float progress,
        bool transitionActive)
    {
        TransitionGeneration = transitionGeneration;
        RouteLayerKey = routeLayerKey;
        IsOutgoing = isOutgoing;
        Progress = Math.Clamp(float.IsFinite(progress) ? progress : 1f, 0f, 1f);
        TransitionActive = transitionActive;
        IsValid = routeLayerKey != 0u;
    }
}

internal unsafe partial struct FrameBuilderState
{
    private const int MaxHeroRouteDepth = 4;

    internal readonly HeroRouteContext ActiveHeroRoute => _heroRouteOverflowDepth > 0
        ? default
        : _heroRouteDepth switch
        {
            1 => _heroRoute0,
            2 => _heroRoute1,
            3 => _heroRoute2,
            4 => _heroRoute3,
            _ => default,
        };

    internal void PushHeroRouteLayer(
        uint transitionGeneration,
        uint routeLayerKey,
        bool isOutgoing,
        float progress,
        bool transitionActive)
    {
        EnsureActive();
        var ctx = new HeroRouteContext(transitionGeneration, routeLayerKey, isOutgoing, progress, transitionActive);
        if (_heroRouteDepth >= MaxHeroRouteDepth)
        {
            _heroRouteOverflowDepth++;
            return;
        }

        switch (_heroRouteDepth)
        {
            case 0: _heroRoute0 = ctx; break;
            case 1: _heroRoute1 = ctx; break;
            case 2: _heroRoute2 = ctx; break;
            case 3: _heroRoute3 = ctx; break;
        }
        _heroRouteDepth++;
    }

    internal void PopHeroRouteLayer()
    {
        if (_heroRouteOverflowDepth > 0)
        {
            _heroRouteOverflowDepth--;
        }
        else if (_heroRouteDepth > 0)
        {
            _heroRouteDepth--;
        }
    }

    internal void RegisterHeroTarget(ComponentId ownerId, HeroKey heroKey, uint nodeIndex)
    {
        EnsureActive();
        if (!heroKey.IsValid || nodeIndex == ElementNode.NoneIndex || nodeIndex >= _nodeCount || _componentHost is null)
        {
            return;
        }

        _componentHost.RegisterHeroTarget(ownerId, heroKey, nodeIndex, ActiveHeroRoute);
    }

    internal void AttachNodeEffect(
        uint nodeIndex,
        in NodeEffectExt effect,
        scoped ReadOnlySpan<ExtraShadow> extraShadows,
        bool preserveExistingM13 = true)
    {
        EnsureActive();
        if (nodeIndex == ElementNode.NoneIndex || nodeIndex >= _nodeCount)
        {
            return;
        }

        NodeEffectExt copy = effect;
        copy.BackdropBlurPx = float.IsFinite(copy.BackdropBlurPx) && copy.BackdropBlurPx > 0f
            ? MathF.Min(copy.BackdropBlurPx, NodeEffectExt.MaxBlurRadiusPx)
            : 0f;
        copy.ForegroundBlurPx = float.IsFinite(copy.ForegroundBlurPx) && copy.ForegroundBlurPx > 0f
            ? MathF.Min(copy.ForegroundBlurPx, NodeEffectExt.MaxBlurRadiusPx)
            : 0f;
        if ((copy.Flags & NodeEffectFlags.HasBackdropSaturation) != 0)
        {
            copy.BackdropSaturation = float.IsFinite(copy.BackdropSaturation)
                ? Math.Clamp(copy.BackdropSaturation, 0f, NodeEffectExt.MaxBackdropSaturation)
                : 1f;
        }

        if (!extraShadows.IsEmpty)
        {
            int count = Math.Min(extraShadows.Length, NodeEffectExt.MaxExtraShadowsPerNode);
            if (_extraShadowCount + (uint)count <= FrameArena.MaxExtraShadows)
            {
                copy.ExtraShadowStart = (ushort)_extraShadowCount;
                copy.ExtraShadowCount = (byte)count;
                for (int i = 0; i < count; i++)
                {
                    _extraShadows[_extraShadowCount++] = extraShadows[i];
                }
            }
            else
            {
                copy.ExtraShadowStart = 0;
                copy.ExtraShadowCount = 0;
            }
        }
        else if (copy.ExtraShadowCount > 0 &&
                 (uint)copy.ExtraShadowStart + copy.ExtraShadowCount > _extraShadowCount)
        {
            copy.ExtraShadowStart = 0;
            copy.ExtraShadowCount = 0;
        }

        ushort existingIdx = _nodeEffectIndices[nodeIndex];
        if (preserveExistingM13 && existingIdx != 0 && existingIdx <= _nodeEffectCount)
        {
            NodeEffectExt prev = _nodeEffects[existingIdx - 1];
            if (copy.InnerShadowCount == 0 && prev.InnerShadowCount != 0)
            {
                copy.InnerShadowCount = prev.InnerShadowCount;
                copy.InnerShadowStart = prev.InnerShadowStart;
            }

            if (copy.FxDescriptorCount == 0 && prev.FxDescriptorCount != 0)
            {
                copy.FxDescriptorStart = prev.FxDescriptorStart;
                copy.FxDescriptorCount = prev.FxDescriptorCount;
                if (HasBackdropGlassDescriptor(in copy))
                {
                    copy.Flags |= NodeEffectFlags.BackdropActive;
                }
            }

            if (copy.LightSceneIndex == 0 && prev.LightSceneIndex != 0)
            {
                copy.LightSceneIndex = prev.LightSceneIndex;
            }
        }

        if (copy.IsEmpty)
        {
            _nodeEffectIndices[nodeIndex] = 0;
            _arena.SyncM6cCounts(_nodeEffectCount, _extraShadowCount);
            return;
        }

        if (existingIdx != 0 && existingIdx <= _nodeEffectCount)
        {
            _nodeEffects[existingIdx - 1] = copy;
            _arena.SetActiveEffectHasRing(existingIdx, false);
            _arena.SyncM6cCounts(_nodeEffectCount, _extraShadowCount);
            return;
        }

        if (_nodeEffectCount >= FrameArena.MaxNodeEffects)
        {
            return;
        }

        _nodeEffects[_nodeEffectCount] = copy;
        _nodeEffectCount++;
        ushort newSlot = (ushort)_nodeEffectCount;
        _nodeEffectIndices[nodeIndex] = newSlot;
        _arena.SetActiveEffectHasRing(newSlot, false);
        _arena.SyncM6cCounts(_nodeEffectCount, _extraShadowCount);
    }

    internal void ApplyNodeEffectPatch(uint nodeIndex, in NodeEffectPatch patch, bool preserveDiagnosticsOverride = true)
    {
        EnsureActive();
        if (!patch.HasAny || nodeIndex == ElementNode.NoneIndex || nodeIndex >= _nodeCount)
        {
            return;
        }

        NodeEffectExt current = NodeEffectExt.Default;
        ushort existingIdx = _nodeEffectIndices[nodeIndex];
        if (existingIdx != 0 && existingIdx <= _nodeEffectCount)
        {
            current = _nodeEffects[existingIdx - 1];
        }

        if ((patch.Mask & NodeEffectPatchMask.ClearBackdrop) != 0)
        {
            current.BackdropBlurPx = 0f;
            current.BackdropSaturation = 0f;
            current.Flags &= ~(NodeEffectFlags.BackdropActive | NodeEffectFlags.HasBackdropSaturation | NodeEffectFlags.BackdropFallbackSolid);
            ClearBackdropGlassForM6cClear(nodeIndex, ref current);
        }

        if ((patch.Mask & NodeEffectPatchMask.BackdropBlur) != 0)
        {
            current.BackdropBlurPx = patch.BackdropBlurPx;
            bool hasActiveSat = (current.Flags & NodeEffectFlags.HasBackdropSaturation) != 0 &&
                                MathF.Abs(current.BackdropSaturation - 1f) > 1e-4f;
            if (patch.BackdropBlurPx > 0f || hasActiveSat || HasBackdropGlassDescriptor(in current))
            {
                current.Flags |= NodeEffectFlags.BackdropActive;
            }
            else
            {
                current.Flags &= ~NodeEffectFlags.BackdropActive;
            }
        }

        if ((patch.Mask & NodeEffectPatchMask.BackdropSaturation) != 0)
        {
            current.BackdropSaturation = patch.BackdropSaturation;
            current.Flags |= NodeEffectFlags.HasBackdropSaturation;
            if (current.BackdropBlurPx > 0f || MathF.Abs(patch.BackdropSaturation - 1f) > 1e-4f || HasBackdropGlassDescriptor(in current))
            {
                current.Flags |= NodeEffectFlags.BackdropActive;
            }
            else
            {
                current.Flags &= ~NodeEffectFlags.BackdropActive;
            }
        }

        if ((patch.Mask & NodeEffectPatchMask.BackdropFallbackColor) != 0)
        {
            current.BackdropFallbackColor = patch.BackdropFallbackColor;
        }

        if ((patch.Mask & NodeEffectPatchMask.BackdropFallbackSolid) != 0)
        {
            if (patch.BackdropFallbackSolid)
            {
                current.Flags |= NodeEffectFlags.BackdropFallbackSolid;
            }
            else
            {
                current.Flags &= ~NodeEffectFlags.BackdropFallbackSolid;
            }
        }

        if ((patch.Mask & NodeEffectPatchMask.ClearForegroundBlur) != 0)
        {
            current.ForegroundBlurPx = 0f;
            current.Flags &= ~NodeEffectFlags.ForegroundBlurDecal;
        }

        if ((patch.Mask & NodeEffectPatchMask.ForegroundBlur) != 0)
        {
            current.ForegroundBlurPx = patch.ForegroundBlurPx;
            if (patch.ForegroundBlurPx > 0f)
            {
                current.Flags |= NodeEffectFlags.ForegroundBlurDecal;
            }
            else
            {
                current.Flags &= ~NodeEffectFlags.ForegroundBlurDecal;
            }
        }

        Span<ExtraShadow> shadows = stackalloc ExtraShadow[NodeEffectExt.MaxExtraShadowsPerNode];
        int nonRingCount = 0;
        bool hasRing = false;
        ExtraShadow ringShadow = default;
        bool shadowsModified = false;

        bool existingHasRing = existingIdx != 0 && _arena.GetActiveEffectHasRing(existingIdx);
        if (current.ExtraShadowCount > 0 &&
            (uint)current.ExtraShadowStart + current.ExtraShadowCount <= _extraShadowCount)
        {
            int existingCount = Math.Min((int)current.ExtraShadowCount, NodeEffectExt.MaxExtraShadowsPerNode);
            int existingNonRingCount = existingHasRing && existingCount > 0 ? existingCount - 1 : existingCount;
            for (int i = 0; i < existingNonRingCount; i++)
            {
                shadows[nonRingCount++] = _extraShadows[current.ExtraShadowStart + i];
            }

            if (existingHasRing && existingCount > 0)
            {
                ringShadow = _extraShadows[current.ExtraShadowStart + existingCount - 1];
                hasRing = ringShadow.SpreadPx > 0f && ringShadow.Color.IsVisible;
            }
        }

        if ((patch.Mask & NodeEffectPatchMask.ClearExtraShadows) != 0)
        {
            nonRingCount = 0;
            shadowsModified = true;
        }
        else if ((patch.Mask & NodeEffectPatchMask.ExtraShadows) != 0)
        {
            nonRingCount = 0;
            if (patch.ExtraShadowCount >= 1) shadows[nonRingCount++] = patch.ExtraShadow0;
            if (patch.ExtraShadowCount >= 2) shadows[nonRingCount++] = patch.ExtraShadow1;
            if (patch.ExtraShadowCount >= 3) shadows[nonRingCount++] = patch.ExtraShadow2;
            shadowsModified = true;
        }

        bool patchRingSpread = (patch.Mask & NodeEffectPatchMask.RingShadow) != 0;
        bool patchRingColor = (patch.Mask & NodeEffectPatchMask.RingColor) != 0;
        bool patchRingColorFallback = (patch.Mask & NodeEffectPatchMask.RingColorFallback) != 0;
        if (patchRingSpread || patchRingColor || patchRingColorFallback)
        {
            shadowsModified = true;
            float nextSpread = patchRingSpread ? patch.RingShadow.SpreadPx : (hasRing ? ringShadow.SpreadPx : 0f);
            if (nextSpread <= 0f)
            {
                ringShadow = default;
                hasRing = false;
            }
            else
            {
                ColorToken nextColor;
                if (patchRingColor)
                {
                    nextColor = patch.RingShadow.Color;
                }
                else if (patchRingColorFallback)
                {
                    nextColor = hasRing && ringShadow.Color.IsVisible
                        ? ringShadow.Color
                        : (patch.RingShadow.Color.IsVisible ? patch.RingShadow.Color : ColorToken.FromTheme(ThemeColorId.FocusRing));
                }
                else if (patchRingSpread && patch.RingShadow.Color.IsVisible)
                {
                    nextColor = patch.RingShadow.Color;
                }
                else if (hasRing && ringShadow.Color.IsVisible)
                {
                    nextColor = ringShadow.Color;
                }
                else
                {
                    nextColor = ColorToken.FromTheme(ThemeColorId.FocusRing);
                }

                ringShadow = nextColor.IsVisible
                    ? new ExtraShadow(0f, 0f, 0f, nextSpread, nextColor)
                    : default;
                hasRing = ringShadow.SpreadPx > 0f && ringShadow.Color.IsVisible;
            }
        }

        if (shadowsModified)
        {
            int totalShadows = nonRingCount;
            bool appendedRing = false;
            if (hasRing && totalShadows < NodeEffectExt.MaxExtraShadowsPerNode)
            {
                shadows[totalShadows++] = ringShadow;
                appendedRing = true;
            }

            current.ExtraShadowStart = 0;
            current.ExtraShadowCount = 0;
            AttachNodeEffect(nodeIndex, in current, shadows[..totalShadows], preserveExistingM13: false);
            ushort finalSlot = _nodeEffectIndices[nodeIndex];
            if (finalSlot != 0)
            {
                _arena.SetActiveEffectHasRing(finalSlot, appendedRing);
            }
        }
        else
        {
            AttachNodeEffect(nodeIndex, in current, ReadOnlySpan<ExtraShadow>.Empty, preserveExistingM13: false);
            ushort finalSlot = _nodeEffectIndices[nodeIndex];
            if (finalSlot != 0)
            {
                _arena.SetActiveEffectHasRing(finalSlot, existingHasRing);
            }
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
}
