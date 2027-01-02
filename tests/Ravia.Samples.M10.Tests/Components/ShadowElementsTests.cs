using Ravia.Samples.M10.Shared;
using Ravia.Three.Tests.Components;
using Xunit;

namespace Ravia.Samples.M10.Tests.Components;

public sealed class ShadowElementsTests
{
    [Fact]
    public void NarrowGalleryPutsMapAndErrorCountsBeforeWrappingSettings()
    {
        var page = new ShadowGallery();
        using var rig = new CanvasTestRig<ShadowGallery>(page, 360, 640);
        for (int i = 0; i < 5; i++) _ = rig.Frame();
        page.TogglePause();
        _ = rig.RunUntilIdle();
        FrameArena arena = rig.Harness.Arena;
        bool found = false;
        foreach (ref readonly ElementNode node in arena.ActiveNodes)
        {
            if (arena.GetNodeUtf8Text(in node).StartsWith("1 map · 0 errors"u8)) found = true;
        }

        Assert.True(found);
        Assert.True(rig.IsIdle);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GalleryAnimatesAndPauses(bool spotlight)
    {
        var page = new ShadowGallery { Spotlight = spotlight };
        using var rig = new CanvasTestRig<ShadowGallery>(page, 480, 640);
        for (int i = 0; i < 5; i++) _ = rig.Frame();
        Assert.Equal(1, page.Renderer.Info.Render.ShadowLights);
        page.TogglePause();
        _ = rig.RunUntilIdle();
        Assert.True(rig.IsIdle);
        if (!spotlight) return;
        page.Benchmark();
        for (int i = 0; i < 6; i++) _ = rig.Frame();
        Assert.Equal(4, page.Renderer.Info.Render.ShadowLights);
        Assert.Equal(17, page.Renderer.Info.Render.DrawCalls / page.Renderer.Info.Render.FrameCalls);
        Assert.False(page.Renderer.Info.AutoReset);
        page.TogglePause();
        _ = rig.RunUntilIdle();
        Assert.True(page.Paused);
        Assert.True(rig.IsIdle);
        Assert.True(page.Renderer.Info.AutoReset);
        Assert.True(page.InvalidRun);
    }

    [Fact]
    public void BenchmarkStartResetsStaleRenderCountersBeforeAccumulating()
    {
        var page = new ShadowGallery { Spotlight = true };
        using var rig = new CanvasTestRig<ShadowGallery>(page, 480, 640);
        for (int i = 0; i < 5; i++) _ = rig.Frame();
        Assert.Equal(1, page.Renderer.Info.Render.FrameCalls);
        Assert.Equal(2, page.Renderer.Info.Render.DrawCalls);

        // Entering Benchmark while Info.Render holds prior non-perf counts must reset before disabling AutoReset.
        page.Benchmark();
        Assert.Equal(0, page.Renderer.Info.Render.FrameCalls);
        Assert.Equal(0, page.Renderer.Info.Render.DrawCalls);

        for (int i = 0; i < 6; i++) _ = rig.Frame();
        Assert.Equal(4, page.Renderer.Info.Render.ShadowLights);
        Assert.Equal(6, page.Renderer.Info.Render.FrameCalls);
        Assert.Equal(17, page.Renderer.Info.Render.DrawCalls / page.Renderer.Info.Render.FrameCalls);
    }

    [Theory]
    [InlineData(false, 1050)]
    [InlineData(true, 1050)]
    [InlineData(false, 1048)]
    public void CaptureChecksTheObservationAfterTheLastFrame(bool fail, int ticks)
    {
        var page = new ShadowGallery { Spotlight = true };
        using var rig = new CanvasTestRig<ShadowGallery>(page, 480, 640);
        page.Benchmark();
        for (int i = 0; i < 6; i++) _ = rig.Frame();
        WebGPURenderer renderer = page.Renderer;
        Assert.Equal(4, renderer.Info.Render.ShadowLights);
        page.TogglePause();
        _ = rig.RunUntilIdle();
        page.TogglePause();
        // Exercise the guard with a synthetic clock. Hardware presentation requires the separate L2 trace.
        for (int i = 0; i <= ticks; i++)
        {
            Assert.True(renderer.InvokeAnimationLoop(200.0 * i));
        }
        Assert.False(page.InvalidRun);
        page.TogglePause();
        Assert.True(renderer.InvokeAnimationLoop(200.0 * (ticks + 1)));
        Assert.False(page.Paused);
        if (fail) renderer.Info.Render.Errors++;
        Assert.True(renderer.InvokeAnimationLoop(200.0 * (ticks + 2)));
        Assert.True(page.Paused);
        Assert.True(renderer.Info.AutoReset);
        Assert.Equal(fail || ticks < 1050, page.InvalidRun);
    }

    [Fact]
    public void FaultStopsCaptureAndRestoresAutoReset()
    {
        var page = new ShadowGallery { Spotlight = true };
        using var rig = new CanvasTestRig<ShadowGallery>(page, 480, 640);
        page.Benchmark();
        for (int i = 0; i < 5; i++) _ = rig.Frame();
        page.Renderer.TestBeforeSubmit = static _ => throw new InvalidOperationException("fault");
        _ = rig.Frame();
        Assert.True(page.Paused);
        Assert.True(page.InvalidRun);
        Assert.True(page.Renderer.Info.AutoReset);
        Assert.True(page.Renderer.Info.Render.LoopFaulted);
    }
}
