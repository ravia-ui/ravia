using Ravia.Gpu;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneDW7aRendererSelectionAndCpuLoopTestsSupport;

namespace Ravia.Host.MacOS.Tests;

public sealed class LaneDW7aRendererSelectionAndCpuLoopTests
{
    // Must-Fail #7: 0 B steady-state managed GC across 120 FrameLoopController redraws + 0 idle submissions across 60 ticks.
    [Fact]
    public void CpuFrameRenderer_SteadyStateZeroGc_And_ZeroIdleSubmissions()
    {
        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var producer = new SyntheticCpuPixelProducer(320u, 240u, RaviaCpuPixelFormat.Bgra8Premul);

        ICpuBitmapPresenter presenter = OperatingSystem.IsMacOS()
            ? MacOsCpuBitmapPresenter.CreateDetached(320u, 240u, dpiScale: 2f)
            : new RecordingCpuBitmapPresenter(RaviaCpuPixelFormat.Bgra8Premul);

        using (presenter)
        using (var renderer = new CpuFrameRenderer(context, producer, presenter, RaviaRendererInfo.DefaultBuiltInCpu, initialDpiScale: 2f))
        {
            var scene = new MinimalSolidScene();
            var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(160f, 120f, 2f));
            controller.SetRenderCapabilities(RenderCapabilities.None);

            // Initial render.
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

            // 120 steady-state redraws must allocate 0 B on the managed GC heap.
            ZeroGcAssert.AssertZeroAllocations(() =>
            {
                scene.MarkDirty();
                FrameStepResult step = controller.StepIfDirty();
                if (step.Kind != FrameStepKind.FullRender)
                {
                    throw new InvalidOperationException($"Expected FullRender, got {step.Kind}.");
                }
            }, warmupIterations: 5, measuredIterations: 120, label: "FrameLoopController + CpuFrameRenderer 120-frame steady-state");

            // 60 consecutive idle ticks must produce 0 frame submissions (0.0% idle CPU).
            long generationBeforeIdle = renderer.FrameGeneration;
            int presentsBeforeIdle = presenter is MacOsCpuBitmapPresenter macPresenter
                ? macPresenter.PresentCount
                : ((RecordingCpuBitmapPresenter)presenter).PresentCount;

            for (int i = 0; i < 60; i++)
            {
                FrameStepResult idle = controller.StepIfDirty();
                Assert.Equal(FrameStepKind.Idle, idle.Kind);
            }

            Assert.Equal(generationBeforeIdle, renderer.FrameGeneration);
            int presentsAfterIdle = presenter is MacOsCpuBitmapPresenter macPresenterAfter
                ? macPresenterAfter.PresentCount
                : ((RecordingCpuBitmapPresenter)presenter).PresentCount;
            Assert.Equal(presentsBeforeIdle, presentsAfterIdle);
        }
    }
}
