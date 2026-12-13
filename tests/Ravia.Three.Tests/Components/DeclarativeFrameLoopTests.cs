using Ravia.Host;
using Ravia.Three.Tests.Rendering;
using Xunit;
using E = global::Ravia.Three.Components;

namespace Ravia.Three.Tests.Components;

/// <summary>
/// F1c must-fail #4 (0 B unchanged re-render and Always frames), #5 (Demand: one frame per change, then idle) and #6
/// (Always / Never / switching / a view that never attaches).
/// </summary>
public sealed class DeclarativeFrameLoopTests
{
    private static E.ThreeState StateOf(E.ThreeCanvas? canvas) => canvas!.State!;

    [Fact]
    public void Demand_IdlesAfterTheFirstFrame()
    {
        var page = new SpikeScene();
        using var rig = new CanvasTestRig<SpikeScene>(page);
        _ = rig.RunUntilIdle();
        E.ThreeState state = StateOf(page.Canvas);
        Assert.True(rig.IsIdle);
        Assert.Equal(1, state.FrameCount);
        long submits = state.Renderer.SubmitCount;
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(FrameStepKind.Idle, rig.Frame());
        }

        Assert.Equal(1, state.FrameCount);
        Assert.Equal(submits, state.Renderer.SubmitCount);
        Assert.False(state.Renderer.HasAnimationLoop);
    }

    [Fact]
    public void Demand_OneParameterChange_RendersExactlyOneFrame()
    {
        var page = new SpikeScene();
        using var rig = new CanvasTestRig<SpikeScene>(page);
        _ = rig.RunUntilIdle();
        E.ThreeState state = StateOf(page.Canvas);
        long frames = state.FrameCount;
        long submits = state.Renderer.SubmitCount;
        int spins = page.Frames;
        page.Set(p => p.Hot = true);
        _ = rig.RunUntilIdle();
        Assert.Equal(frames + 1, state.FrameCount);
        Assert.Equal(submits + 1, state.Renderer.SubmitCount);
        Assert.Equal(spins + 1, page.Frames);
        Assert.True(rig.IsIdle);
    }

    [Fact]
    public void Demand_SeveralChangesBeforeAFrame_RenderOnce()
    {
        var page = new SpikeScene();
        using var rig = new CanvasTestRig<SpikeScene>(page);
        _ = rig.RunUntilIdle();
        E.ThreeState state = StateOf(page.Canvas);
        long frames = state.FrameCount;
        page.Set(p =>
        {
            p.Hot = true;
            p.BoxPosition = (3, 3, 3);
            p.Size = 2;
        });
        state.Invalidate();
        state.Invalidate();
        _ = rig.RunUntilIdle();
        Assert.Equal(frames + 1, state.FrameCount);
    }

    [Fact]
    public void Demand_NoHostWorkAfterTheFrame()
    {
        var page = new SpikeScene();
        using var rig = new CanvasTestRig<SpikeScene>(page);
        _ = rig.RunUntilIdle();
        page.Set(p => p.Hot = true);
        int steps = rig.RunUntilIdle();

        // One full render for the page change; the canvas frame and its producer pass ride along or follow once.
        Assert.InRange(steps, 1, 3);
        Assert.True(rig.IsIdle);
        Assert.Equal(FrameStepKind.Idle, rig.Frame());
    }

    [Fact]
    public void Demand_SubscriberInvalidate_GetsExactlyOneMoreFrame()
    {
        var page = new LoopProbeScene();
        using var rig = new CanvasTestRig<LoopProbeScene>(page);
        _ = rig.RunUntilIdle();
        E.ThreeState state = StateOf(page.Canvas);
        long frames = state.FrameCount;
        page.ReinvalidateFrames = 1;
        state.Invalidate();
        _ = rig.RunUntilIdle();
        Assert.Equal(frames + 2, state.FrameCount);
        Assert.True(rig.IsIdle);
    }

    [Fact]
    public void Demand_ThrowingSubscriber_IsRemoved_AndTheFrameStillRenders()
    {
        var page = new LoopProbeScene();
        using var rig = new CanvasTestRig<LoopProbeScene>(page);
        _ = rig.RunUntilIdle();
        E.ThreeState state = StateOf(page.Canvas);
        Assert.Equal(2, state.SubscriberCount);
        long submits = state.Renderer.SubmitCount;
        int second = page.SecondCalls;
        page.ThrowInFirst = true;
        state.Invalidate();
        _ = rig.RunUntilIdle();
        Assert.Equal(1, state.SubscriberCount);
        Assert.Equal(second + 1, page.SecondCalls);
        Assert.Equal(submits + 1, state.Renderer.SubmitCount);
    }

    [Fact]
    public void Always_RunsEveryFrame()
    {
        var page = new LoopProbeScene { Loop = FrameLoop.Always };
        using var rig = new CanvasTestRig<LoopProbeScene>(page);
        _ = rig.Frame();
        _ = rig.Frame();
        E.ThreeState state = StateOf(page.Canvas);
        long frames = state.FrameCount;
        for (int i = 0; i < 10; i++)
        {
            _ = rig.Frame();
        }

        Assert.Equal(frames + 10, state.FrameCount);
        Assert.False(rig.IsIdle);
    }

    [Fact]
    public void Always_ReArmsAfterAFaultedLoop()
    {
        var page = new LoopProbeScene { Loop = FrameLoop.Always };
        using var rig = new CanvasTestRig<LoopProbeScene>(page);
        _ = rig.Frame();
        E.ThreeState state = StateOf(page.Canvas);

        // The view clears a loop that threw; the next invalidation (or canvas render) re-arms it.
        state.Renderer.SetAnimationLoop(null);
        state.Invalidate();
        long frames = state.FrameCount;
        for (int i = 0; i < 3; i++)
        {
            _ = rig.Frame();
        }

        Assert.True(state.FrameCount >= frames + 2);
    }

    [Fact]
    public void Never_RendersOnlyOnAdvance()
    {
        var page = new LoopProbeScene { Loop = FrameLoop.Never };
        using var rig = new CanvasTestRig<LoopProbeScene>(page);
        _ = rig.RunUntilIdle();
        E.ThreeState state = StateOf(page.Canvas);
        state.Invalidate();
        _ = rig.RunUntilIdle();
        Assert.Equal(0, state.FrameCount);
        Assert.Equal(0, page.FirstCalls);

        state.Advance(16);
        _ = rig.RunUntilIdle();
        Assert.Equal(1, state.FrameCount);
        Assert.Equal(1, page.FirstCalls);
        Assert.True(rig.IsIdle);
    }

    [Fact]
    public void SwitchingAlwaysToDemand_ReturnsToIdle()
    {
        var page = new LoopProbeScene { Loop = FrameLoop.Always };
        using var rig = new CanvasTestRig<LoopProbeScene>(page);
        _ = rig.Frame();
        _ = rig.Frame();
        page.Set(p => p.Loop = FrameLoop.Demand);
        _ = rig.RunUntilIdle();
        Assert.True(rig.IsIdle);
        Assert.False(StateOf(page.Canvas).Renderer.HasAnimationLoop);
    }

    [Fact]
    public void NeverAttachingView_StopsTicking()
    {
        var renderer = new WebGPURenderer();
        var other = new ThreeView { Renderer = renderer };
        using var holder = new HeadlessHarness(other, 32, 32);
        _ = holder.Controller.StepIfDirty();
        var view = new ThreeView { Renderer = renderer };
        using var rig = new HeadlessHarness(view, 32, 32);
        renderer.SetAnimationLoop(_ => { });
        for (int i = 0; i < ThreeView.MaxAttachRetries + 5; i++)
        {
            _ = rig.Controller.TickAnimations(1f / 60f);
            _ = rig.Controller.StepIfDirty();
        }

        Assert.True(view.AttachFailed);
        Assert.False(((IGpuViewport)view).WantsAnimationTick);
        Assert.False(rig.Controller.HasActiveAnimations);
        renderer.Dispose();
    }

    [Fact]
    public void UnchangedRerender_OfAHundredElements_AllocatesNothingAndWritesNothing()
    {
        var page = new HundredScene();
        using var rig = new CanvasTestRig<HundredScene>(page);
        _ = rig.RunUntilIdle();
        E.ThreeState state = StateOf(page.Canvas);
        Assert.Equal(100, state.Scene.Children.Count);
        for (int i = 0; i < 5; i++)
        {
            page.Rerender();
            _ = rig.RunUntilIdle();
        }

        // Sentinels: an unchanged re-render must not copy parameters back into the objects.
        var mesh = (Mesh)state.Scene.Children[7];
        mesh.Position.Z = 99;
        mesh.Visible = false;
        int version = mesh.Material.Version;
        BufferGeometry geometry = mesh.Geometry;
        long frames = state.FrameCount;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            page.Rerender();
            _ = rig.Frame();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(99, mesh.Position.Z);
        Assert.False(mesh.Visible);
        Assert.Equal(version, mesh.Material.Version);
        Assert.Same(geometry, mesh.Geometry);
        Assert.Equal(frames, state.FrameCount);
    }

    [Fact]
    public void AlwaysFrames_WithAHundredOnFrameSubscribers_AllocateNothing()
    {
        var page = new HundredScene { Loop = FrameLoop.Always };
        using var rig = new CanvasTestRig<HundredScene>(page);
        for (int i = 0; i < 30; i++)
        {
            _ = rig.Frame();
        }

        E.ThreeState state = StateOf(page.Canvas);
        Assert.Equal(100, state.SubscriberCount);
        long spins = page.Spins;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++)
        {
            _ = rig.Frame();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(spins + 6000, page.Spins);
    }

    [Fact]
    public void Demand_ResizeUpdatesTheCameraAspect_WithoutAnOnFrame()
    {
        var page = new SpikeScene();
        using var rig = new CanvasTestRig<SpikeScene>(page);
        _ = rig.RunUntilIdle();
        E.ThreeState state = StateOf(page.Canvas);
        var camera = (PerspectiveCamera)state.Camera;
        Assert.Equal(64f / 48f, camera.Aspect, 4);
        int spins = page.Frames;
        _ = rig.Controller.HandleResize(ViewportMetrics.FromLogical(48, 64, 1));
        _ = rig.RunUntilIdle();
        Assert.Equal(48f / 64f, camera.Aspect, 4);
        Assert.Equal(spins, page.Frames);
        Assert.True(rig.IsIdle);
    }

    [Fact]
    public void ThrowingSubscriber_SubscribesAgainOnTheNextParameterChange()
    {
        var page = new LoopProbeScene();
        using var rig = new CanvasTestRig<LoopProbeScene>(page);
        _ = rig.RunUntilIdle();
        E.ThreeState state = StateOf(page.Canvas);
        page.ThrowInFirst = true;
        state.Invalidate();
        _ = rig.RunUntilIdle();
        Assert.Equal(1, state.SubscriberCount);
        page.Set(p =>
        {
            p.ThrowInFirst = false;
            p.FirstName = "fixed";
        });
        _ = rig.RunUntilIdle();
        Assert.Equal(2, state.SubscriberCount);
    }

    [Fact]
    public void AlwaysView_KeepsTickingAfterAttachRetries_SoItCanStillAttach()
    {
        var renderer = new WebGPURenderer();
        var other = new ThreeView { Renderer = renderer };
        using var holder = new HeadlessHarness(other, 32, 32);
        _ = holder.Controller.StepIfDirty();
        var view = new ThreeView { Renderer = renderer, FrameLoop = FrameLoop.Always };
        using var rig = new HeadlessHarness(view, 32, 32);
        for (int i = 0; i < ThreeView.MaxAttachRetries + 5; i++)
        {
            _ = rig.Controller.TickAnimations(1f / 60f);
            _ = rig.Controller.StepIfDirty();
        }

        Assert.True(view.AttachFailed);
        Assert.True(((IGpuViewport)view).WantsAnimationTick);
        renderer.Dispose();
    }
}
