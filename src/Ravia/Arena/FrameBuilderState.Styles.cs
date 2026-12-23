using System.Runtime.CompilerServices;

namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal readonly StyleTargetId CurrentStyleTarget => _currentStyleTarget;
    internal readonly IStyleProvider? ActiveStyleProvider => _componentHost?.ActiveStyleProvider;
    internal readonly byte StyleScopeDepth => _styleScopeDepth;
    internal readonly ulong StyleScopeFingerprint => _styleScopeFingerprint;
    internal readonly uint StyleScopeToken => _styleScopeToken;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly bool IsActiveFor(FrameArena? expectedArena, uint expectedGeneration) =>
        _arena is not null &&
        ReferenceEquals(_arena, expectedArena) &&
        _generation == expectedGeneration &&
        _arena.IsBuilderActive(_generation);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint NextStyleScopeToken()
    {
        unchecked
        {
            _styleScopeSeq++;
            if (_styleScopeSeq == 0u)
            {
                _styleScopeSeq = 1u;
            }

            _styleScopeToken = _styleScopeSeq;
            return _styleScopeToken;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal StyleTargetId EnterStyleTarget(StyleTargetId target)
    {
        StyleTargetId previous = _currentStyleTarget;
        _currentStyleTarget = target;
        return previous;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RestoreStyleTarget(StyleTargetId previous) => _currentStyleTarget = previous;

    internal StyleScopeSnapshot PushStyleScope(StyleScopeId scopeId, out uint activeToken)
    {
        EnsureActive();
        var prev = new StyleScopeSnapshot(_styleScopeDepth, _styleScopeOverflowed, _styleScopeFingerprint, _styleScopeToken);
        activeToken = NextStyleScopeToken();
        if (!scopeId.IsValid)
        {
            return prev;
        }

        if (_styleScopeDepth < StyleScopeChain.MaxDepth)
        {
            _arena.SetStyleScopeAt(_styleScopeDepth, scopeId);
            _styleScopeDepth++;
            _styleScopeFingerprint = StyleIdentityHash.CombineScope(_styleScopeFingerprint, scopeId.Value);
        }
        else
        {
            _styleScopeOverflowed = true;
        }

        return prev;
    }

    internal StyleScopeSnapshot PushStyleScopeChain(in StyleScopeChain chain, out uint activeToken)
    {
        EnsureActive();
        var prev = new StyleScopeSnapshot(_styleScopeDepth, _styleScopeOverflowed, _styleScopeFingerprint, _styleScopeToken);
        activeToken = NextStyleScopeToken();
        if (chain.Overflowed)
        {
            _styleScopeOverflowed = true;
        }

        for (int i = 0; i < chain.Count; i++)
        {
            StyleScopeId scopeId = chain[i];
            if (!scopeId.IsValid)
            {
                continue;
            }

            if (_styleScopeDepth < StyleScopeChain.MaxDepth)
            {
                _arena.SetStyleScopeAt(_styleScopeDepth, scopeId);
                _styleScopeDepth++;
                _styleScopeFingerprint = StyleIdentityHash.CombineScope(_styleScopeFingerprint, scopeId.Value);
            }
            else
            {
                _styleScopeOverflowed = true;
            }
        }

        return prev;
    }

    internal void RestoreStyleScope(FrameArena? expectedArena, uint expectedGeneration, uint expectedToken, StyleScopeSnapshot previous)
    {
        if (!IsActiveFor(expectedArena, expectedGeneration) || _styleScopeToken != expectedToken)
        {
            return;
        }

        for (int i = previous.Depth; i < _styleScopeDepth && i < StyleScopeChain.MaxDepth; i++)
        {
            _arena.SetStyleScopeAt(i, StyleScopeId.None);
        }

        _styleScopeDepth = previous.Depth;
        _styleScopeOverflowed = previous.Overflowed;
        _styleScopeFingerprint = previous.Fingerprint;
        _styleScopeToken = previous.Token;
    }

    internal readonly StyleScopeChain CaptureStyleScopeChain()
    {
        if (_arena is null || !_arena.IsBuilderActive(_generation) || (_styleScopeDepth == 0 && !_styleScopeOverflowed))
        {
            return StyleScopeChain.Empty;
        }

        return _arena.SnapshotStyleScopeChain(_styleScopeDepth, _styleScopeOverflowed, _styleScopeFingerprint);
    }

    internal readonly ComponentStyleContext GetComponentStyle(
        StyleTargetId targetId,
        StyleVariantId variant,
        bool unstyled,
        StyleConditionFlags conditions,
        StyleBreakpointBucket breakpoint)
    {
        IStyleProvider? provider = _componentHost?.ActiveStyleProvider;
        if (provider is null)
        {
            return new ComponentStyleContext(
                provider: null,
                targetId,
                variant,
                unstyled,
                conditions,
                breakpoint,
                StyleScopeChain.Empty);
        }

        StyleScopeChain scopes = CaptureStyleScopeChain();
        return new ComponentStyleContext(provider, targetId, variant, unstyled, conditions, breakpoint, in scopes);
    }

    internal Style BuildStyle(in Style structuralBase, in StyleOverride resolved)
    {
        Style result = resolved.Apply(in structuralBase);
        if ((resolved.Mask & StyleOverrideMask.VisualEffectAll) != 0)
        {
            EnsureActive();
            uint existingFxIdx = result.VisualEffectIndex;
            VisualEffect fx = existingFxIdx != 0u && existingFxIdx <= _visualEffectCount
                ? _visualEffects[existingFxIdx - 1u]
                : VisualEffect.Identity;
            resolved.ApplyVisualEffectTo(ref fx);
            AttachVisualEffect(ref result, in fx);
        }

        return result;
    }

    internal void ApplyStyleChannels(uint nodeIndex, in StyleOverride resolved)
    {
        EnsureActive();
        if (nodeIndex == ElementNode.NoneIndex || nodeIndex >= _nodeCount)
        {
            return;
        }

        if (resolved.HasNodeExt)
        {
            NodeExt ext = GetOrDefaultNodeExt(nodeIndex);
            resolved.ApplyNodeExtTo(ref ext);
            ref readonly ElementNode node = ref _nodes[nodeIndex];
            ApplyDiagnosticsNodeExtOverrideIfAny(node.ComponentId, node.StableKey, ref ext, out _);
            if (!ext.IsDefault || _nodeExtIndices[nodeIndex] != 0)
            {
                _ = TryAttachNodeExt(nodeIndex, in ext);
            }
        }

        if ((resolved.Mask & StyleOverrideMask.Gradient) != 0)
        {
            if (resolved.GradientCleared)
            {
                GradientSpec emptyGrad = default;
                AttachNodeVisuals(
                    nodeIndex,
                    customAspectRatio: 0f,
                    hasCustomAspectRatio: false,
                    in emptyGrad,
                    hasGradient: false,
                    clearGradient: true);
            }
            else if (resolved.Gradient.Kind != GradientKind.None)
            {
                AttachNodeVisuals(
                    nodeIndex,
                    customAspectRatio: 0f,
                    hasCustomAspectRatio: false,
                    in resolved.Gradient,
                    hasGradient: true,
                    clearGradient: false);
            }
        }

        if (resolved.HasEffects)
        {
            ApplyNodeEffectPatch(nodeIndex, in resolved.Effects);
        }

        if ((resolved.Mask & StyleOverrideMask.BorderWidth) != 0 &&
            !resolved.LayoutPatch.HasBorderSides)
        {
            ClearNodePerSideBorders(nodeIndex);
        }

        if (resolved.HasLayoutPatch)
        {
            ApplyNodeLayoutPatch(nodeIndex, in resolved.LayoutPatch);
        }

        if (resolved.HasFxPatch)
        {
            ApplyNodeFxPatch(nodeIndex, in resolved.FxPatch);
        }
    }
}

internal readonly struct StyleScopeSnapshot
{
    public readonly byte Depth;
    public readonly bool Overflowed;
    public readonly ulong Fingerprint;
    public readonly uint Token;

    public StyleScopeSnapshot(byte depth, bool overflowed, ulong fingerprint, uint token)
    {
        Depth = depth;
        Overflowed = overflowed;
        Fingerprint = fingerprint;
        Token = token;
    }
}
