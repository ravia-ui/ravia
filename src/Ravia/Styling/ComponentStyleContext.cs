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
public readonly partial struct ComponentStyleContext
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

    /// <summary>Effective reading and layout directionality at the element's position in the tree (<c>true</c> for RTL).</summary>
    public readonly bool IsRtl;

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
        in StyleScopeChain scopes,
        bool isRtl = false)
    {
        Provider = provider;
        Target = target;
        Variant = variant;
        IsUnstyled = isUnstyled;
        ActiveConditions = activeConditions;
        Breakpoint = breakpoint;
        Scopes = scopes;
        IsRtl = isRtl;
    }

    /// <summary>Creates a <see cref="ComponentStyleContext"/> from a single <see cref="StyleConditionBucket"/>.</summary>
    public ComponentStyleContext(
        IStyleProvider? provider,
        StyleTargetId target,
        StyleVariantId variant,
        bool isUnstyled,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        in StyleScopeChain scopes,
        bool isRtl = false)
        : this(provider, target, variant, isUnstyled, StyleConditionFlagsHelper.FromBucket(state), breakpoint, in scopes, isRtl)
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
        impact = StyleImpact.None;
        StyleOverride acc = IsUnstyled ? StyleOverride.None : visualDefaults;
        bool hasLocalBase = HasAnyOverride(in localOverride);
        IStyleProvider? provider = Provider;
        if (provider is null)
        {
            return hasLocalBase ? StyleOverride.Merge(in acc, in localOverride) : acc;
        }

        if (provider is ImmutableStyleProvider imm)
        {
            ApplyRootBucketsSingleClassBaseOnlyIndexed(imm, publicClass, in localOverride, hasLocalBase, ref acc, ref impact);
            return acc;
        }

        bool applyTarget = !IsUnstyled && Target.IsValid && provider.HasTarget(Target);
        StyleClassId activeClass = publicClass.IsValid && provider.HasPublicClass(publicClass)
            ? publicClass
            : StyleClassId.None;
        ApplyRootBucketsSingleClassBaseOnly(provider, applyTarget, activeClass, in localOverride, hasLocalBase, ref acc, ref impact);
        return acc;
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

        if (provider is ImmutableStyleProvider imm)
        {
            ApplyRootBucketsSingleClassIndexed(imm, publicClass, ref localBuckets, ref acc, ref impact);
            return acc;
        }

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
        impact = StyleImpact.None;
        StyleOverride acc = IsUnstyled ? StyleOverride.None : visualDefaults;
        bool hasLocalBase = HasAnyOverride(in localOverride);
        IStyleProvider? provider = Provider;
        if (provider is null)
        {
            return hasLocalBase ? StyleOverride.Merge(in acc, in localOverride) : acc;
        }

        if (provider is ImmutableStyleProvider imm)
        {
            ApplyRootBucketsMultiClassBaseOnlyIndexed(imm, publicClasses, in localOverride, hasLocalBase, ref acc, ref impact);
            return acc;
        }

        bool applyTarget = !IsUnstyled && Target.IsValid && provider.HasTarget(Target);
        ApplyRootBucketsMultiClassBaseOnly(provider, applyTarget, publicClasses, in localOverride, hasLocalBase, ref acc, ref impact);
        return acc;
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
        if (provider is ImmutableStyleProvider imm)
        {
            ApplyRootBucketsMultiClassIndexed(imm, publicClasses, ref localBuckets, ref acc, ref impact);
            return acc;
        }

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
        impact = StyleImpact.None;
        StyleOverride acc = IsUnstyled ? StyleOverride.None : visualDefaults;
        bool hasLocalBase = HasAnyOverride(in localOverride);
        IStyleProvider? provider = Provider;
        if (provider is null)
        {
            return hasLocalBase ? StyleOverride.Merge(in acc, in localOverride) : acc;
        }

        if (provider is ImmutableStyleProvider imm)
        {
            ApplyPartBucketsBaseOnlyIndexed(imm, part, in localOverride, hasLocalBase, ref acc, ref impact);
            return acc;
        }

        bool applyTarget = !IsUnstyled && Target.IsValid && part.IsValid && provider.HasTarget(Target);
        ApplyPartBucketsBaseOnly(provider, applyTarget, part, in localOverride, hasLocalBase, ref acc, ref impact);
        return acc;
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
        if (provider is ImmutableStyleProvider imm)
        {
            ApplyPartBucketsIndexed(imm, part, ref localBuckets, ref acc, ref impact);
            return acc;
        }

        bool applyTarget = provider is not null && !IsUnstyled && Target.IsValid && part.IsValid && provider.HasTarget(Target);
        ApplyPartBuckets(provider, applyTarget, part, ref localBuckets, ref acc, ref impact);
        return acc;
    }

    /// <summary>Maximum cascade (<see cref="StyleConditionBucket"/>, <see cref="StyleBreakpointBucket"/>) buckets (<c>5 × 5 = 25</c>).</summary>
    internal const int MaxCascadeBuckets = 25;

    /// <summary>Fills <paramref name="destination"/> with the exact LVHFA state × mobile-first breakpoint cascade sequence (0 B GC).</summary>
    internal static int FillCascadeBuckets(
        StyleConditionFlags activeConditions,
        StyleBreakpointBucket breakpoint,
        Span<(StyleConditionBucket State, StyleBreakpointBucket Breakpoint)> destination)
    {
        int count = 0;
        int maxBp = breakpoint == StyleBreakpointBucket.None ? 0 : Math.Min((int)breakpoint, (int)StyleBreakpointBucket.Xl);
        for (int bp = 0; bp <= maxBp; bp++)
        {
            destination[count++] = (StyleConditionBucket.Base, (StyleBreakpointBucket)bp);
        }

        byte condBits = (byte)activeConditions;
        for (int bit = 0; bit < 4; bit++)
        {
            if ((condBits & (1 << bit)) != 0)
            {
                var state = (StyleConditionBucket)(bit + 1);
                for (int bp = 0; bp <= maxBp; bp++)
                {
                    destination[count++] = (state, (StyleBreakpointBucket)bp);
                }
            }
        }

        return count;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool HasAnyOverride(in StyleOverride o) =>
        o.Mask != StyleOverrideMask.None || o.HasLayoutPatch || o.HasFxPatch;
}
