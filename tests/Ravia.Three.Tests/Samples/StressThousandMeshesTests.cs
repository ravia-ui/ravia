using Ravia.Samples.M10.Shared;
using Ravia.Testing;
using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Three.Tests.Samples;

/// <summary>The M10 1,000-mesh stress route (plan F1b B13, F1b-2): draw calls, culling and the target budget live.</summary>
public sealed class StressThousandMeshesTests
{
    private static readonly RaviaTestHostOptions s_options = new() { LogicalWidth = 800f, LogicalHeight = 600f, DpiScale = 1f };

    private static void Run(HeadlessHarness harness, int frames)
    {
        _ = harness.Controller.StepIfDirty();
        for (int i = 0; i < frames; i++)
        {
            _ = harness.Controller.TickAnimations(1f / 60);
            _ = harness.Controller.StepIfDirty();
        }
    }

    [Fact]
    public void Page_DrawsTheGrid_AndTheOverlayFollowsRendererInfo()
    {
        using var page = new StressThousandMeshes();
        Assert.Equal(1000, page.Grid.Children.Count);
        using var harness = new HeadlessHarness(page, 320, 240);
        Run(harness, StressThousandMeshes.StatsInterval + 2);

        RendererRenderInfo render = page.Renderer.Info.Render;
        Assert.True(page.Ticks > StressThousandMeshes.StatsInterval, $"ticks: {page.Ticks}");
        Assert.Equal(1000, render.DrawCalls + render.Culled);
        Assert.True(render.DrawCalls > 100, $"draw calls: {render.DrawCalls}");
        Assert.Equal(4, render.SampleCount);
        Assert.False(render.Degraded);
        Assert.Equal(1000, page.ShownDrawCalls + page.ShownCulled);
        Assert.Equal(4, page.ShownSampleCount);

        // MeshNormalMaterial colours: most of the slot is covered by non-background pixels.
        int lit = 0;
        for (int i = 0; i < harness.Pixels.Length; i += 4)
        {
            lit += harness.Pixels[i] + harness.Pixels[i + 1] + harness.Pixels[i + 2] > 120 ? 1 : 0;
        }

        Assert.True(lit > 2000, $"lit pixels: {lit}");
    }

    [Fact]
    public void SteadyStateFrames_IncludingOverlayRefreshes_Allocate0Bytes()
    {
        using var page = new StressThousandMeshes();
        using var harness = new HeadlessHarness(page, 320, 240);
        Run(harness, 60);

        long ticksBefore = page.Ticks;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4 * StressThousandMeshes.StatsInterval; i++)
        {
            _ = harness.Controller.TickAnimations(1f / 60);
            _ = harness.Controller.StepIfDirty();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(ticksBefore + (4 * StressThousandMeshes.StatsInterval), page.Ticks);
    }

    [Fact]
    public void SmallTargetBudget_ShowsTheLadderInTheOverlay()
    {
        using var page = new StressThousandMeshes(maxTargetBytes: 100_000);
        using var harness = new HeadlessHarness(page, 320, 240);
        Run(harness, StressThousandMeshes.StatsInterval + 2);

        RendererRenderInfo render = page.Renderer.Info.Render;
        Assert.Equal(1, render.SampleCount);
        Assert.True(render.Degraded);
        Assert.True(render.OverBudget);
        Assert.True(page.ShownDegraded);
        Assert.True(page.ShownOverBudget);
        Assert.Equal(1, page.ShownSampleCount);
    }

    [Fact]
    public void Dispose_StopsTheLoopAndReleasesTheRenderer()
    {
        var page = new StressThousandMeshes();
        page.Dispose();
        Assert.Throws<ObjectDisposedException>(() => page.Renderer.Render(new Scene(), new PerspectiveCamera()));
    }

    [Fact]
    public async Task RoutesSwitchToTheStressScene()
    {
        using RaviaTestHost<M10Routes> host = RaviaTestHost.Create(new M10Routes(), s_options);
        await host.TapAsync(UiTarget.ByKey("route-stress"));
        _ = host.AdvanceTime(1f / 60);
        Assert.True(host.Root.ShowsStress);
        Assert.False(host.Root.ShowsCreatingAScene);
        Assert.NotNull(await host.FindByKeyAsync("stress-stats"));
        Assert.NotNull(await host.FindByKeyAsync("stress-view"));

        await host.TapAsync(UiTarget.ByKey("route-seams"));
        _ = host.AdvanceTime(1f / 60);
        Assert.False(host.Root.ShowsStress);
    }

    [Fact]
    public void Preview_BuildsThePage()
    {
        using var page = (StressThousandMeshes)M10StressPreviews.CreateStressThousandMeshes();
        Assert.True(page.Renderer.Antialias);
    }
}
