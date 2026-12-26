using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Canonical zero-GC invalidation classifier mapping <see cref="StyleOverride"/> patches and
/// <see cref="IStyleProvider"/> transitions to <see cref="StyleImpact"/> flags aligned verbatim with
/// <c>StylePropertySchema.cs</c> and <c>M16FakeStyleProviders</c>.
/// </summary>
public static class StyleImpactClassifier
{
    private const StyleOverrideMask TypographyMetricsMask =
        StyleOverrideMask.FontWeight |
        StyleOverrideMask.FontSize |
        StyleOverrideMask.LineHeight;

    private const StyleOverrideMask LayoutAndPaintMask =
        StyleOverrideMask.BorderWidth |
        StyleOverrideMask.TextEllipsis;

    private const StyleOverrideMask LayoutOnlyMask =
        StyleOverrideMask.Direction |
        StyleOverrideMask.JustifyContent |
        StyleOverrideMask.AlignItems |
        StyleOverrideMask.FlexWrap |
        StyleOverrideMask.Position |
        StyleOverrideMask.Overflow |
        StyleOverrideMask.OverflowY |
        StyleOverrideMask.Width |
        StyleOverrideMask.Height |
        StyleOverrideMask.MinWidth |
        StyleOverrideMask.MinHeight |
        StyleOverrideMask.MaxWidth |
        StyleOverrideMask.MaxHeight |
        StyleOverrideMask.PaddingAll |
        StyleOverrideMask.MarginAll |
        StyleOverrideMask.InsetAll |
        StyleOverrideMask.FlexGrow |
        StyleOverrideMask.FlexShrink |
        StyleOverrideMask.FlexBasis |
        StyleOverrideMask.GapRow |
        StyleOverrideMask.GapColumn |
        StyleOverrideMask.AspectRatio |
        StyleOverrideMask.TextNoWrap |
        StyleOverrideMask.DisplayNone |
        StyleOverrideMask.GridLayout |
        StyleOverrideMask.GridSpanAll;

    private const StyleOverrideMask PaintOnlyMask =
        StyleOverrideMask.RadiusAll |
        StyleOverrideMask.Background |
        StyleOverrideMask.BorderColor |
        StyleOverrideMask.TextColor |
        StyleOverrideMask.ShadowOffsetX |
        StyleOverrideMask.ShadowOffsetY |
        StyleOverrideMask.ShadowBlur |
        StyleOverrideMask.ShadowSpread |
        StyleOverrideMask.ShadowColor |
        StyleOverrideMask.ImageFit |
        StyleOverrideMask.VisualEffectAll |
        StyleOverrideMask.Gradient |
        StyleOverrideMask.Effects;

    private const NodeExtPatchMask ShapingNodeExtMask =
        NodeExtPatchMask.FontFamilyId |
        NodeExtPatchMask.Italic |
        NodeExtPatchMask.TabularNums |
        NodeExtPatchMask.IgnoreTextScale |
        NodeExtPatchMask.LetterSpacingPx;

    private const NodeExtPatchMask LayoutAndPaintNodeExtMask =
        NodeExtPatchMask.TextOverflow;

    private const NodeExtPatchMask PaintNodeExtMask =
        NodeExtPatchMask.TextAlign |
        NodeExtPatchMask.Underline |
        NodeExtPatchMask.Strikethrough |
        NodeExtPatchMask.CursorStyle;

    private const NodeLayoutPatchMask LayoutAndPaintPatchMask =
        NodeLayoutPatchMask.TextDirection |
        NodeLayoutPatchMask.BorderSidesAll |
        NodeLayoutPatchMask.ClearPerSideBorders;

    /// <summary>
    /// Classifies the <see cref="StyleImpact"/> of applying <paramref name="patch"/> (0 B GC).
    /// All <see cref="ColorToken"/> channels (including <see cref="ThemeColorId"/> tokens) classify as
    /// <see cref="StyleImpact.Paint"/> and never <see cref="StyleImpact.PaletteOnly"/>, because mutating a
    /// node's <see cref="ColorToken"/> requires re-emitting the node descriptor.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static StyleImpact Classify(in StyleOverride patch)
    {
        StyleImpact impact = StyleImpact.None;
        StyleOverrideMask m = patch.Mask;

        if ((m & TypographyMetricsMask) != 0)
        {
            impact |= StyleImpact.Metrics | StyleImpact.Layout;
        }

        if ((m & LayoutAndPaintMask) != 0)
        {
            impact |= StyleImpact.Layout | StyleImpact.Paint;
        }

        if ((m & LayoutOnlyMask) != 0)
        {
            impact |= StyleImpact.Layout;
        }

        if ((m & PaintOnlyMask) != 0)
        {
            impact |= StyleImpact.Paint;
        }

        if (patch.HasNodeExt)
        {
            NodeExtPatchMask extMask = patch.NodeExt.Mask;
            if ((extMask & ShapingNodeExtMask) != 0)
            {
                impact |= StyleImpact.Metrics | StyleImpact.Layout;
            }

            if ((extMask & NodeExtPatchMask.CustomAspectRatio) != 0)
            {
                impact |= StyleImpact.Layout;
            }

            if ((extMask & LayoutAndPaintNodeExtMask) != 0)
            {
                impact |= StyleImpact.Layout | StyleImpact.Paint;
            }

            if ((extMask & PaintNodeExtMask) != 0)
            {
                impact |= StyleImpact.Paint;
            }
        }

        if (patch.HasLayoutPatch)
        {
            NodeLayoutPatchMask layoutMask = patch.LayoutPatch.Mask;
            if ((layoutMask & LayoutAndPaintPatchMask) != 0)
            {
                impact |= StyleImpact.Layout | StyleImpact.Paint;
            }

            if ((layoutMask & NodeLayoutPatchMask.TextAlignPhysical) != 0)
            {
                impact |= StyleImpact.Paint;
            }
        }

        if (patch.HasFxPatch)
        {
            impact |= StyleImpact.Paint;
        }

        return impact;
    }

    /// <summary>
    /// Classifies the invalidation <see cref="StyleImpact"/> of switching from <paramref name="from"/>
    /// to <paramref name="to"/> (0 B GC). Returns <see cref="StyleImpact.None"/> when identical,
    /// <see cref="StyleImpact.PaletteOnly"/> when rule/class tables are identical and only palette overrides
    /// differ, or the combined rule/palette impact otherwise.
    /// </summary>
    public static StyleImpact ClassifyProviderSwitch(IStyleProvider? from, IStyleProvider? to)
    {
        if (ReferenceEquals(from, to))
        {
            return StyleImpact.None;
        }

        bool palettesDiffer =
            !PalettesEqual(from?.LightPaletteOverride, to?.LightPaletteOverride) ||
            !PalettesEqual(from?.DarkPaletteOverride, to?.DarkPaletteOverride);

        if (from is ImmutableStyleProvider fromImm && to is ImmutableStyleProvider toImm)
        {
            if (fromImm.HasIdenticalRulesAndClasses(toImm))
            {
                return palettesDiffer ? StyleImpact.PaletteOnly : StyleImpact.None;
            }

            StyleImpact combined = fromImm.CombinedRuleImpact | toImm.CombinedRuleImpact;
            if (palettesDiffer)
            {
                combined |= StyleImpact.PaletteOnly;
            }

            return combined;
        }

        if (from is null && to is ImmutableStyleProvider toOnly)
        {
            StyleImpact impact = toOnly.CombinedRuleImpact;
            if (palettesDiffer)
            {
                impact |= StyleImpact.PaletteOnly;
            }

            return impact;
        }

        if (to is null && from is ImmutableStyleProvider fromOnly)
        {
            StyleImpact impact = fromOnly.CombinedRuleImpact;
            if (palettesDiffer)
            {
                impact |= StyleImpact.PaletteOnly;
            }

            return impact;
        }

        return StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint |
            (palettesDiffer ? StyleImpact.PaletteOnly : StyleImpact.None);
    }

    private static bool PalettesEqual(ThemePalette? left, ThemePalette? right)
    {
        if (!left.HasValue && !right.HasValue)
        {
            return true;
        }

        if (!left.HasValue || !right.HasValue)
        {
            return false;
        }

        ThemePalette a = left.Value;
        ThemePalette b = right.Value;
        for (int i = 0; i < ThemePalette.SlotCount; i++)
        {
            ThemeColorRgba ca = a.GetColor(i);
            ThemeColorRgba cb = b.GetColor(i);
            if (BitConverter.SingleToInt32Bits(ca.R) != BitConverter.SingleToInt32Bits(cb.R) ||
                BitConverter.SingleToInt32Bits(ca.G) != BitConverter.SingleToInt32Bits(cb.G) ||
                BitConverter.SingleToInt32Bits(ca.B) != BitConverter.SingleToInt32Bits(cb.B) ||
                BitConverter.SingleToInt32Bits(ca.A) != BitConverter.SingleToInt32Bits(cb.A))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// Winning cascade provenance record for a single resolved style property produced by cold opt-in
/// <see cref="StyleResolver"/> root and part diagnostics.
/// </summary>
public readonly record struct StylePropertyOriginRecord(
    string PropertyName,
    StyleOrigin Origin,
    StyleConditionBucket State,
    StyleBreakpointBucket Breakpoint,
    StyleRuleDebugInfo? DebugInfo = null,
    StyleClassId ClassId = default,
    StyleScopeId ScopeId = default,
    StyleVariantId VariantId = default);

/// <summary>
/// Cold opt-in resolution diagnostic snapshot pairing the final resolved <see cref="StyleOverride"/>
/// and <see cref="StyleImpact"/> with per-property winning <see cref="StylePropertyOriginRecord"/> entries.
/// </summary>
public sealed class StyleResolutionTrace
{
    /// <summary>Creates a <see cref="StyleResolutionTrace"/> snapshot.</summary>
    public StyleResolutionTrace(in StyleOverride resolved, StyleImpact impact, StylePropertyOriginRecord[] origins)
    {
        ArgumentNullException.ThrowIfNull(origins);
        Resolved = resolved;
        Impact = impact;
        Origins = origins;
    }

    /// <summary>Final resolved <see cref="StyleOverride"/> identical to <see cref="ComponentStyleContext"/> resolution.</summary>
    public StyleOverride Resolved { get; }

    /// <summary>Combined <see cref="StyleImpact"/> accumulated from all matched provider rules.</summary>
    public StyleImpact Impact { get; }

    /// <summary>Winning per-property cascade provenance records ordered deterministically by property name.</summary>
    public StylePropertyOriginRecord[] Origins { get; }

    /// <summary>Looks up the winning origin record for <paramref name="propertyName"/> (ordinal match).</summary>
    public bool TryGetOrigin(string propertyName, out StylePropertyOriginRecord record)
    {
        if (!string.IsNullOrEmpty(propertyName))
        {
            StylePropertyOriginRecord[] arr = Origins;
            for (int i = 0; i < arr.Length; i++)
            {
                if (string.Equals(arr[i].PropertyName, propertyName, StringComparison.Ordinal))
                {
                    record = arr[i];
                    return true;
                }
            }
        }

        record = default;
        return false;
    }
}

/// <summary>
/// Unconditionally compiled cold opt-in resolution tracer reproducing <see cref="ComponentStyleContext"/>
/// cascade order verbatim and attributing every winning property to its originating layer and optional debug metadata.
/// </summary>
public static class StyleResolver
{
    private readonly struct BaseOnlyLocalBuckets : ILocalStyleBuckets
    {
        private readonly StyleOverride _localBase;
        private readonly bool _hasBase;

        public BaseOnlyLocalBuckets(in StyleOverride localBase)
        {
            _hasBase = localBase.HasAny;
            _localBase = _hasBase ? localBase : default;
        }

        public void ApplyLocalBucket(StyleConditionBucket condition, StyleBreakpointBucket breakpoint, ref StyleOverride target)
        {
            if (_hasBase && condition == StyleConditionBucket.Base && breakpoint == StyleBreakpointBucket.None)
            {
                target = StyleOverride.Merge(in target, in _localBase);
            }
        }
    }

    /// <summary>Traces root style resolution for a single optional <paramref name="publicClass"/>.</summary>
    public static StyleResolutionTrace TraceRoot(
        in ComponentStyleContext context,
        in StyleOverride visualDefaults,
        in StyleOverride localOverride,
        StyleClassId publicClass = default)
    {
        var local = new BaseOnlyLocalBuckets(in localOverride);
        if (publicClass.IsValid)
        {
            ReadOnlySpan<StyleClassId> single = [publicClass];
            return TraceRoot(in context, in visualDefaults, ref local, single);
        }

        return TraceRoot(in context, in visualDefaults, ref local, ReadOnlySpan<StyleClassId>.Empty);
    }

    /// <summary>Traces root style resolution for ordered <paramref name="publicClasses"/>.</summary>
    public static StyleResolutionTrace TraceRoot(
        in ComponentStyleContext context,
        in StyleOverride visualDefaults,
        in StyleOverride localOverride,
        ReadOnlySpan<StyleClassId> publicClasses)
    {
        var local = new BaseOnlyLocalBuckets(in localOverride);
        return TraceRoot(in context, in visualDefaults, ref local, publicClasses);
    }

    /// <summary>Traces root style resolution with per-bucket local overrides (<typeparamref name="TLocal"/>) and ordered <paramref name="publicClasses"/>.</summary>
    public static StyleResolutionTrace TraceRoot<TLocal>(
        in ComponentStyleContext context,
        in StyleOverride visualDefaults,
        ref TLocal localBuckets,
        ReadOnlySpan<StyleClassId> publicClasses)
        where TLocal : struct, ILocalStyleBuckets
    {
        var origins = new Dictionary<string, StylePropertyOriginRecord>(StringComparer.Ordinal);
        StyleOverride acc = StyleOverride.None;
        StyleImpact impact = StyleImpact.None;

        if (!context.IsUnstyled && visualDefaults.HasAny)
        {
            acc = visualDefaults;
            RecordPatch(origins, in visualDefaults, StyleOrigin.VisualDefault, StyleConditionBucket.Base, StyleBreakpointBucket.None, null, StyleClassId.None, StyleScopeId.None, StyleVariantId.None);
        }

        IStyleProvider? provider = context.Provider;
        bool applyTarget = provider is not null && !context.IsUnstyled && context.Target.IsValid && provider.HasTarget(context.Target);

        // Align multi-class trace order with provider stylesheet declaration order when exposed (CSS parity).
        StyleClassId[]? orderedClassesArr = null;
        ReadOnlySpan<StyleClassId> orderedClasses = publicClasses;
        if (provider is not null && publicClasses.Length > 1)
        {
            bool anyOrdered = false;
            for (int i = 0; i < publicClasses.Length; i++)
            {
                if (publicClasses[i].IsValid && provider.TryGetPublicClassDeclarationOrder(publicClasses[i], out _))
                {
                    anyOrdered = true;
                    break;
                }
            }

            if (anyOrdered)
            {
                orderedClassesArr = new StyleClassId[publicClasses.Length];
                int[] ranks = new int[publicClasses.Length];
                bool[] unordered = new bool[publicClasses.Length];
                int count = 0;
                for (int i = 0; i < publicClasses.Length; i++)
                {
                    StyleClassId cls = publicClasses[i];
                    if (!cls.IsValid || !provider.HasPublicClass(cls))
                    {
                        continue;
                    }

                    bool dup = false;
                    for (int j = 0; j < count; j++)
                    {
                        if (orderedClassesArr[j] == cls)
                        {
                            dup = true;
                            break;
                        }
                    }

                    if (dup)
                    {
                        continue;
                    }

                    bool isUnordered = !provider.TryGetPublicClassDeclarationOrder(cls, out int declOrder);
                    int insertAt = count;
                    while (insertAt > 0 &&
                           ((unordered[insertAt - 1] && !isUnordered) ||
                            (unordered[insertAt - 1] == isUnordered && ranks[insertAt - 1] > declOrder)))
                    {
                        orderedClassesArr[insertAt] = orderedClassesArr[insertAt - 1];
                        ranks[insertAt] = ranks[insertAt - 1];
                        unordered[insertAt] = unordered[insertAt - 1];
                        insertAt--;
                    }

                    orderedClassesArr[insertAt] = cls;
                    ranks[insertAt] = declOrder;
                    unordered[insertAt] = isUnordered;
                    count++;
                }

                orderedClasses = orderedClassesArr.AsSpan(0, count);
            }
        }

        Span<(StyleConditionBucket State, StyleBreakpointBucket Breakpoint)> buckets = stackalloc (StyleConditionBucket, StyleBreakpointBucket)[ComponentStyleContext.MaxCascadeBuckets];
        int bucketCount = ComponentStyleContext.FillCascadeBuckets(context.ActiveConditions, context.Breakpoint, buckets);

        for (int b = 0; b < bucketCount; b++)
        {
            StyleConditionBucket state = buckets[b].State;
            StyleBreakpointBucket bp = buckets[b].Breakpoint;

            if (provider is not null)
            {
                if (applyTarget)
                {
                    TraceOriginLayers(provider, in context, StylePartId.None, state, bp, ref acc, ref impact, origins);
                }

                for (int i = 0; i < orderedClasses.Length; i++)
                {
                    StyleClassId cls = orderedClasses[i];
                    if (cls.IsValid && provider.HasPublicClass(cls))
                    {
                        StyleOverride step = StyleOverride.None;
                        bool matched = provider is ImmutableStyleProvider immCls
                            ? immCls.TryApplyPublicClass(cls, state, bp, context.IsRtl, ref step, ref impact)
                            : provider.TryApplyPublicClass(cls, state, bp, ref step, ref impact);
                        if (matched)
                        {
                            acc = StyleOverride.Merge(in acc, in step);
                            StyleRuleDebugInfo? clsDbg = null;
                            if (provider is ImmutableStyleProvider imm &&
                                imm.TryGetPublicClassDebugMetadata(cls, state, bp, out StyleRuleDebugInfo foundDbg))
                            {
                                clsDbg = foundDbg;
                            }

                            RecordPatch(origins, in step, StyleOrigin.PublicClass, state, bp, clsDbg, cls, StyleScopeId.None, StyleVariantId.None);
                        }
                    }
                }
            }

            StyleOverride localStep = StyleOverride.None;
            localBuckets.ApplyLocalBucket(state, bp, ref localStep);
            if (localStep.HasAny)
            {
                acc = StyleOverride.Merge(in acc, in localStep);
                RecordPatch(origins, in localStep, StyleOrigin.LocalStyle, state, bp, null, StyleClassId.None, StyleScopeId.None, StyleVariantId.None);
            }
        }

        ReconcileMergedOrigins(origins, in acc);
        return new StyleResolutionTrace(in acc, impact, ToSortedArray(origins));
    }

    /// <summary>Traces explicitly published opt-in part resolution (<c>@part</c>).</summary>
    public static StyleResolutionTrace TracePart(
        in ComponentStyleContext context,
        StylePartId part,
        in StyleOverride visualDefaults,
        in StyleOverride localOverride)
    {
        var local = new BaseOnlyLocalBuckets(in localOverride);
        return TracePart(in context, part, in visualDefaults, ref local);
    }

    /// <summary>Traces explicitly published opt-in part resolution with per-bucket local overrides (<typeparamref name="TLocal"/>).</summary>
    public static StyleResolutionTrace TracePart<TLocal>(
        in ComponentStyleContext context,
        StylePartId part,
        in StyleOverride visualDefaults,
        ref TLocal localBuckets)
        where TLocal : struct, ILocalStyleBuckets
    {
        var origins = new Dictionary<string, StylePropertyOriginRecord>(StringComparer.Ordinal);
        StyleOverride acc = StyleOverride.None;
        StyleImpact impact = StyleImpact.None;

        if (!context.IsUnstyled && visualDefaults.HasAny)
        {
            acc = visualDefaults;
            RecordPatch(origins, in visualDefaults, StyleOrigin.VisualDefault, StyleConditionBucket.Base, StyleBreakpointBucket.None, null, StyleClassId.None, StyleScopeId.None, StyleVariantId.None);
        }

        IStyleProvider? provider = context.Provider;
        bool applyTarget = provider is not null && !context.IsUnstyled && context.Target.IsValid && part.IsValid && provider.HasTarget(context.Target);

        Span<(StyleConditionBucket State, StyleBreakpointBucket Breakpoint)> buckets = stackalloc (StyleConditionBucket, StyleBreakpointBucket)[ComponentStyleContext.MaxCascadeBuckets];
        int bucketCount = ComponentStyleContext.FillCascadeBuckets(context.ActiveConditions, context.Breakpoint, buckets);

        for (int b = 0; b < bucketCount; b++)
        {
            StyleConditionBucket state = buckets[b].State;
            StyleBreakpointBucket bp = buckets[b].Breakpoint;

            if (provider is not null && applyTarget)
            {
                TraceOriginLayers(provider, in context, part, state, bp, ref acc, ref impact, origins);
            }

            StyleOverride localStep = StyleOverride.None;
            localBuckets.ApplyLocalBucket(state, bp, ref localStep);
            if (localStep.HasAny)
            {
                acc = StyleOverride.Merge(in acc, in localStep);
                RecordPatch(origins, in localStep, StyleOrigin.LocalStyle, state, bp, null, StyleClassId.None, StyleScopeId.None, StyleVariantId.None);
            }
        }

        ReconcileMergedOrigins(origins, in acc);
        return new StyleResolutionTrace(in acc, impact, ToSortedArray(origins));
    }

    private static void ReconcileMergedOrigins(
        Dictionary<string, StylePropertyOriginRecord> origins,
        in StyleOverride effective)
    {
        if (origins.Count == 0)
        {
            return;
        }

        StyleOverrideMask m = effective.Mask;
        if ((m & StyleOverrideMask.FlexBasis) == 0)
        {
            origins.Remove("flex-basis");
        }

        if ((m & StyleOverrideMask.GridColSpan) == 0)
        {
            origins.Remove("grid-column");
        }

        if ((m & StyleOverrideMask.GridRowSpan) == 0)
        {
            origins.Remove("grid-row");
        }

        if ((m & StyleOverrideMask.Direction) == 0)
        {
            origins.Remove("flex-direction");
        }

        if ((m & StyleOverrideMask.FlexWrap) == 0)
        {
            origins.Remove("flex-wrap");
        }
    }

    private static void TraceOriginLayers(
        IStyleProvider provider,
        in ComponentStyleContext context,
        StylePartId part,
        StyleConditionBucket state,
        StyleBreakpointBucket bp,
        ref StyleOverride acc,
        ref StyleImpact impact,
        Dictionary<string, StylePropertyOriginRecord> origins)
    {
        // 1. Global base rule.
        var baseKey = new StyleRuleLookupKey(context.Target, part, StyleScopeId.None, StyleVariantId.None, state, bp);
        ApplyAndRecordRule(provider, in baseKey, context.IsRtl, StyleOrigin.GlobalBase, StyleScopeId.None, StyleVariantId.None, ref acc, ref impact, origins);

        // 2. Scopes outer-to-inner.
        for (int i = 0; i < context.Scopes.Count; i++)
        {
            StyleScopeId scopeId = context.Scopes[i];
            var scopeKey = new StyleRuleLookupKey(context.Target, part, scopeId, StyleVariantId.None, state, bp);
            ApplyAndRecordRule(provider, in scopeKey, context.IsRtl, StyleOrigin.Scope, scopeId, StyleVariantId.None, ref acc, ref impact, origins);
        }

        // 3. Variant (unscoped, then scoped outer-to-inner).
        if (context.Variant.IsValid)
        {
            var variantKey = new StyleRuleLookupKey(context.Target, part, StyleScopeId.None, context.Variant, state, bp);
            ApplyAndRecordRule(provider, in variantKey, context.IsRtl, StyleOrigin.Variant, StyleScopeId.None, context.Variant, ref acc, ref impact, origins);
            for (int i = 0; i < context.Scopes.Count; i++)
            {
                StyleScopeId scopeId = context.Scopes[i];
                var scopedVariantKey = new StyleRuleLookupKey(context.Target, part, scopeId, context.Variant, state, bp);
                ApplyAndRecordRule(provider, in scopedVariantKey, context.IsRtl, StyleOrigin.Variant, scopeId, context.Variant, ref acc, ref impact, origins);
            }
        }
    }

    private static void ApplyAndRecordRule(
        IStyleProvider provider,
        in StyleRuleLookupKey key,
        bool isRtl,
        StyleOrigin origin,
        StyleScopeId scopeId,
        StyleVariantId variantId,
        ref StyleOverride acc,
        ref StyleImpact impact,
        Dictionary<string, StylePropertyOriginRecord> origins)
    {
        StyleOverride step = StyleOverride.None;
        bool matched = provider is ImmutableStyleProvider imm
            ? imm.TryApplyRule(in key, isRtl, ref step, ref impact)
            : provider.TryApplyRule(in key, ref step, ref impact);
        if (!matched)
        {
            return;
        }

        acc = StyleOverride.Merge(in acc, in step);
        StyleRuleDebugInfo? dbg = provider.TryGetDebugMetadata(in key, out StyleRuleDebugInfo found) ? found : null;
        RecordPatch(origins, in step, origin, key.State, key.Breakpoint, dbg, StyleClassId.None, scopeId, variantId);
    }

    private static void RecordPatch(
        Dictionary<string, StylePropertyOriginRecord> origins,
        in StyleOverride patch,
        StyleOrigin origin,
        StyleConditionBucket state,
        StyleBreakpointBucket bp,
        StyleRuleDebugInfo? debugInfo,
        StyleClassId classId,
        StyleScopeId scopeId,
        StyleVariantId variantId)
    {
        StyleOverrideMask m = patch.Mask;
        if (m != StyleOverrideMask.None)
        {
            RecordBit(origins, m, StyleOverrideMask.Direction, "flex-direction", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.JustifyContent, "justify-content", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.AlignItems, "align-items", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.FlexWrap, "flex-wrap", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.Position, "position", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.Overflow, "overflow", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.OverflowY, "overflow-y", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.FontWeight, "font-weight", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.Width, "width", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.Height, "height", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.MinWidth, "min-width", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.MinHeight, "min-height", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.MaxWidth, "max-width", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.MaxHeight, "max-height", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.PaddingTop, "padding-top", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.PaddingRight, "padding-right", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.PaddingBottom, "padding-bottom", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.PaddingLeft, "padding-left", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.MarginTop, "margin-top", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.MarginRight, "margin-right", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.MarginBottom, "margin-bottom", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.MarginLeft, "margin-left", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.InsetTop, "inset-top", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.InsetRight, "inset-right", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.InsetBottom, "inset-bottom", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.InsetLeft, "inset-left", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.FlexGrow, "flex-grow", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.FlexShrink, "flex-shrink", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.FlexBasis, "flex-basis", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.GapRow, "row-gap", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.GapColumn, "column-gap", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.RadiusTopLeft, "border-top-left-radius", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.RadiusTopRight, "border-top-right-radius", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.RadiusBottomRight, "border-bottom-right-radius", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.RadiusBottomLeft, "border-bottom-left-radius", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.BorderWidth, "border-width", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.FontSize, "font-size", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.LineHeight, "line-height", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.Background, "background", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.BorderColor, "border-color", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.TextColor, "text-color", origin, state, bp, debugInfo, classId, scopeId, variantId);
            if ((m & (StyleOverrideMask.ShadowOffsetX | StyleOverrideMask.ShadowOffsetY | StyleOverrideMask.ShadowBlur | StyleOverrideMask.ShadowSpread | StyleOverrideMask.ShadowColor)) != 0)
            {
                SetOrigin(origins, "shadow", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            RecordBit(origins, m, StyleOverrideMask.ImageFit, "object-fit", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.AspectRatio, "aspect-ratio", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.TextNoWrap, "text-nowrap", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.TextEllipsis, "text-ellipsis", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.DisplayNone, "display", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.Opacity, "opacity", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.TranslateX, "translate-x", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.TranslateY, "translate-y", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.ScaleX, "scale-x", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.ScaleY, "scale-y", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.TransformOrigin, "transform-origin", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.Rotation, "rotate", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.GridLayout, "grid-template-columns", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.GridColSpan, "grid-column", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.GridRowSpan, "grid-row", origin, state, bp, debugInfo, classId, scopeId, variantId);
            RecordBit(origins, m, StyleOverrideMask.Gradient, "background-gradient", origin, state, bp, debugInfo, classId, scopeId, variantId);
        }

        if (patch.HasNodeExt)
        {
            NodeExtPatchMask em = patch.NodeExt.Mask;
            if ((em & NodeExtPatchMask.FontFamilyId) != 0)
            {
                SetOrigin(origins, "font-family", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((em & NodeExtPatchMask.Italic) != 0)
            {
                SetOrigin(origins, "font-style", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((em & NodeExtPatchMask.TabularNums) != 0)
            {
                SetOrigin(origins, "font-variant-numeric", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((em & NodeExtPatchMask.IgnoreTextScale) != 0)
            {
                SetOrigin(origins, "ignore-text-scale", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((em & NodeExtPatchMask.TextAlign) != 0)
            {
                SetOrigin(origins, "text-align", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((em & NodeExtPatchMask.TextOverflow) != 0)
            {
                SetOrigin(origins, "text-overflow", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((em & NodeExtPatchMask.Underline) != 0)
            {
                SetOrigin(origins, "text-decoration-underline", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((em & NodeExtPatchMask.Strikethrough) != 0)
            {
                SetOrigin(origins, "text-decoration-line-through", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((em & NodeExtPatchMask.LetterSpacingPx) != 0)
            {
                SetOrigin(origins, "letter-spacing", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((em & NodeExtPatchMask.CustomAspectRatio) != 0)
            {
                SetOrigin(origins, "aspect-ratio", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((em & NodeExtPatchMask.CursorStyle) != 0)
            {
                SetOrigin(origins, "cursor", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }
        }

        if (patch.HasEffects)
        {
            NodeEffectPatchMask fxm = patch.Effects.Mask;
            if ((fxm & (NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropSaturation | NodeEffectPatchMask.BackdropFallbackColor | NodeEffectPatchMask.BackdropFallbackSolid | NodeEffectPatchMask.ClearBackdrop)) != 0)
            {
                SetOrigin(origins, "backdrop-blur", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((fxm & (NodeEffectPatchMask.ForegroundBlur | NodeEffectPatchMask.ClearForegroundBlur)) != 0)
            {
                SetOrigin(origins, "blur", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((fxm & NodeEffectPatchMask.ClearBackdrop) != 0 &&
                (patch.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) == 0 &&
                origins.ContainsKey("backdrop-glass"))
            {
                SetOrigin(origins, "backdrop-glass", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((fxm & (NodeEffectPatchMask.ExtraShadows | NodeEffectPatchMask.ClearExtraShadows)) != 0)
            {
                SetOrigin(origins, "shadow", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((fxm & (NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColor | NodeEffectPatchMask.RingColorFallback)) != 0)
            {
                SetOrigin(origins, "ring", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }
        }

        if (patch.HasLayoutPatch)
        {
            NodeLayoutPatchMask lm = patch.LayoutPatch.Mask;
            if ((lm & NodeLayoutPatchMask.TextDirection) != 0)
            {
                SetOrigin(origins, "direction", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((lm & NodeLayoutPatchMask.TextAlignPhysical) != 0)
            {
                SetOrigin(origins, "text-align", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((lm & NodeLayoutPatchMask.ClearPerSideBorders) != 0)
            {
                if (origins.ContainsKey("border-top-width"))
                {
                    SetOrigin(origins, "border-top-width", origin, state, bp, debugInfo, classId, scopeId, variantId);
                }

                if (origins.ContainsKey("border-right-width"))
                {
                    SetOrigin(origins, "border-right-width", origin, state, bp, debugInfo, classId, scopeId, variantId);
                }

                if (origins.ContainsKey("border-bottom-width"))
                {
                    SetOrigin(origins, "border-bottom-width", origin, state, bp, debugInfo, classId, scopeId, variantId);
                }

                if (origins.ContainsKey("border-left-width"))
                {
                    SetOrigin(origins, "border-left-width", origin, state, bp, debugInfo, classId, scopeId, variantId);
                }
            }

            if ((lm & NodeLayoutPatchMask.BorderTop) != 0)
            {
                SetOrigin(origins, "border-top-width", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((lm & NodeLayoutPatchMask.BorderRight) != 0)
            {
                SetOrigin(origins, "border-right-width", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((lm & NodeLayoutPatchMask.BorderBottom) != 0)
            {
                SetOrigin(origins, "border-bottom-width", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((lm & NodeLayoutPatchMask.BorderLeft) != 0)
            {
                SetOrigin(origins, "border-left-width", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }
        }

        if (patch.HasFxPatch)
        {
            NodeFxPatchMask tfx = patch.FxPatch.Mask;
            if ((tfx & (NodeFxPatchMask.BackdropGlass | NodeFxPatchMask.ClearBackdropGlass)) != 0)
            {
                SetOrigin(origins, "backdrop-glass", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((tfx & (NodeFxPatchMask.InnerShadow | NodeFxPatchMask.ClearInnerShadow | NodeFxPatchMask.InnerShadowColor | NodeFxPatchMask.InnerShadowColorFallback)) != 0)
            {
                SetOrigin(origins, "inner-shadow", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((tfx & (NodeFxPatchMask.Dither | NodeFxPatchMask.ClearDither)) != 0)
            {
                SetOrigin(origins, "dither", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((tfx & (NodeFxPatchMask.Grain | NodeFxPatchMask.ClearGrain)) != 0)
            {
                SetOrigin(origins, "grain", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((tfx & (NodeFxPatchMask.Shimmer | NodeFxPatchMask.ClearShimmer | NodeFxPatchMask.ShimmerColor | NodeFxPatchMask.ShimmerColorFallback)) != 0)
            {
                SetOrigin(origins, "shimmer", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }

            if ((tfx & (NodeFxPatchMask.RingGlow | NodeFxPatchMask.ClearRingGlow | NodeFxPatchMask.RingGlowColor | NodeFxPatchMask.RingGlowColorFallback)) != 0)
            {
                SetOrigin(origins, "ring-glow", origin, state, bp, debugInfo, classId, scopeId, variantId);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void RecordBit(
        Dictionary<string, StylePropertyOriginRecord> origins,
        StyleOverrideMask mask,
        StyleOverrideMask bit,
        string propertyName,
        StyleOrigin origin,
        StyleConditionBucket state,
        StyleBreakpointBucket bp,
        StyleRuleDebugInfo? debugInfo,
        StyleClassId classId,
        StyleScopeId scopeId,
        StyleVariantId variantId)
    {
        if ((mask & bit) != 0)
        {
            SetOrigin(origins, propertyName, origin, state, bp, debugInfo, classId, scopeId, variantId);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SetOrigin(
        Dictionary<string, StylePropertyOriginRecord> origins,
        string propertyName,
        StyleOrigin origin,
        StyleConditionBucket state,
        StyleBreakpointBucket bp,
        StyleRuleDebugInfo? debugInfo,
        StyleClassId classId,
        StyleScopeId scopeId,
        StyleVariantId variantId) =>
        origins[propertyName] = new StylePropertyOriginRecord(propertyName, origin, state, bp, debugInfo, classId, scopeId, variantId);

    private static StylePropertyOriginRecord[] ToSortedArray(Dictionary<string, StylePropertyOriginRecord> origins)
    {
        if (origins.Count == 0)
        {
            return [];
        }

        var result = new StylePropertyOriginRecord[origins.Count];
        int idx = 0;
        foreach (KeyValuePair<string, StylePropertyOriginRecord> pair in origins)
        {
            result[idx++] = pair.Value;
        }

        Array.Sort(result, static (a, b) => string.CompareOrdinal(a.PropertyName, b.PropertyName));
        return result;
    }
}
