using Ravia.Compiler.Parsing;
using Ravia.Compiler.WebCss;

namespace Ravia.Compiler.Styling;

internal static partial class ComponentStyleResolver
{
    private const ulong MaskDirection = 1UL << 0, MaskJustifyContent = 1UL << 1, MaskAlignItems = 1UL << 2;
    private const ulong MaskFlexWrap = 1UL << 3, MaskPosition = 1UL << 4, MaskOverflow = 1UL << 5, MaskOverflowY = 1UL << 6;
    private const ulong MaskFontWeight = 1UL << 7, MaskWidth = 1UL << 8, MaskHeight = 1UL << 9;
    private const ulong MaskMinWidth = 1UL << 10, MaskMinHeight = 1UL << 11, MaskMaxWidth = 1UL << 12, MaskMaxHeight = 1UL << 13;
    private const ulong MaskPaddingTop = 1UL << 14, MaskPaddingRight = 1UL << 15, MaskPaddingBottom = 1UL << 16, MaskPaddingLeft = 1UL << 17;
    private const ulong MaskMarginTop = 1UL << 18, MaskMarginRight = 1UL << 19, MaskMarginBottom = 1UL << 20, MaskMarginLeft = 1UL << 21;
    private const ulong MaskInsetTop = 1UL << 22, MaskInsetRight = 1UL << 23, MaskInsetBottom = 1UL << 24, MaskInsetLeft = 1UL << 25;
    private const ulong MaskFlexGrow = 1UL << 26, MaskFlexShrink = 1UL << 27, MaskFlexBasis = 1UL << 28;
    private const ulong MaskGapRow = 1UL << 29, MaskGapColumn = 1UL << 30;
    private const ulong MaskRadiusTopLeft = 1UL << 31, MaskRadiusTopRight = 1UL << 32, MaskRadiusBottomRight = 1UL << 33, MaskRadiusBottomLeft = 1UL << 34;
    private const ulong MaskBorderWidth = 1UL << 35, MaskFontSize = 1UL << 36, MaskLineHeight = 1UL << 37;
    private const ulong MaskBackground = 1UL << 38, MaskBorderColor = 1UL << 39, MaskTextColor = 1UL << 40;
    private const ulong MaskShadowOffsetX = 1UL << 41, MaskShadowOffsetY = 1UL << 42, MaskShadowBlur = 1UL << 43, MaskShadowSpread = 1UL << 44, MaskShadowColor = 1UL << 45;
    private const ulong MaskImageFit = 1UL << 46, MaskAspectRatio = 1UL << 47, MaskTextNoWrap = 1UL << 48, MaskTextEllipsis = 1UL << 49, MaskDisplayNone = 1UL << 50;
    private const ulong MaskOpacity = 1UL << 51, MaskTranslateX = 1UL << 52, MaskTranslateY = 1UL << 53, MaskScaleX = 1UL << 54, MaskScaleY = 1UL << 55;
    private const ulong MaskTransformOrigin = 1UL << 56, MaskRotation = 1UL << 61, MaskGradient = 1UL << 62, MaskEffects = 1UL << 63;

    private static EquatableArray<ResolvedStyleBucket> EvaluateDeclarationList(
        string filePath,
        List<ParsedStyleDeclaration> declarations,
        Dictionary<string, ParsedStyleBlock> declaredClasses,
        Dictionary<string, EquatableArray<ResolvedStyleBucket>> resolvedClasses,
        Dictionary<(ThemeTokenKind, string), float> tokenMap,
        CustomThemeModel customTheme,
        List<StylesheetDiagnostic> diagnostics,
        string? disallowDisabledTarget = null)
    {
        if (declarations.Count == 0) return EquatableArray<ResolvedStyleBucket>.Empty;

        var buckets = new Dictionary<(StyleBreakpointBucketKind, StyleConditionBucketKind), BucketBuilderPair>();
        for (int i = 0; i < declarations.Count; i++)
        {
            ParsedStyleDeclaration decl = declarations[i];
            if (decl.Kind == ParsedStyleDeclKind.Apply)
                ApplyDirective(filePath, decl, buckets, declaredClasses, resolvedClasses, customTheme, diagnostics, disallowDisabledTarget);
            else
                ApplyDirectProperty(filePath, decl, buckets, tokenMap, customTheme, diagnostics);
        }

        if (buckets.Count == 0) return EquatableArray<ResolvedStyleBucket>.Empty;

        var orderedKeys = new List<(StyleBreakpointBucketKind Bp, StyleConditionBucketKind Cond)>(buckets.Keys);
        orderedKeys.Sort(static (a, b) => a.Cond != b.Cond ? a.Cond.CompareTo(b.Cond) : a.Bp.CompareTo(b.Bp));

        var result = new List<ResolvedStyleBucket>(orderedKeys.Count);
        for (int i = 0; i < orderedKeys.Count; i++)
        {
            (StyleBreakpointBucketKind bp, StyleConditionBucketKind cond) = orderedKeys[i];
            BucketBuilderPair pair = buckets[(bp, cond)];
            ResolvedStylePatch ltr = pair.Ltr.Build();
            ResolvedStylePatch? rtl = pair.HasLogical ? pair.Rtl.Build() : null;
            if (ltr.HasAny || (rtl is not null && rtl.HasAny))
            {
                result.Add(new ResolvedStyleBucket(cond, bp, ltr, rtl));
            }
        }

        return EquatableArray<ResolvedStyleBucket>.FromList(result);
    }

    private static void ApplyDirective(
        string filePath,
        ParsedStyleDeclaration decl,
        Dictionary<(StyleBreakpointBucketKind, StyleConditionBucketKind), BucketBuilderPair> buckets,
        Dictionary<string, ParsedStyleBlock> declaredClasses,
        Dictionary<string, EquatableArray<ResolvedStyleBucket>> resolvedClasses,
        CustomThemeModel customTheme,
        List<StylesheetDiagnostic> diagnostics,
        string? disallowDisabledTarget)
    {
        var pendingUtilities = new List<RankedApplyItem>(decl.ApplyTokens.Length);
        var probeDiags = new List<RazorDiagnosticInfo>(2);

        for (int i = 0; i < decl.ApplyTokens.Length; i++)
        {
            ParsedApplyToken tok = decl.ApplyTokens[i];
            if (!TrySplitApplyPrefixes(tok.RawToken, out StyleBreakpointBucketKind bp, out StyleConditionBucketKind cond, out string bare))
            {
                diagnostics.Add(new StylesheetDiagnostic("RAV090", filePath, tok.Span, tok.RawToken, $"unsupported variant prefix in '@apply' token '{tok.RawToken}' (supported: optional 'sm:'/'md:'/'lg:'/'xl:' followed by optional 'hover:'/'focus:'/'active:'/'disabled:')"));
                continue;
            }

            if (declaredClasses.ContainsKey(bare))
            {
                if (bp != StyleBreakpointBucketKind.None || cond != StyleConditionBucketKind.Base)
                {
                    diagnostics.Add(new StylesheetDiagnostic("RAV090", filePath, tok.Span, tok.RawToken, $"prefixed helper class reference '{tok.RawToken}' is not allowed in '@apply'; apply '{bare}' without prefixes and declare variants inside '.{bare}'"));
                    continue;
                }

                // Helper class references act as source-order barriers: flush preceding utility run first.
                FlushUtilityRun(pendingUtilities, buckets);

                if (resolvedClasses.TryGetValue(bare, out EquatableArray<ResolvedStyleBucket> helperBuckets))
                {
                    bool reportedHelperDisabled = false;
                    for (int b = 0; b < helperBuckets.Length; b++)
                    {
                        ResolvedStyleBucket hb = helperBuckets[b];
                        if (disallowDisabledTarget is not null && hb.Condition == StyleConditionBucketKind.Disabled)
                        {
                            if (!reportedHelperDisabled)
                            {
                                diagnostics.Add(new StylesheetDiagnostic(
                                    "RAV098",
                                    filePath,
                                    tok.Span,
                                    disallowDisabledTarget,
                                    $"helper class '.{bare}' contains 'disabled:' rules, which cannot apply on built-in primitive target '{disallowDisabledTarget}'"));
                                reportedHelperDisabled = true;
                            }

                            continue;
                        }

                        BucketBuilderPair pair = GetOrCreateBucket(buckets, hb.Breakpoint, hb.Condition);
                        pair.Ltr.MergePatch(hb.Patch);
                        if (hb.RtlPeer is not null) { pair.HasLogical = true; pair.Rtl.MergePatch(hb.RtlPeer); }
                        else pair.Rtl.MergePatch(hb.Patch);
                    }
                }

                continue;
            }

            // Preserve TailwindParser's isVariant / isPrefixed validation (dir-*, *-safe, motion, ripple)
            // by probing with synthetic sm: / hover: prefixes whenever a breakpoint or interactive state is present.
            string probeToken = BuildTailwindProbeToken(bp, cond, bare);
            probeDiags.Clear();
            CompiledStyleSpec spec = TailwindParser.ParseTokenList(probeToken, tok.Span, probeDiags, customTheme);
            if (probeDiags.Count > 0)
            {
                diagnostics.Add(new StylesheetDiagnostic("RAV091", filePath, tok.Span, tok.RawToken, $"unknown or invalid utility '{tok.RawToken}' in '@apply' ({probeDiags[0].Arg1 ?? probeDiags[0].Arg0})"));
                continue;
            }

            StyleDelta ltrDelta = ExtractProbedDelta(spec, bp, cond);
            StyleDelta? rtlDelta = spec.RtlPeer is not null ? ExtractProbedDelta(spec.RtlPeer, bp, cond) : null;
            if (HasUnsupportedDeltaPayload(ltrDelta) ||
                (rtlDelta is not null && HasUnsupportedDeltaPayload(rtlDelta)) ||
                (!HasSupportedDeltaPayload(ltrDelta) && (rtlDelta is null || !HasSupportedDeltaPayload(rtlDelta))))
            {
                diagnostics.Add(new StylesheetDiagnostic("RAV091", filePath, tok.Span, tok.RawToken, $"utility '{tok.RawToken}' is not supported in '.ravia.css' '@apply' rules"));
                continue;
            }

            if (!ValidateUtilityDelta(filePath, tok, ltrDelta, rtlDelta, customTheme, diagnostics))
            {
                continue;
            }

            if (disallowDisabledTarget is not null && cond == StyleConditionBucketKind.Disabled)
            {
                diagnostics.Add(new StylesheetDiagnostic(
                    "RAV098",
                    filePath,
                    tok.Span,
                    disallowDisabledTarget,
                    $"'disabled:' utility '{tok.RawToken}' is not supported on built-in primitive target '{disallowDisabledTarget}' (only custom/library components pass disabled state at runtime)"));
                continue;
            }

            byte rank = WebCssRuleEmitter.TryBuildRule(bare, customTheme, out WebCssRuleEntry webEntry) ? webEntry.CascadeRank : (byte)0;
            pendingUtilities.Add(new RankedApplyItem(i, rank, bp, cond, ltrDelta, rtlDelta));
        }

        FlushUtilityRun(pendingUtilities, buckets);
    }

    private static void FlushUtilityRun(
        List<RankedApplyItem> pendingUtilities,
        Dictionary<(StyleBreakpointBucketKind, StyleConditionBucketKind), BucketBuilderPair> buckets)
    {
        if (pendingUtilities.Count == 0) return;

        // Stable ascending CSS utility rank (r0 -> r1 -> r2 -> r3) within each contiguous utility run.
        pendingUtilities.Sort(static (a, b) => a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank) : a.SourceOrder.CompareTo(b.SourceOrder));

        for (int i = 0; i < pendingUtilities.Count; i++)
        {
            RankedApplyItem item = pendingUtilities[i];
            BucketBuilderPair targetPair = GetOrCreateBucket(buckets, item.Breakpoint, item.Condition);
            targetPair.Ltr.ApplyStyleDelta(item.LtrDelta);
            if (item.RtlDelta is not null) { targetPair.HasLogical = true; targetPair.Rtl.ApplyStyleDelta(item.RtlDelta); }
            else targetPair.Rtl.ApplyStyleDelta(item.LtrDelta);
        }

        pendingUtilities.Clear();
    }

    private static string BuildTailwindProbeToken(StyleBreakpointBucketKind bp, StyleConditionBucketKind cond, string bare)
    {
        bool hasBp = bp != StyleBreakpointBucketKind.None;
        bool hasCond = cond != StyleConditionBucketKind.Base;
        if (!hasBp && !hasCond) return bare;
        if (hasBp && hasCond) return "sm:hover:" + bare;
        return hasBp ? "sm:" + bare : "hover:" + bare;
    }

    private static StyleDelta ExtractProbedDelta(CompiledStyleSpec spec, StyleBreakpointBucketKind bp, StyleConditionBucketKind cond)
    {
        bool hasBp = bp != StyleBreakpointBucketKind.None;
        bool hasCond = cond != StyleConditionBucketKind.Base;
        if (hasBp)
        {
            ResponsiveBucket? sm = spec.Sm;
            if (sm is null) return spec.Base;
            return hasCond ? (sm.Hover ?? sm.Base) : sm.Base;
        }

        return hasCond ? (spec.Hover ?? spec.Base) : spec.Base;
    }

    private static bool HasUnsupportedDeltaPayload(StyleDelta d) =>
        d.HasAnyNodeExt ||
        d.HasAnySafePadding ||
        d.CursorStyle is not null ||
        d.DisplayGrid.HasValue || d.GridColumns.HasValue || d.GridAutoFitMinPx.HasValue ||
        d.GridColSpan.HasValue || d.GridRowSpan.HasValue || d.ClearGridItemSpan ||
        d.RippleMode is not null ||
        d.CustomAspectRatio.HasValue || d.CustomAspectRatioCleared ||
        (d.GradientKind.HasValue && !d.GradientCleared) || d.GradientAngleDeg.HasValue ||
        d.GradientFrom.HasValue || d.GradientVia.HasValue || d.GradientTo.HasValue ||
        d.GradientFromPos.HasValue || d.GradientViaPos.HasValue || d.GradientToPos.HasValue ||
        d.TransitionPropertyMask.HasValue || d.TransitionPropertyReset ||
        d.TransitionDurationSeconds.HasValue || d.TransitionEasing is not null ||
        d.TransitionUseSpring.HasValue || d.PresetAnimation is not null;

    private static bool HasSupportedDeltaPayload(StyleDelta d) =>
        d.Direction is not null || d.JustifyContent is not null || d.AlignItems is not null ||
        d.FlexWrap is not null || d.Position is not null || d.Overflow is not null || d.OverflowY is not null ||
        d.FontWeight.HasValue || d.Width.HasValue || d.Height.HasValue ||
        d.MinWidth.HasValue || d.MinHeight.HasValue || d.MaxWidth.HasValue || d.MaxHeight.HasValue ||
        d.FlexBasis.HasValue ||
        d.PaddingTop.HasValue || d.PaddingRight.HasValue || d.PaddingBottom.HasValue || d.PaddingLeft.HasValue ||
        d.MarginTop.HasValue || d.MarginRight.HasValue || d.MarginBottom.HasValue || d.MarginLeft.HasValue ||
        d.InsetTop.HasValue || d.InsetRight.HasValue || d.InsetBottom.HasValue || d.InsetLeft.HasValue ||
        d.FlexGrow.HasValue || d.FlexShrink.HasValue || d.GapRow.HasValue || d.GapColumn.HasValue ||
        d.RadiusTopLeft.HasValue || d.RadiusTopRight.HasValue || d.RadiusBottomRight.HasValue || d.RadiusBottomLeft.HasValue ||
        d.BorderWidth.HasValue || d.HasAnyPerSideBorder ||
        d.TextDirection is not null || d.TextAlignPhysical.HasValue ||
        d.FontSize.HasValue || d.LineHeight.HasValue ||
        d.Background.HasValue || d.BorderColor.HasValue || d.TextColor.HasValue ||
        d.ShadowCleared || d.ShadowOffsetX.HasValue || d.ShadowOffsetY.HasValue || d.ShadowBlur.HasValue || d.ShadowSpread.HasValue || d.ShadowColor.HasValue ||
        d.Opacity.HasValue || d.TranslateX.HasValue || d.TranslateY.HasValue || d.ScaleX.HasValue || d.ScaleY.HasValue ||
        d.RotationRadians.HasValue || d.OriginX.HasValue || d.OriginY.HasValue ||
        d.ImageFit is not null || d.AspectRatio is not null ||
        d.TextNoWrap.HasValue || d.TextEllipsis.HasValue || d.DisplayNone.HasValue ||
        d.GradientCleared || d.RingCleared || d.HasRingPreset || d.RingSpread.HasValue || d.RingColor.HasValue ||
        d.BackdropCleared || d.BackdropBlurPx.HasValue || d.BackdropSaturation.HasValue || d.ForegroundBlurPx.HasValue ||
        d.BackdropGlassCleared || d.BackdropFxKind is not null ||
        d.InnerShadowCleared || d.HasInnerShadowPreset || d.InnerShadowColor.HasValue ||
        d.DitherEnabled.HasValue || d.GrainCleared || d.GrainIntensity.HasValue ||
        d.ShimmerCleared || d.HasShimmerPreset || d.ShimmerColor.HasValue ||
        d.RingGlowCleared || d.HasRingGlowPreset || d.RingGlowColor.HasValue;

    private static void ApplyDirectProperty(
        string filePath,
        ParsedStyleDeclaration decl,
        Dictionary<(StyleBreakpointBucketKind, StyleConditionBucketKind), BucketBuilderPair> buckets,
        Dictionary<(ThemeTokenKind, string), float> tokenMap,
        CustomThemeModel customTheme,
        List<StylesheetDiagnostic> diagnostics)
    {
        BucketBuilderPair pair = GetOrCreateBucket(buckets, StyleBreakpointBucketKind.None, StyleConditionBucketKind.Base);
        ParsedStyleValue v = decl.Value;

        switch (decl.CanonicalName)
        {
            case "width": if (TryResolveDimension(filePath, decl, v.S0, tokenMap, diagnostics, out TailwindDimension w)) pair.ApplyBoth((b, x) => { b.Mask |= MaskWidth; b.Width = x; }, w); return;
            case "height": if (TryResolveDimension(filePath, decl, v.S0, tokenMap, diagnostics, out TailwindDimension h)) pair.ApplyBoth((b, x) => { b.Mask |= MaskHeight; b.Height = x; }, h); return;
            case "min-width": if (TryResolveDimension(filePath, decl, v.S0, tokenMap, diagnostics, out TailwindDimension minW)) pair.ApplyBoth((b, x) => { b.Mask |= MaskMinWidth; b.MinWidth = x; }, minW); return;
            case "max-width": if (TryResolveDimension(filePath, decl, v.S0, tokenMap, diagnostics, out TailwindDimension maxW)) pair.ApplyBoth((b, x) => { b.Mask |= MaskMaxWidth; b.MaxWidth = x; }, maxW); return;
            case "min-height": if (TryResolveDimension(filePath, decl, v.S0, tokenMap, diagnostics, out TailwindDimension minH)) pair.ApplyBoth((b, x) => { b.Mask |= MaskMinHeight; b.MinHeight = x; }, minH); return;
            case "max-height": if (TryResolveDimension(filePath, decl, v.S0, tokenMap, diagnostics, out TailwindDimension maxH)) pair.ApplyBoth((b, x) => { b.Mask |= MaskMaxHeight; b.MaxHeight = x; }, maxH); return;

            case "padding":
                if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float pt) && TryResolveLength(filePath, decl, v.S1, tokenMap, diagnostics, out float pr) &&
                    TryResolveLength(filePath, decl, v.S2, tokenMap, diagnostics, out float pb) && TryResolveLength(filePath, decl, v.S3, tokenMap, diagnostics, out float pl))
                    pair.ApplyBoth((b, e) => { b.Mask |= MaskPaddingTop | MaskPaddingRight | MaskPaddingBottom | MaskPaddingLeft; b.PaddingTop = e.T; b.PaddingRight = e.R; b.PaddingBottom = e.B; b.PaddingLeft = e.L; }, (T: pt, R: pr, B: pb, L: pl));
                return;
            case "padding-top": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float pT)) pair.ApplyBoth((b, x) => { b.Mask |= MaskPaddingTop; b.PaddingTop = x; }, pT); return;
            case "padding-right": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float pR)) pair.ApplyBoth((b, x) => { b.Mask |= MaskPaddingRight; b.PaddingRight = x; }, pR); return;
            case "padding-bottom": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float pB)) pair.ApplyBoth((b, x) => { b.Mask |= MaskPaddingBottom; b.PaddingBottom = x; }, pB); return;
            case "padding-left": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float pL)) pair.ApplyBoth((b, x) => { b.Mask |= MaskPaddingLeft; b.PaddingLeft = x; }, pL); return;
            case "padding-inline": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float pInl)) pair.ApplyBoth((b, x) => { b.Mask |= MaskPaddingLeft | MaskPaddingRight; b.PaddingLeft = x; b.PaddingRight = x; }, pInl); return;
            case "padding-block": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float pBlk)) pair.ApplyBoth((b, x) => { b.Mask |= MaskPaddingTop | MaskPaddingBottom; b.PaddingTop = x; b.PaddingBottom = x; }, pBlk); return;
            case "padding-inline-start":
                if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float pStart))
                { pair.HasLogical = true; pair.Ltr.Mask |= MaskPaddingLeft; pair.Ltr.PaddingLeft = pStart; pair.Rtl.Mask |= MaskPaddingRight; pair.Rtl.PaddingRight = pStart; }
                return;
            case "padding-inline-end":
                if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float pEnd))
                { pair.HasLogical = true; pair.Ltr.Mask |= MaskPaddingRight; pair.Ltr.PaddingRight = pEnd; pair.Rtl.Mask |= MaskPaddingLeft; pair.Rtl.PaddingLeft = pEnd; }
                return;

            case "margin":
                if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float mt) && TryResolveLength(filePath, decl, v.S1, tokenMap, diagnostics, out float mr) &&
                    TryResolveLength(filePath, decl, v.S2, tokenMap, diagnostics, out float mb) && TryResolveLength(filePath, decl, v.S3, tokenMap, diagnostics, out float ml))
                    pair.ApplyBoth((b, e) => { b.Mask |= MaskMarginTop | MaskMarginRight | MaskMarginBottom | MaskMarginLeft; b.MarginTop = e.T; b.MarginRight = e.R; b.MarginBottom = e.B; b.MarginLeft = e.L; }, (T: mt, R: mr, B: mb, L: ml));
                return;
            case "margin-top": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float mT)) pair.ApplyBoth((b, x) => { b.Mask |= MaskMarginTop; b.MarginTop = x; }, mT); return;
            case "margin-right": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float mR)) pair.ApplyBoth((b, x) => { b.Mask |= MaskMarginRight; b.MarginRight = x; }, mR); return;
            case "margin-bottom": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float mB)) pair.ApplyBoth((b, x) => { b.Mask |= MaskMarginBottom; b.MarginBottom = x; }, mB); return;
            case "margin-left": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float mL)) pair.ApplyBoth((b, x) => { b.Mask |= MaskMarginLeft; b.MarginLeft = x; }, mL); return;
            case "margin-inline": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float mInl)) pair.ApplyBoth((b, x) => { b.Mask |= MaskMarginLeft | MaskMarginRight; b.MarginLeft = x; b.MarginRight = x; }, mInl); return;
            case "margin-block": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float mBlk)) pair.ApplyBoth((b, x) => { b.Mask |= MaskMarginTop | MaskMarginBottom; b.MarginTop = x; b.MarginBottom = x; }, mBlk); return;
            case "margin-inline-start":
                if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float mStart))
                { pair.HasLogical = true; pair.Ltr.Mask |= MaskMarginLeft; pair.Ltr.MarginLeft = mStart; pair.Rtl.Mask |= MaskMarginRight; pair.Rtl.MarginRight = mStart; }
                return;
            case "margin-inline-end":
                if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float mEnd))
                { pair.HasLogical = true; pair.Ltr.Mask |= MaskMarginRight; pair.Ltr.MarginRight = mEnd; pair.Rtl.Mask |= MaskMarginLeft; pair.Rtl.MarginLeft = mEnd; }
                return;

            case "gap": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float gap)) pair.ApplyBoth((b, x) => { b.Mask |= MaskGapRow | MaskGapColumn; b.GapRow = x; b.GapColumn = x; }, gap); return;
            case "row-gap": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float rg)) pair.ApplyBoth((b, x) => { b.Mask |= MaskGapRow; b.GapRow = x; }, rg); return;
            case "column-gap": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float cg)) pair.ApplyBoth((b, x) => { b.Mask |= MaskGapColumn; b.GapColumn = x; }, cg); return;

            case "flex-direction": pair.ApplyBoth((b, x) => { b.Mask |= MaskDirection; b.Direction = x; }, v.EnumText); return;
            case "align-items": pair.ApplyBoth((b, x) => { b.Mask |= MaskAlignItems; b.AlignItems = x; }, v.EnumText); return;
            case "justify-content": pair.ApplyBoth((b, x) => { b.Mask |= MaskJustifyContent; b.JustifyContent = x; }, v.EnumText); return;

            case "font-size": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float fs)) pair.ApplyBoth((b, x) => { b.Mask |= MaskFontSize; b.FontSize = x; }, fs); return;
            case "font-weight": pair.ApplyBoth((b, x) => { b.Mask |= MaskFontWeight; b.FontWeight = x; }, v.FontWeight); return;
            case "line-height":
                if (v.S0.Kind == ParsedScalarKind.Normal) pair.ApplyBoth((b, x) => { b.Mask |= MaskLineHeight; b.LineHeight = x; }, 0f);
                else if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float lh)) pair.ApplyBoth((b, x) => { b.Mask |= MaskLineHeight; b.LineHeight = x; }, lh);
                return;

            case "background": if (TryResolveColor(filePath, decl, v, customTheme, diagnostics, out TailwindColor bg)) pair.ApplyBoth((b, x) => { b.Mask |= MaskBackground | MaskGradient; b.Background = x; b.EffectFlags |= ResolvedNodeEffectFlags.GradientCleared; }, bg); return;
            case "text-color": if (TryResolveColor(filePath, decl, v, customTheme, diagnostics, out TailwindColor tc)) pair.ApplyBoth((b, x) => { b.Mask |= MaskTextColor; b.TextColor = x; }, tc); return;
            case "border-color": if (TryResolveColor(filePath, decl, v, customTheme, diagnostics, out TailwindColor bc)) pair.ApplyBoth((b, x) => { b.Mask |= MaskBorderColor; b.BorderColor = x; }, bc); return;

            case "border-width":
                if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float bw))
                    pair.ApplyBoth((b, x) => { b.Mask |= MaskBorderWidth; b.BorderWidth = x; b.LayoutMask = (b.LayoutMask & ~ResolvedNodeLayoutPatchMask.BorderSidesAll) | ResolvedNodeLayoutPatchMask.ClearPerSideBorders; b.BorderTopPx = b.BorderRightPx = b.BorderBottomPx = b.BorderLeftPx = 0f; }, bw);
                return;
            case "border-top-width": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float bt)) pair.ApplyBoth((b, x) => { b.LayoutMask |= ResolvedNodeLayoutPatchMask.BorderTop; b.BorderTopPx = x; }, bt); return;
            case "border-right-width": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float br)) pair.ApplyBoth((b, x) => { b.LayoutMask |= ResolvedNodeLayoutPatchMask.BorderRight; b.BorderRightPx = x; }, br); return;
            case "border-bottom-width": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float bb)) pair.ApplyBoth((b, x) => { b.LayoutMask |= ResolvedNodeLayoutPatchMask.BorderBottom; b.BorderBottomPx = x; }, bb); return;
            case "border-left-width": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float bl)) pair.ApplyBoth((b, x) => { b.LayoutMask |= ResolvedNodeLayoutPatchMask.BorderLeft; b.BorderLeftPx = x; }, bl); return;

            case "border-radius":
                if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float rtl) && TryResolveLength(filePath, decl, v.S1, tokenMap, diagnostics, out float rtr) &&
                    TryResolveLength(filePath, decl, v.S2, tokenMap, diagnostics, out float rbr) && TryResolveLength(filePath, decl, v.S3, tokenMap, diagnostics, out float rbl))
                    pair.ApplyBoth((b, c) => { b.Mask |= MaskRadiusTopLeft | MaskRadiusTopRight | MaskRadiusBottomRight | MaskRadiusBottomLeft; b.RadiusTopLeft = c.Tl; b.RadiusTopRight = c.Tr; b.RadiusBottomRight = c.Br; b.RadiusBottomLeft = c.Bl; }, (Tl: rtl, Tr: rtr, Br: rbr, Bl: rbl));
                return;
            case "border-top-left-radius": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float r1)) pair.ApplyBoth((b, x) => { b.Mask |= MaskRadiusTopLeft; b.RadiusTopLeft = x; }, r1); return;
            case "border-top-right-radius": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float r2)) pair.ApplyBoth((b, x) => { b.Mask |= MaskRadiusTopRight; b.RadiusTopRight = x; }, r2); return;
            case "border-bottom-right-radius": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float r3)) pair.ApplyBoth((b, x) => { b.Mask |= MaskRadiusBottomRight; b.RadiusBottomRight = x; }, r3); return;
            case "border-bottom-left-radius": if (TryResolveLength(filePath, decl, v.S0, tokenMap, diagnostics, out float r4)) pair.ApplyBoth((b, x) => { b.Mask |= MaskRadiusBottomLeft; b.RadiusBottomLeft = x; }, r4); return;
        }
    }

    private static BucketBuilderPair GetOrCreateBucket(
        Dictionary<(StyleBreakpointBucketKind, StyleConditionBucketKind), BucketBuilderPair> buckets,
        StyleBreakpointBucketKind bp,
        StyleConditionBucketKind cond)
    {
        var key = (bp, cond);
        if (!buckets.TryGetValue(key, out BucketBuilderPair? pair))
        {
            pair = new BucketBuilderPair();
            buckets[key] = pair;
        }

        return pair;
    }

    private readonly record struct RankedApplyItem(
        int SourceOrder,
        byte Rank,
        StyleBreakpointBucketKind Breakpoint,
        StyleConditionBucketKind Condition,
        StyleDelta LtrDelta,
        StyleDelta? RtlDelta);

    private sealed class BucketBuilderPair
    {
        public readonly PatchBuilder Ltr = new();
        public readonly PatchBuilder Rtl = new();
        public bool HasLogical;

        public void ApplyBoth<T>(Action<PatchBuilder, T> apply, T arg) { apply(Ltr, arg); apply(Rtl, arg); }
    }

    private sealed class PatchBuilder
    {
        public ulong Mask;
        public string? Direction, JustifyContent, AlignItems, FlexWrap, Position, Overflow, OverflowY, ImageFit, AspectRatio;
        public ushort FontWeight;
        public TailwindDimension Width, Height, MinWidth, MinHeight, MaxWidth, MaxHeight, FlexBasis;
        public float PaddingTop, PaddingRight, PaddingBottom, PaddingLeft;
        public float MarginTop, MarginRight, MarginBottom, MarginLeft;
        public float InsetTop, InsetRight, InsetBottom, InsetLeft;
        public float FlexGrow, FlexShrink, GapRow, GapColumn;
        public float RadiusTopLeft, RadiusTopRight, RadiusBottomRight, RadiusBottomLeft;
        public float BorderWidth, FontSize, LineHeight;
        public TailwindColor Background, BorderColor, TextColor, ShadowColor;
        public float ShadowOffsetX, ShadowOffsetY, ShadowBlur, ShadowSpread;
        public float Opacity, TranslateX, TranslateY, ScaleX, ScaleY, RotationRadians, OriginX, OriginY;
        public bool TextNoWrap, TextEllipsis, DisplayNone;
        public float RingSpreadPx, BackdropBlurPx, BackdropSaturation, ForegroundBlurPx;
        public TailwindColor RingColor;

        public ResolvedNodeLayoutPatchMask LayoutMask;
        public string? TextDirection;
        public bool TextAlignPhysical;
        public float BorderTopPx, BorderRightPx, BorderBottomPx, BorderLeftPx;

        public ResolvedNodeFxPatchMask FxMask;
        public string? BackdropFxKind;
        public ushort BackdropFxFlags;
        public float GlassParam0, GlassParam1, GlassParam2, GlassParam3;
        public float InnerShadowOffsetX, InnerShadowOffsetY, InnerShadowBlur, InnerShadowSpread;
        public TailwindColor InnerShadowColor, ShimmerColor, RingGlowColor;
        public float GrainIntensity, ShimmerSpeed, ShimmerAngleRad, RingGlowRadiusPx, RingGlowIntensity;
        public ResolvedNodeEffectFlags EffectFlags;

        public void ApplyStyleDelta(StyleDelta d)
        {
            if (d.Direction is not null) { Mask |= MaskDirection; Direction = d.Direction; }
            if (d.JustifyContent is not null) { Mask |= MaskJustifyContent; JustifyContent = d.JustifyContent; }
            if (d.AlignItems is not null) { Mask |= MaskAlignItems; AlignItems = d.AlignItems; }
            if (d.FlexWrap is not null) { Mask |= MaskFlexWrap; FlexWrap = d.FlexWrap; }
            if (d.Position is not null) { Mask |= MaskPosition; Position = d.Position; }
            if (d.Overflow is not null) { Mask |= MaskOverflow; Overflow = d.Overflow; }
            if (d.OverflowY is not null) { Mask |= MaskOverflowY; OverflowY = d.OverflowY; }
            if (d.FontWeight.HasValue) { Mask |= MaskFontWeight; FontWeight = d.FontWeight.Value; }
            if (d.Width.HasValue) { Mask |= MaskWidth; Width = d.Width.Value; }
            if (d.Height.HasValue) { Mask |= MaskHeight; Height = d.Height.Value; }
            if (d.MinWidth.HasValue) { Mask |= MaskMinWidth; MinWidth = d.MinWidth.Value; }
            if (d.MinHeight.HasValue) { Mask |= MaskMinHeight; MinHeight = d.MinHeight.Value; }
            if (d.MaxWidth.HasValue) { Mask |= MaskMaxWidth; MaxWidth = d.MaxWidth.Value; }
            if (d.MaxHeight.HasValue) { Mask |= MaskMaxHeight; MaxHeight = d.MaxHeight.Value; }
            if (d.FlexBasis.HasValue) { Mask |= MaskFlexBasis; FlexBasis = d.FlexBasis.Value; }
            if (d.PaddingTop.HasValue) { Mask |= MaskPaddingTop; PaddingTop = StyleFloatBits.Canonicalize(d.PaddingTop.Value); }
            if (d.PaddingRight.HasValue) { Mask |= MaskPaddingRight; PaddingRight = StyleFloatBits.Canonicalize(d.PaddingRight.Value); }
            if (d.PaddingBottom.HasValue) { Mask |= MaskPaddingBottom; PaddingBottom = StyleFloatBits.Canonicalize(d.PaddingBottom.Value); }
            if (d.PaddingLeft.HasValue) { Mask |= MaskPaddingLeft; PaddingLeft = StyleFloatBits.Canonicalize(d.PaddingLeft.Value); }
            if (d.MarginTop.HasValue) { Mask |= MaskMarginTop; MarginTop = StyleFloatBits.Canonicalize(d.MarginTop.Value); }
            if (d.MarginRight.HasValue) { Mask |= MaskMarginRight; MarginRight = StyleFloatBits.Canonicalize(d.MarginRight.Value); }
            if (d.MarginBottom.HasValue) { Mask |= MaskMarginBottom; MarginBottom = StyleFloatBits.Canonicalize(d.MarginBottom.Value); }
            if (d.MarginLeft.HasValue) { Mask |= MaskMarginLeft; MarginLeft = StyleFloatBits.Canonicalize(d.MarginLeft.Value); }
            if (d.InsetTop.HasValue) { Mask |= MaskInsetTop; InsetTop = StyleFloatBits.Canonicalize(d.InsetTop.Value); }
            if (d.InsetRight.HasValue) { Mask |= MaskInsetRight; InsetRight = StyleFloatBits.Canonicalize(d.InsetRight.Value); }
            if (d.InsetBottom.HasValue) { Mask |= MaskInsetBottom; InsetBottom = StyleFloatBits.Canonicalize(d.InsetBottom.Value); }
            if (d.InsetLeft.HasValue) { Mask |= MaskInsetLeft; InsetLeft = StyleFloatBits.Canonicalize(d.InsetLeft.Value); }
            if (d.FlexGrow.HasValue) { Mask |= MaskFlexGrow; FlexGrow = StyleFloatBits.Canonicalize(d.FlexGrow.Value); }
            if (d.FlexShrink.HasValue) { Mask |= MaskFlexShrink; FlexShrink = StyleFloatBits.Canonicalize(d.FlexShrink.Value); }
            if (d.GapRow.HasValue) { Mask |= MaskGapRow; GapRow = StyleFloatBits.Canonicalize(d.GapRow.Value); }
            if (d.GapColumn.HasValue) { Mask |= MaskGapColumn; GapColumn = StyleFloatBits.Canonicalize(d.GapColumn.Value); }
            if (d.RadiusTopLeft.HasValue) { Mask |= MaskRadiusTopLeft; RadiusTopLeft = StyleFloatBits.Canonicalize(d.RadiusTopLeft.Value); }
            if (d.RadiusTopRight.HasValue) { Mask |= MaskRadiusTopRight; RadiusTopRight = StyleFloatBits.Canonicalize(d.RadiusTopRight.Value); }
            if (d.RadiusBottomRight.HasValue) { Mask |= MaskRadiusBottomRight; RadiusBottomRight = StyleFloatBits.Canonicalize(d.RadiusBottomRight.Value); }
            if (d.RadiusBottomLeft.HasValue) { Mask |= MaskRadiusBottomLeft; RadiusBottomLeft = StyleFloatBits.Canonicalize(d.RadiusBottomLeft.Value); }

            if (d.BorderWidth.HasValue)
            {
                Mask |= MaskBorderWidth;
                BorderWidth = StyleFloatBits.Canonicalize(d.BorderWidth.Value);
                if (!d.HasAnyPerSideBorder)
                {
                    LayoutMask = (LayoutMask & ~ResolvedNodeLayoutPatchMask.BorderSidesAll) | ResolvedNodeLayoutPatchMask.ClearPerSideBorders;
                    BorderTopPx = BorderRightPx = BorderBottomPx = BorderLeftPx = 0f;
                }
            }

            if (d.BorderTopPx.HasValue) { LayoutMask |= ResolvedNodeLayoutPatchMask.BorderTop; BorderTopPx = StyleFloatBits.Canonicalize(d.BorderTopPx.Value); }
            if (d.BorderRightPx.HasValue) { LayoutMask |= ResolvedNodeLayoutPatchMask.BorderRight; BorderRightPx = StyleFloatBits.Canonicalize(d.BorderRightPx.Value); }
            if (d.BorderBottomPx.HasValue) { LayoutMask |= ResolvedNodeLayoutPatchMask.BorderBottom; BorderBottomPx = StyleFloatBits.Canonicalize(d.BorderBottomPx.Value); }
            if (d.BorderLeftPx.HasValue) { LayoutMask |= ResolvedNodeLayoutPatchMask.BorderLeft; BorderLeftPx = StyleFloatBits.Canonicalize(d.BorderLeftPx.Value); }
            if (d.TextDirection is not null) { LayoutMask |= ResolvedNodeLayoutPatchMask.TextDirection; TextDirection = d.TextDirection; }
            if (d.TextAlignPhysical.HasValue) { LayoutMask |= ResolvedNodeLayoutPatchMask.TextAlignPhysical; TextAlignPhysical = d.TextAlignPhysical.Value; }

            if (d.FontSize.HasValue) { Mask |= MaskFontSize; FontSize = StyleFloatBits.Canonicalize(d.FontSize.Value); }
            if (d.LineHeight.HasValue) { Mask |= MaskLineHeight; LineHeight = StyleFloatBits.Canonicalize(d.LineHeight.Value); }
            if (d.Background.HasValue) { Mask |= MaskBackground; Background = d.Background.Value; }
            if (d.BorderColor.HasValue) { Mask |= MaskBorderColor; BorderColor = d.BorderColor.Value; }
            if (d.TextColor.HasValue) { Mask |= MaskTextColor; TextColor = d.TextColor.Value; }

            if (d.ShadowCleared)
            {
                Mask |= MaskShadowOffsetX | MaskShadowOffsetY | MaskShadowBlur | MaskShadowSpread | MaskShadowColor | MaskEffects;
                ShadowOffsetX = ShadowOffsetY = ShadowBlur = ShadowSpread = 0f;
                ShadowColor = TailwindColor.FromTheme("Transparent");
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.ShadowColorExplicit) | ResolvedNodeEffectFlags.ShadowCleared | ResolvedNodeEffectFlags.ShadowResetPrior;
            }
            else
            {
                if (d.ShadowOffsetX.HasValue) { Mask |= MaskShadowOffsetX; ShadowOffsetX = StyleFloatBits.Canonicalize(d.ShadowOffsetX.Value); EffectFlags &= ~ResolvedNodeEffectFlags.ShadowCleared; }
                if (d.ShadowOffsetY.HasValue) { Mask |= MaskShadowOffsetY; ShadowOffsetY = StyleFloatBits.Canonicalize(d.ShadowOffsetY.Value); EffectFlags &= ~ResolvedNodeEffectFlags.ShadowCleared; }
                if (d.ShadowBlur.HasValue) { Mask |= MaskShadowBlur; ShadowBlur = StyleFloatBits.Canonicalize(d.ShadowBlur.Value); EffectFlags &= ~ResolvedNodeEffectFlags.ShadowCleared; }
                if (d.ShadowSpread.HasValue) { Mask |= MaskShadowSpread; ShadowSpread = StyleFloatBits.Canonicalize(d.ShadowSpread.Value); EffectFlags &= ~ResolvedNodeEffectFlags.ShadowCleared; }
                if (d.ShadowColor.HasValue)
                {
                    if (d.ShadowColorExplicit || (EffectFlags & ResolvedNodeEffectFlags.ShadowColorExplicit) == 0)
                    {
                        Mask |= MaskShadowColor;
                        ShadowColor = d.ShadowColor.Value;
                        if (d.ShadowColorExplicit) EffectFlags |= ResolvedNodeEffectFlags.ShadowColorExplicit;
                    }
                }
            }

            if (d.Opacity.HasValue) { Mask |= MaskOpacity; Opacity = StyleFloatBits.Canonicalize(d.Opacity.Value); }
            if (d.TranslateX.HasValue) { Mask |= MaskTranslateX; TranslateX = StyleFloatBits.Canonicalize(d.TranslateX.Value); }
            if (d.TranslateY.HasValue) { Mask |= MaskTranslateY; TranslateY = StyleFloatBits.Canonicalize(d.TranslateY.Value); }
            if (d.ScaleX.HasValue) { Mask |= MaskScaleX; ScaleX = StyleFloatBits.Canonicalize(d.ScaleX.Value); }
            if (d.ScaleY.HasValue) { Mask |= MaskScaleY; ScaleY = StyleFloatBits.Canonicalize(d.ScaleY.Value); }
            if (d.RotationRadians.HasValue) { Mask |= MaskRotation; RotationRadians = StyleFloatBits.Canonicalize(d.RotationRadians.Value); }
            if (d.OriginX.HasValue || d.OriginY.HasValue) { Mask |= MaskTransformOrigin; if (d.OriginX.HasValue) OriginX = StyleFloatBits.Canonicalize(d.OriginX.Value); if (d.OriginY.HasValue) OriginY = StyleFloatBits.Canonicalize(d.OriginY.Value); }

            if (d.ImageFit is not null) { Mask |= MaskImageFit; ImageFit = d.ImageFit; }
            if (d.AspectRatio is not null) { Mask |= MaskAspectRatio; AspectRatio = d.AspectRatio; }
            if (d.TextNoWrap.HasValue) { Mask |= MaskTextNoWrap; TextNoWrap = d.TextNoWrap.Value; }
            if (d.TextEllipsis.HasValue) { Mask |= MaskTextEllipsis; TextEllipsis = d.TextEllipsis.Value; }
            if (d.DisplayNone.HasValue) { Mask |= MaskDisplayNone; DisplayNone = d.DisplayNone.Value; }
            if (d.GradientCleared) { Mask |= MaskGradient; EffectFlags |= ResolvedNodeEffectFlags.GradientCleared; }
            if (d.RingCleared)
            {
                Mask |= MaskEffects;
                RingSpreadPx = 0f;
                RingColor = default;
                EffectFlags = (EffectFlags & ~(ResolvedNodeEffectFlags.RingSet | ResolvedNodeEffectFlags.RingSpreadSet | ResolvedNodeEffectFlags.RingColorSet | ResolvedNodeEffectFlags.RingColorExplicit)) | ResolvedNodeEffectFlags.RingCleared | ResolvedNodeEffectFlags.RingResetPrior;
            }
            else if (d.HasRingPreset || d.RingSpread.HasValue || d.RingColor.HasValue)
            {
                Mask |= MaskEffects;
                if (d.HasRingPreset || d.RingSpread.HasValue)
                {
                    EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.RingCleared) | ResolvedNodeEffectFlags.RingSet;
                    if (d.RingSpread.HasValue) { RingSpreadPx = StyleFloatBits.Canonicalize(d.RingSpread.Value); EffectFlags |= ResolvedNodeEffectFlags.RingSpreadSet; }
                }

                if (d.RingColor.HasValue && (d.RingColorExplicit || (EffectFlags & ResolvedNodeEffectFlags.RingColorExplicit) == 0))
                {
                    RingColor = d.RingColor.Value;
                    EffectFlags |= ResolvedNodeEffectFlags.RingColorSet;
                    if (d.RingColorExplicit) EffectFlags |= ResolvedNodeEffectFlags.RingColorExplicit;
                }
            }

            if (d.BackdropCleared)
            {
                Mask |= MaskEffects;
                BackdropBlurPx = 0f;
                BackdropSaturation = 0f;
                EffectFlags = (EffectFlags & ~(ResolvedNodeEffectFlags.BackdropBlurSet | ResolvedNodeEffectFlags.BackdropBlurPxSet | ResolvedNodeEffectFlags.BackdropSaturationSet)) | ResolvedNodeEffectFlags.BackdropBlurCleared | ResolvedNodeEffectFlags.BackdropBlurResetPrior;
            }
            else if (d.BackdropBlurPx.HasValue || d.BackdropSaturation.HasValue)
            {
                Mask |= MaskEffects;
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.BackdropBlurCleared) | ResolvedNodeEffectFlags.BackdropBlurSet;
                if (d.BackdropBlurPx.HasValue) { BackdropBlurPx = StyleFloatBits.Canonicalize(d.BackdropBlurPx.Value); EffectFlags |= ResolvedNodeEffectFlags.BackdropBlurPxSet; }
                if (d.BackdropSaturation.HasValue) { BackdropSaturation = StyleFloatBits.Canonicalize(d.BackdropSaturation.Value); EffectFlags |= ResolvedNodeEffectFlags.BackdropSaturationSet; }
            }

            if (d.ForegroundBlurPx.HasValue)
            {
                Mask |= MaskEffects;
                ForegroundBlurPx = StyleFloatBits.Canonicalize(d.ForegroundBlurPx.Value);
                EffectFlags |= ResolvedNodeEffectFlags.ForegroundBlurSet;
            }

            ApplyDeltaFx(d);
        }

        private void ApplyDeltaFx(StyleDelta d)
        {
            if (d.BackdropGlassCleared) { FxMask = (FxMask & ~ResolvedNodeFxPatchMask.BackdropGlass) | ResolvedNodeFxPatchMask.ClearBackdropGlass; BackdropFxKind = null; BackdropFxFlags = 0; GlassParam0 = GlassParam1 = GlassParam2 = GlassParam3 = 0f; }
            else if (d.BackdropFxKind is not null)
            {
                FxMask = (FxMask & ~ResolvedNodeFxPatchMask.ClearBackdropGlass) | ResolvedNodeFxPatchMask.BackdropGlass;
                BackdropFxKind = d.BackdropFxKind; BackdropFxFlags = d.BackdropFxFlags;
                GlassParam0 = StyleFloatBits.Canonicalize(d.GlassParam0 ?? 0f); GlassParam1 = StyleFloatBits.Canonicalize(d.GlassParam1 ?? 0f);
                GlassParam2 = StyleFloatBits.Canonicalize(d.GlassParam2 ?? 0f); GlassParam3 = StyleFloatBits.Canonicalize(d.GlassParam3 ?? 0f);
            }

            if (d.InnerShadowCleared)
            {
                FxMask = (FxMask & ~(ResolvedNodeFxPatchMask.InnerShadow | ResolvedNodeFxPatchMask.InnerShadowColor)) | ResolvedNodeFxPatchMask.ClearInnerShadow;
                InnerShadowOffsetX = InnerShadowOffsetY = InnerShadowBlur = InnerShadowSpread = 0f;
                InnerShadowColor = default;
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.InnerShadowColorExplicit) | ResolvedNodeEffectFlags.InnerShadowResetPrior;
            }
            else
            {
                if (d.HasInnerShadowPreset)
                {
                    FxMask = (FxMask & ~ResolvedNodeFxPatchMask.ClearInnerShadow) | ResolvedNodeFxPatchMask.InnerShadow;
                    InnerShadowOffsetX = StyleFloatBits.Canonicalize(d.InnerShadowOffsetX ?? 0f);
                    InnerShadowOffsetY = StyleFloatBits.Canonicalize(d.InnerShadowOffsetY ?? 0f);
                    InnerShadowBlur = StyleFloatBits.Canonicalize(d.InnerShadowBlur ?? 0f);
                    InnerShadowSpread = StyleFloatBits.Canonicalize(d.InnerShadowSpread ?? 0f);
                }

                if (d.InnerShadowColor.HasValue && (d.InnerShadowColorExplicit || (EffectFlags & ResolvedNodeEffectFlags.InnerShadowColorExplicit) == 0))
                {
                    FxMask |= ResolvedNodeFxPatchMask.InnerShadowColor;
                    InnerShadowColor = d.InnerShadowColor.Value;
                    if (d.InnerShadowColorExplicit) EffectFlags |= ResolvedNodeEffectFlags.InnerShadowColorExplicit;
                }
            }

            if (d.DitherEnabled.HasValue) FxMask = d.DitherEnabled.Value ? (FxMask & ~ResolvedNodeFxPatchMask.ClearDither) | ResolvedNodeFxPatchMask.Dither : (FxMask & ~ResolvedNodeFxPatchMask.Dither) | ResolvedNodeFxPatchMask.ClearDither;
            if (d.GrainCleared) { FxMask = (FxMask & ~ResolvedNodeFxPatchMask.Grain) | ResolvedNodeFxPatchMask.ClearGrain; GrainIntensity = 0f; }
            else if (d.GrainIntensity.HasValue) { FxMask = (FxMask & ~ResolvedNodeFxPatchMask.ClearGrain) | ResolvedNodeFxPatchMask.Grain; GrainIntensity = StyleFloatBits.Canonicalize(d.GrainIntensity.Value); }

            if (d.ShimmerCleared)
            {
                FxMask = (FxMask & ~(ResolvedNodeFxPatchMask.Shimmer | ResolvedNodeFxPatchMask.ShimmerColor)) | ResolvedNodeFxPatchMask.ClearShimmer;
                ShimmerSpeed = ShimmerAngleRad = 0f;
                ShimmerColor = default;
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.ShimmerColorExplicit) | ResolvedNodeEffectFlags.ShimmerResetPrior;
            }
            else
            {
                if (d.HasShimmerPreset)
                {
                    FxMask = (FxMask & ~ResolvedNodeFxPatchMask.ClearShimmer) | ResolvedNodeFxPatchMask.Shimmer;
                    if (d.ShimmerSpeed.HasValue) ShimmerSpeed = StyleFloatBits.Canonicalize(d.ShimmerSpeed.Value);
                    if (d.ShimmerAngleRad.HasValue) ShimmerAngleRad = StyleFloatBits.Canonicalize(d.ShimmerAngleRad.Value);
                }

                if (d.ShimmerColor.HasValue && (d.ShimmerColorExplicit || (EffectFlags & ResolvedNodeEffectFlags.ShimmerColorExplicit) == 0))
                {
                    FxMask |= ResolvedNodeFxPatchMask.ShimmerColor;
                    ShimmerColor = d.ShimmerColor.Value;
                    if (d.ShimmerColorExplicit) EffectFlags |= ResolvedNodeEffectFlags.ShimmerColorExplicit;
                }
            }

            if (d.RingGlowCleared)
            {
                FxMask = (FxMask & ~(ResolvedNodeFxPatchMask.RingGlow | ResolvedNodeFxPatchMask.RingGlowColor)) | ResolvedNodeFxPatchMask.ClearRingGlow;
                RingGlowRadiusPx = RingGlowIntensity = 0f;
                RingGlowColor = default;
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.RingGlowColorExplicit) | ResolvedNodeEffectFlags.RingGlowResetPrior;
            }
            else
            {
                if (d.HasRingGlowPreset)
                {
                    FxMask = (FxMask & ~ResolvedNodeFxPatchMask.ClearRingGlow) | ResolvedNodeFxPatchMask.RingGlow;
                    if (d.RingGlowRadiusPx.HasValue) RingGlowRadiusPx = StyleFloatBits.Canonicalize(d.RingGlowRadiusPx.Value);
                    if (d.RingGlowIntensity.HasValue) RingGlowIntensity = StyleFloatBits.Canonicalize(d.RingGlowIntensity.Value);
                }

                if (d.RingGlowColor.HasValue && (d.RingGlowColorExplicit || (EffectFlags & ResolvedNodeEffectFlags.RingGlowColorExplicit) == 0))
                {
                    FxMask |= ResolvedNodeFxPatchMask.RingGlowColor;
                    RingGlowColor = d.RingGlowColor.Value;
                    if (d.RingGlowColorExplicit) EffectFlags |= ResolvedNodeEffectFlags.RingGlowColorExplicit;
                }
            }
        }

        public void MergePatch(ResolvedStylePatch p)
        {
            ulong m = p.StyleOverrideMaskBits;
            Mask |= m;
            if ((m & MaskDirection) != 0) Direction = p.Direction;
            if ((m & MaskJustifyContent) != 0) JustifyContent = p.JustifyContent;
            if ((m & MaskAlignItems) != 0) AlignItems = p.AlignItems;
            if ((m & MaskFlexWrap) != 0) FlexWrap = p.FlexWrap;
            if ((m & MaskPosition) != 0) Position = p.Position;
            if ((m & MaskOverflow) != 0) Overflow = p.Overflow;
            if ((m & MaskOverflowY) != 0) OverflowY = p.OverflowY;
            if ((m & MaskFontWeight) != 0) FontWeight = p.FontWeight;
            if ((m & MaskWidth) != 0) Width = p.Width;
            if ((m & MaskHeight) != 0) Height = p.Height;
            if ((m & MaskMinWidth) != 0) MinWidth = p.MinWidth;
            if ((m & MaskMinHeight) != 0) MinHeight = p.MinHeight;
            if ((m & MaskMaxWidth) != 0) MaxWidth = p.MaxWidth;
            if ((m & MaskMaxHeight) != 0) MaxHeight = p.MaxHeight;
            if ((m & MaskFlexBasis) != 0) FlexBasis = p.FlexBasis;
            if ((m & MaskPaddingTop) != 0) PaddingTop = p.PaddingTop;
            if ((m & MaskPaddingRight) != 0) PaddingRight = p.PaddingRight;
            if ((m & MaskPaddingBottom) != 0) PaddingBottom = p.PaddingBottom;
            if ((m & MaskPaddingLeft) != 0) PaddingLeft = p.PaddingLeft;
            if ((m & MaskMarginTop) != 0) MarginTop = p.MarginTop;
            if ((m & MaskMarginRight) != 0) MarginRight = p.MarginRight;
            if ((m & MaskMarginBottom) != 0) MarginBottom = p.MarginBottom;
            if ((m & MaskMarginLeft) != 0) MarginLeft = p.MarginLeft;
            if ((m & MaskInsetTop) != 0) InsetTop = p.InsetTop;
            if ((m & MaskInsetRight) != 0) InsetRight = p.InsetRight;
            if ((m & MaskInsetBottom) != 0) InsetBottom = p.InsetBottom;
            if ((m & MaskInsetLeft) != 0) InsetLeft = p.InsetLeft;
            if ((m & MaskFlexGrow) != 0) FlexGrow = p.FlexGrow;
            if ((m & MaskFlexShrink) != 0) FlexShrink = p.FlexShrink;
            if ((m & MaskGapRow) != 0) GapRow = p.GapRow;
            if ((m & MaskGapColumn) != 0) GapColumn = p.GapColumn;
            if ((m & MaskRadiusTopLeft) != 0) RadiusTopLeft = p.RadiusTopLeft;
            if ((m & MaskRadiusTopRight) != 0) RadiusTopRight = p.RadiusTopRight;
            if ((m & MaskRadiusBottomRight) != 0) RadiusBottomRight = p.RadiusBottomRight;
            if ((m & MaskRadiusBottomLeft) != 0) RadiusBottomLeft = p.RadiusBottomLeft;
            if ((m & MaskBorderWidth) != 0) BorderWidth = p.BorderWidth;
            if ((m & MaskFontSize) != 0) FontSize = p.FontSize;
            if ((m & MaskLineHeight) != 0) LineHeight = p.LineHeight;
            if ((m & MaskBackground) != 0) Background = p.Background;
            if ((m & MaskBorderColor) != 0) BorderColor = p.BorderColor;
            if ((m & MaskTextColor) != 0) TextColor = p.TextColor;
            if ((p.EffectFlags & ResolvedNodeEffectFlags.ShadowResetPrior) != 0)
            {
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.ShadowColorExplicit) | ResolvedNodeEffectFlags.ShadowResetPrior;
                if ((p.EffectFlags & ResolvedNodeEffectFlags.ShadowCleared) == 0 && (m & MaskShadowColor) == 0)
                {
                    Mask &= ~MaskShadowColor;
                    ShadowColor = default;
                }
            }

            if ((m & MaskShadowOffsetX) != 0) ShadowOffsetX = p.ShadowOffsetX;
            if ((m & MaskShadowOffsetY) != 0) ShadowOffsetY = p.ShadowOffsetY;
            if ((m & MaskShadowBlur) != 0) ShadowBlur = p.ShadowBlur;
            if ((m & MaskShadowSpread) != 0) ShadowSpread = p.ShadowSpread;
            if ((m & MaskShadowColor) != 0)
            {
                bool pExplicit = (p.EffectFlags & ResolvedNodeEffectFlags.ShadowColorExplicit) != 0;
                bool pCleared = (p.EffectFlags & ResolvedNodeEffectFlags.ShadowCleared) != 0;
                if (pCleared || pExplicit || (EffectFlags & ResolvedNodeEffectFlags.ShadowColorExplicit) == 0)
                {
                    ShadowColor = p.ShadowColor;
                }
            }
            if ((m & MaskOpacity) != 0) Opacity = p.Opacity;
            if ((m & MaskTranslateX) != 0) TranslateX = p.TranslateX;
            if ((m & MaskTranslateY) != 0) TranslateY = p.TranslateY;
            if ((m & MaskScaleX) != 0) ScaleX = p.ScaleX;
            if ((m & MaskScaleY) != 0) ScaleY = p.ScaleY;
            if ((m & MaskRotation) != 0) RotationRadians = p.RotationRadians;
            if ((m & MaskTransformOrigin) != 0) { OriginX = p.OriginX; OriginY = p.OriginY; }
            if ((m & MaskImageFit) != 0) ImageFit = p.ImageFit;
            if ((m & MaskAspectRatio) != 0) AspectRatio = p.AspectRatio;
            if ((m & MaskTextNoWrap) != 0) TextNoWrap = p.TextNoWrap;
            if ((m & MaskTextEllipsis) != 0) TextEllipsis = p.TextEllipsis;
            if ((m & MaskDisplayNone) != 0) DisplayNone = p.DisplayNone;

            ResolvedNodeLayoutPatchMask lm = p.LayoutPatch.Mask;
            if ((lm & ResolvedNodeLayoutPatchMask.TextDirection) != 0) { LayoutMask |= ResolvedNodeLayoutPatchMask.TextDirection; TextDirection = p.LayoutPatch.TextDirection; }
            if ((lm & ResolvedNodeLayoutPatchMask.TextAlignPhysical) != 0) { LayoutMask |= ResolvedNodeLayoutPatchMask.TextAlignPhysical; TextAlignPhysical = p.LayoutPatch.TextAlignPhysical; }
            if ((lm & ResolvedNodeLayoutPatchMask.ClearPerSideBorders) != 0) { LayoutMask = (LayoutMask & ~ResolvedNodeLayoutPatchMask.BorderSidesAll) | ResolvedNodeLayoutPatchMask.ClearPerSideBorders; BorderTopPx = BorderRightPx = BorderBottomPx = BorderLeftPx = 0f; }
            if ((lm & ResolvedNodeLayoutPatchMask.BorderTop) != 0) { LayoutMask |= ResolvedNodeLayoutPatchMask.BorderTop; BorderTopPx = p.LayoutPatch.BorderTopPx; }
            if ((lm & ResolvedNodeLayoutPatchMask.BorderRight) != 0) { LayoutMask |= ResolvedNodeLayoutPatchMask.BorderRight; BorderRightPx = p.LayoutPatch.BorderRightPx; }
            if ((lm & ResolvedNodeLayoutPatchMask.BorderBottom) != 0) { LayoutMask |= ResolvedNodeLayoutPatchMask.BorderBottom; BorderBottomPx = p.LayoutPatch.BorderBottomPx; }
            if ((lm & ResolvedNodeLayoutPatchMask.BorderLeft) != 0) { LayoutMask |= ResolvedNodeLayoutPatchMask.BorderLeft; BorderLeftPx = p.LayoutPatch.BorderLeftPx; }

            ResolvedNodeFxPatchMask fm = p.FxPatch.Mask;
            if ((fm & ResolvedNodeFxPatchMask.ClearBackdropGlass) != 0) { FxMask = (FxMask & ~ResolvedNodeFxPatchMask.BackdropGlass) | ResolvedNodeFxPatchMask.ClearBackdropGlass; BackdropFxKind = null; BackdropFxFlags = 0; GlassParam0 = GlassParam1 = GlassParam2 = GlassParam3 = 0f; }
            else if ((fm & ResolvedNodeFxPatchMask.BackdropGlass) != 0) { FxMask = (FxMask & ~ResolvedNodeFxPatchMask.ClearBackdropGlass) | ResolvedNodeFxPatchMask.BackdropGlass; BackdropFxKind = p.FxPatch.BackdropFxKind; BackdropFxFlags = p.FxPatch.BackdropFxFlags; GlassParam0 = p.FxPatch.GlassParam0; GlassParam1 = p.FxPatch.GlassParam1; GlassParam2 = p.FxPatch.GlassParam2; GlassParam3 = p.FxPatch.GlassParam3; }
            if ((p.EffectFlags & ResolvedNodeEffectFlags.InnerShadowResetPrior) != 0)
            {
                FxMask &= ~ResolvedNodeFxPatchMask.InnerShadowColor;
                InnerShadowColor = default;
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.InnerShadowColorExplicit) | ResolvedNodeEffectFlags.InnerShadowResetPrior;
            }

            if ((fm & ResolvedNodeFxPatchMask.ClearInnerShadow) != 0)
            {
                FxMask = (FxMask & ~(ResolvedNodeFxPatchMask.InnerShadow | ResolvedNodeFxPatchMask.InnerShadowColor)) | ResolvedNodeFxPatchMask.ClearInnerShadow;
                InnerShadowOffsetX = InnerShadowOffsetY = InnerShadowBlur = InnerShadowSpread = 0f;
                InnerShadowColor = default;
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.InnerShadowColorExplicit) | ResolvedNodeEffectFlags.InnerShadowResetPrior;
            }
            else if ((fm & ResolvedNodeFxPatchMask.InnerShadow) != 0)
            {
                FxMask = (FxMask & ~ResolvedNodeFxPatchMask.ClearInnerShadow) | ResolvedNodeFxPatchMask.InnerShadow;
                InnerShadowOffsetX = p.FxPatch.InnerShadowOffsetX;
                InnerShadowOffsetY = p.FxPatch.InnerShadowOffsetY;
                InnerShadowBlur = p.FxPatch.InnerShadowBlur;
                InnerShadowSpread = p.FxPatch.InnerShadowSpread;
            }

            if ((fm & ResolvedNodeFxPatchMask.InnerShadowColor) != 0 && ((p.EffectFlags & ResolvedNodeEffectFlags.InnerShadowColorExplicit) != 0 || (EffectFlags & ResolvedNodeEffectFlags.InnerShadowColorExplicit) == 0))
            {
                FxMask |= ResolvedNodeFxPatchMask.InnerShadowColor;
                InnerShadowColor = p.FxPatch.InnerShadowColor;
                if ((p.EffectFlags & ResolvedNodeEffectFlags.InnerShadowColorExplicit) != 0) EffectFlags |= ResolvedNodeEffectFlags.InnerShadowColorExplicit;
            }

            if ((fm & ResolvedNodeFxPatchMask.ClearDither) != 0) FxMask = (FxMask & ~ResolvedNodeFxPatchMask.Dither) | ResolvedNodeFxPatchMask.ClearDither;
            else if ((fm & ResolvedNodeFxPatchMask.Dither) != 0) FxMask = (FxMask & ~ResolvedNodeFxPatchMask.ClearDither) | ResolvedNodeFxPatchMask.Dither;
            if ((fm & ResolvedNodeFxPatchMask.ClearGrain) != 0) { FxMask = (FxMask & ~ResolvedNodeFxPatchMask.Grain) | ResolvedNodeFxPatchMask.ClearGrain; GrainIntensity = 0f; }
            else if ((fm & ResolvedNodeFxPatchMask.Grain) != 0) { FxMask = (FxMask & ~ResolvedNodeFxPatchMask.ClearGrain) | ResolvedNodeFxPatchMask.Grain; GrainIntensity = p.FxPatch.GrainIntensity; }

            if ((p.EffectFlags & ResolvedNodeEffectFlags.ShimmerResetPrior) != 0)
            {
                FxMask &= ~ResolvedNodeFxPatchMask.ShimmerColor;
                ShimmerColor = default;
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.ShimmerColorExplicit) | ResolvedNodeEffectFlags.ShimmerResetPrior;
            }

            if ((fm & ResolvedNodeFxPatchMask.ClearShimmer) != 0)
            {
                FxMask = (FxMask & ~(ResolvedNodeFxPatchMask.Shimmer | ResolvedNodeFxPatchMask.ShimmerColor)) | ResolvedNodeFxPatchMask.ClearShimmer;
                ShimmerSpeed = ShimmerAngleRad = 0f;
                ShimmerColor = default;
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.ShimmerColorExplicit) | ResolvedNodeEffectFlags.ShimmerResetPrior;
            }
            else if ((fm & ResolvedNodeFxPatchMask.Shimmer) != 0)
            {
                FxMask = (FxMask & ~ResolvedNodeFxPatchMask.ClearShimmer) | ResolvedNodeFxPatchMask.Shimmer;
                ShimmerSpeed = p.FxPatch.ShimmerSpeed;
                ShimmerAngleRad = p.FxPatch.ShimmerAngleRad;
            }

            if ((fm & ResolvedNodeFxPatchMask.ShimmerColor) != 0 && ((p.EffectFlags & ResolvedNodeEffectFlags.ShimmerColorExplicit) != 0 || (EffectFlags & ResolvedNodeEffectFlags.ShimmerColorExplicit) == 0))
            {
                FxMask |= ResolvedNodeFxPatchMask.ShimmerColor;
                ShimmerColor = p.FxPatch.ShimmerColor;
                if ((p.EffectFlags & ResolvedNodeEffectFlags.ShimmerColorExplicit) != 0) EffectFlags |= ResolvedNodeEffectFlags.ShimmerColorExplicit;
            }

            if ((p.EffectFlags & ResolvedNodeEffectFlags.RingGlowResetPrior) != 0)
            {
                FxMask &= ~ResolvedNodeFxPatchMask.RingGlowColor;
                RingGlowColor = default;
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.RingGlowColorExplicit) | ResolvedNodeEffectFlags.RingGlowResetPrior;
            }

            if ((fm & ResolvedNodeFxPatchMask.ClearRingGlow) != 0)
            {
                FxMask = (FxMask & ~(ResolvedNodeFxPatchMask.RingGlow | ResolvedNodeFxPatchMask.RingGlowColor)) | ResolvedNodeFxPatchMask.ClearRingGlow;
                RingGlowRadiusPx = RingGlowIntensity = 0f;
                RingGlowColor = default;
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.RingGlowColorExplicit) | ResolvedNodeEffectFlags.RingGlowResetPrior;
            }
            else if ((fm & ResolvedNodeFxPatchMask.RingGlow) != 0)
            {
                FxMask = (FxMask & ~ResolvedNodeFxPatchMask.ClearRingGlow) | ResolvedNodeFxPatchMask.RingGlow;
                RingGlowRadiusPx = p.FxPatch.RingGlowRadiusPx;
                RingGlowIntensity = p.FxPatch.RingGlowIntensity;
            }

            if ((fm & ResolvedNodeFxPatchMask.RingGlowColor) != 0 && ((p.EffectFlags & ResolvedNodeEffectFlags.RingGlowColorExplicit) != 0 || (EffectFlags & ResolvedNodeEffectFlags.RingGlowColorExplicit) == 0))
            {
                FxMask |= ResolvedNodeFxPatchMask.RingGlowColor;
                RingGlowColor = p.FxPatch.RingGlowColor;
                if ((p.EffectFlags & ResolvedNodeEffectFlags.RingGlowColorExplicit) != 0) EffectFlags |= ResolvedNodeEffectFlags.RingGlowColorExplicit;
            }

            // Reconcile mutually exclusive EffectFlags channels cleanly instead of blind bitwise OR.
            ResolvedNodeEffectFlags ef = p.EffectFlags;
            if ((ef & ResolvedNodeEffectFlags.ShadowCleared) != 0)
            {
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.ShadowColorExplicit)
                    | ResolvedNodeEffectFlags.ShadowCleared
                    | (ef & ResolvedNodeEffectFlags.ShadowColorExplicit);
            }
            else if ((m & (MaskShadowOffsetX | MaskShadowOffsetY | MaskShadowBlur | MaskShadowSpread)) != 0)
            {
                EffectFlags &= ~ResolvedNodeEffectFlags.ShadowCleared;
                if ((ef & ResolvedNodeEffectFlags.ShadowColorExplicit) != 0) EffectFlags |= ResolvedNodeEffectFlags.ShadowColorExplicit;
            }
            else if ((ef & ResolvedNodeEffectFlags.ShadowColorExplicit) != 0) EffectFlags |= ResolvedNodeEffectFlags.ShadowColorExplicit;

            if ((ef & ResolvedNodeEffectFlags.GradientCleared) != 0) EffectFlags |= ResolvedNodeEffectFlags.GradientCleared;
            else if ((m & MaskGradient) != 0) EffectFlags &= ~ResolvedNodeEffectFlags.GradientCleared;

            if ((ef & ResolvedNodeEffectFlags.RingResetPrior) != 0)
            {
                RingColor = default;
                EffectFlags = (EffectFlags & ~(ResolvedNodeEffectFlags.RingColorSet | ResolvedNodeEffectFlags.RingColorExplicit)) | ResolvedNodeEffectFlags.RingResetPrior;
            }

            if ((ef & ResolvedNodeEffectFlags.RingCleared) != 0)
            {
                RingSpreadPx = 0f; RingColor = default;
                EffectFlags = (EffectFlags & ~(ResolvedNodeEffectFlags.RingSet | ResolvedNodeEffectFlags.RingSpreadSet | ResolvedNodeEffectFlags.RingColorSet | ResolvedNodeEffectFlags.RingColorExplicit)) | ResolvedNodeEffectFlags.RingCleared | ResolvedNodeEffectFlags.RingResetPrior;
            }
            else if ((ef & ResolvedNodeEffectFlags.RingSet) != 0)
            {
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.RingCleared) | ResolvedNodeEffectFlags.RingSet;
                if ((ef & ResolvedNodeEffectFlags.RingSpreadSet) != 0) { RingSpreadPx = p.RingSpreadPx; EffectFlags |= ResolvedNodeEffectFlags.RingSpreadSet; }
            }

            if ((ef & ResolvedNodeEffectFlags.RingColorSet) != 0 && ((ef & ResolvedNodeEffectFlags.RingColorExplicit) != 0 || (EffectFlags & ResolvedNodeEffectFlags.RingColorExplicit) == 0))
            {
                RingColor = p.RingColor;
                EffectFlags |= ResolvedNodeEffectFlags.RingColorSet;
                if ((ef & ResolvedNodeEffectFlags.RingColorExplicit) != 0) EffectFlags |= ResolvedNodeEffectFlags.RingColorExplicit;
            }

            if ((ef & ResolvedNodeEffectFlags.BackdropBlurResetPrior) != 0)
            {
                BackdropBlurPx = 0f; BackdropSaturation = 0f;
                EffectFlags = (EffectFlags & ~(ResolvedNodeEffectFlags.BackdropBlurSet | ResolvedNodeEffectFlags.BackdropBlurPxSet | ResolvedNodeEffectFlags.BackdropSaturationSet)) | ResolvedNodeEffectFlags.BackdropBlurResetPrior;
            }

            if ((ef & ResolvedNodeEffectFlags.BackdropBlurCleared) != 0)
            {
                BackdropBlurPx = 0f; BackdropSaturation = 0f;
                EffectFlags = (EffectFlags & ~(ResolvedNodeEffectFlags.BackdropBlurSet | ResolvedNodeEffectFlags.BackdropBlurPxSet | ResolvedNodeEffectFlags.BackdropSaturationSet)) | ResolvedNodeEffectFlags.BackdropBlurCleared | ResolvedNodeEffectFlags.BackdropBlurResetPrior;
            }
            else if ((ef & ResolvedNodeEffectFlags.BackdropBlurSet) != 0)
            {
                EffectFlags = (EffectFlags & ~ResolvedNodeEffectFlags.BackdropBlurCleared) | ResolvedNodeEffectFlags.BackdropBlurSet;
                if ((ef & ResolvedNodeEffectFlags.BackdropBlurPxSet) != 0) { BackdropBlurPx = p.BackdropBlurPx; EffectFlags |= ResolvedNodeEffectFlags.BackdropBlurPxSet; }
                if ((ef & ResolvedNodeEffectFlags.BackdropSaturationSet) != 0) { BackdropSaturation = p.BackdropSaturation; EffectFlags |= ResolvedNodeEffectFlags.BackdropSaturationSet; }
            }

            if ((ef & ResolvedNodeEffectFlags.ForegroundBlurSet) != 0)
            {
                ForegroundBlurPx = p.ForegroundBlurPx;
                EffectFlags |= ResolvedNodeEffectFlags.ForegroundBlurSet;
            }
        }

        public ResolvedStylePatch Build() => new()
        {
            StyleOverrideMaskBits = Mask,
            Direction = Direction,
            JustifyContent = JustifyContent,
            AlignItems = AlignItems,
            FlexWrap = FlexWrap,
            Position = Position,
            Overflow = Overflow,
            OverflowY = OverflowY,
            FontWeight = FontWeight,
            Width = Width,
            Height = Height,
            MinWidth = MinWidth,
            MinHeight = MinHeight,
            MaxWidth = MaxWidth,
            MaxHeight = MaxHeight,
            FlexBasis = FlexBasis,
            PaddingTop = StyleFloatBits.Canonicalize(PaddingTop),
            PaddingRight = StyleFloatBits.Canonicalize(PaddingRight),
            PaddingBottom = StyleFloatBits.Canonicalize(PaddingBottom),
            PaddingLeft = StyleFloatBits.Canonicalize(PaddingLeft),
            MarginTop = StyleFloatBits.Canonicalize(MarginTop),
            MarginRight = StyleFloatBits.Canonicalize(MarginRight),
            MarginBottom = StyleFloatBits.Canonicalize(MarginBottom),
            MarginLeft = StyleFloatBits.Canonicalize(MarginLeft),
            InsetTop = StyleFloatBits.Canonicalize(InsetTop),
            InsetRight = StyleFloatBits.Canonicalize(InsetRight),
            InsetBottom = StyleFloatBits.Canonicalize(InsetBottom),
            InsetLeft = StyleFloatBits.Canonicalize(InsetLeft),
            FlexGrow = StyleFloatBits.Canonicalize(FlexGrow),
            FlexShrink = StyleFloatBits.Canonicalize(FlexShrink),
            GapRow = StyleFloatBits.Canonicalize(GapRow),
            GapColumn = StyleFloatBits.Canonicalize(GapColumn),
            RadiusTopLeft = StyleFloatBits.Canonicalize(RadiusTopLeft),
            RadiusTopRight = StyleFloatBits.Canonicalize(RadiusTopRight),
            RadiusBottomRight = StyleFloatBits.Canonicalize(RadiusBottomRight),
            RadiusBottomLeft = StyleFloatBits.Canonicalize(RadiusBottomLeft),
            BorderWidth = StyleFloatBits.Canonicalize(BorderWidth),
            FontSize = StyleFloatBits.Canonicalize(FontSize),
            LineHeight = StyleFloatBits.Canonicalize(LineHeight),
            Background = Background,
            BorderColor = BorderColor,
            TextColor = TextColor,
            ShadowOffsetX = StyleFloatBits.Canonicalize(ShadowOffsetX),
            ShadowOffsetY = StyleFloatBits.Canonicalize(ShadowOffsetY),
            ShadowBlur = StyleFloatBits.Canonicalize(ShadowBlur),
            ShadowSpread = StyleFloatBits.Canonicalize(ShadowSpread),
            ShadowColor = ShadowColor,
            Opacity = StyleFloatBits.Canonicalize(Opacity),
            TranslateX = StyleFloatBits.Canonicalize(TranslateX),
            TranslateY = StyleFloatBits.Canonicalize(TranslateY),
            ScaleX = StyleFloatBits.Canonicalize(ScaleX),
            ScaleY = StyleFloatBits.Canonicalize(ScaleY),
            RotationRadians = StyleFloatBits.Canonicalize(RotationRadians),
            OriginX = StyleFloatBits.Canonicalize(OriginX),
            OriginY = StyleFloatBits.Canonicalize(OriginY),
            ImageFit = ImageFit,
            AspectRatio = AspectRatio,
            TextNoWrap = TextNoWrap,
            TextEllipsis = TextEllipsis,
            DisplayNone = DisplayNone,
            RingSpreadPx = StyleFloatBits.Canonicalize(RingSpreadPx),
            RingColor = RingColor,
            BackdropBlurPx = StyleFloatBits.Canonicalize(BackdropBlurPx),
            BackdropSaturation = StyleFloatBits.Canonicalize(BackdropSaturation),
            ForegroundBlurPx = StyleFloatBits.Canonicalize(ForegroundBlurPx),
            LayoutPatch = new ResolvedNodeLayoutPatch(LayoutMask, TextDirection, TextAlignPhysical, BorderTopPx, BorderRightPx, BorderBottomPx, BorderLeftPx),
            FxPatch = new ResolvedNodeFxPatch(FxMask, BackdropFxKind, BackdropFxFlags, GlassParam0, GlassParam1, GlassParam2, GlassParam3, InnerShadowOffsetX, InnerShadowOffsetY, InnerShadowBlur, InnerShadowSpread, InnerShadowColor, GrainIntensity, ShimmerSpeed, ShimmerAngleRad, ShimmerColor, RingGlowRadiusPx, RingGlowIntensity, RingGlowColor),
            EffectFlags = EffectFlags,
        };
    }
}
