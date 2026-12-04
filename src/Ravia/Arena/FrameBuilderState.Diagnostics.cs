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
        state._rootNodeIndex = arena.RootNodeIndex;
        state._hasOverlays = arena.HasOverlays;
        state._stack[0] = new ContainerStackEntry(attachContainerIdx, attachLastChildIdx);
        state._depth = 1;
        return state;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly void RecordDiagnosticsBaseKey(ComponentId ownerId, uint stableKey, uint baseKey)
    {
        if (_componentHost is { IsDiagnosticsAttached: true })
        {
            _componentHost.RecordDiagnosticsBaseKey(ownerId, stableKey, baseKey);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ApplyDiagnosticsOverrideIfAny(uint componentId, uint stableKey, ref Style style)
    {
        if (_componentHost is not { HasDiagnosticsOverrides: true } || componentId == 0 || stableKey == 0)
        {
            return;
        }

        if (!_componentHost.TryGetDiagnosticsStyleOverride(componentId, stableKey, out StyleOverride patch) || !patch.HasAny)
        {
            return;
        }

        patch.ApplyTo(ref style);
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
