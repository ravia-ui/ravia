using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Ravia.Samples.M14.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Post-merge Wave 7A end-to-end integration tests wiring real <c>A7a</c> (<see cref="RaviaSoftwareRenderer"/>),
/// <c>D7a</c> (<see cref="CpuFrameRenderer"/> + <see cref="MacOsCpuBitmapPresenter"/>), and
/// <c>E7a</c> (<see cref="RaviaSoftwareTestSession"/> + <see cref="M14BenchmarkHarness"/>).
/// </summary>
public sealed class Wave7AM14IntegrationTests
{
    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void Wave7A_LiveTinySkia_To_MacOsCpuBitmapPresenter_ZeroGc_And_PresentsPixels()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        const uint width = 320u;
        const uint height = 240u;

        using var context = new RaviaGpuContext();
        _ = RaviaGoldenFont.EnsureRegistered();
        var opts = new RaviaSoftwareRendererOptions
        {
            Width = width,
            Height = height,
            PreferredFormat = RaviaCpuPixelFormat.Bgra8Premul,
            Flags = 0,
            MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
        };

        using var software = new RaviaSoftwareRenderer(in opts);
        using MacOsCpuBitmapPresenter presenter = MacOsCpuBitmapPresenter.CreateDetached(width, height, dpiScale: 1f);
        using var frameRenderer = new CpuFrameRenderer(
            context,
            software,
            presenter,
            RaviaRendererMode.SoftwareOnly,
            initialDpiScale: 1f);

        ThemePalette dark = ThemePalettes.Dark;
        frameRenderer.SetTheme(in dark);
        using var arena = new FrameArena();
        var root = new RootViewportWrapper(new M14SharedFormScene());
        var scene = new ComponentScene<RootViewportWrapper>(root);
        var controller = new FrameLoopController(
            scene,
            arena,
            frameRenderer,
            ViewportMetrics.FromLogical(width, height, 1f));
        controller.SetRenderCapabilities(RenderCapabilities.None);

        // Two warmup frames settle font/glyph caches, <Virtualize> initial visible-window mount, and presenter state.
        FrameStepResult first = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, first.Kind);
        root.MarkDirty();
        FrameStepResult second = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, second.Kind);
        Assert.Equal(2, presenter.PresentCount);
        Assert.Equal(2u, presenter.LastGeneration);
        Assert.NotEqual(0, presenter.CurrentImageHandle);

        // Idle check: 0 frames submitted when not dirty.
        FrameStepResult idle = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.Idle, idle.Kind);
        Assert.Equal(2, presenter.PresentCount);

        // Steady-state dirty CPU render -> macOS CoreGraphics present loop must allocate 0 B on GC heap.
        bool allFullRender = true;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            root.MarkDirty();
            FrameStepResult step = controller.StepIfDirty();
            allFullRender &= step.Kind == FrameStepKind.FullRender;
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allFullRender);
        Assert.Equal(0L, delta);
        Assert.Equal(7, presenter.PresentCount);
        Assert.Equal(7u, presenter.LastGeneration);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, frameRenderer.RendererInfo.ActiveBackend);
        Assert.False(frameRenderer.RendererInfo.WgpuInitialized);
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuGpuParity)]
    public async Task Wave7A_LiveTinySkia_Vs_MetalGpu_Parity_M14SharedFormScene()
    {
        CpuGpuComparisonSessionResult result = await RaviaSoftwareTestSession.RunCpuGpuParityAsync(
            static () => new RootViewportWrapper(new M14SharedFormScene()),
            logicalWidth: 960f,
            logicalHeight: 620f,
            dpiScale: 1f,
            cpuPixelProducerFactory: null);

        Assert.Equal(RaviaRendererBackendKind.HardwareGpu, result.GpuInfo.ActiveBackend);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, result.CpuInfo.ActiveBackend);
        Assert.False(result.CpuInfo.WgpuInitialized);
        Assert.Equal(RenderCapabilities.None, result.CpuInfo.ActiveCapabilities);

        Assert.True(result.LayoutReport.Passed, result.LayoutReport.Summary);
        Assert.Equal(0f, result.LayoutReport.MaxObservedDriftPx);
        result.PixelReport.ThrowIfFailed();
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public async Task Wave7A_LiveTinySkia_M14BenchmarkHarness_Sw3_960x620_ZeroGc_And_Budgets()
    {
        var benchOptions = new M14BenchmarkOptions
        {
            RendererMode = RaviaRendererMode.SoftwareOnly,
            CpuPixelProducerFactory = null, // live A7a RaviaSoftwareRenderer (tiny-skia)
            Resolutions = [M14BenchmarkResolution.Sw3DefaultMatrix[0]],
            Workloads = M14BenchmarkWorkload.Sw3DefaultWorkloads,
            WarmupFrames = 1,
            MeasuredFrames = 3,
            ColdStartIterations = 1,
            IdleChecks = 3,
        };

        M14BenchmarkReport report = await M14BenchmarkHarness.RunAsync(
            static () => new M14SharedFormScene(),
            benchOptions);

        Assert.Equal(3, report.Entries.Count);
        Assert.True(report.SoftwareCompiled);
        foreach (M14BenchmarkEntry entry in report.Entries)
        {
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, entry.ActiveBackend);
            Assert.False(entry.WgpuInitialized);
            Assert.True(entry.MeetsZeroGcBudget, $"{entry.Workload}: alloc={entry.SteadyStateRenderAllocBytes} B");
            Assert.True(entry.MeetsIdleBudget, $"{entry.Workload}: idle={entry.IdleFrameSubmissions}");
            Assert.True(entry.MeetsMemoryBudget, $"{entry.Workload}: buffers={entry.ActivePixelBufferCount}, bytes={entry.EstimatedPixelBuffersBytes}");
            Assert.InRange(entry.ActivePixelBufferCount, 1, 2);
            Assert.True(entry.FrameTimeP50Ms > 0.0);
        }

        string json = M14BenchmarkReportFormatter.ToJson(report);
        M14BenchmarkReport? roundTrip = M14BenchmarkReportFormatter.FromJson(json);
        Assert.NotNull(roundTrip);
        Assert.Equal(report.Entries.Count, roundTrip.Entries.Count);

        string markdown = M14BenchmarkReportFormatter.ToMarkdown(report);
        Assert.Contains("960x620@1x", markdown, StringComparison.Ordinal);
        Assert.Contains("BuiltInCpu", markdown, StringComparison.Ordinal);
    }

    private sealed class RootViewportWrapper(M14SharedFormScene child) : RaviaComponent
    {
        private readonly M14SharedFormScene _child = child;

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in rootStyle, selfId.Value, stableKey: 1u);
            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 2u, out M14SharedFormScene? mounted, out ComponentId childId))
            {
                mounted = _child;
                childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 2u, mounted);
            }

            b.RenderChild(mounted, childId, paramsChanged: false);
            b.CloseCol();
        }
    }
}
