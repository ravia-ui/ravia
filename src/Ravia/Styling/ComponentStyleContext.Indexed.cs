using System.Runtime.CompilerServices;

namespace Ravia;

public readonly partial struct ComponentStyleContext
{
    private const int StackPublicClassCacheLimit = 8;

    private readonly struct PublicClassSlot
    {
        public readonly StyleClassId ClassId;
        public readonly PublicClassRange Range;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public PublicClassSlot(StyleClassId classId, PublicClassRange range)
        {
            ClassId = classId;
            Range = range;
        }
    }

    [InlineArray(StackPublicClassCacheLimit)]
    private struct PublicClassSlotCache
    {
        private PublicClassSlot _element0;
    }

    private static int PreparePublicClassSlots(
        ImmutableStyleProvider imm,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        Span<PublicClassSlot> stackSlots,
        out byte stateMask,
        out byte bpMask)
    {
        stateMask = 0;
        bpMask = 0;
        int count = 0;
        bool overflow = false;
        for (int i = 0; i < publicClasses.Length; i++)
        {
            StyleClassId cls = publicClasses[i];
            if (!imm.TryGetPublicClassRange(cls, out PublicClassRange r))
            {
                continue;
            }

            stateMask |= r.StateMask;
            bpMask |= r.BreakpointMask;
            if (overflow)
            {
                continue;
            }

            bool dup = false;
            for (int j = 0; j < count; j++)
            {
                if (stackSlots[j].ClassId == cls)
                {
                    dup = true;
                    break;
                }
            }

            if (dup)
            {
                continue;
            }

            if (count < stackSlots.Length)
            {
                // Insertion-sort by stylesheet DeclarationOrder ascending so multi-class resolution
                // matches CSS source-order precedence regardless of HTML/Razor Class attribute order (0 B GC).
                int insertAt = count;
                while (insertAt > 0 && stackSlots[insertAt - 1].Range.DeclarationOrder > r.DeclarationOrder)
                {
                    stackSlots[insertAt] = stackSlots[insertAt - 1];
                    insertAt--;
                }

                stackSlots[insertAt] = new PublicClassSlot(cls, r);
                count++;
            }
            else
            {
                overflow = true;
            }
        }

        return overflow ? -1 : count;
    }

    private void ApplyRootBucketsSingleClassBaseOnlyIndexed(
        ImmutableStyleProvider imm,
        StyleClassId publicClass,
        in StyleOverride localOverride,
        bool hasLocalBase,
        ref StyleOverride acc,
        ref StyleImpact impact)
    {
        TargetRuleRange targetRange = default;
        bool hasTarget = !IsUnstyled && Target.IsValid && imm.TryGetTargetRange(Target, out targetRange);

        bool hasClass = imm.TryGetPublicClassRange(publicClass, out PublicClassRange classRange);
        if (!hasClass)
        {
            classRange = default;
        }

        byte activeStateMask = (byte)((hasTarget ? targetRange.StateMask : 0) | (hasClass ? classRange.StateMask : 0));
        byte activeBpMask = (byte)((hasTarget ? targetRange.BreakpointMask : 0) | (hasClass ? classRange.BreakpointMask : 0));

        // Always evaluate (Base, None) so localOverride merges at the end of (Base, None).
        if (hasTarget)
        {
            ApplyOriginLayersIndexed(imm, in targetRange, StylePartId.None, StyleConditionBucket.Base, StyleBreakpointBucket.None, ref acc, ref impact);
        }

        if (hasClass)
        {
            _ = imm.TryApplyPublicClassInRange(in classRange, publicClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, ref acc, ref impact, IsRtl);
        }

        if (hasLocalBase)
        {
            acc = acc.HasAny ? StyleOverride.Merge(in acc, in localOverride) : localOverride;
        }

        if (activeStateMask == 0 || activeBpMask == 0)
        {
            return;
        }

        int maxBp = EffectiveMaxBreakpoint();
        if (maxBp > 0 && (activeStateMask & 1) != 0 && (activeBpMask & ~1) != 0)
        {
            for (int bp = (int)StyleBreakpointBucket.Sm; bp <= maxBp; bp++)
            {
                if ((activeBpMask & (1 << bp)) == 0)
                {
                    continue;
                }

                if (hasTarget)
                {
                    ApplyOriginLayersIndexed(imm, in targetRange, StylePartId.None, StyleConditionBucket.Base, (StyleBreakpointBucket)bp, ref acc, ref impact);
                }

                if (hasClass)
                {
                    _ = imm.TryApplyPublicClassInRange(in classRange, publicClass, StyleConditionBucket.Base, (StyleBreakpointBucket)bp, ref acc, ref impact, IsRtl);
                }
            }
        }

        StyleConditionFlags cond = ActiveConditions;
        if (cond == StyleConditionFlags.None || (activeStateMask & ~1) == 0)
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
            if ((activeStateMask & (1 << (int)state)) == 0)
            {
                continue;
            }

            for (int bp = 0; bp <= maxBp; bp++)
            {
                if ((activeBpMask & (1 << bp)) == 0)
                {
                    continue;
                }

                if (hasTarget)
                {
                    ApplyOriginLayersIndexed(imm, in targetRange, StylePartId.None, state, (StyleBreakpointBucket)bp, ref acc, ref impact);
                }

                if (hasClass)
                {
                    _ = imm.TryApplyPublicClassInRange(in classRange, publicClass, state, (StyleBreakpointBucket)bp, ref acc, ref impact, IsRtl);
                }
            }
        }
    }

    private void ApplyRootBucketsMultiClassBaseOnlyIndexed(
        ImmutableStyleProvider imm,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        in StyleOverride localOverride,
        bool hasLocalBase,
        ref StyleOverride acc,
        ref StyleImpact impact)
    {
        TargetRuleRange targetRange = default;
        bool hasTarget = !IsUnstyled && Target.IsValid && imm.TryGetTargetRange(Target, out targetRange);

        PublicClassSlotCache slotCache = default;
        Span<PublicClassSlot> stackSlots = slotCache;
        int slotCount = PreparePublicClassSlots(imm, publicClasses, stackSlots, out byte classStateMask, out byte classBpMask);

        byte activeStateMask = (byte)((hasTarget ? targetRange.StateMask : 0) | classStateMask);
        byte activeBpMask = (byte)((hasTarget ? targetRange.BreakpointMask : 0) | classBpMask);

        if (hasTarget)
        {
            ApplyOriginLayersIndexed(imm, in targetRange, StylePartId.None, StyleConditionBucket.Base, StyleBreakpointBucket.None, ref acc, ref impact);
        }

        if (classStateMask != 0 && (classStateMask & 1) != 0 && (classBpMask & 1) != 0)
        {
            ApplyPublicClassesIndexed(imm, publicClasses, stackSlots, slotCount, StyleConditionBucket.Base, StyleBreakpointBucket.None, ref acc, ref impact);
        }

        if (hasLocalBase)
        {
            acc = acc.HasAny ? StyleOverride.Merge(in acc, in localOverride) : localOverride;
        }

        if (activeStateMask == 0 || activeBpMask == 0)
        {
            return;
        }

        int maxBp = EffectiveMaxBreakpoint();
        if (maxBp > 0 && (activeStateMask & 1) != 0 && (activeBpMask & ~1) != 0)
        {
            for (int bp = (int)StyleBreakpointBucket.Sm; bp <= maxBp; bp++)
            {
                if ((activeBpMask & (1 << bp)) == 0)
                {
                    continue;
                }

                var bpBucket = (StyleBreakpointBucket)bp;
                if (hasTarget)
                {
                    ApplyOriginLayersIndexed(imm, in targetRange, StylePartId.None, StyleConditionBucket.Base, bpBucket, ref acc, ref impact);
                }

                if (classStateMask != 0 && (classStateMask & 1) != 0 && (classBpMask & (1 << bp)) != 0)
                {
                    ApplyPublicClassesIndexed(imm, publicClasses, stackSlots, slotCount, StyleConditionBucket.Base, bpBucket, ref acc, ref impact);
                }
            }
        }

        StyleConditionFlags cond = ActiveConditions;
        if (cond == StyleConditionFlags.None || (activeStateMask & ~1) == 0)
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
            int stateBit = 1 << (int)state;
            if ((activeStateMask & stateBit) == 0)
            {
                continue;
            }

            for (int bp = 0; bp <= maxBp; bp++)
            {
                int bpBit = 1 << bp;
                if ((activeBpMask & bpBit) == 0)
                {
                    continue;
                }

                var bpBucket = (StyleBreakpointBucket)bp;
                if (hasTarget)
                {
                    ApplyOriginLayersIndexed(imm, in targetRange, StylePartId.None, state, bpBucket, ref acc, ref impact);
                }

                if ((classStateMask & stateBit) != 0 && (classBpMask & bpBit) != 0)
                {
                    ApplyPublicClassesIndexed(imm, publicClasses, stackSlots, slotCount, state, bpBucket, ref acc, ref impact);
                }
            }
        }
    }

    private void ApplyPartBucketsBaseOnlyIndexed(
        ImmutableStyleProvider imm,
        StylePartId part,
        in StyleOverride localOverride,
        bool hasLocalBase,
        ref StyleOverride acc,
        ref StyleImpact impact)
    {
        TargetRuleRange targetRange = default;
        bool hasTarget = !IsUnstyled &&
                         Target.IsValid &&
                         part.IsValid &&
                         imm.TryGetTargetRange(Target, out targetRange) &&
                         (targetRange.Features & TargetRuleFeatureFlags.HasParts) != 0;

        if (hasTarget)
        {
            ApplyOriginLayersIndexed(imm, in targetRange, part, StyleConditionBucket.Base, StyleBreakpointBucket.None, ref acc, ref impact);
        }

        if (hasLocalBase)
        {
            acc = acc.HasAny ? StyleOverride.Merge(in acc, in localOverride) : localOverride;
        }

        if (!hasTarget)
        {
            return;
        }

        int maxBp = EffectiveMaxBreakpoint();
        if (maxBp > 0 && (targetRange.StateMask & 1) != 0 && (targetRange.BreakpointMask & ~1) != 0)
        {
            for (int bp = (int)StyleBreakpointBucket.Sm; bp <= maxBp; bp++)
            {
                if ((targetRange.BreakpointMask & (1 << bp)) != 0)
                {
                    ApplyOriginLayersIndexed(imm, in targetRange, part, StyleConditionBucket.Base, (StyleBreakpointBucket)bp, ref acc, ref impact);
                }
            }
        }

        StyleConditionFlags cond = ActiveConditions;
        if (cond == StyleConditionFlags.None || (targetRange.StateMask & ~1) == 0)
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
            if ((targetRange.StateMask & (1 << (int)state)) == 0)
            {
                continue;
            }

            for (int bp = 0; bp <= maxBp; bp++)
            {
                if ((targetRange.BreakpointMask & (1 << bp)) != 0)
                {
                    ApplyOriginLayersIndexed(imm, in targetRange, part, state, (StyleBreakpointBucket)bp, ref acc, ref impact);
                }
            }
        }
    }

    private void ApplyRootBucketsSingleClassIndexed<TLocal>(
        ImmutableStyleProvider imm,
        StyleClassId publicClass,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        TargetRuleRange targetRange = default;
        bool hasTarget = !IsUnstyled && Target.IsValid && imm.TryGetTargetRange(Target, out targetRange);

        bool hasClass = imm.TryGetPublicClassRange(publicClass, out PublicClassRange classRange);
        StyleClassId activeClass = hasClass ? publicClass : StyleClassId.None;
        if (!hasClass)
        {
            classRange = default;
        }

        int maxBp = EffectiveMaxBreakpoint();
        for (int bp = 0; bp <= maxBp; bp++)
        {
            var bpBucket = (StyleBreakpointBucket)bp;
            if (hasTarget)
            {
                ApplyOriginLayersIndexed(imm, in targetRange, StylePartId.None, StyleConditionBucket.Base, bpBucket, ref acc, ref impact);
            }

            if (activeClass.IsValid)
            {
                _ = imm.TryApplyPublicClassInRange(in classRange, activeClass, StyleConditionBucket.Base, bpBucket, ref acc, ref impact, IsRtl);
            }

            localBuckets.ApplyLocalBucket(StyleConditionBucket.Base, bpBucket, ref acc);
        }

        StyleConditionFlags cond = ActiveConditions;
        if (cond != StyleConditionFlags.None)
        {
            ApplyActiveStatesIndexedSingleClass(imm, hasTarget, in targetRange, activeClass, in classRange, cond, maxBp, ref localBuckets, ref acc, ref impact);
        }
    }

    private void ApplyActiveStatesIndexedSingleClass<TLocal>(
        ImmutableStyleProvider imm,
        bool hasTarget,
        in TargetRuleRange targetRange,
        StyleClassId activeClass,
        in PublicClassRange classRange,
        StyleConditionFlags cond,
        int maxBp,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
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
                if (hasTarget)
                {
                    ApplyOriginLayersIndexed(imm, in targetRange, StylePartId.None, state, bpBucket, ref acc, ref impact);
                }

                if (activeClass.IsValid)
                {
                    _ = imm.TryApplyPublicClassInRange(in classRange, activeClass, state, bpBucket, ref acc, ref impact, IsRtl);
                }

                localBuckets.ApplyLocalBucket(state, bpBucket, ref acc);
            }
        }
    }

    private void ApplyRootBucketsMultiClassIndexed<TLocal>(
        ImmutableStyleProvider imm,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        TargetRuleRange targetRange = default;
        bool hasTarget = !IsUnstyled && Target.IsValid && imm.TryGetTargetRange(Target, out targetRange);

        PublicClassSlotCache slotCache = default;
        Span<PublicClassSlot> stackSlots = slotCache;
        int slotCount = PreparePublicClassSlots(imm, publicClasses, stackSlots, out byte classStateMask, out byte classBpMask);

        int maxBp = EffectiveMaxBreakpoint();
        for (int bp = 0; bp <= maxBp; bp++)
        {
            var bpBucket = (StyleBreakpointBucket)bp;
            if (hasTarget)
            {
                ApplyOriginLayersIndexed(imm, in targetRange, StylePartId.None, StyleConditionBucket.Base, bpBucket, ref acc, ref impact);
            }

            if ((classStateMask & 1) != 0 && (classBpMask & (1 << bp)) != 0)
            {
                ApplyPublicClassesIndexed(imm, publicClasses, stackSlots, slotCount, StyleConditionBucket.Base, bpBucket, ref acc, ref impact);
            }

            localBuckets.ApplyLocalBucket(StyleConditionBucket.Base, bpBucket, ref acc);
        }

        StyleConditionFlags cond = ActiveConditions;
        if (cond != StyleConditionFlags.None)
        {
            ApplyActiveStatesIndexedMultiClass(imm, hasTarget, in targetRange, publicClasses, stackSlots, slotCount, classStateMask, classBpMask, cond, maxBp, ref localBuckets, ref acc, ref impact);
        }
    }

    private void ApplyActiveStatesIndexedMultiClass<TLocal>(
        ImmutableStyleProvider imm,
        bool hasTarget,
        in TargetRuleRange targetRange,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        scoped ReadOnlySpan<PublicClassSlot> stackSlots,
        int slotCount,
        byte classStateMask,
        byte classBpMask,
        StyleConditionFlags cond,
        int maxBp,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        byte condBits = (byte)cond;
        for (int bit = 0; bit < 4; bit++)
        {
            if ((condBits & (1 << bit)) == 0)
            {
                continue;
            }

            var state = (StyleConditionBucket)(bit + 1);
            int stateBit = 1 << (int)state;
            for (int bp = 0; bp <= maxBp; bp++)
            {
                var bpBucket = (StyleBreakpointBucket)bp;
                if (hasTarget)
                {
                    ApplyOriginLayersIndexed(imm, in targetRange, StylePartId.None, state, bpBucket, ref acc, ref impact);
                }

                if ((classStateMask & stateBit) != 0 && (classBpMask & (1 << bp)) != 0)
                {
                    ApplyPublicClassesIndexed(imm, publicClasses, stackSlots, slotCount, state, bpBucket, ref acc, ref impact);
                }

                localBuckets.ApplyLocalBucket(state, bpBucket, ref acc);
            }
        }
    }

    private void ApplyPartBucketsIndexed<TLocal>(
        ImmutableStyleProvider imm,
        StylePartId part,
        ref TLocal localBuckets,
        ref StyleOverride acc,
        ref StyleImpact impact)
        where TLocal : struct, ILocalStyleBuckets
    {
        TargetRuleRange targetRange = default;
        bool hasTarget = !IsUnstyled &&
                         Target.IsValid &&
                         part.IsValid &&
                         imm.TryGetTargetRange(Target, out targetRange) &&
                         (targetRange.Features & TargetRuleFeatureFlags.HasParts) != 0;

        int maxBp = EffectiveMaxBreakpoint();
        for (int bp = 0; bp <= maxBp; bp++)
        {
            var bpBucket = (StyleBreakpointBucket)bp;
            if (hasTarget)
            {
                ApplyOriginLayersIndexed(imm, in targetRange, part, StyleConditionBucket.Base, bpBucket, ref acc, ref impact);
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
                if (hasTarget)
                {
                    ApplyOriginLayersIndexed(imm, in targetRange, part, state, bpBucket, ref acc, ref impact);
                }

                localBuckets.ApplyLocalBucket(state, bpBucket, ref acc);
            }
        }
    }

    private void ApplyPublicClassesIndexed(
        ImmutableStyleProvider imm,
        scoped ReadOnlySpan<StyleClassId> publicClasses,
        scoped ReadOnlySpan<PublicClassSlot> stackSlots,
        int slotCount,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        ref StyleOverride acc,
        ref StyleImpact impact)
    {
        if (slotCount >= 0)
        {
            for (int i = 0; i < slotCount; i++)
            {
                _ = imm.TryApplyPublicClassInRange(in stackSlots[i].Range, stackSlots[i].ClassId, state, breakpoint, ref acc, ref impact, IsRtl);
            }

            return;
        }

        // Rare >8 distinct public classes overflow: exact stylesheet DeclarationOrder ascending scan (0 B GC).
        int lastOrder = -1;
        while (true)
        {
            int nextOrder = int.MaxValue;
            StyleClassId nextClass = StyleClassId.None;
            PublicClassRange nextRange = default;
            for (int i = 0; i < publicClasses.Length; i++)
            {
                StyleClassId cls = publicClasses[i];
                if (imm.TryGetPublicClassRange(cls, out PublicClassRange r) &&
                    r.DeclarationOrder > lastOrder &&
                    r.DeclarationOrder < nextOrder)
                {
                    nextOrder = r.DeclarationOrder;
                    nextClass = cls;
                    nextRange = r;
                }
            }

            if (nextOrder == int.MaxValue)
            {
                break;
            }

            _ = imm.TryApplyPublicClassInRange(in nextRange, nextClass, state, breakpoint, ref acc, ref impact, IsRtl);
            lastOrder = nextOrder;
        }
    }

    private void ApplyOriginLayersIndexed(
        ImmutableStyleProvider imm,
        in TargetRuleRange range,
        StylePartId part,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        ref StyleOverride acc,
        ref StyleImpact impact)
    {
        if ((range.StateMask & (1 << (int)state)) == 0 ||
            (range.BreakpointMask & (1 << (int)breakpoint)) == 0)
        {
            return;
        }

        // 1. Global base rule.
        var baseKey = new StyleRuleLookupKey(Target, part, StyleScopeId.None, StyleVariantId.None, state, breakpoint);
        _ = imm.TryApplyRuleInRange(in range, in baseKey, ref acc, ref impact, IsRtl);

        // 2. Scopes outer-to-inner.
        if (Scopes.Count > 0 && (range.Features & TargetRuleFeatureFlags.HasScopes) != 0)
        {
            for (int i = 0; i < Scopes.Count; i++)
            {
                var scopeKey = new StyleRuleLookupKey(Target, part, Scopes[i], StyleVariantId.None, state, breakpoint);
                _ = imm.TryApplyRuleInRange(in range, in scopeKey, ref acc, ref impact, IsRtl);
            }
        }

        // 3. Selected variant: unscoped and scoped-variant checks remain independent so scoped-only variants apply cleanly.
        if (Variant.IsValid)
        {
            if ((range.Features & TargetRuleFeatureFlags.HasVariants) != 0)
            {
                var variantKey = new StyleRuleLookupKey(Target, part, StyleScopeId.None, Variant, state, breakpoint);
                _ = imm.TryApplyRuleInRange(in range, in variantKey, ref acc, ref impact, IsRtl);
            }

            if (Scopes.Count > 0 && (range.Features & TargetRuleFeatureFlags.HasScopedVariants) != 0)
            {
                for (int i = 0; i < Scopes.Count; i++)
                {
                    var scopedVariantKey = new StyleRuleLookupKey(Target, part, Scopes[i], Variant, state, breakpoint);
                    _ = imm.TryApplyRuleInRange(in range, in scopedVariantKey, ref acc, ref impact, IsRtl);
                }
            }
        }
    }
}
