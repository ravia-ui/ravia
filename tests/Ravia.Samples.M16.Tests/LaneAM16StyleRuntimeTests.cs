using Acme.Controls;
using Ravia.Samples.M16.LaneA;
using Ravia.Samples.M16.Shared;
using Xunit;

namespace Ravia.Samples.M16.Tests;

public sealed class LaneAM16StyleRuntimeTests
{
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
}
