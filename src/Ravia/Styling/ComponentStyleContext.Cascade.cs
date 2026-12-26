using System.Runtime.CompilerServices;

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
        if (provider is ImmutableStyleProvider imm)
        {
            TargetRuleRange targetRange = default;
            bool hasTarget = !IsUnstyled && Target.IsValid && imm.TryGetTargetRange(Target, out targetRange);

            bool hasClass = imm.TryGetPublicClassRange(publicClass, out PublicClassRange classRange);
            if (!hasClass)
            {
                classRange = default;
            }

            int maxBp = EffectiveMaxBreakpoint();
            ApplyActiveStatesIndexedSingleClass(imm, hasTarget, in targetRange, hasClass ? publicClass : StyleClassId.None, in classRange, cond, maxBp, ref localBuckets, ref acc, ref impact);
            return acc;
        }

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
        if (provider is ImmutableStyleProvider imm)
        {
            TargetRuleRange targetRange = default;
            bool hasTarget = !IsUnstyled && Target.IsValid && imm.TryGetTargetRange(Target, out targetRange);

            PublicClassSlotCache slotCache = default;
            Span<PublicClassSlot> stackSlots = slotCache;
            int slotCount = PreparePublicClassSlots(imm, publicClasses, stackSlots, out byte classStateMask, out byte classBpMask);
            int maxBp = EffectiveMaxBreakpoint();
            ApplyActiveStatesIndexedMultiClass(imm, hasTarget, in targetRange, publicClasses, stackSlots, slotCount, classStateMask, classBpMask, cond, maxBp, ref localBuckets, ref acc, ref impact);
            return acc;
        }

        bool applyTarget = provider is not null && !IsUnstyled && Target.IsValid && provider.HasTarget(Target);
        ulong validClassMask = ComputeValidClassMask(provider, publicClasses);
        ApplyRootActiveStatesMultiClass(provider, applyTarget, publicClasses, validClassMask, cond, ref localBuckets, ref acc, ref impact);
        return acc;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int EffectiveMaxBreakpoint() =>
        Breakpoint == StyleBreakpointBucket.None
            ? 0
            : Math.Min((int)Breakpoint, (int)StyleBreakpointBucket.Xl);

    private static ulong ComputeValidClassMask(IStyleProvider? provider, scoped ReadOnlySpan<StyleClassId> publicClasses)
    {
        if (provider is null || publicClasses.IsEmpty)
        {
            return 0UL;
        }

        ulong mask = 0UL;
        int limit = Math.Min(publicClasses.Length, 64);
        for (int i = 0; i < limit; i++)
        {
            StyleClassId cls = publicClasses[i];
            if (cls.IsValid && provider.HasPublicClass(cls))
            {
                mask |= 1UL << i;
            }
        }

        return mask;
    }

    private void ApplyRootBucketsSingleClassBaseOnly(
        IStyleProvider provider,
        bool applyTarget,
        StyleClassId publicClass,
        in StyleOverride localOverride,
        bool hasLocalBase,
        ref StyleOverride acc,
        ref StyleImpact impact)
    {
        int maxBp = EffectiveMaxBreakpoint();
        if (applyTarget)
        {
            ApplyOriginLayers(provider, StylePartId.None, StyleConditionBucket.Base, StyleBreakpointBucket.None, ref acc, ref impact);
        }

        if (publicClass.IsValid)
        {
            _ = provider.TryApplyPublicClass(publicClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, ref acc, ref impact);
        }

        if (hasLocalBase)
        {
            acc = acc.HasAny ? StyleOverride.Merge(in acc, in localOverride) : localOverride;
        }

        if (!applyTarget && !publicClass.IsValid)
        {
            return;
        }

        for (int bp = (int)StyleBreakpointBucket.Sm; bp <= maxBp; bp++)
        {
            var bpBucket = (StyleBreakpointBucket)bp;
            if (applyTarget)
            {
                ApplyOriginLayers(provider, StylePartId.None, StyleConditionBucket.Base, bpBucket, ref acc, ref impact);
            }

            if (publicClass.IsValid)
            {
                _ = provider.TryApplyPublicClass(publicClass, StyleConditionBucket.Base, bpBucket, ref acc, ref impact);
            }
        }

        StyleConditionFlags cond = ActiveConditions;
        if (cond == StyleConditionFlags.None)
        {
            return;
        }

        byte condBits = (byte)cond;
        for (int bit = 0; bit < 4; bit++)
        {
            if ((condBits & (1 << bit)) == 0)
            {
                continue;
            }

            var state = (StyleConditionBucket)(bit + 1);
            for (int bp = 0; bp <= maxBp; bp++)
            {
                var bpBucket = (StyleBreakpointBucket)bp;
                if (applyTarget)
                {
                    ApplyOriginLayers(provider, StylePartId.None, state, bpBucket, ref acc, ref impact);
                }

                if (publicClass.IsValid)
                {
                    _ = provider.TryApplyPublicClass(publicClass, state, bpBucket, ref acc, ref impact);
                }
            }
        }
    }

    private void ApplyRootBucketsMultiClassBaseOnly(
        IStyleProvider provider,
        bool applyTarget,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        in StyleOverride localOverride,
        bool hasLocalBase,
        ref StyleOverride acc,
        ref StyleImpact impact)
    {
        ulong validClassMask = ComputeValidClassMask(provider, publicClasses);
        bool anyClasses = validClassMask != 0UL || publicClasses.Length > 64;
        int maxBp = EffectiveMaxBreakpoint();

        if (applyTarget)
        {
            ApplyOriginLayers(provider, StylePartId.None, StyleConditionBucket.Base, StyleBreakpointBucket.None, ref acc, ref impact);
        }

        if (anyClasses)
        {
            ApplyPublicClassesCustom(provider, publicClasses, validClassMask, StyleConditionBucket.Base, StyleBreakpointBucket.None, ref acc, ref impact);
        }

        if (hasLocalBase)
        {
            acc = acc.HasAny ? StyleOverride.Merge(in acc, in localOverride) : localOverride;
        }

        if (!applyTarget && !anyClasses)
        {
            return;
        }

        for (int bp = (int)StyleBreakpointBucket.Sm; bp <= maxBp; bp++)
        {
            var bpBucket = (StyleBreakpointBucket)bp;
            if (applyTarget)
            {
                ApplyOriginLayers(provider, StylePartId.None, StyleConditionBucket.Base, bpBucket, ref acc, ref impact);
            }

            if (anyClasses)
            {
                ApplyPublicClassesCustom(provider, publicClasses, validClassMask, StyleConditionBucket.Base, bpBucket, ref acc, ref impact);
            }
        }

        StyleConditionFlags cond = ActiveConditions;
        if (cond == StyleConditionFlags.None)
        {
            return;
        }

        byte condBits = (byte)cond;
        for (int bit = 0; bit < 4; bit++)
        {
            if ((condBits & (1 << bit)) == 0)
            {
                continue;
            }

            var state = (StyleConditionBucket)(bit + 1);
            for (int bp = 0; bp <= maxBp; bp++)
            {
                var bpBucket = (StyleBreakpointBucket)bp;
                if (applyTarget)
                {
                    ApplyOriginLayers(provider, StylePartId.None, state, bpBucket, ref acc, ref impact);
                }

                if (anyClasses)
                {
                    ApplyPublicClassesCustom(provider, publicClasses, validClassMask, state, bpBucket, ref acc, ref impact);
                }
            }
        }
    }

    private void ApplyPartBucketsBaseOnly(
        IStyleProvider provider,
        bool applyTarget,
        StylePartId part,
        in StyleOverride localOverride,
        bool hasLocalBase,
        ref StyleOverride acc,
        ref StyleImpact impact)
    {
        if (applyTarget)
        {
            ApplyOriginLayers(provider, part, StyleConditionBucket.Base, StyleBreakpointBucket.None, ref acc, ref impact);
        }

        if (hasLocalBase)
        {
            acc = acc.HasAny ? StyleOverride.Merge(in acc, in localOverride) : localOverride;
        }

        if (!applyTarget)
        {
            return;
        }

        int maxBp = EffectiveMaxBreakpoint();
        for (int bp = (int)StyleBreakpointBucket.Sm; bp <= maxBp; bp++)
        {
            ApplyOriginLayers(provider, part, StyleConditionBucket.Base, (StyleBreakpointBucket)bp, ref acc, ref impact);
        }

        StyleConditionFlags cond = ActiveConditions;
        if (cond == StyleConditionFlags.None)
        {
            return;
        }

        byte condBits = (byte)cond;
        for (int bit = 0; bit < 4; bit++)
        {
            if ((condBits & (1 << bit)) == 0)
            {
                continue;
            }

            var state = (StyleConditionBucket)(bit + 1);
            for (int bp = 0; bp <= maxBp; bp++)
            {
                ApplyOriginLayers(provider, part, state, (StyleBreakpointBucket)bp, ref acc, ref impact);
            }
        }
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
        byte condBits = (byte)cond;
        for (int bit = 0; bit < 4; bit++)
        {
            if ((condBits & (1 << bit)) != 0)
            {
                ApplyRootStateAcrossBreakpointsSingleClass(provider, applyTarget, publicClass, (StyleConditionBucket)(bit + 1), ref localBuckets, ref acc, ref impact);
            }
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
        int maxBp = EffectiveMaxBreakpoint();
        for (int bp = 0; bp <= maxBp; bp++)
        {
            var bpBucket = (StyleBreakpointBucket)bp;
            if (provider is not null)
            {
                if (applyTarget)
                {
                    ApplyOriginLayers(provider, StylePartId.None, state, bpBucket, ref acc, ref impact);
                }

                if (publicClass.IsValid)
                {
                    _ = provider.TryApplyPublicClass(publicClass, state, bpBucket, ref acc, ref impact);
                }
            }

            localBuckets.ApplyLocalBucket(state, bpBucket, ref acc);
        }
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
        ulong validClassMask = ComputeValidClassMask(provider, publicClasses);
        ApplyRootStateAcrossBreakpointsMultiClass(provider, applyTarget, publicClasses, validClassMask, StyleConditionBucket.Base, ref localBuckets, ref acc, ref impact);
        StyleConditionFlags cond = ActiveConditions;
        if (cond != StyleConditionFlags.None)
        {
            ApplyRootActiveStatesMultiClass(provider, applyTarget, publicClasses, validClassMask, cond, ref localBuckets, ref acc, ref impact);
        }
    }

    private void ApplyRootActiveStatesMultiClass<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        ulong validClassMask,
        StyleConditionFlags cond,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        byte condBits = (byte)cond;
        for (int bit = 0; bit < 4; bit++)
        {
            if ((condBits & (1 << bit)) != 0)
            {
                ApplyRootStateAcrossBreakpointsMultiClass(provider, applyTarget, publicClasses, validClassMask, (StyleConditionBucket)(bit + 1), ref localBuckets, ref acc, ref impact);
            }
        }
    }

    private void ApplyRootStateAcrossBreakpointsMultiClass<TLocal>(
        IStyleProvider? provider,
        bool applyTarget,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        ulong validClassMask,
        StyleConditionBucket state,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        int maxBp = EffectiveMaxBreakpoint();
        bool anyClasses = provider is not null && (validClassMask != 0UL || publicClasses.Length > 64);
        for (int bp = 0; bp <= maxBp; bp++)
        {
            var bpBucket = (StyleBreakpointBucket)bp;
            if (provider is not null)
            {
                if (applyTarget)
                {
                    ApplyOriginLayers(provider, StylePartId.None, state, bpBucket, ref acc, ref impact);
                }

                if (anyClasses)
                {
                    ApplyPublicClassesCustom(provider, publicClasses, validClassMask, state, bpBucket, ref acc, ref impact);
                }
            }

            localBuckets.ApplyLocalBucket(state, bpBucket, ref acc);
        }
    }

    private static void ApplyPublicClassesCustom(
        IStyleProvider provider,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        ulong validClassMask,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        ref StyleOverride acc,
        ref StyleImpact impact)
    {
        int maskLimit = Math.Min(publicClasses.Length, 64);

        // If the custom/wrapper provider exposes stylesheet declaration order, resolve multi-class conflicts
        // in ascending declaration order (matching ImmutableStyleProvider & Web CSS, 0 B GC).
        if (publicClasses.Length > 1 && TryApplyPublicClassesCustomOrdered(provider, publicClasses, validClassMask, maskLimit, state, breakpoint, ref acc, ref impact))
        {
            return;
        }

        for (int i = 0; i < maskLimit; i++)
        {
            if ((validClassMask & (1UL << i)) != 0UL)
            {
                _ = provider.TryApplyPublicClass(publicClasses[i], state, breakpoint, ref acc, ref impact);
            }
        }

        for (int i = maskLimit; i < publicClasses.Length; i++)
        {
            StyleClassId cls = publicClasses[i];
            if (cls.IsValid && provider.HasPublicClass(cls))
            {
                _ = provider.TryApplyPublicClass(cls, state, breakpoint, ref acc, ref impact);
            }
        }
    }

    private static bool TryApplyPublicClassesCustomOrdered(
        IStyleProvider provider,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        ulong validClassMask,
        int maskLimit,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        ref StyleOverride acc,
        ref StyleImpact impact)
    {
        bool anyOrdered = false;
        Span<StyleClassId> orderedIds = stackalloc StyleClassId[8];
        Span<int> orderedRanks = stackalloc int[8];
        Span<byte> orderedUnorderedFlags = stackalloc byte[8];
        int count = 0;
        bool overflow = false;

        for (int i = 0; i < publicClasses.Length; i++)
        {
            StyleClassId cls = publicClasses[i];
            bool valid = i < maskLimit
                ? (validClassMask & (1UL << i)) != 0UL
                : (cls.IsValid && provider.HasPublicClass(cls));
            if (!valid)
            {
                continue;
            }

            byte isUnordered;
            if (provider.TryGetPublicClassDeclarationOrder(cls, out int rank))
            {
                anyOrdered = true;
                isUnordered = 0;
            }
            else
            {
                rank = 0;
                isUnordered = 1;
            }

            if (overflow)
            {
                continue;
            }

            bool dup = false;
            for (int j = 0; j < count; j++)
            {
                if (orderedIds[j] == cls)
                {
                    dup = true;
                    break;
                }
            }

            if (dup)
            {
                continue;
            }

            if (count < orderedIds.Length)
            {
                int insertAt = count;
                while (insertAt > 0 &&
                       (orderedUnorderedFlags[insertAt - 1] > isUnordered ||
                        (orderedUnorderedFlags[insertAt - 1] == isUnordered && orderedRanks[insertAt - 1] > rank)))
                {
                    orderedIds[insertAt] = orderedIds[insertAt - 1];
                    orderedRanks[insertAt] = orderedRanks[insertAt - 1];
                    orderedUnorderedFlags[insertAt] = orderedUnorderedFlags[insertAt - 1];
                    insertAt--;
                }

                orderedIds[insertAt] = cls;
                orderedRanks[insertAt] = rank;
                orderedUnorderedFlags[insertAt] = isUnordered;
                count++;
            }
            else
            {
                overflow = true;
            }
        }

        if (!anyOrdered)
        {
            return false;
        }

        if (!overflow)
        {
            for (int i = 0; i < count; i++)
            {
                _ = provider.TryApplyPublicClass(orderedIds[i], state, breakpoint, ref acc, ref impact);
            }

            return true;
        }

        // Rare >8 distinct classes overflow on custom provider: ascending (rank, attributeIndex) scan (0 B GC)
        // supporting full int range (including negatives and int.MaxValue), equal-rank ties, and deduplication.
        bool hasLast = false;
        int lastRank = 0;
        int lastIdx = -1;
        while (true)
        {
            bool foundNext = false;
            int nextRank = 0;
            int nextIdx = -1;
            StyleClassId nextCls = StyleClassId.None;
            for (int i = 0; i < publicClasses.Length; i++)
            {
                StyleClassId cls = publicClasses[i];
                bool valid = i < maskLimit
                    ? (validClassMask & (1UL << i)) != 0UL
                    : (cls.IsValid && provider.HasPublicClass(cls));
                if (!valid || !provider.TryGetPublicClassDeclarationOrder(cls, out int r))
                {
                    continue;
                }

                bool dup = false;
                for (int k = 0; k < i; k++)
                {
                    if (publicClasses[k] == cls)
                    {
                        dup = true;
                        break;
                    }
                }

                if (dup)
                {
                    continue;
                }

                if (hasLast && (r < lastRank || (r == lastRank && i <= lastIdx)))
                {
                    continue;
                }

                if (!foundNext || r < nextRank || (r == nextRank && i < nextIdx))
                {
                    foundNext = true;
                    nextRank = r;
                    nextIdx = i;
                    nextCls = cls;
                }
            }

            if (!foundNext)
            {
                break;
            }

            _ = provider.TryApplyPublicClass(nextCls, state, breakpoint, ref acc, ref impact);
            hasLast = true;
            lastRank = nextRank;
            lastIdx = nextIdx;
        }

        // Apply any unordered fallback classes in attribute order (deduplicated).
        for (int i = 0; i < publicClasses.Length; i++)
        {
            StyleClassId cls = publicClasses[i];
            bool valid = i < maskLimit
                ? (validClassMask & (1UL << i)) != 0UL
                : (cls.IsValid && provider.HasPublicClass(cls));
            if (!valid || provider.TryGetPublicClassDeclarationOrder(cls, out _))
            {
                continue;
            }

            bool dup = false;
            for (int k = 0; k < i; k++)
            {
                if (publicClasses[k] == cls)
                {
                    dup = true;
                    break;
                }
            }

            if (!dup)
            {
                _ = provider.TryApplyPublicClass(cls, state, breakpoint, ref acc, ref impact);
            }
        }

        return true;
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
        int maxBp = EffectiveMaxBreakpoint();
        for (int bp = 0; bp <= maxBp; bp++)
        {
            var bpBucket = (StyleBreakpointBucket)bp;
            if (provider is not null && applyTarget)
            {
                ApplyOriginLayers(provider, part, StyleConditionBucket.Base, bpBucket, ref acc, ref impact);
            }

            localBuckets.ApplyLocalBucket(StyleConditionBucket.Base, bpBucket, ref acc);
        }

        StyleConditionFlags cond = ActiveConditions;
        if (cond == StyleConditionFlags.None)
        {
            return;
        }

        byte condBits = (byte)cond;
        for (int bit = 0; bit < 4; bit++)
        {
            if ((condBits & (1 << bit)) == 0)
            {
                continue;
            }

            var state = (StyleConditionBucket)(bit + 1);
            for (int bp = 0; bp <= maxBp; bp++)
            {
                var bpBucket = (StyleBreakpointBucket)bp;
                if (provider is not null && applyTarget)
                {
                    ApplyOriginLayers(provider, part, state, bpBucket, ref acc, ref impact);
                }

                localBuckets.ApplyLocalBucket(state, bpBucket, ref acc);
            }
        }
    }

    private void ApplyOriginLayers(
        IStyleProvider provider,
        StylePartId part,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        ref StyleOverride acc,
        ref StyleImpact impact)
    {
        var baseKey = new StyleRuleLookupKey(Target, part, StyleScopeId.None, StyleVariantId.None, state, breakpoint);
        _ = provider.TryApplyRule(in baseKey, ref acc, ref impact);

        for (int i = 0; i < Scopes.Count; i++)
        {
            var scopeKey = new StyleRuleLookupKey(Target, part, Scopes[i], StyleVariantId.None, state, breakpoint);
            _ = provider.TryApplyRule(in scopeKey, ref acc, ref impact);
        }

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
