using System.Diagnostics;
using Ravia.Host;
using Ravia.Three.Components;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-4 matrix 7: full label and proxy load allocates nothing per host frame and idles completely.</summary>
public sealed class OverlayZeroGcTests(ITestOutputHelper output)
{
    [Fact]
    public void FullLoadOrbitAllocatesNothingAndThenIdles()
    {
        LabelBody.ResetCounters();
        var page = new ManyLabels { Count = OverlayRegistry.HtmlLimit, Occluded = OverlayRegistry.OcclusionLimit, Meshes = OverlayRegistry.ProxyLimit };
        using var rig = new Components.CanvasTestRig<ManyLabels>(page, 64, 64) { UnmountOnDispose = true };
        rig.RunUntilIdle();
        var state = page.Canvas!.State!;
        var overlay = state.Overlay!;
        Assert.Equal((OverlayRegistry.HtmlLimit, OverlayRegistry.ProxyLimit), (overlay.HtmlCount, overlay.ProxyCount));
        int mounts = LabelBody.Mounts;
        for (int i = 0; i < 1024; i++) Cycle(rig, i);
        long rays = overlay.Rays, canvasFrames = state.FrameCount;
        int full = rig.Controller.FullRenderCount;
        var clock = Stopwatch.StartNew();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5000; i++) Cycle(rig, i);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"{clock.Elapsed.TotalMilliseconds / 10000:F3} ms per host frame");
        Assert.Equal(0, bytes);
        // Every cycle steps the host twice; at least one step draws the canvas and one the labels.
        Assert.True(state.FrameCount - canvasFrames >= 5000);
        Assert.True(rig.Controller.FullRenderCount - full >= 5000);
        Assert.True(overlay.Rays - rays >= 5000 * OverlayRegistry.OcclusionLimit);
        Assert.Equal(mounts, LabelBody.Mounts);

        rig.RunUntilIdle();
        Assert.True(rig.IsIdle);
        long producers = state.View!.ProducerRenders, submits = state.Renderer.SubmitCount;
        canvasFrames = state.FrameCount;
        for (int i = 0; i < 10; i++) Assert.Equal(FrameStepKind.Idle, rig.Frame());
        // A UI-only frame redraws labels without touching the 3D view.
        page.Set(static _ => { });
        Assert.Equal(FrameStepKind.FullRender, rig.Frame());
        rig.RunUntilIdle();
        Assert.Equal((producers, submits, canvasFrames), (state.View.ProducerRenders, state.Renderer.SubmitCount, state.FrameCount));
        Assert.Equal(FrameStepKind.Idle, rig.Frame());
    }

    private static void Cycle(Components.CanvasTestRig<ManyLabels> rig, int i)
    {
        float to = (i & 1) == 0 ? 40 : 24;
        rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 32, 32, PointerButton.Primary));
        rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, to, 32, PointerButton.Primary));
        rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, to, 32, PointerButton.Primary));
        rig.Frame();
        rig.Frame();
    }
}
