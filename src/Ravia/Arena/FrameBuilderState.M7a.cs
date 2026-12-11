using System.Runtime.CompilerServices;

namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    private const int MaxDirectionDepth = 63;

    internal readonly bool IsRtl
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => ((_rtlStackMask >> _dirDepth) & 1UL) != 0UL;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly bool ReadIsRtl()
    {
        _componentHost?.NotifyDirectionRead();
        return IsRtl;
    }

    internal readonly TextDirection ScopedDirection
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            if (((_explicitDirMask >> _dirDepth) & 1UL) == 0UL)
            {
                return TextDirection.Inherit;
            }

            if (((_autoDirMask >> _dirDepth) & 1UL) != 0UL)
            {
                return TextDirection.Auto;
            }

            return ((_rtlStackMask >> _dirDepth) & 1UL) != 0UL ? TextDirection.Rtl : TextDirection.Ltr;
        }
    }

    internal void SetRootDirection(bool isRtl)
    {
        EnsureActive();
        _arena.SetActiveFrameRtl(isRtl);
        if (_dirDepth == 0 && _dirOverflowDepth == 0 && (_explicitDirMask & 1UL) == 0UL)
        {
            _rtlStackMask = isRtl ? 1UL : 0UL;
        }
    }

    internal void PushDirection(TextDirection direction)
    {
        EnsureActive();
        if (_dirDepth >= MaxDirectionDepth)
        {
            _dirOverflowDepth++;
            return;
        }

        bool curRtl = ((_rtlStackMask >> _dirDepth) & 1UL) != 0UL;
        bool curExplicit = ((_explicitDirMask >> _dirDepth) & 1UL) != 0UL;
        bool curAuto = ((_autoDirMask >> _dirDepth) & 1UL) != 0UL;

        bool nextRtl;
        bool nextExplicit;
        bool nextAuto;
        switch (direction)
        {
            case TextDirection.Ltr:
                nextRtl = false;
                nextExplicit = true;
                nextAuto = false;
                break;
            case TextDirection.Rtl:
                nextRtl = true;
                nextExplicit = true;
                nextAuto = false;
                break;
            case TextDirection.Auto:
                nextRtl = curRtl;
                nextExplicit = true;
                nextAuto = true;
                break;
            default:
                nextRtl = curRtl;
                nextExplicit = curExplicit;
                nextAuto = curAuto;
                break;
        }

        _dirDepth++;
        ulong bit = 1UL << _dirDepth;
        _rtlStackMask = nextRtl ? (_rtlStackMask | bit) : (_rtlStackMask & ~bit);
        _explicitDirMask = nextExplicit ? (_explicitDirMask | bit) : (_explicitDirMask & ~bit);
        _autoDirMask = nextAuto ? (_autoDirMask | bit) : (_autoDirMask & ~bit);
    }

    internal void PopDirection()
    {
        if (_dirOverflowDepth > 0)
        {
            _dirOverflowDepth--;
            return;
        }

        if (_dirDepth > 0)
        {
            _dirDepth--;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private readonly NodeLayoutExt CreateInitialNodeLayoutExt()
    {
        TextDirection scoped = ScopedDirection;
        return scoped == TextDirection.Inherit
            ? NodeLayoutExt.Default
            : new NodeLayoutExt { Flags = NodeLayoutExt.EncodeDirectionFlags(scoped) };
    }

    internal void AttachNodeLayoutExt(uint nodeIndex, in NodeLayoutExt layoutExt)
    {
        EnsureActive();
        if (nodeIndex >= _nodeCount)
        {
            return;
        }

        NodeLayoutExt sanitized = layoutExt;
        sanitized.Flags &= NodeLayoutFlags.ValidMask;
        _nodeLayoutExts[nodeIndex] = sanitized;
        ReapplyDiagnosticsLayoutOverrideIfAny(nodeIndex);
    }

    internal void ClearNodePerSideBorders(uint nodeIndex, bool preserveDiagnosticsOverride = true)
    {
        EnsureActive();
        if (nodeIndex >= _nodeCount)
        {
            return;
        }

        ref NodeLayoutExt current = ref _nodeLayoutExts[nodeIndex];
        current.HasPerSideBorders = false;
        current.BorderTopPx16 = 0;
        current.BorderRightPx16 = 0;
        current.BorderBottomPx16 = 0;
        current.BorderLeftPx16 = 0;

        if (preserveDiagnosticsOverride)
        {
            ReapplyDiagnosticsLayoutOverrideIfAny(nodeIndex);
        }
    }

    internal void ApplyNodeLayoutPatch(
        uint nodeIndex,
        in NodeLayoutPatch patch,
        bool preserveDiagnosticsOverride = true)
    {
        EnsureActive();
        if (nodeIndex >= _nodeCount || !patch.HasAny)
        {
            return;
        }

        float uniformBorder = _nodes[nodeIndex].Style.BorderWidth;
        patch.ApplyTo(ref _nodeLayoutExts[nodeIndex], uniformBorder);
        _nodeLayoutExts[nodeIndex].Flags &= NodeLayoutFlags.ValidMask;

        if (preserveDiagnosticsOverride)
        {
            ReapplyDiagnosticsLayoutOverrideIfAny(nodeIndex);
        }
    }

    private void ReapplyDiagnosticsLayoutOverrideIfAny(uint nodeIndex)
    {
        if (_componentHost is not { HasDiagnosticsOverrides: true })
        {
            return;
        }

        ref readonly ElementNode node = ref _nodes[nodeIndex];
        if (node.ComponentId == 0 ||
            node.StableKey == 0 ||
            !_componentHost.TryGetDiagnosticsStyleOverride(node.ComponentId, node.StableKey, out StyleOverride diagPatch))
        {
            return;
        }

        if ((diagPatch.Mask & StyleOverrideMask.BorderWidth) != 0 && !diagPatch.LayoutPatch.HasBorderSides)
        {
            ClearNodePerSideBorders(nodeIndex, preserveDiagnosticsOverride: false);
        }

        if (diagPatch.HasLayoutPatch)
        {
            ApplyNodeLayoutPatch(nodeIndex, in diagPatch.LayoutPatch, preserveDiagnosticsOverride: false);
        }
    }
}
