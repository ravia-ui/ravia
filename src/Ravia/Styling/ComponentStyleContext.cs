using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Zero-GC stack-carried resolution context returned by <see cref="FrameBuilder.GetComponentStyle(StyleVariantId, bool, StyleConditionFlags, StyleBreakpointBucket)"/>.
/// Within every active (<see cref="StyleConditionBucket"/>, <see cref="StyleBreakpointBucket"/>) bucket,
/// merges patches in canonical precedence order:
/// <c>visualDefaults (base) -&gt; globalBase -&gt; scopes (outer -&gt; inner) -&gt; variant -&gt; publicClass(es) -&gt; local</c>,
/// so higher condition/breakpoint buckets (e.g., global <c>hover:</c>) naturally override lower local base declarations
/// while matching local conditional declarations win within their own bucket.
/// </summary>
public readonly struct ComponentStyleContext
{
    /// <summary>Active design-system provider, or <c>null</c> on the zero-overhead unstyled fast path.</summary>
    public readonly IStyleProvider? Provider;

    /// <summary>Target identity of the component being resolved.</summary>
    public readonly StyleTargetId Target;

    /// <summary>Selected named style variant, or <see cref="StyleVariantId.None"/>.</summary>
    public readonly StyleVariantId Variant;

    /// <summary>True when <c>Unstyled="true"</c> strips visual defaults and global/scope/variant rules.</summary>
    public readonly bool IsUnstyled;

    /// <summary>Bitmask of simultaneously active interactive states evaluated in LVHFA order.</summary>
    public readonly StyleConditionFlags ActiveConditions;

    /// <summary>Active responsive breakpoint bucket (None, Sm, Md, Lg, or Xl).</summary>
    public readonly StyleBreakpointBucket Breakpoint;

    /// <summary>Active outer-to-inner visual placement scope chain.</summary>
    public readonly StyleScopeChain Scopes;

    /// <summary>Highest-precedence active interactive condition bucket in <see cref="ActiveConditions"/>.</summary>
    public StyleConditionBucket State => StyleConditionFlagsHelper.HighestBucket(ActiveConditions);

    /// <summary>Creates a <see cref="ComponentStyleContext"/> with simultaneous <see cref="StyleConditionFlags"/>.</summary>
    public ComponentStyleContext(
        IStyleProvider? provider,
        StyleTargetId target,
        StyleVariantId variant,
        bool isUnstyled,
        StyleConditionFlags activeConditions,
        StyleBreakpointBucket breakpoint,
        in StyleScopeChain scopes)
    {
        Provider = provider;
        Target = target;
        Variant = variant;
        IsUnstyled = isUnstyled;
        ActiveConditions = activeConditions;
        Breakpoint = breakpoint;
        Scopes = scopes;
    }

    /// <summary>Creates a <see cref="ComponentStyleContext"/> from a single <see cref="StyleConditionBucket"/>.</summary>
    public ComponentStyleContext(
        IStyleProvider? provider,
        StyleTargetId target,
        StyleVariantId variant,
        bool isUnstyled,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        in StyleScopeChain scopes)
        : this(provider, target, variant, isUnstyled, StyleConditionFlagsHelper.FromBucket(state), breakpoint, in scopes)
    {
    }

    /// <summary>True when a design-system <see cref="IStyleProvider"/> is active.</summary>
    public bool HasProvider => Provider is not null;

    /// <summary>Active provider version (<c>0</c> when no provider is active).</summary>
    public uint ProviderVersion => Provider?.Version ?? 0u;

    /// <summary>Active design system ID (<see cref="DesignSystemId.None"/> when no provider is active).</summary>
    public DesignSystemId SystemId => Provider?.Id ?? DesignSystemId.None;

    /// <summary>
    /// Resolves the component's root <see cref="StyleOverride"/> patch (0 B GC).
    /// <paramref name="localOverride"/> is merged at the end of the <c>(Base, None)</c> bucket so higher
    /// interactive/responsive buckets (such as global <c>hover:</c>) retain precedence over local base values.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public StyleOverride ResolveRoot(
        in StyleOverride visualDefaults,
        in StyleOverride localOverride,
        StyleClassId publicClass = default) =>
        ResolveRoot(in visualDefaults, in localOverride, publicClass, out _);

    /// <summary>
    /// Resolves the component's root <see cref="StyleOverride"/> patch and reports its combined <see cref="StyleImpact"/> (0 B GC).
    /// <paramref name="localOverride"/> is merged inside the <c>(Base, None)</c> bucket.
    /// </summary>
    public StyleOverride ResolveRoot(
        in StyleOverride visualDefaults,
        in StyleOverride localOverride,
        StyleClassId publicClass,
        out StyleImpact impact)
    {
        if (Provider is null)
        {
            impact = StyleImpact.None;
            StyleOverride acc = IsUnstyled ? StyleOverride.None : visualDefaults;
            return HasAnyOverride(in localOverride) ? StyleOverride.Merge(in acc, in localOverride) : acc;
        }

        var baseLocal = new BaseOnlyLocalBuckets(in localOverride);
        return ResolveRoot(in visualDefaults, ref baseLocal, publicClass, out impact);
    }

    /// <summary>
    /// Resolves the component's root <see cref="StyleOverride"/> patch with per-bucket local overrides
    /// (<typeparamref name="TLocal"/>) merged inside each matching (<see cref="StyleConditionBucket"/>, <see cref="StyleBreakpointBucket"/>) bucket (0 B GC).
    /// </summary>
    public StyleOverride ResolveRoot<TLocal>(
        in StyleOverride visualDefaults,
        ref TLocal localBuckets,
        StyleClassId publicClass,
        out StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        impact = StyleImpact.None;
        StyleOverride acc = IsUnstyled ? StyleOverride.None : visualDefaults;
        IStyleProvider? provider = Provider;

        bool applyTarget = provider is not null && !IsUnstyled && Target.IsValid && provider.HasTarget(Target);
        StyleClassId activeClass = provider is not null && publicClass.IsValid && provider.HasPublicClass(publicClass)
            ? publicClass
            : StyleClassId.None;

        ApplyRootBucketsSingleClass(provider, applyTarget, activeClass, ref localBuckets, ref acc, ref impact);
        return acc;
    }

    /// <summary>
    /// Resolves the component's root <see cref="StyleOverride"/> patch with multiple ordered public Razor classes (0 B GC).
    /// <paramref name="localOverride"/> is merged inside the <c>(Base, None)</c> bucket.
    /// </summary>
    public StyleOverride ResolveRoot(
        in StyleOverride visualDefaults,
        in StyleOverride localOverride,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        out StyleImpact impact)
    {
        if (Provider is null)
        {
            impact = StyleImpact.None;
            StyleOverride acc = IsUnstyled ? StyleOverride.None : visualDefaults;
            return HasAnyOverride(in localOverride) ? StyleOverride.Merge(in acc, in localOverride) : acc;
        }

        var baseLocal = new BaseOnlyLocalBuckets(in localOverride);
        return ResolveRoot(in visualDefaults, ref baseLocal, publicClasses, out impact);
    }

    /// <summary>
    /// Resolves the component's root <see cref="StyleOverride"/> patch with multiple ordered public Razor classes
    /// and per-bucket local overrides (<typeparamref name="TLocal"/>) (0 B GC).
    /// </summary>
    public StyleOverride ResolveRoot<TLocal>(
        in StyleOverride visualDefaults,
        ref TLocal localBuckets,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        out StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        impact = StyleImpact.None;
        StyleOverride acc = IsUnstyled ? StyleOverride.None : visualDefaults;
        IStyleProvider? provider = Provider;
        bool applyTarget = provider is not null && !IsUnstyled && Target.IsValid && provider.HasTarget(Target);

        ApplyRootBucketsMultiClass(provider, applyTarget, publicClasses, ref localBuckets, ref acc, ref impact);
        return acc;
    }

    /// <summary>
    /// Resolves an explicitly published opt-in part (never leaks root rules into private children; 0 B GC).
    /// <paramref name="localOverride"/> is merged inside the <c>(Base, None)</c> bucket.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public StyleOverride ResolvePart(
        StylePartId part,
        in StyleOverride visualDefaults,
        in StyleOverride localOverride) =>
        ResolvePart(part, in visualDefaults, in localOverride, out _);

    /// <summary>
    /// Resolves an explicitly published opt-in part and reports its combined <see cref="StyleImpact"/> (0 B GC).
    /// <paramref name="localOverride"/> is merged inside the <c>(Base, None)</c> bucket.
    /// </summary>
    public StyleOverride ResolvePart(
        StylePartId part,
        in StyleOverride visualDefaults,
        in StyleOverride localOverride,
        out StyleImpact impact)
    {
        if (Provider is null)
        {
            impact = StyleImpact.None;
            StyleOverride acc = IsUnstyled ? StyleOverride.None : visualDefaults;
            return HasAnyOverride(in localOverride) ? StyleOverride.Merge(in acc, in localOverride) : acc;
        }

        var baseLocal = new BaseOnlyLocalBuckets(in localOverride);
        return ResolvePart(part, in visualDefaults, ref baseLocal, out impact);
    }

    /// <summary>
    /// Resolves an explicitly published opt-in part with per-bucket local overrides (<typeparamref name="TLocal"/>) (0 B GC).
    /// </summary>
    public StyleOverride ResolvePart<TLocal>(
        StylePartId part,
        in StyleOverride visualDefaults,
        ref TLocal localBuckets,
        out StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        impact = StyleImpact.None;
        StyleOverride acc = IsUnstyled ? StyleOverride.None : visualDefaults;
        IStyleProvider? provider = Provider;
        bool applyTarget = provider is not null && !IsUnstyled && Target.IsValid && part.IsValid && provider.HasTarget(Target);

        ApplyPartBuckets(provider, applyTarget, part, ref localBuckets, ref acc, ref impact);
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
        ApplyRootViewportLevelSingleClass(provider, applyTarget, publicClass, StyleBreakpointBucket.None, ref localBuckets, ref acc, ref impact);

        if (Breakpoint != StyleBreakpointBucket.None)
        {
            int maxBp = Math.Min((int)Breakpoint, (int)StyleBreakpointBucket.Xl);
            for (int bp = (int)StyleBreakpointBucket.Sm; bp <= maxBp; bp++)
            {
                ApplyRootViewportLevelSingleClass(provider, applyTarget, publicClass, (StyleBreakpointBucket)bp, ref localBuckets, ref acc, ref impact);
            }
        }
    }

    private void ApplyRootViewportLevelSingleClass<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        StyleClassId publicClass,
        StyleBreakpointBucket breakpoint,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        ApplyRootBucketSingleClass(provider, applyTarget, publicClass, StyleConditionBucket.Base, breakpoint, ref localBuckets, ref acc, ref impact);
        StyleConditionFlags cond = ActiveConditions;
        if (cond == StyleConditionFlags.None)
        {
            return;
        }

        if ((cond & StyleConditionFlags.Hover) != 0)
        {
            ApplyRootBucketSingleClass(provider, applyTarget, publicClass, StyleConditionBucket.Hover, breakpoint, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Focus) != 0)
        {
            ApplyRootBucketSingleClass(provider, applyTarget, publicClass, StyleConditionBucket.Focus, breakpoint, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Active) != 0)
        {
            ApplyRootBucketSingleClass(provider, applyTarget, publicClass, StyleConditionBucket.Active, breakpoint, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Disabled) != 0)
        {
            ApplyRootBucketSingleClass(provider, applyTarget, publicClass, StyleConditionBucket.Disabled, breakpoint, ref localBuckets, ref acc, ref impact);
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
        ApplyRootViewportLevelMultiClass(provider, applyTarget, publicClasses, StyleBreakpointBucket.None, ref localBuckets, ref acc, ref impact);

        if (Breakpoint != StyleBreakpointBucket.None)
        {
            int maxBp = Math.Min((int)Breakpoint, (int)StyleBreakpointBucket.Xl);
            for (int bp = (int)StyleBreakpointBucket.Sm; bp <= maxBp; bp++)
            {
                ApplyRootViewportLevelMultiClass(provider, applyTarget, publicClasses, (StyleBreakpointBucket)bp, ref localBuckets, ref acc, ref impact);
            }
        }
    }

    private void ApplyRootViewportLevelMultiClass<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        StyleBreakpointBucket breakpoint,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        ApplyRootBucketMultiClass(provider, applyTarget, publicClasses, StyleConditionBucket.Base, breakpoint, ref localBuckets, ref acc, ref impact);
        StyleConditionFlags cond = ActiveConditions;
        if (cond == StyleConditionFlags.None)
        {
            return;
        }

        if ((cond & StyleConditionFlags.Hover) != 0)
        {
            ApplyRootBucketMultiClass(provider, applyTarget, publicClasses, StyleConditionBucket.Hover, breakpoint, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Focus) != 0)
        {
            ApplyRootBucketMultiClass(provider, applyTarget, publicClasses, StyleConditionBucket.Focus, breakpoint, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Active) != 0)
        {
            ApplyRootBucketMultiClass(provider, applyTarget, publicClasses, StyleConditionBucket.Active, breakpoint, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Disabled) != 0)
        {
            ApplyRootBucketMultiClass(provider, applyTarget, publicClasses, StyleConditionBucket.Disabled, breakpoint, ref localBuckets, ref acc, ref impact);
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
        ApplyPartViewportLevel(provider, applyTarget, part, StyleBreakpointBucket.None, ref localBuckets, ref acc, ref impact);

        if (Breakpoint != StyleBreakpointBucket.None)
        {
            int maxBp = Math.Min((int)Breakpoint, (int)StyleBreakpointBucket.Xl);
            for (int bp = (int)StyleBreakpointBucket.Sm; bp <= maxBp; bp++)
            {
                ApplyPartViewportLevel(provider, applyTarget, part, (StyleBreakpointBucket)bp, ref localBuckets, ref acc, ref impact);
            }
        }
    }

    private void ApplyPartViewportLevel<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        StylePartId part,
        StyleBreakpointBucket breakpoint,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        ApplyPartBucket(provider, applyTarget, part, StyleConditionBucket.Base, breakpoint, ref localBuckets, ref acc, ref impact);
        StyleConditionFlags cond = ActiveConditions;
        if (cond == StyleConditionFlags.None)
        {
            return;
        }

        if ((cond & StyleConditionFlags.Hover) != 0)
        {
            ApplyPartBucket(provider, applyTarget, part, StyleConditionBucket.Hover, breakpoint, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Focus) != 0)
        {
            ApplyPartBucket(provider, applyTarget, part, StyleConditionBucket.Focus, breakpoint, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Active) != 0)
        {
            ApplyPartBucket(provider, applyTarget, part, StyleConditionBucket.Active, breakpoint, ref localBuckets, ref acc, ref impact);
        }

        if ((cond & StyleConditionFlags.Disabled) != 0)
        {
            ApplyPartBucket(provider, applyTarget, part, StyleConditionBucket.Disabled, breakpoint, ref localBuckets, ref acc, ref impact);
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

    /// <summary>Maximum cascade (<see cref="StyleConditionBucket"/>, <see cref="StyleBreakpointBucket"/>) buckets (<c>5 × 5 = 25</c>).</summary>
    internal const int MaxCascadeBuckets = 25;

    /// <summary>Fills <paramref name="destination"/> with the exact mobile-first breakpoint × LVHFA condition cascade sequence (0 B GC).</summary>
    internal static int FillCascadeBuckets(
        StyleConditionFlags activeConditions,
        StyleBreakpointBucket breakpoint,
        Span<(StyleConditionBucket State, StyleBreakpointBucket Breakpoint)> destination)
    {
        int count = 0;
        int maxBp = breakpoint == StyleBreakpointBucket.None ? 0 : Math.Min((int)breakpoint, (int)StyleBreakpointBucket.Xl);
        byte condBits = (byte)activeConditions;
        for (int bp = 0; bp <= maxBp; bp++)
        {
            var bucketBp = (StyleBreakpointBucket)bp;
            destination[count++] = (StyleConditionBucket.Base, bucketBp);
            for (int bit = 0; bit < 4; bit++)
            {
                if ((condBits & (1 << bit)) != 0)
                {
                    destination[count++] = ((StyleConditionBucket)(bit + 1), bucketBp);
                }
            }
        }

        return count;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool HasAnyOverride(in StyleOverride o) =>
        o.Mask != StyleOverrideMask.None || o.HasLayoutPatch || o.HasFxPatch;

    private readonly struct BaseOnlyLocalBuckets : ILocalStyleBuckets
    {
        private readonly StyleOverride _localBase;
        private readonly bool _hasBase;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public BaseOnlyLocalBuckets(in StyleOverride localBase)
        {
            _hasBase = HasAnyOverride(in localBase);
            _localBase = _hasBase ? localBase : default;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ApplyLocalBucket(StyleConditionBucket condition, StyleBreakpointBucket breakpoint, ref StyleOverride target)
        {
            if (_hasBase && condition == StyleConditionBucket.Base && breakpoint == StyleBreakpointBucket.None)
            {
                target = StyleOverride.Merge(in target, in _localBase);
            }
        }
    }
}
