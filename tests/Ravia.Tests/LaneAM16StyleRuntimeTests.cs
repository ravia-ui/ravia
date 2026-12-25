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
