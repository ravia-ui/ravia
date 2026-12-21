using System.Runtime.CompilerServices;

namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal readonly bool IsDiagnosticsAttached =>
        _componentHost is { IsDiagnosticsAttached: true };

    internal static FrameBuilderState CreateForDiagnosticsOverlay(
        FrameArena arena,
        uint generation,
        uint attachContainerIdx,
        uint attachLastChildIdx)
    {
        var state = new FrameBuilderState(arena, generation);
        state._nodeCount = arena.NodeCount;
        state._utf8ByteCount = arena.Utf8ByteCount;
        state._visualEffectCount = arena.VisualEffectCount;
        state._rippleCount = arena.RippleCount;
        state._nodeExtCount = arena.NodeExtCount;
        state._richTextSpanCount = arena.RichTextSpanCount;
        state._imageCropCount = arena.ImageCropCount;
        state._gradientCount = arena.GradientCount;
        state._canvasCommandCount = arena.CanvasCommandCount;
        state._canvasPointCount = arena.CanvasPointCount;
        state._nodeEffectCount = arena.NodeEffectCount;
        state._extraShadowCount = arena.ExtraShadowCount;
        state._fxDescriptorCount = arena.FxDescriptorCount;
        state._innerShadowCount = arena.InnerShadowCount;
        state._lightSceneCount = arena.LightSceneCount;
        state._lightSourceCount = arena.LightSourceCount;
        state._lightOccluderCount = arena.LightOccluderCount;
        state._rootNodeIndex = arena.RootNodeIndex;
        state._hasOverlays = arena.HasOverlays;
        state._stack[0] = new ContainerStackEntry(attachContainerIdx, attachLastChildIdx);
        state._depth = 1;
        // Seed builder-local explicit LTR stack for the English Diagnostics HUD without mutating arena.EffectiveFrameRtl.
        state._rtlStackMask = 0UL;
        state._explicitDirMask = 1UL;
        state._autoDirMask = 0UL;
        state._dirDepth = 0;
        state._dirOverflowDepth = 0;
        return state;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly void RecordDiagnosticsBaseKey(ComponentId ownerId, uint stableKey, uint baseKey)
    {
        EnsureActive();
        if (_componentHost is { IsDiagnosticsAttached: true })
        {
            _componentHost.RecordDiagnosticsBaseKey(ownerId, stableKey, baseKey);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ApplyDiagnosticsNodeExtOverrideIfAny(
        uint componentId,
        uint stableKey,
        ref NodeExt nodeExt,
        out bool modifiedNodeExt)
    {
        modifiedNodeExt = false;
        if (_componentHost is not { HasDiagnosticsOverrides: true } || componentId == 0 || stableKey == 0)
        {
            return;
        }

        if (!_componentHost.TryGetDiagnosticsStyleOverride(componentId, stableKey, out StyleOverride patch) || !patch.HasNodeExt)
        {
            return;
        }

        patch.ApplyNodeExtTo(ref nodeExt);
        modifiedNodeExt = true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ApplyDiagnosticsOverrideIfAny(uint componentId, uint stableKey, ref Style style)
    {
        NodeExt unused = default;
        ApplyDiagnosticsOverrideIfAny(componentId, stableKey, ref style, ref unused, out _);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ApplyDiagnosticsOverrideIfAny(
        uint componentId,
        uint stableKey,
        ref Style style,
        ref NodeExt nodeExt,
        out bool modifiedNodeExt)
    {
        ApplyDiagnosticsOverrideIfAny(componentId, stableKey, ref style, ref nodeExt, out modifiedNodeExt, out _, out _);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ApplyDiagnosticsOverrideIfAny(
        uint componentId,
        uint stableKey,
        ref Style style,
        ref NodeExt nodeExt,
        out bool modifiedNodeExt,
        out NodeEffectPatch effectPatch,
        out bool hasEffectPatch)
    {
        ApplyDiagnosticsOverrideIfAny(
            componentId,
            stableKey,
            ref style,
            ref nodeExt,
            out modifiedNodeExt,
            out effectPatch,
            out hasEffectPatch,
            out _,
            out _,
            out _,
            out _,
            out _);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ApplyDiagnosticsOverrideIfAny(
        uint componentId,
        uint stableKey,
        ref Style style,
        ref NodeExt nodeExt,
        out bool modifiedNodeExt,
        out NodeEffectPatch effectPatch,
        out bool hasEffectPatch,
        out NodeLayoutPatch layoutPatch,
        out bool hasLayoutPatch,
        out bool clearPerSideBorders) =>
        ApplyDiagnosticsOverrideIfAny(
            componentId,
            stableKey,
            ref style,
            ref nodeExt,
            out modifiedNodeExt,
            out effectPatch,
            out hasEffectPatch,
            out layoutPatch,
            out hasLayoutPatch,
            out clearPerSideBorders,
            out _,
            out _);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ApplyDiagnosticsOverrideIfAny(
        uint componentId,
        uint stableKey,
        ref Style style,
        ref NodeExt nodeExt,
        out bool modifiedNodeExt,
        out NodeEffectPatch effectPatch,
        out bool hasEffectPatch,
        out NodeLayoutPatch layoutPatch,
        out bool hasLayoutPatch,
        out bool clearPerSideBorders,
        out NodeFxPatch fxPatch,
        out bool hasFxPatch)
    {
        modifiedNodeExt = false;
        effectPatch = default;
        hasEffectPatch = false;
        layoutPatch = default;
        hasLayoutPatch = false;
        clearPerSideBorders = false;
        fxPatch = default;
        hasFxPatch = false;
        if (_componentHost is not { HasDiagnosticsOverrides: true } || componentId == 0 || stableKey == 0)
        {
            return;
        }

        if (!_componentHost.TryGetDiagnosticsStyleOverride(componentId, stableKey, out StyleOverride patch) || !patch.HasAny)
        {
            return;
        }

        patch.ApplyTo(ref style);
        if (patch.HasNodeExt)
        {
            patch.ApplyNodeExtTo(ref nodeExt);
            modifiedNodeExt = true;
        }

        if (patch.HasEffects)
        {
            effectPatch = patch.Effects;
            hasEffectPatch = true;
        }

        if ((patch.Mask & StyleOverrideMask.BorderWidth) != 0 && !patch.LayoutPatch.HasBorderSides)
        {
            clearPerSideBorders = true;
        }

        if (patch.HasLayoutPatch)
        {
            layoutPatch = patch.LayoutPatch;
            hasLayoutPatch = true;
        }

        if (patch.HasFxPatch)
        {
            fxPatch = patch.FxPatch;
            hasFxPatch = true;
        }

        if (patch.HasGradient)
        {
            if (patch.GradientCleared || !patch.Gradient.IsActive)
            {
                nodeExt.GradientIndex = 0;
                modifiedNodeExt = true;
            }
            else if (_gradientCount < FrameArena.MaxGradients)
            {
                _gradients[_gradientCount] = patch.Gradient;
                _gradientCount++;
                _arena.SyncM5a2Counts(_imageCropCount, _gradientCount);
                nodeExt.GradientIndex = (ushort)_gradientCount;
                modifiedNodeExt = true;
            }
        }

        if ((patch.Mask & StyleOverrideMask.VisualEffectAll) != 0)
        {
            uint existingFx = style.VisualEffectIndex;
            if (existingFx != 0 && existingFx <= _visualEffectCount)
            {
                VisualEffect merged = _visualEffects[existingFx - 1];
                patch.ApplyVisualEffectTo(ref merged);
                _visualEffects[existingFx - 1] = merged.Sanitize();
            }
            else
            {
                VisualEffect fx = VisualEffect.Identity;
                patch.ApplyVisualEffectTo(ref fx);
                AttachVisualEffect(ref style, in fx);
            }
        }
    }
}
