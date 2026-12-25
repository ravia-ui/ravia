using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

internal static partial class TailwindParser
{
    public static (string Prefix, float MinWidthPoints)[] GetResponsiveBreakpoints() =>
        new[]
        {
            ("sm:", 640f),
            ("md:", 768f),
            ("lg:", 1024f),
            ("xl:", 1280f),
        };

    private static ParsedClassAttribute ParseClassAttributeSegmented(
        string rawValue,
        SourceSpan attrSpan,
        List<RazorDiagnosticInfo> diagnostics,
        CustomThemeModel customTheme = default,
        StylesheetPublicClassCatalog publicClasses = default)
    {
        int firstAt = rawValue.IndexOf('@');
        if (firstAt < 0)
        {
            CompiledStyleSpec spec = ParseTokenList(rawValue, attrSpan, diagnostics, customTheme, publicClasses);
            return new ParsedClassAttribute(spec);
        }

        // Scan all static chunks and @(cond ? "a" : "b") conditional chunks in left-to-right order.
        var rawChunks = new List<RawClassChunk>(4);
        int cursor = 0;
        int conditionalCount = 0;

        while (cursor < rawValue.Length)
        {
            int atIdx = rawValue.IndexOf('@', cursor);
            if (atIdx < 0)
            {
                string tail = rawValue.Substring(cursor);
                if (!string.IsNullOrWhiteSpace(tail))
                {
                    rawChunks.Add(RawClassChunk.Static(tail, cursor));
                }

                break;
            }

            if (atIdx > cursor)
            {
                string staticPart = rawValue.Substring(cursor, atIdx - cursor);
                if (!string.IsNullOrWhiteSpace(staticPart))
                {
                    rawChunks.Add(RawClassChunk.Static(staticPart, cursor));
                }
            }

            if (atIdx + 1 >= rawValue.Length || rawValue[atIdx + 1] != '(')
            {
                diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    ComputeSubSpan(attrSpan, rawValue, atIdx, 1),
                    "Dynamic 'Class' expression must be a compile-time conditional literal '@(cond ? \"tokensA\" : \"tokensB\")'."));
                return new ParsedClassAttribute(new CompiledStyleSpec());
            }

            var scanner = new RazorLexer(rawValue.Substring(atIdx + 1));
            if (!scanner.TryReadBalancedCSharp('(', ')', out string innerExpr, out _))
            {
                diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    ComputeSubSpan(attrSpan, rawValue, atIdx, rawValue.Length - atIdx),
                    "Unterminated '@(...)' expression inside 'Class' attribute."));
                return new ParsedClassAttribute(new CompiledStyleSpec());
            }

            if (!TryParseConditionalLiterals(innerExpr, out string condExpr, out string trueTokens, out string falseTokens))
            {
                diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    ComputeSubSpan(attrSpan, rawValue, atIdx, 1 + scanner.Position),
                    "Conditional 'Class' expression must have string-literal branches: '@(condition ? \"true-classes\" : \"false-classes\")'."));
                return new ParsedClassAttribute(new CompiledStyleSpec());
            }

            bool hasSubSpans = TryLocateConditionalSubSpans(
                rawValue,
                atIdx,
                innerExpr,
                condExpr,
                trueTokens,
                falseTokens,
                out int condOffset,
                out int trueOffset,
                out int falseOffset);
            SourceSpan condSpan = hasSubSpans
                ? ComputeSubSpan(attrSpan, rawValue, condOffset, condExpr.Length)
                : attrSpan;

            if (RazorLexer.ContainsForbiddenJsInterop(condExpr, out string jsToken, out _, out _))
            {
                diagnostics.Add(new RazorDiagnosticInfo("RAV002", condSpan, jsToken));
            }

            conditionalCount++;
            rawChunks.Add(RawClassChunk.Conditional(
                condExpr,
                condSpan,
                trueTokens,
                hasSubSpans ? trueOffset : -1,
                falseTokens,
                hasSubSpans ? falseOffset : -1));

            cursor = atIdx + 1 + scanner.Position;
        }

        if (conditionalCount == 0)
        {
            return new ParsedClassAttribute(new CompiledStyleSpec());
        }

        // Single-ternary fast path: fold surrounding static tokens into True/False specs (preserves 2-method codegen).
        if (conditionalCount == 1)
        {
            var trueSpec = new CompiledStyleSpec();
            var falseSpec = new CompiledStyleSpec();
            string condExpr = string.Empty;
            SourceSpan condSpan = attrSpan;

            for (int i = 0; i < rawChunks.Count; i++)
            {
                RawClassChunk ch = rawChunks[i];
                if (!ch.IsConditional)
                {
                    ApplyTokenListWithSpans(ch.StaticTokens!, trueSpec, attrSpan, ch.StaticOffset, rawValue, diagnostics, customTheme, resolveLogicalAsRtl: false, publicClasses);
                    ApplyTokenListWithSpans(ch.StaticTokens!, falseSpec, attrSpan, ch.StaticOffset, rawValue, diagnostics: null, customTheme, resolveLogicalAsRtl: false, publicClasses);
                }
                else
                {
                    condExpr = ch.ConditionExpr!;
                    condSpan = ch.ConditionSpan;
                    ApplyTokenListWithSpans(ch.TrueTokens!, trueSpec, attrSpan, ch.TrueOffset, rawValue, diagnostics, customTheme, resolveLogicalAsRtl: false, publicClasses);
                    ApplyTokenListWithSpans(ch.FalseTokens!, falseSpec, attrSpan, ch.FalseOffset, rawValue, diagnostics, customTheme, resolveLogicalAsRtl: false, publicClasses);
                }
            }

            FinalizeShadowColors(trueSpec);
            FinalizeShadowColors(falseSpec);

            // Replay exact chunk order in RTL mode for whichever branch contains logical tokens.
            if (trueSpec.AnyDeltaHasLogicalTokens())
            {
                var rtlTrue = new CompiledStyleSpec();
                for (int i = 0; i < rawChunks.Count; i++)
                {
                    RawClassChunk ch = rawChunks[i];
                    if (!ch.IsConditional)
                    {
                        ApplyTokenListWithSpans(ch.StaticTokens!, rtlTrue, attrSpan, ch.StaticOffset, rawValue, diagnostics: null, customTheme, resolveLogicalAsRtl: true);
                    }
                    else
                    {
                        ApplyTokenListWithSpans(ch.TrueTokens!, rtlTrue, attrSpan, ch.TrueOffset, rawValue, diagnostics: null, customTheme, resolveLogicalAsRtl: true);
                    }
                }

                FinalizeShadowColors(rtlTrue);
                trueSpec.RtlPeer = rtlTrue;
            }

            if (falseSpec.AnyDeltaHasLogicalTokens())
            {
                var rtlFalse = new CompiledStyleSpec();
                for (int i = 0; i < rawChunks.Count; i++)
                {
                    RawClassChunk ch = rawChunks[i];
                    if (!ch.IsConditional)
                    {
                        ApplyTokenListWithSpans(ch.StaticTokens!, rtlFalse, attrSpan, ch.StaticOffset, rawValue, diagnostics: null, customTheme, resolveLogicalAsRtl: true);
                    }
                    else
                    {
                        ApplyTokenListWithSpans(ch.FalseTokens!, rtlFalse, attrSpan, ch.FalseOffset, rawValue, diagnostics: null, customTheme, resolveLogicalAsRtl: true);
                    }
                }

                FinalizeShadowColors(rtlFalse);
                falseSpec.RtlPeer = rtlFalse;
            }

            return new ParsedClassAttribute(condExpr, trueSpec, falseSpec, condSpan);
        }

        // Multi-ternary path: build ordered ClassSegment[] in O(N) without 2^N combinatorial blowup.
        var segments = new List<ClassSegment>(rawChunks.Count);
        for (int i = 0; i < rawChunks.Count; i++)
        {
            RawClassChunk ch = rawChunks[i];
            if (!ch.IsConditional)
            {
                var staticSpec = new CompiledStyleSpec();
                ApplyTokenListWithSpans(ch.StaticTokens!, staticSpec, attrSpan, ch.StaticOffset, rawValue, diagnostics, customTheme, resolveLogicalAsRtl: false, publicClasses);
                ReplayRtlPeerIfLogical(staticSpec, ch.StaticTokens!, attrSpan, ch.StaticOffset, rawValue, customTheme);
                segments.Add(new ClassSegment(staticSpec));
            }
            else
            {
                var tSpec = new CompiledStyleSpec();
                var fSpec = new CompiledStyleSpec();
                ApplyTokenListWithSpans(ch.TrueTokens!, tSpec, attrSpan, ch.TrueOffset, rawValue, diagnostics, customTheme, resolveLogicalAsRtl: false, publicClasses);
                ApplyTokenListWithSpans(ch.FalseTokens!, fSpec, attrSpan, ch.FalseOffset, rawValue, diagnostics, customTheme, resolveLogicalAsRtl: false, publicClasses);
                ReplayRtlPeerIfLogical(tSpec, ch.TrueTokens!, attrSpan, ch.TrueOffset, rawValue, customTheme);
                ReplayRtlPeerIfLogical(fSpec, ch.FalseTokens!, attrSpan, ch.FalseOffset, rawValue, customTheme);
                segments.Add(new ClassSegment(ch.ConditionExpr!, tSpec, fSpec, ch.ConditionSpan));
            }
        }

        FinalizeMultiSegmentShadowColors(segments);
        FinalizeMultiSegmentFxColors(segments);
        return new ParsedClassAttribute(segments);
    }

    private static bool TryResolveTokenTarget(
        string fullToken,
        CompiledStyleSpec spec,
        SourceSpan attrSpan,
        List<RazorDiagnosticInfo>? diagnostics,
        out StyleDelta target,
        out string utilityToken,
        out bool isVariant,
        StylesheetPublicClassCatalog publicClasses = default)
    {
        target = spec.Base;
        utilityToken = fullToken;
        isVariant = false;

        int firstColon = fullToken.IndexOf(':');
        if (firstColon < 0)
        {
            return true;
        }

        isVariant = true;
        string p1 = fullToken.Substring(0, firstColon);
        string rem1 = fullToken.Substring(firstColon + 1);
        int secondColon = rem1.IndexOf(':');

        if (secondColon < 0)
        {
            if (TryParseBreakpointPrefix(p1, out TailwindBreakpoint bp))
            {
                target = spec.GetOrCreateBreakpoint(bp).Base;
                utilityToken = rem1;
                isVariant = false;
                return true;
            }

            if (TrySelectStateDelta(p1, spec.Hover, spec.Focus, spec.Active, out target))
            {
                utilityToken = rem1;
                return true;
            }

            if (TryInterceptUnsupportedPrefixedPublicClass(fullToken, attrSpan, diagnostics, publicClasses))
            {
                return false;
            }

            diagnostics?.Add(new RazorDiagnosticInfo("RAV011", attrSpan, p1));
            return false;
        }

        string p2 = rem1.Substring(0, secondColon);
        string rem2 = rem1.Substring(secondColon + 1);
        if (rem2.IndexOf(':') >= 0)
        {
            if (TryInterceptUnsupportedPrefixedPublicClass(fullToken, attrSpan, diagnostics, publicClasses))
            {
                return false;
            }

            diagnostics?.Add(new RazorDiagnosticInfo("RAV011", attrSpan, fullToken.Substring(0, fullToken.LastIndexOf(':'))));
            return false;
        }

        // Combined prefix MUST be [sm|md|lg|xl]:[hover|focus|active]:utility (never reversed/duplicate).
        if (!TryParseBreakpointPrefix(p1, out TailwindBreakpoint combinedBp))
        {
            if (TryInterceptUnsupportedPrefixedPublicClass(fullToken, attrSpan, diagnostics, publicClasses))
            {
                return false;
            }

            diagnostics?.Add(new RazorDiagnosticInfo("RAV011", attrSpan, p1 + ":" + p2));
            return false;
        }

        ResponsiveBucket bucket = spec.GetOrCreateBreakpoint(combinedBp);
        if (!TrySelectStateDelta(p2, bucket.Hover, bucket.Focus, bucket.Active, out target))
        {
            if (TryInterceptUnsupportedPrefixedPublicClass(fullToken, attrSpan, diagnostics, publicClasses))
            {
                return false;
            }

            diagnostics?.Add(new RazorDiagnosticInfo("RAV011", attrSpan, p1 + ":" + p2));
            return false;
        }

        utilityToken = rem2;
        return true;
    }

    private static bool TryParseBreakpointPrefix(string prefix, out TailwindBreakpoint breakpoint)
    {
        switch (prefix)
        {
            case "sm":
                breakpoint = TailwindBreakpoint.Sm;
                return true;
            case "md":
                breakpoint = TailwindBreakpoint.Md;
                return true;
            case "lg":
                breakpoint = TailwindBreakpoint.Lg;
                return true;
            case "xl":
                breakpoint = TailwindBreakpoint.Xl;
                return true;
            default:
                breakpoint = TailwindBreakpoint.None;
                return false;
        }
    }

    private static bool TrySelectStateDelta(
        string prefix,
        StyleDelta hover,
        StyleDelta focus,
        StyleDelta active,
        out StyleDelta selected)
    {
        switch (prefix)
        {
            case "hover":
                selected = hover;
                return true;
            case "focus":
                selected = focus;
                return true;
            case "active":
                selected = active;
                return true;
            default:
                selected = hover;
                return false;
        }
    }

    private static void FinalizeResponsiveBaseShadowColors(
        CompiledStyleSpec spec,
        TailwindColor? baseShadowColor,
        bool baseHasRealShadowColor,
        ref bool earlierVariantMutatedShadowColor,
        TailwindColor? baseRingColor,
        bool baseHasVisibleRingColor,
        ref bool earlierVariantClearedRing)
    {
        if (spec.Sm is not null) FinalizeVariantShadowColor(spec.Sm.Base, baseShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor, baseRingColor, baseHasVisibleRingColor, ref earlierVariantClearedRing);
        if (spec.Md is not null) FinalizeVariantShadowColor(spec.Md.Base, baseShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor, baseRingColor, baseHasVisibleRingColor, ref earlierVariantClearedRing);
        if (spec.Lg is not null) FinalizeVariantShadowColor(spec.Lg.Base, baseShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor, baseRingColor, baseHasVisibleRingColor, ref earlierVariantClearedRing);
        if (spec.Xl is not null) FinalizeVariantShadowColor(spec.Xl.Base, baseShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor, baseRingColor, baseHasVisibleRingColor, ref earlierVariantClearedRing);
    }

    private static void FinalizeStateShadowColors(
        CompiledStyleSpec spec,
        Func<CompiledStyleSpec, StyleDelta> selectUnscoped,
        Func<ResponsiveBucket, StyleDelta> selectResponsive,
        TailwindColor? baseShadowColor,
        bool baseHasRealShadowColor,
        ref bool earlierVariantMutatedShadowColor,
        TailwindColor? baseRingColor,
        bool baseHasVisibleRingColor,
        ref bool earlierVariantClearedRing)
    {
        FinalizeVariantShadowColor(selectUnscoped(spec), baseShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor, baseRingColor, baseHasVisibleRingColor, ref earlierVariantClearedRing);
        if (spec.Sm is not null) FinalizeVariantShadowColor(selectResponsive(spec.Sm), baseShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor, baseRingColor, baseHasVisibleRingColor, ref earlierVariantClearedRing);
        if (spec.Md is not null) FinalizeVariantShadowColor(selectResponsive(spec.Md), baseShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor, baseRingColor, baseHasVisibleRingColor, ref earlierVariantClearedRing);
        if (spec.Lg is not null) FinalizeVariantShadowColor(selectResponsive(spec.Lg), baseShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor, baseRingColor, baseHasVisibleRingColor, ref earlierVariantClearedRing);
        if (spec.Xl is not null) FinalizeVariantShadowColor(selectResponsive(spec.Xl), baseShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor, baseRingColor, baseHasVisibleRingColor, ref earlierVariantClearedRing);
    }

    private struct MultiSegmentShadowState
    {
        public TailwindColor? Color;
        public bool HasRealShadowColor;
        public bool Mutated;
        public TailwindColor? RingColor;
        public bool HasVisibleRingColor;
        public bool RingCleared;
    }

    private static void FinalizeMultiSegmentShadowColors(List<ClassSegment> segments)
    {
        MultiSegmentShadowState state = default;

        // 1. Base deltas across all segments in strict left-to-right runtime order.
        for (int i = 0; i < segments.Count; i++)
        {
            ClassSegment seg = segments[i];
            if (!seg.IsConditional)
            {
                FinalizeBaseSegmentDelta(seg.Primary.Base, ref state);
            }
            else
            {
                MultiSegmentShadowState tState = state;
                MultiSegmentShadowState fState = state;
                FinalizeBaseSegmentDelta(seg.Primary.Base, ref tState);
                FinalizeBaseSegmentDelta(seg.FalseBranch!.Base, ref fState);
                state = JoinShadowStates(tState, fState);
            }
        }

        // 2. Responsive base deltas (sm -> md -> lg -> xl), then interactive states (Hover -> Focus -> Active).
        bool mutated = state.Mutated;
        bool ringCleared = state.RingCleared;
        FinalizeMultiSegmentResponsiveBase(segments, TailwindBreakpoint.Sm, state.Color, state.HasRealShadowColor, ref mutated, state.RingColor, state.HasVisibleRingColor, ref ringCleared);
        FinalizeMultiSegmentResponsiveBase(segments, TailwindBreakpoint.Md, state.Color, state.HasRealShadowColor, ref mutated, state.RingColor, state.HasVisibleRingColor, ref ringCleared);
        FinalizeMultiSegmentResponsiveBase(segments, TailwindBreakpoint.Lg, state.Color, state.HasRealShadowColor, ref mutated, state.RingColor, state.HasVisibleRingColor, ref ringCleared);
        FinalizeMultiSegmentResponsiveBase(segments, TailwindBreakpoint.Xl, state.Color, state.HasRealShadowColor, ref mutated, state.RingColor, state.HasVisibleRingColor, ref ringCleared);

        FinalizeMultiSegmentState(segments, static s => s.Hover, static b => b.Hover, state.Color, state.HasRealShadowColor, ref mutated, state.RingColor, state.HasVisibleRingColor, ref ringCleared);
        FinalizeMultiSegmentState(segments, static s => s.Focus, static b => b.Focus, state.Color, state.HasRealShadowColor, ref mutated, state.RingColor, state.HasVisibleRingColor, ref ringCleared);
        FinalizeMultiSegmentState(segments, static s => s.Active, static b => b.Active, state.Color, state.HasRealShadowColor, ref mutated, state.RingColor, state.HasVisibleRingColor, ref ringCleared);
    }

    private static void FinalizeBaseSegmentDelta(StyleDelta delta, ref MultiSegmentShadowState state)
    {
        FinalizeRingColorOnDelta(delta, state.RingColor, state.HasVisibleRingColor, state.RingCleared);
        if (delta.RingCleared)
        {
            state.RingColor = null;
            state.HasVisibleRingColor = false;
            state.RingCleared = true;
        }
        else if (delta.RingColor.HasValue)
        {
            state.RingColor = delta.RingColor;
            state.HasVisibleRingColor = IsVisibleShadowColor(delta.RingColor);
            state.RingCleared = !state.HasVisibleRingColor;
        }

        if (delta.HasShadowPreset && !delta.ShadowColorExplicit)
        {
            if (!state.HasRealShadowColor)
            {
                delta.ShadowColor = TailwindColor.FromTheme("Shadow");
            }
            else if (state.Mutated)
            {
                delta.ShadowColor = state.Color ?? TailwindColor.FromTheme("Shadow");
            }
            else
            {
                delta.ShadowColor = null;
            }
        }

        if (delta.ShadowColor.HasValue)
        {
            state.Color = delta.ShadowColor;
            state.HasRealShadowColor = IsVisibleShadowColor(delta.ShadowColor);
            state.Mutated = !state.HasRealShadowColor;
        }
    }

    private static MultiSegmentShadowState JoinShadowStates(MultiSegmentShadowState a, MultiSegmentShadowState b)
    {
        bool bothReal = a.HasRealShadowColor && b.HasRealShadowColor;
        bool sameColor = Nullable.Equals(a.Color, b.Color);
        bool bothRing = a.HasVisibleRingColor && b.HasVisibleRingColor;
        bool sameRing = Nullable.Equals(a.RingColor, b.RingColor);
        return new MultiSegmentShadowState
        {
            Color = sameColor ? a.Color : null,
            HasRealShadowColor = bothReal,
            Mutated = a.Mutated || b.Mutated,
            RingColor = sameRing ? a.RingColor : null,
            HasVisibleRingColor = bothRing,
            RingCleared = a.RingCleared || b.RingCleared,
        };
    }

    private static void FinalizeMultiSegmentResponsiveBase(
        List<ClassSegment> segments,
        TailwindBreakpoint bp,
        TailwindColor? baseShadowColor,
        bool baseHasRealShadowColor,
        ref bool mutated,
        TailwindColor? baseRingColor,
        bool baseHasVisibleRingColor,
        ref bool ringCleared)
    {
        for (int i = 0; i < segments.Count; i++)
        {
            ClassSegment seg = segments[i];
            ResponsiveBucket? tb = seg.Primary.GetBreakpoint(bp);
            if (tb is not null) FinalizeVariantShadowColor(tb.Base, baseShadowColor, baseHasRealShadowColor, ref mutated, baseRingColor, baseHasVisibleRingColor, ref ringCleared);
            ResponsiveBucket? fb = seg.FalseBranch?.GetBreakpoint(bp);
            if (fb is not null) FinalizeVariantShadowColor(fb.Base, baseShadowColor, baseHasRealShadowColor, ref mutated, baseRingColor, baseHasVisibleRingColor, ref ringCleared);
        }
    }

    private static void FinalizeMultiSegmentState(
        List<ClassSegment> segments,
        Func<CompiledStyleSpec, StyleDelta> selectUnscoped,
        Func<ResponsiveBucket, StyleDelta> selectResponsive,
        TailwindColor? baseShadowColor,
        bool baseHasRealShadowColor,
        ref bool mutated,
        TailwindColor? baseRingColor,
        bool baseHasVisibleRingColor,
        ref bool ringCleared)
    {
        for (int i = 0; i < segments.Count; i++)
        {
            ClassSegment seg = segments[i];
            FinalizeVariantShadowColor(selectUnscoped(seg.Primary), baseShadowColor, baseHasRealShadowColor, ref mutated, baseRingColor, baseHasVisibleRingColor, ref ringCleared);
            if (seg.FalseBranch is not null) FinalizeVariantShadowColor(selectUnscoped(seg.FalseBranch), baseShadowColor, baseHasRealShadowColor, ref mutated, baseRingColor, baseHasVisibleRingColor, ref ringCleared);
        }

        TailwindBreakpoint[] bps = { TailwindBreakpoint.Sm, TailwindBreakpoint.Md, TailwindBreakpoint.Lg, TailwindBreakpoint.Xl };
        for (int b = 0; b < bps.Length; b++)
        {
            for (int i = 0; i < segments.Count; i++)
            {
                ClassSegment seg = segments[i];
                ResponsiveBucket? tb = seg.Primary.GetBreakpoint(bps[b]);
                if (tb is not null) FinalizeVariantShadowColor(selectResponsive(tb), baseShadowColor, baseHasRealShadowColor, ref mutated, baseRingColor, baseHasVisibleRingColor, ref ringCleared);
                ResponsiveBucket? fb = seg.FalseBranch?.GetBreakpoint(bps[b]);
                if (fb is not null) FinalizeVariantShadowColor(selectResponsive(fb), baseShadowColor, baseHasRealShadowColor, ref mutated, baseRingColor, baseHasVisibleRingColor, ref ringCleared);
            }
        }
    }

    private readonly struct RawClassChunk
    {
        public readonly bool IsConditional;
        public readonly string? StaticTokens;
        public readonly int StaticOffset;
        public readonly string? ConditionExpr;
        public readonly SourceSpan ConditionSpan;
        public readonly string? TrueTokens;
        public readonly int TrueOffset;
        public readonly string? FalseTokens;
        public readonly int FalseOffset;

        private RawClassChunk(
            bool isConditional,
            string? staticTokens,
            int staticOffset,
            string? conditionExpr,
            SourceSpan conditionSpan,
            string? trueTokens,
            int trueOffset,
            string? falseTokens,
            int falseOffset)
        {
            IsConditional = isConditional;
            StaticTokens = staticTokens;
            StaticOffset = staticOffset;
            ConditionExpr = conditionExpr;
            ConditionSpan = conditionSpan;
            TrueTokens = trueTokens;
            TrueOffset = trueOffset;
            FalseTokens = falseTokens;
            FalseOffset = falseOffset;
        }

        public static RawClassChunk Static(string tokens, int offset) =>
            new(false, tokens, offset, null, default, null, -1, null, -1);

        public static RawClassChunk Conditional(
            string condExpr,
            SourceSpan condSpan,
            string trueTokens,
            int trueOffset,
            string falseTokens,
            int falseOffset) =>
            new(true, null, -1, condExpr, condSpan, trueTokens, trueOffset, falseTokens, falseOffset);
    }
}
