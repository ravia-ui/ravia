using Acme.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Samples.M16.LaneD;
using Xunit;

namespace Ravia.Samples.M16.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDM16LiveAppearanceTests
{
    [Fact]
    public void MF8_LaneDShowcasePageInteractiveExperimentZeroGcAndModularityLocGate()
    {
        // 1. Exercise LaneDShowcasePage interactively and assert 0 B steady-state GC.
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var page = new LaneDShowcasePage();
        ComponentId rootId = host.MountRoot(page);
        InteractionSnapshot snap = default;

        void RenderOneFrame()
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            Assert.True(fb.NodeCount > 0u);
            Assert.False(fb.Truncated);
        }

        RenderOneFrame();

        // Trigger the built-in 6-step Window Experiment button, batched switch, unknown ID, and reset.
        var runExpClick = new UiEvent(UiEventKind.Click, stableKey: LaneDShowcasePage.RunSixStepKey);
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in runExpClick);
        RenderOneFrame();
        Assert.True(page.SixStepExperimentPassed);
        Assert.Equal(0, page.WindowCDisposedCallbackCount);

        var batchClick = new UiEvent(UiEventKind.Click, stableKey: LaneDShowcasePage.BatchCoalesceKey);
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in batchClick);
        RenderOneFrame();
        Assert.Equal(1, page.LastBatchInvalidationDelta);
        Assert.Equal(1, page.LastBatchFrameDelta);

        var resetClick = new UiEvent(UiEventKind.Click, stableKey: LaneDShowcasePage.ResetKey);
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in resetClick);
        RenderOneFrame();

        // Warm up steady-state render, then assert 0 B GC across 64 frames.
        for (int w = 0; w < 8; w++)
        {
            host.MarkComponentDirty(rootId);
            RenderOneFrame();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            host.MarkComponentDirty(rootId);
            RenderOneFrame();
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);

        // Unmount disposes self-contained coordinator and handles cleanly.
        host.Clear();
        Assert.True(page.IsCoordinatorDisposed);

        // 1b. Dedicated FrameLoopController steady-state 0 B GC gate across repeated switches, CachedThemeRedraw,
        //     FullRender, no-ops, unknown-ID calls, and IsDirty polling (MF8).
        using var hotCoord = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: true);
        var hotScene = new ComponentScene<MultiWindowProbeRoot>(new MultiWindowProbeRoot(), initialPalette: ThemePalettes.Light);
        using var hotArena = new FrameArena();
        var hotRenderer = new TrackingFrameRenderer(isBuiltInCpu: false);
        var hotController = new FrameLoopController(hotScene, hotArena, hotRenderer, ViewportMetrics.FromLogical(640f, 480f, 1f));
        using IWindowAppearanceHandle hotWin = hotCoord.AttachWindow(hotController);
        DesignSystemId unknownHot = DesignSystemId.FromName("UnknownHot");
        Assert.Equal(FrameStepKind.FullRender, hotController.StepIfDirty().Kind);

        for (int w = 0; w < 8; w++)
        {
            RunFrameLoopAppearanceCycle(hotController, hotWin, unknownHot);
        }

        long loopBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            RunFrameLoopAppearanceCycle(hotController, hotWin, unknownHot);
        }

        long loopAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, loopAfter - loopBefore);

        // 2. Modular file size gate: every touched/added non-test source file <= 1,000 LOC.
        string repoRoot = FindRepoRoot();
        string[] nonTestFiles =
        [
            "src/Ravia/App/RaviaAppBuilder.cs",
            "src/Ravia/App/RaviaAppBuilder.Appearance.cs",
            "src/Ravia/App/IRaviaPlugin.cs",
            "src/Ravia.Host/HostAppearanceCoordinator.cs",
            "src/Ravia.Host/HostAppearanceCoordinator.Flush.cs",
            "src/Ravia.Host/WindowAppearanceHandle.cs",
            "src/Ravia.Host/IRaviaScene.cs",
            "src/Ravia.Host/ComponentScene.cs",
            "src/Ravia.Host/ComponentScene.Appearance.cs",
            "src/Ravia.Host/FrameLoopController.cs",
            "src/Ravia.Host/FrameLoopController.Appearance.cs",
            "src/Ravia.Host/DesktopWindowSession.cs",
            "src/Ravia.Host/DesktopWindowSession.Appearance.cs",
            "src/Ravia.Host/DesktopWindowCoordinator.cs",
            "src/Ravia.Host/DesktopWindowCoordinator.Startup.cs",
            "src/Ravia.Host/RaviaApp.SmokeCheck.cs",
            "src/Ravia.Host/RaviaApp.SmokeCheck.Provider.cs",
            "src/Ravia.Host/RaviaApp.SmokeCheck.Software.cs",
            "samples/Ravia.Samples.M16/LaneD/LaneDShowcasePage.cs",
        ];

        foreach (string rel in nonTestFiles)
        {
            string path = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), $"Expected non-test file '{rel}' to exist.");
            int loc = File.ReadLines(path).Count();
            Assert.True(loc <= 1000, $"Non-test file '{rel}' has {loc} lines (exceeds 1,000 LOC limit).");
        }
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate RaviaUi.slnx.");
    }

    private static void RunFrameLoopAppearanceCycle(
        FrameLoopController controller,
        IWindowAppearanceHandle win,
        DesignSystemId unknownId)
    {
        _ = win.SetDesignSystem(unknownId);
        _ = controller.IsDirty;
        _ = win.SetColorScheme(ColorScheme.Dark);
        _ = controller.IsDirty;
        FrameStepResult cached = controller.StepIfDirty();
        if (cached.Kind != FrameStepKind.CachedThemeRedraw)
        {
            throw new InvalidOperationException($"Expected CachedThemeRedraw, got {cached.Kind}.");
        }

        _ = win.SetColorScheme(ColorScheme.Dark);
        if (controller.IsDirty)
        {
            throw new InvalidOperationException("Same-value SetColorScheme must not mark controller dirty.");
        }

        _ = win.SetDesignSystem(M16FakeStyleProviders.CompactId);
        FrameStepResult full1 = controller.StepIfDirty();
        if (full1.Kind != FrameStepKind.FullRender)
        {
            throw new InvalidOperationException($"Expected FullRender, got {full1.Kind}.");
        }

        _ = win.SetColorScheme(ColorScheme.Light);
        _ = controller.StepIfDirty();
        _ = win.SetDesignSystem(M16FakeStyleProviders.GlassId);
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty();
    }

    private sealed class MultiWindowProbeRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, componentId: Id.Value, stableKey: 1u);
            _ = b.Text(Ravia.Style.Default, "Probe"u8, stableKey: 2u);
            b.CloseCol();
        }
    }

    private sealed class TrackingFrameRenderer(bool isBuiltInCpu) : IFrameRenderer
    {
        private ThemePalette _palette;

        public int RenderCount { get; private set; }
        public RaviaRendererInfo RendererInfo { get; } = isBuiltInCpu
            ? new RaviaRendererInfo(
                RequestedMode: RaviaRendererMode.SoftwareOnly,
                ActiveBackend: RaviaRendererBackendKind.BuiltInCpu,
                ActiveCapabilities: RenderCapabilities.None,
                SoftwareCompiled: true,
                WgpuInitialized: false,
                AdapterName: "cpu")
            : RaviaRendererInfo.DefaultHardware;

        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) => _palette = palette;

        public unsafe RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RenderCount++;
            WriteLayoutBoxes(arena);
            return new RaviaRenderStats(1, arena.NodeCount, 0, 0);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            WriteLayoutBoxes(arena);
            return true;
        }

        private static unsafe void WriteLayoutBoxes(FrameArena arena)
        {
            FramePacket packet = arena.BuildPacket();
            for (uint i = 0; i < packet.NodeCount; i++)
            {
                packet.LayoutBoxesOut[i] = i == 0
                    ? new LayoutBox(0f, 0f, 400f, 400f, 400f, 400f)
                    : new LayoutBox(0f, 0f, 200f, 40f, 200f, 40f);
            }
        }

        public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration)
        {
            cachedFrameGeneration = RenderCount + 1;
            return RenderFrame(arena);
        }

        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            _palette = palette;
            return RenderFrame(arena, out cachedFrameGeneration);
        }

        public RaviaRenderStats RedrawCached()
        {
            _ = _palette;
            return new RaviaRenderStats(1, 1, 0, 0);
        }

        public bool TryRedrawCached(out RaviaRenderStats stats)
        {
            if (isBuiltInCpu)
            {
                stats = default;
                return false;
            }

            stats = RedrawCached();
            return true;
        }
    }
}
