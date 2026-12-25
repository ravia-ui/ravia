namespace Ravia;

public readonly partial struct ComponentStyleContext
{
    /// <summary>
    /// Resolves ONLY the active interactive state buckets (<c>Hover</c> → <c>Focus</c> → <c>Active</c> →
    /// <c>Disabled</c> across <c>None..Breakpoint</c>) on top of <paramref name="seed"/> for a single
    /// public class and per-bucket local overrides (<typeparamref name="TLocal"/>) (0 B GC).
    /// </summary>
    public StyleOverride ResolveActiveStates<TLocal>(
        in StyleOverride seed,
        ref TLocal localBuckets,
        StyleClassId publicClass,
        out StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        impact = StyleImpact.None;
        StyleOverride acc = seed;
        StyleConditionFlags cond = ActiveConditions;
        if (cond == StyleConditionFlags.None)
        {
            return acc;
        }

        IStyleProvider? provider = Provider;
        bool applyTarget = provider is not null && !IsUnstyled && Target.IsValid && provider.HasTarget(Target);
        StyleClassId activeClass = provider is not null && publicClass.IsValid && provider.HasPublicClass(publicClass)
            ? publicClass
            : StyleClassId.None;

        ApplyRootActiveStatesSingleClass(provider, applyTarget, activeClass, cond, ref localBuckets, ref acc, ref impact);
        return acc;
    }

    /// <summary>
    /// Resolves ONLY the active interactive state buckets (<c>Hover</c> → <c>Focus</c> → <c>Active</c> →
    /// <c>Disabled</c> across <c>None..Breakpoint</c>) on top of <paramref name="seed"/> for zero or more
    /// public classes and per-bucket local overrides (<typeparamref name="TLocal"/>) (0 B GC).
    /// </summary>
    public StyleOverride ResolveActiveStates<TLocal>(
        in StyleOverride seed,
        ref TLocal localBuckets,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        out StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        impact = StyleImpact.None;
        StyleOverride acc = seed;
        StyleConditionFlags cond = ActiveConditions;
        if (cond == StyleConditionFlags.None)
        {
            return acc;
        }

        IStyleProvider? provider = Provider;
        bool applyTarget = provider is not null && !IsUnstyled && Target.IsValid && provider.HasTarget(Target);
        ApplyRootActiveStatesMultiClass(provider, applyTarget, publicClasses, cond, ref localBuckets, ref acc, ref impact);
        return acc;
    }

    private void ApplyRootBucketsSingleClass<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        StyleClassId publicClass,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        ApplyRootStateAcrossBreakpointsSingleClass(provider, applyTarget, publicClass, StyleConditionBucket.Base, ref localBuckets, ref acc, ref impact);
        StyleConditionFlags cond = ActiveConditions;
        if (cond != StyleConditionFlags.None)
        {
            ApplyRootActiveStatesSingleClass(provider, applyTarget, publicClass, cond, ref localBuckets, ref acc, ref impact);
        }
    }

    private void ApplyRootActiveStatesSingleClass<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        StyleClassId publicClass,
        StyleConditionFlags cond,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        if ((cond & StyleConditionFlags.Hover) != 0)
        {
            ApplyRootStateAcrossBreakpointsSingleClass(provider, applyTarget, publicClass, StyleConditionBucket.Hover, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Focus) != 0)
        {
            ApplyRootStateAcrossBreakpointsSingleClass(provider, applyTarget, publicClass, StyleConditionBucket.Focus, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Active) != 0)
        {
            ApplyRootStateAcrossBreakpointsSingleClass(provider, applyTarget, publicClass, StyleConditionBucket.Active, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Disabled) != 0)
        {
            ApplyRootStateAcrossBreakpointsSingleClass(provider, applyTarget, publicClass, StyleConditionBucket.Disabled, ref localBuckets, ref acc, ref impact);
        }
    }

    private void ApplyRootStateAcrossBreakpointsSingleClass<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        StyleClassId publicClass,
        StyleConditionBucket state,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        ApplyRootBucketSingleClass(provider, applyTarget, publicClass, state, StyleBreakpointBucket.None, ref localBuckets, ref acc, ref impact);
        if (Breakpoint != StyleBreakpointBucket.None)
        {
            int maxBp = Math.Min((int)Breakpoint, (int)StyleBreakpointBucket.Xl);
            for (int bp = (int)StyleBreakpointBucket.Sm; bp <= maxBp; bp++)
            {
                ApplyRootBucketSingleClass(provider, applyTarget, publicClass, state, (StyleBreakpointBucket)bp, ref localBuckets, ref acc, ref impact);
            }
        }
    }

    private void ApplyRootBucketSingleClass<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        StyleClassId publicClass,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        if (provider is not null)
        {
            if (applyTarget)
            {
                ApplyOriginLayers(provider, StylePartId.None, state, breakpoint, ref acc, ref impact);
            }

            if (publicClass.IsValid)
            {
                _ = provider.TryApplyPublicClass(publicClass, state, breakpoint, ref acc, ref impact);
            }
        }

        localBuckets.ApplyLocalBucket(state, breakpoint, ref acc);
    }

    private void ApplyRootBucketsMultiClass<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        ApplyRootStateAcrossBreakpointsMultiClass(provider, applyTarget, publicClasses, StyleConditionBucket.Base, ref localBuckets, ref acc, ref impact);
        StyleConditionFlags cond = ActiveConditions;
        if (cond != StyleConditionFlags.None)
        {
            ApplyRootActiveStatesMultiClass(provider, applyTarget, publicClasses, cond, ref localBuckets, ref acc, ref impact);
        }
    }

    private void ApplyRootActiveStatesMultiClass<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        StyleConditionFlags cond,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        if ((cond & StyleConditionFlags.Hover) != 0)
        {
            ApplyRootStateAcrossBreakpointsMultiClass(provider, applyTarget, publicClasses, StyleConditionBucket.Hover, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Focus) != 0)
        {
            ApplyRootStateAcrossBreakpointsMultiClass(provider, applyTarget, publicClasses, StyleConditionBucket.Focus, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Active) != 0)
        {
            ApplyRootStateAcrossBreakpointsMultiClass(provider, applyTarget, publicClasses, StyleConditionBucket.Active, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Disabled) != 0)
        {
            ApplyRootStateAcrossBreakpointsMultiClass(provider, applyTarget, publicClasses, StyleConditionBucket.Disabled, ref localBuckets, ref acc, ref impact);
        }
    }

    private void ApplyRootStateAcrossBreakpointsMultiClass<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        StyleConditionBucket state,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        ApplyRootBucketMultiClass(provider, applyTarget, publicClasses, state, StyleBreakpointBucket.None, ref localBuckets, ref acc, ref impact);
        if (Breakpoint != StyleBreakpointBucket.None)
        {
            int maxBp = Math.Min((int)Breakpoint, (int)StyleBreakpointBucket.Xl);
            for (int bp = (int)StyleBreakpointBucket.Sm; bp <= maxBp; bp++)
            {
                ApplyRootBucketMultiClass(provider, applyTarget, publicClasses, state, (StyleBreakpointBucket)bp, ref localBuckets, ref acc, ref impact);
            }
        }
    }

    private void ApplyRootBucketMultiClass<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        if (provider is not null)
        {
            if (applyTarget)
            {
                ApplyOriginLayers(provider, StylePartId.None, state, breakpoint, ref acc, ref impact);
            }

            for (int i = 0; i < publicClasses.Length; i++)
            {
                StyleClassId cls = publicClasses[i];
                if (cls.IsValid && provider.HasPublicClass(cls))
                {
                    _ = provider.TryApplyPublicClass(cls, state, breakpoint, ref acc, ref impact);
                }
            }
        }

        localBuckets.ApplyLocalBucket(state, breakpoint, ref acc);
    }

    private void ApplyPartBuckets<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        StylePartId part,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        ApplyPartStateAcrossBreakpoints(provider, applyTarget, part, StyleConditionBucket.Base, ref localBuckets, ref acc, ref impact);
        StyleConditionFlags cond = ActiveConditions;
        if (cond == StyleConditionFlags.None)
        {
            return;
        }

        if ((cond & StyleConditionFlags.Hover) != 0)
        {
            ApplyPartStateAcrossBreakpoints(provider, applyTarget, part, StyleConditionBucket.Hover, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Focus) != 0)
        {
            ApplyPartStateAcrossBreakpoints(provider, applyTarget, part, StyleConditionBucket.Focus, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Active) != 0)
        {
            ApplyPartStateAcrossBreakpoints(provider, applyTarget, part, StyleConditionBucket.Active, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Disabled) != 0)
        {
            ApplyPartStateAcrossBreakpoints(provider, applyTarget, part, StyleConditionBucket.Disabled, ref localBuckets, ref acc, ref impact);
        }
    }

    private void ApplyPartStateAcrossBreakpoints<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        StylePartId part,
        StyleConditionBucket state,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        ApplyPartBucket(provider, applyTarget, part, state, StyleBreakpointBucket.None, ref localBuckets, ref acc, ref impact);
        if (Breakpoint != StyleBreakpointBucket.None)
        {
            int maxBp = Math.Min((int)Breakpoint, (int)StyleBreakpointBucket.Xl);
            for (int bp = (int)StyleBreakpointBucket.Sm; bp <= maxBp; bp++)
            {
                ApplyPartBucket(provider, applyTarget, part, state, (StyleBreakpointBucket)bp, ref localBuckets, ref acc, ref impact);
            }
        }
    }

    private void ApplyPartBucket<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        StylePartId part,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        if (provider is not null && applyTarget)
        {
            ApplyOriginLayers(provider, part, state, breakpoint, ref acc, ref impact);
        }

        localBuckets.ApplyLocalBucket(state, breakpoint, ref acc);
    }

    private void ApplyOriginLayers(
        IStyleProvider provider,
        StylePartId part,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        ref StyleOverride acc,
        ref StyleImpact impact)
    {
        // 1. Global base rule.
        var baseKey = new StyleRuleLookupKey(Target, part, StyleScopeId.None, StyleVariantId.None, state, breakpoint);
        _ = provider.TryApplyRule(in baseKey, ref acc, ref impact);

        // 2. Scopes outer-to-inner.
        for (int i = 0; i < Scopes.Count; i++)
        {
            StyleScopeId scopeId = Scopes[i];
            var scopeKey = new StyleRuleLookupKey(Target, part, scopeId, StyleVariantId.None, state, breakpoint);
            _ = provider.TryApplyRule(in scopeKey, ref acc, ref impact);
        }

        // 3. Selected variant (unscoped, then scoped outer-to-inner).
        if (Variant.IsValid)
        {
            var variantKey = new StyleRuleLookupKey(Target, part, StyleScopeId.None, Variant, state, breakpoint);
            _ = provider.TryApplyRule(in variantKey, ref acc, ref impact);
            for (int i = 0; i < Scopes.Count; i++)
            {
                var scopedVariantKey = new StyleRuleLookupKey(Target, part, Scopes[i], Variant, state, breakpoint);
                _ = provider.TryApplyRule(in scopedVariantKey, ref acc, ref impact);
            }
        }
    }
}
