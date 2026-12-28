using Ravia.Navigation;
using Ravia.Samples.M7d.Web.Parity;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Headless smoke, accessibility (<c>&lt;Image&gt;</c>/<c>&lt;SvgImage&gt;</c> <c>aria-label</c>),
/// <see cref="RaviaWebGpuHost.CopyLabeledLayoutBoxes"/>, and <c>0 B</c> steady-state GC coverage
/// for all 9 <c>M12p</c>/<c>M13</c>/<c>M15</c>/<c>M16</c> parity scenarios across <see cref="RaviaWebHost"/> and <see cref="RaviaWebGpuHost"/>.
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
    public void Catalog_ExposesAllNineCanonicalSlugs_AndRejectsUnknown()
    {
        Assert.Equal(9, ParityScenarioCatalog.All.Count);
        string[] expected =
        [
            "layout-flex-grid",
            "typography-icons-media",
            "clip-effects-theme",
            "scroll-virtualize",
            "nav-input-overlays",
            "controls-rich",
            "visual-fx-glass-light",
            "m15-authoring-canvas",
            "m16-global-styling",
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
        ParityScenarioStyling? styling = def.Styling?.Invoke();
        if (styling is not null)
        {
            htmlHost.RegisterStyleProviders(styling.Providers);
        }

        RaviaComponent htmlComp = def.Factory();
        ComponentId htmlRootId = htmlHost.MountRoot(htmlComp, "parity-root");

        var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend, navigationController: new NavigationController(routes, "/"));
        Assert.True(await gpuHost.InitializeAsync("parity-canvas", def.DefaultWidth, def.DefaultHeight, 2f));
        if (styling is not null)
        {
            _ = gpuHost.ConfigureAppearance(styling.Providers, DesignSystemId.Default, ColorScheme.Dark, styling.Light, styling.Dark);
        }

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

        // M15 authoring & scoped Canvas (Group 8): Stepper B +, Swap Rows, Item #101 after reorder, and Canvas click
        var m15HtmlComp = new ParityM15AuthoringCanvasScenario();
        var m15HtmlBackend = new InMemoryWebDomBackend();
        using (var m15HtmlHost = new RaviaWebHost(m15HtmlBackend, navigationController: new NavigationController(routes, "/")))
        {
            m15HtmlHost.UpdateViewport(600f, 560f, 1f);
            ComponentId m15RootId = m15HtmlHost.MountRoot(m15HtmlComp, "parity-root");
            Assert.Equal("stepperA=0;stepperB=0;order=101,102;i101=0;i102=0;canvas=0", m15HtmlComp.GetParityStateSummary());
            Assert.Equal(2, m15HtmlBackend.CountActiveNodes(WebNodeKind.Canvas));

            string m15HtmlSnapshot = m15HtmlBackend.RenderHtmlSnapshot();
            Assert.Contains("aria-label=\"p:m15-canvas-passive\"", m15HtmlSnapshot, StringComparison.Ordinal);
            Assert.Contains("aria-label=\"p:m15-canvas-click\"", m15HtmlSnapshot, StringComparison.Ordinal);
            Assert.Matches("<canvas[^>]*data-testid=\"p:m15-canvas-click\"", m15HtmlSnapshot);

            // Resolve Stepper B (+), Swap Rows, Ping #101 after reorder, and interactive WebNodeKind.Canvas
            // via emitted DOM routing metadata and dispatch through RaviaWebHost.DispatchWebEvent.
            Assert.True(m15HtmlBackend.TryFindNodeByTestId("p:stepper-b-up", out uint stepComp, out uint stepKey, out ushort stepSlot));
            Assert.Equal(m15HtmlComp.StepperBId.Value, stepComp);
            Assert.Equal(ElementNode.SimpleEventSlot, stepSlot);
            Assert.True(m15HtmlHost.DispatchWebEvent(new WebInputEvent(stepComp, stepKey, stepSlot, UiEventKind.Click)));
            _ = m15HtmlHost.RenderFrame();

            ClickButtons(m15HtmlHost, m15HtmlBackend, "Swap Rows", "Ping #101");

            Assert.True(m15HtmlBackend.TryFindNodeByTestId("p:m15-canvas-click", out uint canvasComp, out uint canvasKey, out ushort canvasSlot));
            Assert.Equal(m15RootId.Value, canvasComp);
            Assert.Equal(ParityM15AuthoringCanvasScenario.ClickCanvasKey, canvasKey);
            Assert.Equal(ElementNode.SimpleEventSlot, canvasSlot);
            Assert.True(m15HtmlHost.DispatchWebEvent(new WebInputEvent(canvasComp, canvasKey, canvasSlot, UiEventKind.Click)));
            _ = m15HtmlHost.RenderFrame();

            Assert.Equal("stepperA=0;stepperB=1;order=102,101;i101=1;i102=0;canvas=1", m15HtmlComp.GetParityStateSummary());
        }

        var m15GpuComp = new ParityM15AuthoringCanvasScenario();
        var m15GpuBackend = new MockWebGpuBackend();
        using (var m15GpuHost = new RaviaWebGpuHost(m15GpuBackend, navigationController: new NavigationController(routes, "/")))
        {
            Assert.True(await m15GpuHost.InitializeAsync("parity-canvas", 600f, 560f, 2f));
            _ = m15GpuHost.MountRoot(m15GpuComp);
            Assert.NotEqual(ComponentId.None, m15GpuComp.StepperBId);

            // Hit-test and click all four interactive targets (including post-reorder fragment row and CanvasScope)
            // through RaviaWebGpuHost.CopyLabeledLayoutBoxes + DispatchPointerClick.
            ClickGpuLabeledBox(m15GpuHost, "p:stepper-b-up");
            ClickGpuLabeledBox(m15GpuHost, "p:frag-swap");
            ClickGpuLabeledBox(m15GpuHost, "p:frag-row-101");
            ClickGpuLabeledBox(m15GpuHost, "p:m15-canvas-click");

            Assert.Equal("stepperA=0;stepperB=1;order=102,101;i101=1;i102=0;canvas=1", m15GpuComp.GetParityStateSummary());
        }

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

    private static void ClickGpuLabeledBox(RaviaWebGpuHost gpuHost, string ariaLabel)
    {
        WebGpuLabeledLayoutBox[] boxes = new WebGpuLabeledLayoutBox[32];
        int written = gpuHost.CopyLabeledLayoutBoxes(boxes, out int totalCount);
        Assert.Equal(totalCount, written);
        WebGpuLabeledLayoutBox? found = null;
        for (int i = 0; i < written; i++)
        {
            if (string.Equals(boxes[i].Label, ariaLabel, StringComparison.Ordinal))
            {
                found = boxes[i];
                break;
            }
        }

        Assert.True(found.HasValue, $"Expected labeled layout box '{ariaLabel}' in WebGPU host.");
        WebGpuLabeledLayoutBox box = found!.Value;
        Assert.True(box.Width > 0f && box.Height > 0f, $"Expected non-empty bounds for '{ariaLabel}'.");
        Assert.True(gpuHost.DispatchPointerClick(box.X + (box.Width * 0.5f), box.Y + (box.Height * 0.5f)));
        _ = gpuHost.RenderFrame();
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
        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b;
        }
    }

    private sealed class HtmlFallbackProbeComponent : RaviaComponent
    {
        public bool ObservedHtmlFallback { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId self = b.OwnerId;
            ObservedHtmlFallback = b.IsHtmlFallback;
            _ = b.Box(Style.Default, self.Value, 1u);
        }
    }
}
