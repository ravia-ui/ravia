using System.Runtime.CompilerServices;
using Acme.Controls;
using Xunit;

namespace Ravia.Portable.Tests;

/// <summary>
/// Portable <c>A9c</c> (<c>M16a.3</c>) blocking tests verifying:
/// <list type="bullet">
/// <item><description><c>A9c-MF1</c>: Bit-exact equivalence between indexed <see cref="ImmutableStyleProvider"/> + <see cref="ComponentStyleContext"/>, <see cref="StyleResolver"/>, and custom non-<see cref="ImmutableStyleProvider"/> providers across all 16 condition flags, 5 breakpoints, 0..8 scopes, scoped-only variants, <c>publicClasses.Length == 10</c>, <c>IsUnstyled == true</c> with public classes, <c>&gt; 64</c> custom classes, invalid enum guards, and <c>0 B</c> steady-state GC.</description></item>
/// <item><description><c>A9c-MF8</c> (portable slice): Frozen value-type and ABI sizes remain invariant.</description></item>
/// </list>
/// </summary>
public sealed class LaneAM16StylePerformancePortableTests
{
    private static readonly StyleTargetId ButtonTarget = M16FakeStyleProviders.ButtonTarget;
    private static readonly StyleTargetId ScopedOnlyTarget = StyleTargetId.ForQualified("Perf/ScopedOnly");
    private static readonly StyleTargetId MissingTarget = StyleTargetId.ForQualified("Perf/Missing");
    private static readonly StylePartId FillPart = StylePartId.FromName("fill");
    private static readonly StylePartId UnusedPart = StylePartId.FromName("unused");
    private static readonly StyleScopeId EditorScope = M16FakeStyleProviders.EditorScope;
    private static readonly StyleScopeId SidebarScope = StyleScopeId.FromName("sidebar");
    private static readonly StyleVariantId PrimaryVariant = M16FakeStyleProviders.PrimaryVariant;
    private static readonly StyleVariantId AccentVariant = StyleVariantId.FromName("accent");

    /// <summary>
    /// Independent linear-scan oracle backed directly by the raw rule/class arrays (never delegates
    /// to <see cref="ImmutableStyleProvider"/>) so sorting, range slicing, and bitmask indexing are
    /// independently validated across the full matrix.
    /// </summary>
    private sealed class LinearScanOracleProvider(
        DesignSystemId id,
        string name,
        uint version,
        StyleRuleEntry[] rules,
        StylePublicClassEntry[] classes) : IStyleProvider
    {
        public DesignSystemId Id => id;
        public string Name => name;
        public uint Version => version;

        public bool HasTarget(StyleTargetId target)
        {
            if (!target.IsValid)
            {
                return false;
            }

            for (int i = 0; i < rules.Length; i++)
            {
                if (rules[i].Key.Target == target)
                {
                    return true;
                }
            }

            return false;
        }

        public bool HasPublicClass(StyleClassId classId)
        {
            if (!classId.IsValid)
            {
                return false;
            }

            for (int i = 0; i < classes.Length; i++)
            {
                if (classes[i].ClassId == classId)
                {
                    return true;
                }
            }

            return false;
        }

        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
        {
            for (int i = 0; i < rules.Length; i++)
            {
                if (rules[i].Key == key)
                {
                    target = StyleOverride.Merge(in target, in rules[i].Patch);
                    impact |= rules[i].Impact;
                    return true;
                }
            }

            return false;
        }

        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact)
        {
            for (int i = 0; i < classes.Length; i++)
            {
                if (classes[i].ClassId == classId && classes[i].State == state && classes[i].Breakpoint == breakpoint)
                {
                    target = StyleOverride.Merge(in target, in classes[i].Patch);
                    impact |= classes[i].Impact;
                    return true;
                }
            }

            return false;
        }
    }

    private readonly struct TestLocalBuckets : ILocalStyleBuckets
    {
        public readonly StyleOverride BaseLocal;
        public readonly StyleOverride HoverMdLocal;

        public TestLocalBuckets(in StyleOverride baseLocal, in StyleOverride hoverMdLocal)
        {
            BaseLocal = baseLocal;
            HoverMdLocal = hoverMdLocal;
        }

        public void ApplyLocalBucket(StyleConditionBucket condition, StyleBreakpointBucket breakpoint, ref StyleOverride target)
        {
            if (condition == StyleConditionBucket.Base && breakpoint == StyleBreakpointBucket.None && BaseLocal.HasAny)
            {
                target = StyleOverride.Merge(in target, in BaseLocal);
            }
            else if (condition == StyleConditionBucket.Hover && breakpoint == StyleBreakpointBucket.Md && HoverMdLocal.HasAny)
            {
                target = StyleOverride.Merge(in target, in HoverMdLocal);
            }
        }
    }

    private static (ImmutableStyleProvider Provider, LinearScanOracleProvider Oracle, StyleClassId[] TenClasses, StyleClassId[] SixtySixClasses) BuildRichProvider()
    {
        var tenClasses = new StyleClassId[10];
        for (int i = 0; i < tenClasses.Length; i++)
        {
            tenClasses[i] = StyleClassId.FromName($"cls-{i}");
        }

        var sixtySixClasses = new StyleClassId[66];
        for (int i = 0; i < sixtySixClasses.Length; i++)
        {
            sixtySixClasses[i] = StyleClassId.FromName($"many-{i}");
        }

        var rules = new List<StyleRuleEntry>
        {
            new(new StyleRuleLookupKey(ButtonTarget), StyleOverride.Empty.WithPadding(8f, 16f).WithBorderWidth(1f).WithBackground(ColorToken.FromHexRgba(0x112233FFu))),
            new(new StyleRuleLookupKey(ButtonTarget, Breakpoint: StyleBreakpointBucket.Md), StyleOverride.Empty.WithPaddingLeft(24f)),
            new(new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope), StyleOverride.Empty.WithPaddingTop(4f)),
            new(new StyleRuleLookupKey(ButtonTarget, Scope: SidebarScope, State: StyleConditionBucket.Hover), StyleOverride.Empty.WithBorderWidth(2f)),
            new(new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
            new(new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope, Variant: PrimaryVariant, State: StyleConditionBucket.Focus, Breakpoint: StyleBreakpointBucket.Lg), StyleOverride.Empty.WithBorderColor(ColorToken.FromTheme(ThemeColorId.FocusRing))),
            new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Active), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover))),
            new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Disabled, Breakpoint: StyleBreakpointBucket.Xl), StyleOverride.Empty.WithOpacity(0.5f)),
            // Scoped-only variant target: NO unscoped Variant rule (must NOT be skipped by HasVariants == false!).
            new(new StyleRuleLookupKey(ScopedOnlyTarget, Scope: EditorScope, Variant: AccentVariant), StyleOverride.Empty.WithPadding(6f, 14f).WithBackground(ColorToken.FromHexRgba(0x334455FFu))),
            new(new StyleRuleLookupKey(ScopedOnlyTarget, Scope: EditorScope, Variant: AccentVariant, State: StyleConditionBucket.Hover, Breakpoint: StyleBreakpointBucket.Sm), StyleOverride.Empty.WithBorderWidth(3f)),
            // Part rule on ScopedOnlyTarget.
            new(new StyleRuleLookupKey(ScopedOnlyTarget, Part: FillPart), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
            new(new StyleRuleLookupKey(ScopedOnlyTarget, Part: FillPart, Scope: EditorScope, State: StyleConditionBucket.Hover, Breakpoint: StyleBreakpointBucket.Md), StyleOverride.Empty.WithBorderRadius(Corners.All(6f))),
        };

        var classes = new List<StylePublicClassEntry>
        {
            new(tenClasses[0], StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBorderRadius(Corners.All(4f))),
            new(tenClasses[3], StyleConditionBucket.Base, StyleBreakpointBucket.Sm, StyleOverride.Empty.WithMinWidth(Dimension.Px(88f))),
            // Index 9 (> 8 stack cache) with hover + md rules!
            new(tenClasses[9], StyleConditionBucket.Hover, StyleBreakpointBucket.Md, StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0xAA5599FFu)).WithPaddingRight(30f)),
            new(tenClasses[9], StyleConditionBucket.Focus, StyleBreakpointBucket.Xl, StyleOverride.Empty.WithBorderWidth(4f)),
            // Index 65 (>= 64 custom provider ulong mask) with hover + lg rule!
            new(sixtySixClasses[0], StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithGap(6f)),
            new(sixtySixClasses[65], StyleConditionBucket.Hover, StyleBreakpointBucket.Lg, StyleOverride.Empty.WithBorderColor(ColorToken.FromHexRgba(0x22EE44FFu))),
        };

        StyleRuleEntry[] ruleArray = rules.ToArray();
        StylePublicClassEntry[] classArray = classes.ToArray();
        DesignSystemId id = DesignSystemId.FromName("PerfOracle");
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            id,
            "PerfOracle",
            version: 1u,
            rules: ruleArray,
            publicClasses: classArray);
        var oracle = new LinearScanOracleProvider(id, "PerfOracle", 1u, ruleArray, classArray);

        return (provider, oracle, tenClasses, sixtySixClasses);
    }

    [Fact]
    public void A9c_MF1_IndexedImmutableProviderMatchesOracleBitForBitAcrossAllEdgeCasesAndAllocatesZeroBytes()
    {
        (ImmutableStyleProvider imm, LinearScanOracleProvider custom, StyleClassId[] tenClasses, StyleClassId[] sixtySixClasses) = BuildRichProvider();

        StyleOverride visualDefaults = StyleOverride.Empty.WithPadding(2f, 4f).WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary));
        StyleOverride localBase = StyleOverride.Empty.WithPaddingX(20f);
        StyleOverride localHoverMd = StyleOverride.Empty.WithBorderRadius(Corners.All(10f));
        var localBuckets = new TestLocalBuckets(in localBase, in localHoverMd);

        StyleScopeChain emptyScope = StyleScopeChain.Empty;
        StyleScopeChain editorScope = StyleScopeChain.Empty.Push(EditorScope);
        StyleScopeChain deepScope = StyleScopeChain.Empty.Push(SidebarScope).Push(EditorScope);
        StyleScopeChain eightDeepScope = StyleScopeChain.Empty
            .Push(StyleScopeId.FromName("d0"))
            .Push(StyleScopeId.FromName("d1"))
            .Push(StyleScopeId.FromName("d2"))
            .Push(SidebarScope)
            .Push(StyleScopeId.FromName("d4"))
            .Push(StyleScopeId.FromName("d5"))
            .Push(StyleScopeId.FromName("d6"))
            .Push(EditorScope);
        Assert.Equal(StyleScopeChain.MaxDepth, eightDeepScope.Count);
        Assert.False(eightDeepScope.Overflowed);

        StyleScopeChain[] scopes = [emptyScope, editorScope, deepScope, eightDeepScope];
        StyleTargetId[] targets = [ButtonTarget, ScopedOnlyTarget, MissingTarget];
        StyleVariantId[] variants = [StyleVariantId.None, PrimaryVariant, AccentVariant];
        bool[] unstyledFlags = [false, true];

        // 1. Exhaustive matrix across targets, variants, scopes, unstyled, all 16 condition flags, and all 5 breakpoints.
        foreach (StyleTargetId target in targets)
        {
            foreach (StyleVariantId variant in variants)
            {
                foreach (StyleScopeChain scope in scopes)
                {
                    foreach (bool unstyled in unstyledFlags)
                    {
                        for (int condInt = 0; condInt < 16; condInt++)
                        {
                            var cond = (StyleConditionFlags)condInt;
                            for (int bpInt = 0; bpInt <= (int)StyleBreakpointBucket.Xl; bpInt++)
                            {
                                var bp = (StyleBreakpointBucket)bpInt;
                                var immCtx = new ComponentStyleContext(imm, target, variant, unstyled, cond, bp, in scope);
                                var customCtx = new ComponentStyleContext(custom, target, variant, unstyled, cond, bp, in scope);

                                // (a) Single-class base-only
                                StyleOverride immR1 = immCtx.ResolveRoot(in visualDefaults, in localBase, tenClasses[9], out StyleImpact immImp1);
                                StyleOverride customR1 = customCtx.ResolveRoot(in visualDefaults, in localBase, tenClasses[9], out StyleImpact customImp1);
                                Assert.Equal(customR1, immR1);
                                Assert.Equal(customImp1, immImp1);

                                // (b) Single-class <TLocal>
                                TestLocalBuckets lbA = localBuckets;
                                TestLocalBuckets lbB = localBuckets;
                                StyleOverride immR2 = immCtx.ResolveRoot(in visualDefaults, ref lbA, tenClasses[9], out StyleImpact immImp2);
                                StyleOverride customR2 = customCtx.ResolveRoot(in visualDefaults, ref lbB, tenClasses[9], out StyleImpact customImp2);
                                Assert.Equal(customR2, immR2);
                                Assert.Equal(customImp2, immImp2);

                                // (c) Multi-class (Length == 10, > 8 stack cache) base-only & <TLocal>
                                StyleOverride immR3 = immCtx.ResolveRoot(in visualDefaults, in localBase, tenClasses, out StyleImpact immImp3);
                                StyleOverride customR3 = customCtx.ResolveRoot(in visualDefaults, in localBase, tenClasses, out StyleImpact customImp3);
                                Assert.Equal(customR3, immR3);
                                Assert.Equal(customImp3, immImp3);

                                lbA = localBuckets;
                                lbB = localBuckets;
                                StyleOverride immR4 = immCtx.ResolveRoot(in visualDefaults, ref lbA, tenClasses, out StyleImpact immImp4);
                                StyleOverride customR4 = customCtx.ResolveRoot(in visualDefaults, ref lbB, tenClasses, out StyleImpact customImp4);
                                Assert.Equal(customR4, immR4);
                                Assert.Equal(customImp4, immImp4);

                                // (d) ResolveActiveStates single & multi-class
                                lbA = localBuckets;
                                lbB = localBuckets;
                                StyleOverride immAct1 = immCtx.ResolveActiveStates(in visualDefaults, ref lbA, tenClasses[9], out StyleImpact immActImp1);
                                StyleOverride customAct1 = customCtx.ResolveActiveStates(in visualDefaults, ref lbB, tenClasses[9], out StyleImpact customActImp1);
                                Assert.Equal(customAct1, immAct1);
                                Assert.Equal(customActImp1, immActImp1);

                                lbA = localBuckets;
                                lbB = localBuckets;
                                StyleOverride immAct2 = immCtx.ResolveActiveStates(in visualDefaults, ref lbA, tenClasses, out StyleImpact immActImp2);
                                StyleOverride customAct2 = customCtx.ResolveActiveStates(in visualDefaults, ref lbB, tenClasses, out StyleImpact customActImp2);
                                Assert.Equal(customAct2, immAct2);
                                Assert.Equal(customActImp2, immActImp2);

                                // (e) ResolvePart (existing FillPart & absent UnusedPart)
                                StyleOverride immP1 = immCtx.ResolvePart(FillPart, in visualDefaults, in localBase, out StyleImpact immPImp1);
                                StyleOverride customP1 = customCtx.ResolvePart(FillPart, in visualDefaults, in localBase, out StyleImpact customPImp1);
                                Assert.Equal(customP1, immP1);
                                Assert.Equal(customPImp1, immPImp1);

                                lbA = localBuckets;
                                lbB = localBuckets;
                                StyleOverride immP2 = immCtx.ResolvePart(UnusedPart, in visualDefaults, ref lbA, out StyleImpact immPImp2);
                                StyleOverride customP2 = customCtx.ResolvePart(UnusedPart, in visualDefaults, ref lbB, out StyleImpact customPImp2);
                                Assert.Equal(customP2, immP2);
                                Assert.Equal(customPImp2, immPImp2);
                            }
                        }
                    }
                }
            }
        }

        // 2. Verify targeted edge cases explicitly against StyleResolver.TraceRoot / TracePart:
        // (a) Scoped-only variant (@scope editor { ScopedOnly.accent } with NO unscoped ScopedOnly.accent) MUST apply.
        var scopedOnlyCtx = new ComponentStyleContext(imm, ScopedOnlyTarget, AccentVariant, false, StyleConditionFlags.Hover, StyleBreakpointBucket.Sm, in editorScope);
        StyleOverride scopedOnlyActual = scopedOnlyCtx.ResolveRoot(StyleOverride.None, StyleOverride.None, StyleClassId.None, out StyleImpact scopedOnlyImpact);
        StyleResolutionTrace scopedOnlyTrace = StyleResolver.TraceRoot(in scopedOnlyCtx, StyleOverride.None, StyleOverride.None);
        Assert.Equal(scopedOnlyTrace.Resolved, scopedOnlyActual);
        Assert.Equal(scopedOnlyTrace.Impact, scopedOnlyImpact);
        Assert.Equal(3f, scopedOnlyActual.Values.BorderWidth);
        Assert.Equal(6f, scopedOnlyActual.Values.Padding.Top);

        // (b) publicClasses.Length == 10: index 9 hover+md and focus+xl MUST apply!
        var tenCtx = new ComponentStyleContext(imm, MissingTarget, StyleVariantId.None, false, StyleConditionFlags.Hover | StyleConditionFlags.Focus, StyleBreakpointBucket.Xl, in emptyScope);
        StyleOverride tenActual = tenCtx.ResolveRoot(StyleOverride.None, in localBase, tenClasses, out StyleImpact tenImpact);
        StyleResolutionTrace tenTrace = StyleResolver.TraceRoot(in tenCtx, StyleOverride.None, in localBase, tenClasses);
        Assert.Equal(tenTrace.Resolved, tenActual);
        Assert.Equal(tenTrace.Impact, tenImpact);
        Assert.Equal(30f, tenActual.Values.Padding.Right);
        Assert.Equal(4f, tenActual.Values.BorderWidth);

        // (c) IsUnstyled == true skips target rules while public class at index 9 STILL applies!
        var unstyledCtx = new ComponentStyleContext(imm, ButtonTarget, PrimaryVariant, isUnstyled: true, StyleConditionFlags.Hover, StyleBreakpointBucket.Md, in editorScope);
        StyleOverride unstyledActual = unstyledCtx.ResolveRoot(in visualDefaults, in localBase, tenClasses, out StyleImpact unstyledImpact);
        StyleResolutionTrace unstyledTrace = StyleResolver.TraceRoot(in unstyledCtx, in visualDefaults, in localBase, tenClasses);
        Assert.Equal(unstyledTrace.Resolved, unstyledActual);
        Assert.Equal(unstyledTrace.Impact, unstyledImpact);
        Assert.Equal(30f, unstyledActual.Values.Padding.Right);
        Assert.Equal(0u, (uint)(unstyledActual.Mask & StyleOverrideMask.PaddingTop)); // ButtonTarget rule skipped!

        // (d) Custom non-ImmutableStyleProvider with 66 public classes: index 65 (>= 64) hover+lg MUST apply!
        var manyCustomCtx = new ComponentStyleContext(custom, MissingTarget, StyleVariantId.None, false, StyleConditionFlags.Hover, StyleBreakpointBucket.Lg, in emptyScope);
        StyleOverride manyCustomActual = manyCustomCtx.ResolveRoot(StyleOverride.None, StyleOverride.None, sixtySixClasses, out StyleImpact manyCustomImpact);
        var manyImmCtx = new ComponentStyleContext(imm, MissingTarget, StyleVariantId.None, false, StyleConditionFlags.Hover, StyleBreakpointBucket.Lg, in emptyScope);
        StyleOverride manyImmActual = manyImmCtx.ResolveRoot(StyleOverride.None, StyleOverride.None, sixtySixClasses, out StyleImpact manyImmImpact);
        Assert.Equal(manyImmActual, manyCustomActual);
        Assert.Equal(manyImmImpact, manyCustomImpact);
        Assert.Equal(ColorToken.FromHexRgba(0x22EE44FFu), manyCustomActual.Values.BorderColor);

        // (e) ResolvePart + StyleResolver.TracePart concrete FillPart values (including inside 8-deep scope).
        var partTraceCtx = new ComponentStyleContext(imm, ScopedOnlyTarget, AccentVariant, false, StyleConditionFlags.Hover, StyleBreakpointBucket.Md, in eightDeepScope);
        StyleOverride partActual = partTraceCtx.ResolvePart(FillPart, StyleOverride.None, StyleOverride.None, out StyleImpact partImpact);
        StyleResolutionTrace partTrace = StyleResolver.TracePart(in partTraceCtx, FillPart, StyleOverride.None, StyleOverride.None);
        Assert.Equal(partTrace.Resolved, partActual);
        Assert.Equal(partTrace.Impact, partImpact);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), partActual.Values.Background);
        Assert.Equal(Corners.All(6f), partActual.Values.BorderRadius);

        // (f) Public TryApplyRule / TryApplyPublicClass safely reject out-of-range enum buckets without bitshift wraparound.
        StyleOverride sink = StyleOverride.None;
        StyleImpact sinkImpact = StyleImpact.None;
        var invalidRuleKey = new StyleRuleLookupKey(ButtonTarget, State: (StyleConditionBucket)99, Breakpoint: (StyleBreakpointBucket)99);
        Assert.False(imm.TryApplyRule(in invalidRuleKey, ref sink, ref sinkImpact));
        Assert.False(imm.TryApplyPublicClass(tenClasses[0], (StyleConditionBucket)99, (StyleBreakpointBucket)99, ref sink, ref sinkImpact));

        // 3. Steady-state 0 B GC proof across all indexed hot paths (including > 8 public classes, <TLocal>, ResolvePart, ResolveActiveStates).
        for (int w = 0; w < 8; w++)
        {
            RunZeroGcIndexedProbe(imm, in visualDefaults, in localBase, localBuckets, in deepScope, tenClasses);
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            RunZeroGcIndexedProbe(imm, in visualDefaults, in localBase, localBuckets, in deepScope, tenClasses);
        }

        long gcAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, gcAfter - gcBefore);
    }

    private static void RunZeroGcIndexedProbe(
        ImmutableStyleProvider imm,
        in StyleOverride visualDefaults,
        in StyleOverride localBase,
        TestLocalBuckets localBuckets,
        in StyleScopeChain deepScope,
        ReadOnlySpan<StyleClassId> tenClasses)
    {
        var ctx = new ComponentStyleContext(
            imm, ButtonTarget, PrimaryVariant, isUnstyled: false,
            StyleConditionFlags.Hover | StyleConditionFlags.Focus, StyleBreakpointBucket.Xl, in deepScope);
        _ = ctx.ResolveRoot(in visualDefaults, in localBase, tenClasses[9], out _);
        _ = ctx.ResolveRoot(in visualDefaults, in localBase, tenClasses, out _);
        _ = ctx.ResolveRoot(in visualDefaults, ref localBuckets, tenClasses[9], out _);
        _ = ctx.ResolveRoot(in visualDefaults, ref localBuckets, tenClasses, out _);
        _ = ctx.ResolveActiveStates(in visualDefaults, ref localBuckets, tenClasses, out _);

        var partCtx = new ComponentStyleContext(
            imm, ScopedOnlyTarget, AccentVariant, isUnstyled: false,
            StyleConditionFlags.Hover, StyleBreakpointBucket.Md, in deepScope);
        _ = partCtx.ResolvePart(FillPart, in visualDefaults, in localBase, out _);
        _ = partCtx.ResolvePart(FillPart, in visualDefaults, ref localBuckets, out _);
    }

    [Fact]
    public void A9c_MF8_PortableFrozenAbiAndValueTypeSizesUnchanged()
    {
        Assert.Equal(256, Unsafe.SizeOf<ElementNode>());
        Assert.Equal(32, Unsafe.SizeOf<NodeEffectExt>());
        Assert.Equal(12, Unsafe.SizeOf<NodeLayoutExt>());
        Assert.Equal(8, Unsafe.SizeOf<StyleTargetId>());
        Assert.Equal(80, Unsafe.SizeOf<StyleScopeChain>());
        Assert.Equal(112, Unsafe.SizeOf<ComponentStyleContext>());
        Assert.Equal(552, Unsafe.SizeOf<StyleOverride>());
    }
}
