using System.Runtime.CompilerServices;

namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal readonly StyleTargetId CurrentStyleTarget => _currentStyleTarget;
    internal readonly IStyleProvider? ActiveStyleProviderRaw => _componentHost?.ActiveStyleProvider;
    internal readonly byte StyleScopeDepth => _styleScopeDepth;
    internal readonly bool StyleScopeOverflowed => _styleScopeOverflowed;
    internal readonly ulong StyleScopeFingerprint => _styleScopeFingerprint;
    internal readonly uint StyleScopeToken => _styleScopeToken;

    internal readonly IStyleProvider? ActiveStyleProvider
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            _componentHost?.NotifyStyleRead(dependencyIncomplete: _styleScopeOverflowed);
            return _componentHost?.ActiveStyleProvider;
        }
    }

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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly StyleBreakpointBucket ReadActiveBreakpointBucket()
    {
        _componentHost?.NotifyBreakpointRead();
        if (_arena is null)
        {
            return StyleBreakpointBucket.None;
        }

        ResponsiveBreakpoints bp = _arena.ActiveBreakpoints;
        if ((bp & ResponsiveBreakpoints.Xl) != 0)
        {
            return StyleBreakpointBucket.Xl;
        }

        if ((bp & ResponsiveBreakpoints.Lg) != 0)
        {
            return StyleBreakpointBucket.Lg;
        }

        if ((bp & ResponsiveBreakpoints.Md) != 0)
        {
            return StyleBreakpointBucket.Md;
        }

        if ((bp & ResponsiveBreakpoints.Sm) != 0)
        {
            return StyleBreakpointBucket.Sm;
        }

        return StyleBreakpointBucket.None;
    }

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

    internal StyleScopeSnapshot EnterStyleScopeChain(
        in StyleScopeChain originatingChain,
        out uint activeToken,
        out StyleScopeChain replacedChain)
    {
        EnsureActive();
        var prev = new StyleScopeSnapshot(_styleScopeDepth, _styleScopeOverflowed, _styleScopeFingerprint, _styleScopeToken);
        replacedChain = CaptureStyleScopeChainRaw();
        activeToken = NextStyleScopeToken();

        _arena.RestoreStyleScopeChain(in originatingChain);
        byte clamped = originatingChain.Count > StyleScopeChain.MaxDepth
            ? (byte)StyleScopeChain.MaxDepth
            : originatingChain.Count;
        _styleScopeDepth = clamped;
        _styleScopeOverflowed = originatingChain.Overflowed;
        _styleScopeFingerprint = originatingChain.Fingerprint;
        return prev;
    }

    internal void RestoreStyleScope(FrameArena? expectedArena, uint expectedGeneration, uint expectedToken, StyleScopeSnapshot previous)
    {
        if (!IsActiveFor(expectedArena, expectedGeneration) || _styleScopeToken != expectedToken)
        {
            return;
        }

        _arena.ClearStyleScopesFrom(previous.Depth);
        _styleScopeDepth = previous.Depth;
        _styleScopeOverflowed = previous.Overflowed;
        _styleScopeFingerprint = previous.Fingerprint;
        _styleScopeToken = previous.Token;
    }

    internal void RestoreReplacedStyleScope(
        FrameArena? expectedArena,
        uint expectedGeneration,
        uint expectedToken,
        StyleScopeSnapshot previous,
        in StyleScopeChain replacedChain)
    {
        if (!IsActiveFor(expectedArena, expectedGeneration) || _styleScopeToken != expectedToken)
        {
            return;
        }

        _arena.RestoreStyleScopeChain(in replacedChain);
        _styleScopeDepth = previous.Depth;
        _styleScopeOverflowed = previous.Overflowed;
        _styleScopeFingerprint = previous.Fingerprint;
        _styleScopeToken = previous.Token;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly StyleScopeChain CaptureStyleScopeChainRaw()
    {
        if (_arena is null || !_arena.IsBuilderActive(_generation) || (_styleScopeDepth == 0 && !_styleScopeOverflowed))
        {
            return StyleScopeChain.Empty;
        }

        return _arena.SnapshotStyleScopeChain(_styleScopeDepth, _styleScopeOverflowed, _styleScopeFingerprint);
    }

    internal readonly StyleScopeChain CaptureStyleScopeChain()
    {
        _componentHost?.NotifyStyleScopeRead(dependencyIncomplete: _styleScopeOverflowed);
        return CaptureStyleScopeChainRaw();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly bool MatchesActiveStyleScopeChain(in StyleScopeChain cached)
    {
        if (cached.Overflowed || _styleScopeOverflowed)
        {
            return false;
        }

        if (cached.Count != _styleScopeDepth || cached.Fingerprint != _styleScopeFingerprint)
        {
            return false;
        }

        if (cached.Count == 0)
        {
            return true;
        }

        if (_arena is null || !_arena.IsBuilderActive(_generation))
        {
            return false;
        }

        for (int i = 0; i < cached.Count; i++)
        {
            if (_arena.GetStyleScopeAt(i).Value != cached[i].Value)
            {
                return false;
            }
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly StyleScopeCheckpoint CaptureStyleScopeCheckpoint() =>
        new(CaptureStyleScopeChainRaw(), _styleScopeToken);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RestoreStyleScopeCheckpointIfNeeded(in StyleScopeCheckpoint checkpoint)
    {
        if (_styleScopeToken == checkpoint.Token)
        {
            return;
        }

        RestoreStyleScopeCheckpointForce(in checkpoint);
    }

    internal void RestoreStyleScopeCheckpointForce(in StyleScopeCheckpoint checkpoint)
    {
        if (_arena is null || !_arena.IsBuilderActive(_generation))
        {
            return;
        }

        _arena.RestoreStyleScopeChain(in checkpoint.Chain);
        _styleScopeDepth = checkpoint.Chain.Count > StyleScopeChain.MaxDepth
            ? (byte)StyleScopeChain.MaxDepth
            : checkpoint.Chain.Count;
        _styleScopeOverflowed = checkpoint.Chain.Overflowed;
        _styleScopeFingerprint = checkpoint.Chain.Fingerprint;
        _styleScopeToken = checkpoint.Token;
    }

    internal readonly ComponentStyleContext GetComponentStyle(
        StyleTargetId targetId,
        StyleVariantId variant,
        bool unstyled,
        StyleConditionFlags conditions,
        StyleBreakpointBucket breakpoint)
    {
        _componentHost?.NotifyStyleRead(dependencyIncomplete: _styleScopeOverflowed);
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

        StyleScopeChain scopes = CaptureStyleScopeChainRaw();
        bool isRtl = provider is ImmutableStyleProvider { HasDirectionalRules: true }
            ? ReadIsRtl()
            : IsRtl;
        return new ComponentStyleContext(provider, targetId, variant, unstyled, conditions, breakpoint, in scopes, isRtl);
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RollbackVisualEffectCount(uint savedVisualEffectCount)
    {
        if (_visualEffectCount > savedVisualEffectCount && _arena is not null && _arena.IsBuilderActive(_generation))
        {
            _visualEffectCount = savedVisualEffectCount;
            _arena.SyncVisualEffectCount(savedVisualEffectCount);
        }
    }

    internal void RecordStyledRootNode(uint nodeIndex)
    {
        EnsureActive();
        if (nodeIndex != ElementNode.NoneIndex && nodeIndex < _nodeCount && _owner.Component.IsValid)
        {
            _componentHost?.RecordStyledRootNode(_owner.Component, nodeIndex);
        }
    }

    internal void RecordStyledRootConditions(StyleConditionFlags conditions)
    {
        EnsureActive();
        if (_owner.Component.IsValid)
        {
            _componentHost?.RecordStyledRootConditions(_owner.Component, conditions);
        }
    }

    internal void ApplyStyleChannels(uint nodeIndex, in StyleOverride resolved, bool applyFxPatch = true)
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

        if (applyFxPatch && resolved.HasFxPatch)
        {
            ApplyNodeFxPatch(nodeIndex, in resolved.FxPatch);
        }
    }

    internal void ApplyTypographyNodeExt(uint nodeIndex, in StyleOverride resolved)
    {
        EnsureActive();
        if (nodeIndex == ElementNode.NoneIndex || nodeIndex >= _nodeCount || !resolved.HasNodeExt)
        {
            return;
        }

        NodeExtPatch src = resolved.NodeExt;
        NodeExtPatchMask typoMask = src.Mask & ~(NodeExtPatchMask.CustomAspectRatio | NodeExtPatchMask.CursorStyle);
        if (typoMask == NodeExtPatchMask.None)
        {
            return;
        }

        var labelPatch = new NodeExtPatch(typoMask, src.FontFamilyId, src.Flags, src.LetterSpacingPx);
        NodeExt ext = GetOrDefaultNodeExt(nodeIndex);
        labelPatch.ApplyTo(ref ext);
        if (!ext.IsDefault || _nodeExtIndices[nodeIndex] != 0)
        {
            _ = TryAttachNodeExt(nodeIndex, in ext);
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
