using Ravia.Host;
using Ravia.Rendering.Tests.Components.M10;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>
/// M10.0 (F0a) contracts the Ravia.Three declarative layer relies on: <c>T13</c> zero-node children
/// attached through a cascaded parent, and secondary-button (right-drag) gestures on <c>&lt;GpuViewport&gt;</c>.
/// </summary>
public sealed class ThreeT13ZeroNodeCascadeTests
{
    [Fact]
    public async Task ZeroNodeChildren_AttachViaCascade_AddNoNodes_AndDetachWhenParentUnmountsFirst()
    {
        using var host = RaviaTestHost.Create(new T13Scene());
        await host.WaitForSettledAsync();
        T13Scene scene = host.Root;

        // (b) both children attached once through the fixed cascade.
        Assert.Equal(["a", "b"], scene.Root.Children);
        Assert.Equal(2, scene.Root.AttachCount);
        uint withMeshes = host.Arena.NodeCount;

        // (c) the 0-node children add no ElementNodes: same count with the meshes removed.
        scene.Set(showCanvas: true, showMeshes: false);
        await host.WaitForSettledAsync();
        Assert.Empty(scene.Root.Children);
        Assert.Equal(withMeshes, host.Arena.NodeCount);

        scene.Set(showCanvas: true, showMeshes: true);
        await host.WaitForSettledAsync();
        Assert.Equal(["a", "b"], scene.Root.Children);

        // (e) steady-state re-render (synchronous frame step) with attached children allocates 0 B.
        for (int i = 0; i < 4; i++)
        {
            scene.Bump();
            _ = host.StepFrame();
        }

        scene.Bump();
        long before = GC.GetAllocatedBytesForCurrentThread();
        FrameStepResult step = host.StepFrame();
        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.NotEqual(FrameStepKind.Idle, step.Kind);
        Assert.Equal(0L, delta);
        Assert.Equal(4, scene.Root.AttachCount);

        // (d) removing the canvas (parent unmounts first) still detaches both children.
        scene.Set(showCanvas: false, showMeshes: true);
        await host.WaitForSettledAsync();
        Assert.Empty(scene.Root.Children);
        Assert.Equal(4, scene.Root.DetachCount);
        Assert.Equal(withMeshes - 1, host.Arena.NodeCount);
    }

    [Fact]
    public async Task GpuViewport_RightDrag_DispatchesSecondaryPanEvents()
    {
        using var host = RaviaTestHost.Create(
            new GestureViewportProbe(),
            new RaviaTestHostOptions { LogicalWidth = 200f, LogicalHeight = 200f, EnableGpuRendering = true });
        await host.WaitForSettledAsync();

        await host.SecondaryDragAsync(new UiPoint(50f, 100f), new UiPoint(150f, 100f), steps: 5);
        await host.WaitForSettledAsync();

        GestureViewportProbe probe = host.Root;
        Assert.Equal(1, probe.TiltStarts);
        Assert.True(probe.TiltUpdates >= 1, $"expected SecondaryPanUpdate, got {probe.TiltUpdates}");
        Assert.Equal(1, probe.TiltEnds);
        Assert.True(probe.TiltDx > 50f, $"expected rightward tilt delta, got {probe.TiltDx}");
        Assert.Equal(0, probe.Pans);
    }
}
