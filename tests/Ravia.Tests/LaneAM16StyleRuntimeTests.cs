using Acme.Controls;
using Ravia.Samples.M16.LaneA;
using Ravia.Samples.M16.Shared;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Full-suite <c>A9a</c> runtime tests covering <c>M16FakeStyleProviders</c> parity across all 3 systems
/// (<c>A9a-MF1</c>), <c>0 B</c> steady-state GC across lookups, multi-class resolution, <see cref="StyleOverride"/>
/// equality/hashing, and <see cref="LaneAShowcasePage"/> inside <see cref="M16ShowcaseShell"/> (<c>A9a-MF7</c>),
/// and non-test LOC gates (<c>A9a-MF8</c>).
/// </summary>
public sealed class LaneAM16StyleRuntimeTests
{
    private static ImmutableStyleProvider CreateDefaultProvider()
    {
        StyleOverride surface = StyleOverride.Empty.WithBorderWidth(1f).WithBorderRadius(Corners.All(8f));
        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.DefaultId,
            "Default",
            1u,
            rules: [
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), StyleOverride.Empty.WithPadding(8f, 16f).WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Scope: M16FakeStyleProviders.EditorScope), StyleOverride.Empty.WithPadding(6f, 12f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Variant: M16FakeStyleProviders.PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.TextTarget), StyleOverride.Empty.WithFontSize(14f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.PanelTarget), in surface),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ToolbarTarget), StyleOverride.Empty.WithGap(8f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeButtonTarget), StyleOverride.Empty.WithPadding(8f, 16f).WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeMeterTarget), StyleOverride.Empty.WithWidth(Dimension.Px(120f))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeMeterTarget, Part: M16FakeStyleProviders.MeterFillPart), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
            ],
            publicClasses: [
                new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in surface),
            ]);
    }

    private static ImmutableStyleProvider CreateCompactProvider()
    {
        StyleOverride surface = StyleOverride.Empty.WithBorderWidth(0f);
        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.CompactId,
            "Compact",
            1u,
            rules: [
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), StyleOverride.Empty.WithPadding(4f, 8f).WithWidth(Dimension.Px(120f)).WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Scope: M16FakeStyleProviders.EditorScope), StyleOverride.Empty.WithPadding(2f, 6f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Variant: M16FakeStyleProviders.PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.TextTarget), StyleOverride.Empty.WithFontSize(13f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.PanelTarget), in surface),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ToolbarTarget), StyleOverride.Empty.WithGap(4f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeButtonTarget), StyleOverride.Empty.WithPadding(4f, 8f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeMeterTarget), StyleOverride.Empty.WithWidth(Dimension.Px(100f))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeMeterTarget, Part: M16FakeStyleProviders.MeterFillPart), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
            ],
            publicClasses: [
                new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in surface),
            ]);
    }

    [Fact]
    public void A9a_MF1_DefaultAndCompactOracleParityWithM16FakeStyleProviders()
    {
        (IStyleProvider Actual, IStyleProvider Expected)[] pairs =
        [
            (CreateDefaultProvider(), M16FakeStyleProviders.Default),
            (CreateCompactProvider(), M16FakeStyleProviders.Compact),
        ];

        StyleScopeChain noneScope = StyleScopeChain.Empty;
        StyleScopeChain editorScope = StyleScopeChain.Empty.Push(M16FakeStyleProviders.EditorScope);
        StyleOverride px5 = StyleOverride.Empty.WithPaddingX(20f);

        foreach ((IStyleProvider actual, IStyleProvider expected) in pairs)
        {
            StyleOverride[] locals = [StyleOverride.None, StyleOverride.None, px5, px5];
            StyleVariantId[] variants = [StyleVariantId.None, M16FakeStyleProviders.PrimaryVariant, StyleVariantId.None, M16FakeStyleProviders.PrimaryVariant];
            StyleScopeChain[] scopes = [noneScope, noneScope, noneScope, editorScope];

            for (int i = 0; i < 4; i++)
            {
                StyleOverride aRes = new ComponentStyleContext(actual, M16FakeStyleProviders.ButtonTarget, variants[i], false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in scopes[i])
                    .ResolveRoot(StyleOverride.None, in locals[i], StyleClassId.None, out StyleImpact aImp);
                StyleOverride eRes = new ComponentStyleContext(expected, M16FakeStyleProviders.ButtonTarget, variants[i], false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in scopes[i])
                    .ResolveRoot(StyleOverride.None, in locals[i], StyleClassId.None, out StyleImpact eImp);
                Assert.Equal(eRes, aRes);
                Assert.Equal(eImp, aImp);
            }

            StyleOverride aFill = new ComponentStyleContext(actual, M16FakeStyleProviders.AcmeMeterTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope)
                .ResolvePart(M16FakeStyleProviders.MeterFillPart, StyleOverride.None, StyleOverride.None, out StyleImpact aFillImp);
            StyleOverride eFill = new ComponentStyleContext(expected, M16FakeStyleProviders.AcmeMeterTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope)
                .ResolvePart(M16FakeStyleProviders.MeterFillPart, StyleOverride.None, StyleOverride.None, out StyleImpact eFillImp);
            Assert.Equal(eFill, aFill);
            Assert.Equal(eFillImp, aFillImp);
        }
    }

    [Fact]
    public void A9a_MF7_ZeroGcSteadyStateLookupsResolveMultiClassAndLaneAShowcasePage()
    {
        StyleClassId chipClass = StyleClassId.FromName("chip");
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            M16FakeStyleProviders.GlassId,
            "Glass",
            1u,
            rules: [
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), StyleOverride.Empty.WithPadding(8f, 16f).WithBorderWidth(1f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Scope: M16FakeStyleProviders.EditorScope), StyleOverride.Empty.WithPadding(4f, 8f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Variant: M16FakeStyleProviders.PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, State: StyleConditionBucket.Hover), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeMeterTarget, Part: M16FakeStyleProviders.MeterFillPart), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
            ],
            publicClasses: [
                new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBorderRadius(Corners.All(8f))),
                new(chipClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithPaddingX(10f)),
            ]);

        ImmutableStyleProvider compact = CreateCompactProvider();
        StyleScopeChain editor = StyleScopeChain.Empty.Push(M16FakeStyleProviders.EditorScope);
        StyleOverride local = StyleOverride.Empty.WithPaddingX(20f);
        StyleOverride altLocal = M16FakeStyleProviders.PaddingX(20f);
        StyleRuleLookupKey hitKey = new(M16FakeStyleProviders.ButtonTarget, State: StyleConditionBucket.Hover);
        StyleRuleLookupKey missKey = new(StyleTargetId.ForQualified("Missing/Control"), State: StyleConditionBucket.Active, Breakpoint: StyleBreakpointBucket.Lg);
        StyleClassId[] multiClassArr = [M16FakeStyleProviders.SurfaceClass, chipClass];

        // 1. Warmup + 0 B GC for ImmutableStyleProvider, ComponentStyleContext, StyleOverride, and StyleImpactClassifier.
        for (int w = 0; w < 8; w++)
        {
            RunHotRuntimeOps(provider, compact, in editor, in local, in altLocal, in hitKey, in missKey, multiClassArr);
        }

        long beforeRuntime = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            RunHotRuntimeOps(provider, compact, in editor, in local, in altLocal, in hitKey, in missKey, multiClassArr);
        }

        long afterRuntime = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, afterRuntime - beforeRuntime);

        // 2. Mount LaneAShowcasePage inside M16ShowcaseShell (tab 1) and verify interactive clicks + 0 B GC steady-state page render.
        using var arena = new FrameArena();
        var shellHost = new ComponentHost();
        shellHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var shell = new M16ShowcaseShell(initialTab: 1);
        shell.AttachHost(shellHost);
        ComponentId shellId = shellHost.MountRoot(shell);
        InteractionSnapshot snap = default;

        shellHost.BeginRenderFrame();
        FrameBuilder shellFb = arena.BeginFrame(960f, 620f, 1f, in snap, shellHost);
        shellHost.RenderRoot(ref shellFb, shellId);
        shellHost.PruneUnvisitedChildren();
        Assert.True(shellFb.NodeCount > 10u);
        Assert.False(shellFb.Truncated);

        // Direct LaneAShowcasePage steady-state 0 B GC verification inside the 904 x 470 content rect.
        var pageHost = new ComponentHost();
        pageHost.AttachStyleProvider(provider);
        var page = new LaneAShowcasePage();
        ComponentId pageId = pageHost.MountRoot(page);

        for (int w = 0; w < 8; w++)
        {
            pageHost.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, pageHost);
            pageHost.RenderRoot(ref fb, pageId);
            pageHost.PruneUnvisitedChildren();
            Assert.False(fb.Truncated);
        }

        long beforePage = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            pageHost.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, pageHost);
            pageHost.RenderRoot(ref fb, pageId);
            pageHost.PruneUnvisitedChildren();
        }

        long afterPage = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, afterPage - beforePage);

        // Exercise interactive provider & condition toggles on LaneAShowcasePage (0 remounts, clean render after each).
        var nonClick = new UiEvent(UiEventKind.Focus, stableKey: 100u);
        pageHost.DispatchEvent(pageId, ElementNode.SimpleEventSlot, in nonClick);
        Assert.Equal(1, page.SelectedProviderIndex);

        uint[] clicks = [100u, 102u, 103u, 200u, 201u, 101u];
        foreach (uint key in clicks)
        {
            var click = new UiEvent(UiEventKind.Click, stableKey: key);
            pageHost.DispatchEvent(pageId, ElementNode.SimpleEventSlot, in click);
            pageHost.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, pageHost);
            pageHost.RenderRoot(ref fb, pageId);
            pageHost.PruneUnvisitedChildren();
            Assert.True(fb.NodeCount > 10u);
            Assert.False(fb.Truncated);
        }

        Assert.Equal(1, page.SelectedProviderIndex);
        Assert.True(page.SimulateHover);
        Assert.True(page.SimulateFocus);

        pageHost.Clear();
        shellHost.Clear();
    }

    private static void RunHotRuntimeOps(
        ImmutableStyleProvider provider,
        ImmutableStyleProvider compact,
        in StyleScopeChain editor,
        in StyleOverride local,
        in StyleOverride altLocal,
        in StyleRuleLookupKey hitKey,
        in StyleRuleLookupKey missKey,
        ReadOnlySpan<StyleClassId> multiClasses)
    {
        StyleOverride acc = StyleOverride.None;
        StyleImpact imp = StyleImpact.None;
        _ = provider.HasTarget(M16FakeStyleProviders.ButtonTarget);
        _ = provider.HasTarget(missKey.Target);
        _ = provider.HasPublicClass(M16FakeStyleProviders.SurfaceClass);
        _ = provider.TryApplyRule(in hitKey, ref acc, ref imp);
        _ = provider.TryApplyRule(in missKey, ref acc, ref imp);
        _ = provider.TryApplyPublicClass(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, ref acc, ref imp);

        var ctx = new ComponentStyleContext(
            provider, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant,
            isUnstyled: false, StyleConditionFlags.Hover | StyleConditionFlags.Focus, StyleBreakpointBucket.Md, in editor);
        StyleOverride r1 = ctx.ResolveRoot(StyleOverride.None, in local, M16FakeStyleProviders.SurfaceClass, out _);
        StyleOverride r2 = ctx.ResolveRoot(StyleOverride.None, in local, multiClasses, out _);
        StyleOverride p1 = ctx.ResolvePart(M16FakeStyleProviders.MeterFillPart, StyleOverride.None, StyleOverride.None, out _);

        StyleOverride merged = StyleOverride.Merge(in r1, in local);
        _ = local.Equals(altLocal);
        _ = local.GetHashCode();
        _ = merged.Equals(r2);
        _ = StyleImpactClassifier.Classify(in r2);
        _ = StyleImpactClassifier.Classify(in p1);
        _ = StyleImpactClassifier.ClassifyProviderSwitch(provider, compact);
    }

    [Fact]
    public void A9a_MF8_TouchedNonTestFilesStayWithinLocLimits()
    {
        string repoRoot = FindRepoRoot();
        (string Path, int MaxLoc)[] files =
        [
            ("src/Ravia/Primitives/StyleOverride.M16.cs", 1000),
            ("src/Ravia/Primitives/StyleOverride.cs", 965),
            ("src/Ravia/Styling/ImmutableStyleProvider.cs", 1000),
            ("src/Ravia/Styling/StyleResolver.cs", 1000),
            ("src/Ravia/Styling/ComponentStyleContext.cs", 580),
            ("samples/Ravia.Samples.M16/LaneA/LaneAShowcasePage.cs", 1000),
        ];

        foreach ((string rel, int maxLoc) in files)
        {
            string full = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), $"Expected A9a file '{rel}' to exist.");
            int loc = File.ReadLines(full).Count();
            Assert.True(loc <= maxLoc, $"File '{rel}' has {loc} lines (max allowed: {maxLoc}).");
        }
    }

    [Fact]
    public void A9a_TextOverflowSwitch_ChangesNativeMeasuredLayoutAndClassifiesLayoutImpact()
    {
        // Proves why TextEllipsis & TextOverflow MUST classify as Layout | Paint:
        // constrained TextNoWrap text changes its native Taffy-computed width when switching Clip -> Ellipsis / Fade.
        static float MeasureTextWidth(StyleOverride patch)
        {
            using var arena = new FrameArena();
            using var gpu = new Ravia.Gpu.RaviaGpuContext();
            InteractionSnapshot snap = default;
            FrameBuilder fb = arena.BeginFrame(200f, 100f, 1f, in snap);

            Style rowStyle = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Px(80f),
                Height = Dimension.Px(40f),
            };
            _ = fb.OpenRow(in rowStyle);

            Style textStyle = Style.Default with
            {
                FontSize = 14f,
                Flags = StyleFlags.TextNoWrap,
            };
            patch.ApplyTo(ref textStyle);
            uint textIdx = fb.Text(in textStyle, "A very long non-wrapping text string that overflows 80pt"u8);
            fb.ApplyStyleChannels(textIdx, in patch);
            fb.CloseRow();

            gpu.ComputeLayout(arena);
            return arena.ActiveLayoutBoxes[(int)textIdx].Width;
        }

        StyleOverride clipPatch = StyleOverride.Empty.WithTextOverflow(TextOverflow.Default);
        StyleOverride ellipsisPatch = StyleOverride.Empty.WithTextEllipsis(true);
        StyleOverride fadePatch = StyleOverride.Empty.WithTextOverflow(TextOverflow.Fade);

        float clipWidth = MeasureTextWidth(clipPatch);
        float ellipsisWidth = MeasureTextWidth(ellipsisPatch);
        float fadeWidth = MeasureTextWidth(fadePatch);

        Assert.True(clipWidth > 80f, $"Expected unconstrained Clip text width > 80pt, got {clipWidth}.");
        Assert.True(ellipsisWidth <= 80.5f, $"Expected Ellipsis text width clamped <= 80pt, got {ellipsisWidth}.");
        Assert.True(fadeWidth <= 80.5f, $"Expected Fade text width clamped <= 80pt, got {fadeWidth}.");

        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, StyleImpactClassifier.Classify(in clipPatch));
        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, StyleImpactClassifier.Classify(in ellipsisPatch));
        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, StyleImpactClassifier.Classify(in fadePatch));
    }

    [Fact]
    public void M3_MultiPublicClassResolvesInStylesheetDeclarationOrderIncludingOverflowWithZeroGc()
    {
        // Declare 10 public classes in stylesheet order (c0..c9); c9 sets BorderWidth=10 and must win over c0..c8
        // regardless of attribute order passed to ResolveRoot (both <= 8 stack path and > 8 overflow path, 0 B GC).
        var classIds = new StyleClassId[10];
        var entries = new StylePublicClassEntry[10];
        for (int i = 0; i < 10; i++)
        {
            classIds[i] = StyleClassId.FromName($"cls_{i}");
            entries[i] = new StylePublicClassEntry(
                classIds[i],
                StyleConditionBucket.Base,
                StyleBreakpointBucket.None,
                StyleOverride.Empty.WithBorderWidth(i + 1f));
        }

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules: ReadOnlySpan<StyleRuleEntry>.Empty,
            publicClasses: entries);

        var ctx = new ComponentStyleContext(
            provider,
            StyleTargetId.None,
            StyleVariantId.None,
            isUnstyled: false,
            StyleConditionFlags.None,
            StyleBreakpointBucket.None,
            StyleScopeChain.Empty);

        // Reversed attribute order (2 classes): [c9, c0] -> c9 (declared later) still wins!
        StyleClassId[] reversedPair = [classIds[9], classIds[0]];
        StyleOverride resolvedPair = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)reversedPair, out _);
        Assert.Equal(10f, resolvedPair.Values.BorderWidth);

        // Reversed attribute order (>8 overflow path, 10 classes): [c9..c0] -> c9 still wins with 0 B GC!
        StyleClassId[] reversedTen = [classIds[9], classIds[8], classIds[7], classIds[6], classIds[5], classIds[4], classIds[3], classIds[2], classIds[1], classIds[0]];
        for (int w = 0; w < 4; w++)
        {
            _ = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)reversedTen, out _);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        StyleOverride resolvedTen = StyleOverride.None;
        for (int i = 0; i < 32; i++)
        {
            resolvedTen = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)reversedTen, out _);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(10f, resolvedTen.Values.BorderWidth);

        // EffectiveStyleInspector agrees on reversed attribute order too!
        Diagnostics.DiagnosticsEffectiveStyleInspection inspected = Diagnostics.EffectiveStyleInspector.Inspect(new Diagnostics.EffectiveStyleInspectionRequest
        {
            Provider = provider,
            PublicClasses = reversedPair,
        });
        Assert.True(inspected.TryGetProperty("border-width", out Diagnostics.DiagnosticsStylePropertyEntry? bw));
        Assert.Equal("10px", bw!.EffectiveValue);
    }

    [Fact]
    public void M6_ProviderSwitchReorderingPublicClassesInvalidatesAndFlipsWinner()
    {
        StyleClassId surface = StyleClassId.FromName("surface");
        StyleClassId accent = StyleClassId.FromName("accent");
        ColorToken surfaceBg = ColorToken.FromHexRgba(0x112233FFu);
        ColorToken accentBg = ColorToken.FromHexRgba(0x445566FFu);
        ColorToken hoverBg = ColorToken.FromHexRgba(0x778899FFu);

        ImmutableStyleProvider provSurfaceThenAccent = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules: ReadOnlySpan<StyleRuleEntry>.Empty,
            publicClasses:
            [
                new StylePublicClassEntry(surface, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(surfaceBg)),
                new StylePublicClassEntry(surface, StyleConditionBucket.Hover, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(hoverBg)),
                new StylePublicClassEntry(accent, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(accentBg)),
            ]);

        // Same relative class order (.surface before .accent), only interleaved buckets -> StyleImpact.None!
        ImmutableStyleProvider provSameOrderInterleaved = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            2u,
            rules: ReadOnlySpan<StyleRuleEntry>.Empty,
            publicClasses:
            [
                new StylePublicClassEntry(surface, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(surfaceBg)),
                new StylePublicClassEntry(accent, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(accentBg)),
                new StylePublicClassEntry(surface, StyleConditionBucket.Hover, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(hoverBg)),
            ]);

        // Reversed class declaration order (.accent before .surface) -> MUST classify as non-None and flip winner!
        ImmutableStyleProvider provAccentThenSurface = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            3u,
            rules: ReadOnlySpan<StyleRuleEntry>.Empty,
            publicClasses:
            [
                new StylePublicClassEntry(accent, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(accentBg)),
                new StylePublicClassEntry(surface, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(surfaceBg)),
                new StylePublicClassEntry(surface, StyleConditionBucket.Hover, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(hoverBg)),
            ]);

        Assert.Equal(StyleImpact.None, StyleImpactClassifier.ClassifyProviderSwitch(provSurfaceThenAccent, provSameOrderInterleaved));
        Assert.NotEqual(StyleImpact.None, StyleImpactClassifier.ClassifyProviderSwitch(provSurfaceThenAccent, provAccentThenSurface));

        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(provSurfaceThenAccent);
        var root = new DualClassRootComponent(surface, accent);
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot emptyInput = default;
        RenderOnce(host, arena, rootId, in emptyInput);
        Assert.Equal(accentBg, root.LastBackground);
        Assert.Equal(1, root.RenderCount);

        // Switching to reversed declaration order MUST invalidate and flip winning background to surfaceBg!
        StyleImpact impact = host.SwitchStyleProvider(provAccentThenSurface);
        Assert.NotEqual(StyleImpact.None, impact);
        Assert.True(host.HasDirtyComponents);
        RenderOnce(host, arena, rootId, in emptyInput);
        Assert.Equal(surfaceBg, root.LastBackground);
        Assert.Equal(2, root.RenderCount);
    }

    [Fact]
    public void M7_PerSubtreeRtlRuleAndClassSelectionInvalidatesMemoizedChildrenWithZeroGc()
    {
        StyleTargetId boxTarget = PrimitiveStyleTargets.Box;
        StyleClassId chipClass = StyleClassId.FromName("chip");

        var baseRuleKey = new StyleRuleLookupKey(boxTarget);
        StyleOverride ltrRulePatch = StyleOverride.Empty.WithPaddingLeft(16f);
        StyleOverride rtlRulePatch = StyleOverride.Empty.WithPaddingRight(16f);
        StyleOverride ltrClassPatch = StyleOverride.Empty.WithMarginLeft(12f);
        StyleOverride rtlClassPatch = StyleOverride.Empty.WithMarginRight(12f);

        ImmutableStyleProvider dirProvider = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules: [new StyleRuleEntry(baseRuleKey, in ltrRulePatch)],
            publicClasses: [new StylePublicClassEntry(chipClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in ltrClassPatch)],
            rtlRuleOverrides: [new StyleRuleEntry(baseRuleKey, in rtlRulePatch)],
            rtlPublicClassOverrides: [new StylePublicClassEntry(chipClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in rtlClassPatch)]);

        ImmutableStyleProvider ltrOnlyProvider = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            2u,
            rules: [new StyleRuleEntry(baseRuleKey, in ltrRulePatch)],
            publicClasses: [new StylePublicClassEntry(chipClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in ltrClassPatch)]);

        Assert.True(dirProvider.HasDirectionalRules);
        Assert.False(ltrOnlyProvider.HasDirectionalRules);
        Assert.NotEqual(StyleImpact.None, StyleImpactClassifier.ClassifyProviderSwitch(ltrOnlyProvider, dirProvider));

        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(dirProvider);
        var root = new DirectionalMemoParentComponent(chipClass);
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot emptyInput = default;

        // Frame 1: LTR subtree -> padding-left: 16, margin-left: 12.
        RenderOnce(host, arena, rootId, in emptyInput);
        Assert.Equal(1, root.Child.RenderCount);
        Assert.Equal(16f, root.Child.LastPaddingLeft);
        Assert.Equal(0f, root.Child.LastPaddingRight);
        Assert.Equal(12f, root.Child.LastMarginLeft);
        Assert.Equal(0f, root.Child.LastMarginRight);

        // Frame 2: Flip parent PushDirection to RTL -> memoized child MUST re-render and pick up RTL overrides!
        root.SetUseRtl(true);
        RenderOnce(host, arena, rootId, in emptyInput);
        Assert.Equal(2, root.Child.RenderCount);
        Assert.Equal(0f, root.Child.LastPaddingLeft);
        Assert.Equal(16f, root.Child.LastPaddingRight);
        Assert.Equal(0f, root.Child.LastMarginLeft);
        Assert.Equal(12f, root.Child.LastMarginRight);

        // Steady-state 0 B GC check on RTL resolution!
        var rtlCtx = new ComponentStyleContext(dirProvider, boxTarget, StyleVariantId.None, false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty, isRtl: true);
        for (int w = 0; w < 4; w++)
        {
            _ = rtlCtx.ResolveRoot(StyleOverride.None, StyleOverride.None, chipClass);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        StyleOverride resolved = StyleOverride.None;
        for (int i = 0; i < 32; i++)
        {
            resolved = rtlCtx.ResolveRoot(StyleOverride.None, StyleOverride.None, chipClass);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(16f, resolved.Values.Padding.Right);
        Assert.Equal(12f, resolved.Values.Margin.Right);

        // EffectiveStyleInspector agrees when IsRtl: true!
        Diagnostics.DiagnosticsEffectiveStyleInspection inspected = Diagnostics.EffectiveStyleInspector.Inspect(new Diagnostics.EffectiveStyleInspectionRequest
        {
            Provider = dirProvider,
            Target = boxTarget,
            PublicClasses = [chipClass],
            IsRtl = true,
        });
        Assert.True(inspected.TryGetProperty("padding-right", out Diagnostics.DiagnosticsStylePropertyEntry? pr));
        Assert.Equal("16px", pr!.EffectiveValue);
        Assert.True(inspected.TryGetProperty("margin-right", out Diagnostics.DiagnosticsStylePropertyEntry? mr));
        Assert.Equal("12px", mr!.EffectiveValue);
    }

    [Fact]
    public void M8_ControlPartWithPartConditionsPreservesIsRtl()
    {
        StyleTargetId sliderTarget = StyleTargetId.ForQualified("Ravia.Controls/Slider");
        StylePartId trackPart = StylePartId.FromName("track");
        var trackBaseKey = new StyleRuleLookupKey(sliderTarget, trackPart);
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules: [new StyleRuleEntry(trackBaseKey, StyleOverride.Empty.WithPaddingLeft(14f))],
            rtlRuleOverrides: [new StyleRuleEntry(trackBaseKey, StyleOverride.Empty.WithPaddingRight(14f))]);

        var rootCtx = new ComponentStyleContext(
            provider,
            sliderTarget,
            StyleVariantId.None,
            isUnstyled: false,
            StyleConditionFlags.None,
            StyleBreakpointBucket.None,
            StyleScopeChain.Empty,
            isRtl: true);
        ComponentStyleContext partCtx = Controls.ControlRootStyleHelper.WithPartConditions(in rootCtx, StyleConditionFlags.Hover);
        Assert.True(partCtx.IsRtl);

        StyleOverride resolved = partCtx.ResolvePart(trackPart, StyleOverride.None, StyleOverride.None);
        Assert.Equal(0f, resolved.Values.Padding.Left);
        Assert.Equal(14f, resolved.Values.Padding.Right);
    }

    [Fact]
    public void L13_WrapperStyleProviderExposingDeclarationOrderMatchesStylesheetOrderWithZeroGc()
    {
        StyleClassId first = StyleClassId.FromName("surface");
        StyleClassId second = StyleClassId.FromName("accent");
        ColorToken firstBg = ColorToken.FromHexRgba(0x112233FFu);
        ColorToken secondBg = ColorToken.FromHexRgba(0x445566FFu);

        ImmutableStyleProvider inner = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules: ReadOnlySpan<StyleRuleEntry>.Empty,
            publicClasses:
            [
                new StylePublicClassEntry(first, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(firstBg)),
                new StylePublicClassEntry(second, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(secondBg)),
            ]);
        IStyleProvider wrapper = new ForwardingStyleProviderWrapper(inner);

        var ctx = new ComponentStyleContext(
            wrapper,
            StyleTargetId.None,
            StyleVariantId.None,
            isUnstyled: false,
            StyleConditionFlags.None,
            StyleBreakpointBucket.None,
            StyleScopeChain.Empty);

        // Pass reversed attribute order [second, first] -> stylesheet second (`accent`) MUST still win!
        StyleClassId[] reversed = [second, first];
        for (int w = 0; w < 4; w++)
        {
            _ = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)reversed, out _);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)reversed, out _);
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(secondBg, resolved.Values.Background);

        // StyleResolver and EffectiveStyleInspector agree via IStyleProvider.TryGetPublicClassDeclarationOrder!
        StyleResolutionTrace trace = StyleResolver.TraceRoot(in ctx, StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)reversed);
        Assert.Equal(secondBg, trace.Resolved.Values.Background);

        Diagnostics.DiagnosticsEffectiveStyleInspection inspected = Diagnostics.EffectiveStyleInspector.Inspect(new Diagnostics.EffectiveStyleInspectionRequest
        {
            Provider = wrapper,
            PublicClasses = reversed,
        });
        Assert.True(inspected.TryGetProperty("background", out Diagnostics.DiagnosticsStylePropertyEntry? bgProp));
        Assert.Equal("#445566", bgProp!.EffectiveValue);
    }

    private sealed class ForwardingStyleProviderWrapper(ImmutableStyleProvider inner) : IStyleProvider
    {
        public DesignSystemId Id => inner.Id;
        public string Name => inner.Name;
        public uint Version => inner.Version;
        public bool HasTarget(StyleTargetId target) => inner.HasTarget(target);
        public bool HasPublicClass(StyleClassId classId) => inner.HasPublicClass(classId);
        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact) =>
            inner.TryApplyRule(in key, ref target, ref impact);
        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact) =>
            inner.TryApplyPublicClass(classId, state, breakpoint, ref target, ref impact);
        public bool TryGetPublicClassDeclarationOrder(StyleClassId classId, out int declarationOrder) =>
            inner.TryGetPublicClassDeclarationOrder(classId, out declarationOrder);
    }

    [Fact]
    public void L16_CustomProviderOverflowNinePlusClassesHandlesTiesNegativesAndIntMaxValueWithZeroGc()
    {
        // 10 distinct classes (>8 overflow path) + duplicate, negative rank, equal-rank tie, int.MaxValue rank, and unordered fallback!
        var cNeg = StyleClassId.FromName("l16-neg");
        var cTieA = StyleClassId.FromName("l16-tie-a");
        var cTieB = StyleClassId.FromName("l16-tie-b");
        var cMid1 = StyleClassId.FromName("l16-mid-1");
        var cMid2 = StyleClassId.FromName("l16-mid-2");
        var cMid3 = StyleClassId.FromName("l16-mid-3");
        var cMid4 = StyleClassId.FromName("l16-mid-4");
        var cMid5 = StyleClassId.FromName("l16-mid-5");
        var cMax = StyleClassId.FromName("l16-max");
        var cUnord = StyleClassId.FromName("l16-unord");

        var ranks = new Dictionary<StyleClassId, int>
        {
            [cNeg] = -10,
            [cTieA] = 0,
            [cTieB] = 0,
            [cMid1] = 1,
            [cMid2] = 2,
            [cMid3] = 3,
            [cMid4] = 4,
            [cMid5] = 5,
            [cMax] = int.MaxValue,
        };
        var patches = new Dictionary<StyleClassId, StyleOverride>
        {
            [cNeg] = StyleOverride.Empty.WithPaddingTop(11f),
            [cTieA] = StyleOverride.Empty.WithPaddingLeft(4f),
            [cTieB] = StyleOverride.Empty.WithPaddingLeft(9f),
            [cMid1] = StyleOverride.Empty.WithPaddingRight(1f),
            [cMid2] = StyleOverride.Empty.WithPaddingRight(2f),
            [cMid3] = StyleOverride.Empty.WithPaddingRight(3f),
            [cMid4] = StyleOverride.Empty.WithPaddingRight(4f),
            [cMid5] = StyleOverride.Empty.WithPaddingRight(5f),
            [cMax] = StyleOverride.Empty.WithPaddingBottom(20f).WithBorderWidth(2f),
            [cUnord] = StyleOverride.Empty.WithBorderWidth(6f),
        };
        IStyleProvider custom = new CustomRankedStyleProvider(ranks, patches);

        // Pass cUnord BEFORE cMax and cTieA BEFORE cTieB, with duplicate cTieA at the end:
        // Expected order: cNeg(-10) -> cTieA(0, idx 1) -> cTieB(0, idx 2) -> cMid1..5(1..5) -> cMax(int.MaxValue) -> cUnord(unordered).
        StyleClassId[] input = [cUnord, cTieA, cTieB, cMax, cMid5, cMid4, cMid3, cMid2, cMid1, cNeg, cTieA];
        var ctx = new ComponentStyleContext(
            custom,
            StyleTargetId.None,
            StyleVariantId.None,
            isUnstyled: false,
            StyleConditionFlags.None,
            StyleBreakpointBucket.None,
            StyleScopeChain.Empty);

        for (int w = 0; w < 4; w++)
        {
            _ = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)input, out _);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)input, out _);
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);

        Assert.Equal(11f, resolved.Values.Padding.Top);     // cNeg (-10) applied!
        Assert.Equal(9f, resolved.Values.Padding.Left);     // cTieB (rank 0, later attr index) beat cTieA (rank 0), duplicate cTieA ignored!
        Assert.Equal(5f, resolved.Values.Padding.Right);    // cMid5 (rank 5) beat cMid1..4!
        Assert.Equal(20f, resolved.Values.Padding.Bottom);  // cMax (int.MaxValue) applied!
        Assert.Equal(6f, resolved.Values.BorderWidth);      // cUnord sorted AFTER cMax (int.MaxValue)!

        // StyleResolver.TraceRoot agrees identically on the same >8 custom provider input.
        StyleResolutionTrace trace = StyleResolver.TraceRoot(in ctx, StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)input);
        Assert.Equal(11f, trace.Resolved.Values.Padding.Top);
        Assert.Equal(9f, trace.Resolved.Values.Padding.Left);
        Assert.Equal(5f, trace.Resolved.Values.Padding.Right);
        Assert.Equal(20f, trace.Resolved.Values.Padding.Bottom);
        Assert.Equal(6f, trace.Resolved.Values.BorderWidth);
    }

    private sealed class CustomRankedStyleProvider(
        Dictionary<StyleClassId, int> ranks,
        Dictionary<StyleClassId, StyleOverride> patches) : IStyleProvider
    {
        public DesignSystemId Id => DesignSystemId.Default;
        public string Name => "CustomRanked";
        public uint Version => 1u;
        public bool HasTarget(StyleTargetId target) => false;
        public bool HasPublicClass(StyleClassId classId) => patches.ContainsKey(classId);
        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact) => false;

        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact)
        {
            if (state != StyleConditionBucket.Base || breakpoint != StyleBreakpointBucket.None || !patches.TryGetValue(classId, out StyleOverride patch))
            {
                return false;
            }

            target = StyleOverride.Merge(in target, in patch);
            impact |= StyleImpact.Layout;
            return true;
        }

        public bool TryGetPublicClassDeclarationOrder(StyleClassId classId, out int declarationOrder) =>
            ranks.TryGetValue(classId, out declarationOrder);
    }

    private static void RenderOnce(ComponentHost host, FrameArena arena, ComponentId rootId, in InteractionSnapshot input)
    {
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(400f, 300f, 1f, in input, host);
        host.RenderRoot(ref fb, rootId);
        host.PruneUnvisitedChildren();
    }

    private sealed class DualClassRootComponent(StyleClassId first, StyleClassId second) : RaviaComponent
    {
        public ColorToken LastBackground { get; private set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            ReadOnlySpan<StyleClassId> classes = [first, second];
            ComponentStyleContext ctx = b.GetComponentStyle(StyleTargetId.None);
            StyleOverride ov = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, classes, out _);
            Style s = Style.Default;
            ov.ApplyTo(ref s);
            LastBackground = s.Background;
            _ = b.OpenBox(in s);
            b.CloseBox();
        }
    }

    private sealed class DirectionalMemoParentComponent(StyleClassId chipClass) : RaviaComponent
    {
        private bool _useRtl;
        public DirectionalMemoChildComponent Child { get; } = new(chipClass);

        public void SetUseRtl(bool useRtl)
        {
            _useRtl = useRtl;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default);
            using (b.PushDirection(_useRtl ? TextDirection.Rtl : TextDirection.Ltr))
            {
                if (!b.TryGetChild(Id, 1u, 1u, out DirectionalMemoChildComponent? c, out ComponentId cid))
                {
                    c = Child;
                    cid = b.MountChild(Id, 1u, 1u, c);
                }

                // Pass paramsChanged: false so child ONLY re-renders via ReadsDirection invalidation!
                b.RenderChild(c, cid, paramsChanged: false);
            }

            b.CloseCol();
        }
    }

    private sealed class DirectionalMemoChildComponent(StyleClassId chipClass) : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public float LastPaddingLeft { get; private set; }
        public float LastPaddingRight { get; private set; }
        public float LastMarginLeft { get; private set; }
        public float LastMarginRight { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            ComponentStyleContext ctx = b.GetComponentStyle(PrimitiveStyleTargets.Box);
            StyleOverride ov = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, chipClass);
            Style s = Style.Default;
            ov.ApplyTo(ref s);
            LastPaddingLeft = s.Padding.Left;
            LastPaddingRight = s.Padding.Right;
            LastMarginLeft = s.Margin.Left;
            LastMarginRight = s.Margin.Right;
            _ = b.OpenBox(in s);
            b.CloseBox();
        }
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }
}
