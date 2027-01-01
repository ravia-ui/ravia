using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Portable.Tests;

public sealed class FrameLoopControllerTests
{
    [Fact]
    public void DemandDrivenLoop_IdlesAtZeroFrames_WhenClean()
    {
        using var arena = new FrameArena();
        var scene = new StubScene();
        var renderer = new FakeFrameRenderer();
        var initial = ViewportMetrics.FromLogical(960f, 620f, 2.0f);
        var options = new WindowOptions("Test Window", 960f, 620f, SmokeCheckMode: false);

        Assert.Equal("Test Window", options.Title);
        Assert.Equal(1920u, initial.PhysicalWidth);
        Assert.Equal(1240u, initial.PhysicalHeight);

        var controller = new FrameLoopController(scene, arena, renderer, initial);
        Assert.True(controller.IsDirty);

        // Initial render executes 1 full render + initial theme upload.
        FrameStepResult initialStep = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, initialStep.Kind);
        Assert.Equal(1, controller.FullRenderCount);
        Assert.Equal(0, controller.CachedRedrawCount);
        Assert.Equal(1, scene.RenderCallCount);
        Assert.Equal(1, renderer.SetThemeCalls);
        Assert.False(controller.IsDirty);

        // 25 consecutive idle ticks emit 0 frames (0.0% idle CPU invariant).
        for (int i = 0; i < 25; i++)
        {
            FrameStepResult idle = controller.StepIfDirty();
            Assert.Equal(FrameStepKind.Idle, idle.Kind);
        }

        Assert.Equal(1, controller.TotalPresentedFrames);
        Assert.Equal(1, scene.RenderCallCount);

        // KeyCode.T triggers O(1) theme swap -> 1 cached redraw, 0 relayouts, 0 Scene.Render calls.
        Assert.True(controller.HandleKeyDown(KeyCode.T));
        FrameStepResult swapStep = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.CachedThemeRedraw, swapStep.Kind);
        Assert.Equal(1, controller.FullRenderCount);
        Assert.Equal(1, controller.CachedRedrawCount);
        Assert.Equal(1, scene.RenderCallCount);
        Assert.Equal(2, renderer.SetThemeCalls);
        Assert.Equal(1, renderer.RedrawCachedCalls);

        // Direct SwapThemePalette also triggers cached redraw only.
        controller.SwapThemePalette(ThemePalettes.Dark);
        Assert.Equal(FrameStepKind.CachedThemeRedraw, controller.StepIfDirty().Kind);
        Assert.Equal(1, controller.FullRenderCount);
        Assert.Equal(2, controller.CachedRedrawCount);

        // Space triggers layout invalidation -> 1 full render.
        Assert.True(controller.HandleKeyDown(KeyCode.Space));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(2, controller.FullRenderCount);
        Assert.Equal(2, scene.RenderCallCount);

        // Unhandled key leaves loop clean.
        Assert.False(controller.HandleKeyDown(KeyCode.Unknown));
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

        // Same-size resize is a no-op; changed resize resizes swapchain and renders synchronously.
        Assert.Equal(FrameStepKind.Idle, controller.HandleResize(initial).Kind);
        var resized = ViewportMetrics.FromLogical(1200f, 800f, 2.0f);
        FrameStepResult resizeStep = controller.HandleResize(resized);
        Assert.Equal(FrameStepKind.FullRender, resizeStep.Kind);
        Assert.Equal(resized, controller.CurrentMetrics);
        Assert.Equal(1, renderer.ResizeCalls);
        Assert.Equal(2400u, renderer.LastPhysicalWidth);
        Assert.Equal(1600u, renderer.LastPhysicalHeight);
        Assert.Equal(3, controller.FullRenderCount);

        // Explicit MarkDirty triggers 1 full render and returns to Idle.
        controller.MarkDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

        // Exercise IRaviaScene default interface members on StubScene (backward compatibility + coverage).
        Assert.False(controller.HasActiveAnimations);
        Assert.False(controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 10f, 10f)));
        Assert.False(controller.TickAnimations(1f / 120f));
        controller.HandleWindowResignKey();
        ((IRaviaScene)scene).AttachWakeup(null);
        ((IRaviaScene)scene).DetachWakeup();
    }

    private sealed class StubScene : IRaviaScene
    {
        public int RenderCallCount { get; private set; }

        public ThemePalette InitialPalette => ThemePalettes.Dark;

        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation)
        {
            if (key == KeyCode.T)
            {
                invalidation.SwapThemePalette(ThemePalettes.Light);
                return true;
            }

            if (key == KeyCode.Space)
            {
                invalidation.MarkDirty();
                return true;
            }

            return false;
        }

        public void Render(ref FrameBuilder b, ViewportMetrics viewport)
        {
            RenderCallCount++;
            b.OpenCol(Style.Default with
            {
                Width = Dimension.Px(viewport.LogicalWidth),
                Height = Dimension.Px(viewport.LogicalHeight),
            });
            b.Text(Style.Default, "Stub"u8);
            b.CloseCol();
        }
    }

    [Fact]
    public void TransientRenderFailed_OnHasPendingUpdatesOnlyFrame_PreservesDirtyForRetry()
    {
        using var arena = new FrameArena();
        var scene = new PendingOnlyScene();
        var renderer = new FakeFrameRenderer();
        var metrics = ViewportMetrics.FromLogical(640f, 400f, 1.0f);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);

        // Initial render succeeds and clears dirty state.
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.False(controller.IsDirty);

        // Trigger a HasPendingUpdates-only update + theme swap while the renderer throws transient RenderFailed.
        scene.Pending = true;
        Assert.True(controller.HandleKeyDown(KeyCode.T));
        renderer.ThrowOnNextRender = true;
        Assert.True(controller.IsDirty);
        int themeCallsBefore = renderer.SetThemeCalls;

        Assert.Throws<InvalidOperationException>(() => controller.StepIfDirty());

        // Pending flag was drained during Render, but controller must remain dirty (including _themeDirty) for retry.
        Assert.False(scene.Pending);
        Assert.True(controller.IsDirty);
        Assert.Equal(1, scene.AfterRenderCalls);

        // Next retry succeeds, re-applies SetTheme, and runs OnAfterRender.
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.False(controller.IsDirty);
        Assert.Equal(2, scene.AfterRenderCalls);
        Assert.Equal(themeCallsBefore + 2, renderer.SetThemeCalls);
    }

    private sealed class PendingOnlyScene : IRaviaScene
    {
        public bool Pending { get; set; }
        public int AfterRenderCalls { get; private set; }
        public ThemePalette InitialPalette => ThemePalettes.Dark;
        public bool HasPendingUpdates => Pending;

        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation)
        {
            if (key == KeyCode.T)
            {
                invalidation.SwapThemePalette(ThemePalettes.Light);
                return true;
            }

            return false;
        }

        public void Render(ref FrameBuilder b, ViewportMetrics viewport)
        {
            Pending = false;
            b.Box(Style.Default with
            {
                Width = Dimension.Px(viewport.LogicalWidth),
                Height = Dimension.Px(viewport.LogicalHeight),
            });
        }

        public void OnAfterRender(FrameArena arena)
        {
            _ = arena;
            AfterRenderCalls++;
        }
    }

    private sealed class FakeFrameRenderer : IFrameRenderer
    {
        public int ResizeCalls { get; private set; }
        public uint LastPhysicalWidth { get; private set; }
        public uint LastPhysicalHeight { get; private set; }
        public int SetThemeCalls { get; private set; }
        public int RenderFrameCalls { get; private set; }
        public int RedrawCachedCalls { get; private set; }
        public bool ThrowOnNextRender { get; set; }

        public void Resize(uint physicalWidth, uint physicalHeight)
        {
            ResizeCalls++;
            LastPhysicalWidth = physicalWidth;
            LastPhysicalHeight = physicalHeight;
        }

        public void SetTheme(in ThemePalette palette)
        {
            _ = palette;
            SetThemeCalls++;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RenderFrameCalls++;
            if (ThrowOnNextRender)
            {
                ThrowOnNextRender = false;
                throw new InvalidOperationException("Simulated occluded RenderFailed");
            }

            return new RaviaRenderStats(1, arena.NodeCount, 1, 64);
        }

        public RaviaRenderStats RedrawCached()
        {
            RedrawCachedCalls++;
            return new RaviaRenderStats(1, 2, 1, 64);
        }
    }
}
