using Acme.Controls;
using Ravia.Samples.M16.LaneA;
using Ravia.Samples.M16.Shared;
using Xunit;

namespace Ravia.Samples.M16.Tests;

public sealed class LaneAM16StylePerformanceTests
{
    private static readonly StyleTargetId ButtonTarget = M16FakeStyleProviders.ButtonTarget;
    private static readonly StyleScopeId EditorScope = M16FakeStyleProviders.EditorScope;
    private static readonly StyleVariantId PrimaryVariant = M16FakeStyleProviders.PrimaryVariant;
    private static readonly StyleClassId SurfaceClass = M16FakeStyleProviders.SurfaceClass;
    private static readonly StyleClassId PillClass = StyleClassId.FromName("pill");

    private static ImmutableStyleProvider CreateGlassImmutableProvider()
    {
        StyleOverride glassSurface = StyleOverride.Empty
            .WithLiquidGlass(14f, 0.35f, 0.12f, 0.45f)
            .WithInnerShadow(new InnerShadow(0f, 1f, 6f, 0f, ColorToken.FromHexRgba(0xFFFFFF30u)))
            .WithBackground(ColorToken.FromHexRgba(0xFFFFFF20u))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromHexRgba(0xFFFFFF40u));

        StyleOverride buttonBase = StyleOverride.Merge(
            in glassSurface,
            StyleOverride.Empty
                .WithPadding(8f, 16f)
                .WithBorderRadius(Corners.All(12f))
                .WithMinWidth(Dimension.Px(96f))
                .WithMinHeight(Dimension.Px(32f))
                .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary)));

        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.GlassId,
            "Glass",
            1u,
            rules: [
                new(new StyleRuleLookupKey(ButtonTarget), in buttonBase),
                new(new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope), StyleOverride.Empty.WithPadding(4f, 8f)),
                new(new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x3B82F640u))),
                new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.TextTarget), StyleOverride.Empty.WithFontSize(14f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.PanelTarget), in glassSurface),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ToolbarTarget), StyleOverride.Empty.WithGap(8f)),
            ],
            publicClasses: [
                new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in glassSurface),
                new(PillClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBorderRadius(Corners.All(999f))),
            ]);
    }

    [Fact]
    public void A9c_MF7_UpgradedLaneAShowcasePageBenchmarkFallbacksZeroGcAndDispose()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var shellHost = new ComponentHost();
        try
        {
            host.AttachStyleProvider(CreateGlassImmutableProvider());
            var page = new LaneAShowcasePage();
            ComponentId pageId = host.MountRoot(page);
            InteractionSnapshot snap = default;

            // Initial render before running benchmark.
            host.BeginRenderFrame();
            FrameBuilder fb0 = arena.BeginFrame(904f, 470f, 1f, in snap, host);
            host.RenderRoot(ref fb0, pageId);
            host.PruneUnvisitedChildren();
            Assert.False(fb0.Truncated);
            Assert.False(page.LastPerfSnapshot.HasRun);

            // Trigger A9c controls: Red.Transp (501), HighContrast (502), Run 1k Bench (500).
            uint[] a9cClicks = [501u, 502u, 500u, 502u, 501u, 500u];
            foreach (uint key in a9cClicks)
            {
                var click = new UiEvent(UiEventKind.Click, stableKey: key);
                host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, in click);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
                host.RenderRoot(ref fb, pageId);
                host.PruneUnvisitedChildren();
                Assert.True(fb.NodeCount > 15u);
                Assert.False(fb.Truncated);
            }

            LaneAPerfSnapshot perf = page.LastPerfSnapshot;
            Assert.True(perf.HasRun);
            Assert.Equal(2, perf.RunCount);
            Assert.Equal(0L, perf.LastGcBytes);
            Assert.Equal((uint)FrameArena.MaxFxDescriptors, perf.SaturatedFxCount);
            Assert.Equal((uint)FrameArena.MaxInnerShadows, perf.SaturatedInnerShadowCount);
            Assert.False(perf.ReducedTransparencyActive);
            Assert.False(perf.HighContrastActive);

            // Verify existing A9a/A9b triggers remain intact.
            uint[] existingClicks = [100u, 102u, 300u, 301u, 302u, 303u];
            foreach (uint key in existingClicks)
            {
                var click = new UiEvent(UiEventKind.Click, stableKey: key);
                host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, in click);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
                host.RenderRoot(ref fb, pageId);
                host.PruneUnvisitedChildren();
                Assert.False(fb.Truncated);
            }

            // Warmup + 0 B steady-state GC proof for upgraded LaneAShowcasePage.
            for (int w = 0; w < 8; w++)
            {
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
                host.RenderRoot(ref fb, pageId);
                host.PruneUnvisitedChildren();
            }

            long gcBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 64; i++)
            {
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
                host.RenderRoot(ref fb, pageId);
                host.PruneUnvisitedChildren();
            }

            long gcAfter = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, gcAfter - gcBefore);

            // Verify inside M16ShowcaseShell at 960 x 620.
            shellHost.AttachStyleProvider(CreateGlassImmutableProvider());
            var shell = new M16ShowcaseShell(initialTab: 1);
            shell.AttachHost(shellHost);
            ComponentId shellId = shellHost.MountRoot(shell);
            shellHost.BeginRenderFrame();
            FrameBuilder shellFb = arena.BeginFrame(960f, 620f, 1f, in snap, shellHost);
            shellHost.RenderRoot(ref shellFb, shellId);
            shellHost.PruneUnvisitedChildren();
            Assert.False(shellFb.Truncated);

            host.Clear();
            page.Dispose();
            page.Dispose(); // Idempotent double-dispose.
        }
        finally
        {
            host.Clear();
            shellHost.Clear();
        }
    }
}
