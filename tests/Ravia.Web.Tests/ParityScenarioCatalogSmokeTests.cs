using Ravia.Navigation;
using Ravia.Samples.M7d.Web.Parity;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Headless smoke, accessibility (<c>&lt;Image&gt;</c>/<c>&lt;SvgImage&gt;</c> <c>aria-label</c>),
/// <see cref="RaviaWebGpuHost.CopyLabeledLayoutBoxes"/>, and <c>0 B</c> steady-state GC coverage
/// for all 7 <c>M12p</c>/<c>M13</c> parity scenarios across <see cref="RaviaWebHost"/> and <see cref="RaviaWebGpuHost"/>.
/// </summary>
[Collection("WebZeroGc")]
public sealed class ParityScenarioCatalogSmokeTests
{
    public static TheoryData<string> ScenarioSlugs()
    {
        var data = new TheoryData<string>();
        foreach (ParityScenarioDefinition def in ParityScenarioCatalog.All)
        {
            data.Add(def.Slug);
        }

        return data;
    }

    [Fact]
    public void Catalog_ExposesAllSevenCanonicalSlugs_AndRejectsUnknown()
    {
        Assert.Equal(7, ParityScenarioCatalog.All.Count);
        string[] expected =
        [
            "layout-flex-grid",
            "typography-icons-media",
            "clip-effects-theme",
            "scroll-virtualize",
            "nav-input-overlays",
            "controls-rich",
            "visual-fx-glass-light",
        ];

        for (int i = 0; i < expected.Length; i++)
        {
            Assert.True(ParityScenarioCatalog.TryGet(expected[i], out ParityScenarioDefinition? def));
            Assert.NotNull(def);
            Assert.True(ParityScenarioCatalog.TryCreateScenario(expected[i], out RaviaComponent? comp));
            Assert.IsAssignableFrom<IParityScenarioComponent>(comp);
        }

        Assert.False(ParityScenarioCatalog.TryGet("bogus-scenario", out _));
        Assert.False(ParityScenarioCatalog.TryCreateScenario(null, out _));
    }

    [Theory]
    [MemberData(nameof(ScenarioSlugs))]
    public async Task ParityScenario_RendersOnHtmlAndWebGpu_WithUniqueLandmarksAndZeroGc(string slug)
    {
        Assert.True(ParityScenarioCatalog.TryGet(slug, out ParityScenarioDefinition? def));
        Assert.NotNull(def);

        var routes = new RouteRegistry();
        routes.Map("/", static _ => new DummyRouteView());
        routes.Map("/docs", static _ => new DummyRouteView());
        routes.Map("/settings", static _ => new DummyRouteView());

        var domBackend = new InMemoryWebDomBackend();
        using var htmlHost = new RaviaWebHost(domBackend, navigationController: new NavigationController(routes, "/"));
        htmlHost.UpdateViewport(def!.DefaultWidth, def.DefaultHeight, 1f);
        RaviaComponent htmlComp = def.Factory();
        ComponentId htmlRootId = htmlHost.MountRoot(htmlComp, "parity-root");

        var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend, navigationController: new NavigationController(routes, "/"));
        Assert.True(await gpuHost.InitializeAsync("parity-canvas", def.DefaultWidth, def.DefaultHeight, 2f));
        RaviaComponent gpuComp = def.Factory();
        ComponentId gpuRootId = gpuHost.MountRoot(gpuComp);

        // Verify parity landmarks exist on WebGPU and contain no duplicate p:* labels.
        WebGpuLabeledLayoutBox[] boxes = new WebGpuLabeledLayoutBox[128];
        int written = gpuHost.CopyLabeledLayoutBoxes(boxes, out int totalCount);
        Assert.True(totalCount >= 2, $"Scenario '{slug}' expected at least 2 labeled nodes, found {totalCount}.");
        Assert.Equal(Math.Min(boxes.Length, totalCount), written);
        Assert.True(gpuHost.InstanceCount > 0, $"Scenario '{slug}' emitted 0 WebGPU instances.");

        var seenParityLabels = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < written; i++)
        {
            if (boxes[i].Label.StartsWith("p:", StringComparison.Ordinal))
            {
                Assert.True(
                    seenParityLabels.Add(boxes[i].Label),
                    $"Duplicate WebGPU parity landmark '{boxes[i].Label}' in scenario '{slug}'.");
            }
        }

        Assert.Contains("p:root", seenParityLabels);
        Assert.Equal(
            ((IParityScenarioComponent)htmlComp).GetParityStateSummary(),
            ((IParityScenarioComponent)gpuComp).GetParityStateSummary());

        // Steady-state 0 B GC verification on both HTML and WebGPU hosts.
        for (int i = 0; i < 2; i++)
        {
            htmlHost.Components.MarkComponentDirty(htmlRootId);
            _ = htmlHost.RenderFrame();
            gpuHost.Components.MarkComponentDirty(gpuRootId);
            _ = gpuHost.RenderFrame();
        }

        uint htmlFrameBefore = htmlHost.Components.CurrentFrame;
        long htmlBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            htmlHost.Components.MarkComponentDirty(htmlRootId);
            _ = htmlHost.RenderFrame();
        }

        long htmlGc = GC.GetAllocatedBytesForCurrentThread() - htmlBefore;
        Assert.Equal(5u, htmlHost.Components.CurrentFrame - htmlFrameBefore);
        Assert.Equal(0L, htmlGc);

        int gpuFrames = 0;
        long gpuBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            gpuHost.Components.MarkComponentDirty(gpuRootId);
            if (gpuHost.RenderFrame())
            {
                gpuFrames++;
            }
        }

        long gpuGc = GC.GetAllocatedBytesForCurrentThread() - gpuBefore;
        Assert.Equal(5, gpuFrames);
        Assert.Equal(0L, gpuGc);
    }

    [Fact]
    public void ImageAndSvgImage_EmitAriaLabelIndependentlyAlongsideAlt_OnRaviaWeb()
    {
        var domBackend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(domBackend);
        host.UpdateViewport(600f, 640f, 1f);
        host.MountRoot<ParityTypographyIconsMediaScenario>("parity-root");

        string html = domBackend.RenderHtmlSnapshot();
        Assert.Contains("alt=\"Synthetic gradient photo\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"p:image-crop\"", html, StringComparison.Ordinal);
        Assert.Contains("clip-path:inset(", html, StringComparison.Ordinal);
        Assert.Contains("alt=\"Vector badge\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"p:svg-badge\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void RaviaWebHost_SetsHtmlFallbackOnFrameBuilder_SoFxSuppressesRafTicks()
    {
        var domBackend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(domBackend);
        host.UpdateViewport(400f, 300f, 1f);
        var probe = new HtmlFallbackProbeComponent();
        host.MountRoot(probe, "probe-root");

        Assert.True(probe.ObservedHtmlFallback);
    }

    [Fact]
    public async Task ParityScenarios_InteractiveCallbacks_UpdateStateIdentically()
    {
        // Exercise button/interaction handlers in scenarios 1, 2, 4, 5, 6 so coverage stays >= 90%.
        var routes = new RouteRegistry();
        routes.Map("/", static _ => new DummyRouteView());
        routes.Map("/docs", static _ => new DummyRouteView());
        routes.Map("/settings", static _ => new DummyRouteView());

        // Layout toggle
        var layoutComp = new ParityLayoutFlexGridScenario();
        MountAndClick(routes, layoutComp, "Fixed-3");
        Assert.Equal("grid=autofit", layoutComp.GetParityStateSummary());

        // Typography canvas toggle
        var typoComp = new ParityTypographyIconsMediaScenario();
        MountAndClick(routes, typoComp, "Highlight Off");
        Assert.Equal("highlight=on", typoComp.GetParityStateSummary());

        // Scroll jump
        var scrollComp = new ParityScrollVirtualizeScenario();
        MountAndClick(routes, scrollComp, "Jump #40");
        Assert.Contains("ensureIdx=40", scrollComp.GetParityStateSummary(), StringComparison.Ordinal);

        // Nav & overlays click + popover toggle + ICanDeactivate guard block, unblock, and unmount cleanup
        var navComp = new ParityNavInputOverlaysScenario();
        var navController = new NavigationController(routes, "/");
        var navBackend = new InMemoryWebDomBackend();
        using (var navHost = new RaviaWebHost(navBackend, navigationController: navController))
        {
            navHost.UpdateViewport(600f, 700f, 1f);
            navHost.MountRoot(navComp, "parity-root");
            ClickButtons(navHost, navBackend, "Clicks: 0", "Open Popover", "Guard: Off");
            Assert.Contains("clicks=1;popover=open;guard=on", navComp.GetParityStateSummary(), StringComparison.Ordinal);
            Assert.False(navComp.CanDeactivateNow);
            Assert.False(await navComp.CanDeactivateAsync(NavigationLeaveReason.Replace));
            Assert.False(await navController.TryReplaceAsync("/settings"));
            Assert.Equal("/", navController.CurrentPath);

            // Disarm guard -> Replace succeeds
            ClickButtons(navHost, navBackend, "Guard: On");
            Assert.True(navComp.CanDeactivateNow);
            Assert.True(await navController.TryReplaceAsync("/settings"));
            Assert.Equal("/settings", navController.CurrentPath);

            // Re-arm guard and unmount host -> OnUnmount must unregister guard from navController
            ClickButtons(navHost, navBackend, "Guard: Off");
            Assert.False(navController.CanDeactivateRangeNow(0));
        }

        Assert.True(navController.CanDeactivateRangeNow(0));

        // Visual FX / Liquid Glass / LightScene / Compute toggle
        var fxComp = new ParityVisualFxGlassLightScenario();
        MountAndClick(routes, fxComp, "Preset: Default");
        Assert.Equal("visual-fx-glass-light=boosted:1", fxComp.GetParityStateSummary());

        // CopyLabeledLayoutBoxes truncation behavior when destination span is smaller than totalCount
        var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend);
        Assert.True(await gpuHost.InitializeAsync("c", 600f, 600f, 2f));
        gpuHost.MountRoot(new ParityClipEffectsThemeScenario());
        WebGpuLabeledLayoutBox[] tiny = new WebGpuLabeledLayoutBox[2];
        int written = gpuHost.CopyLabeledLayoutBoxes(tiny, out int total);
        Assert.Equal(2, written);
        Assert.True(total > 2);
    }

    private static void MountAndClick(RouteRegistry routes, RaviaComponent comp, params string[] buttonTexts)
    {
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, navigationController: new NavigationController(routes, "/"));
        host.UpdateViewport(600f, 700f, 1f);
        host.MountRoot(comp, "parity-root");
        ClickButtons(host, backend, buttonTexts);
    }

    private static void ClickButtons(RaviaWebHost host, InMemoryWebDomBackend backend, params string[] buttonTexts)
    {
        for (int i = 0; i < buttonTexts.Length; i++)
        {
            Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, buttonTexts[i], out uint compId, out uint stableKey, out ushort slotId));
            var ev = new UiEvent(UiEventKind.Click, stableKey: stableKey);
            host.Components.DispatchEvent(new ComponentId(compId), slotId, in ev);
            _ = host.RenderFrame();
        }
    }

    private sealed class DummyRouteView : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId self)
        {
            _ = b;
            _ = self;
        }
    }

    private sealed class HtmlFallbackProbeComponent : RaviaComponent
    {
        public bool ObservedHtmlFallback { get; private set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId self)
        {
            ObservedHtmlFallback = b.IsHtmlFallback;
            _ = b.Box(Style.Default, self.Value, 1u);
        }
    }
}
