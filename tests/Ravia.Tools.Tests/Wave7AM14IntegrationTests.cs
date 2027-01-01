using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Ravia.Samples.M14.Shared;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.Wave7AM14IntegrationTestsSupport;

namespace Ravia.Tools.Tests;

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
}
