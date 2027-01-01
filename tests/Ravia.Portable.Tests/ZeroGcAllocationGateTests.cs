using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Portable.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class ZeroGcAllocationGateTests
{
    [Fact]
    public void FrameLoopController_ResizeKeyDownAndStep_200Iterations_AllocatesZeroGcBytes()
    {
        using var arena = new FrameArena();
        var scene = new ZeroGcScene();
        var renderer = new ZeroGcRenderer();
        var metricsA = ViewportMetrics.FromLogical(960f, 620f, 2.0f);
        var metricsB = ViewportMetrics.FromLogical(1040f, 680f, 2.0f);
        var controller = new FrameLoopController(scene, arena, renderer, metricsA);

        // Warmup initial render, theme swap, resize, and idle step.
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.T);
        _ = controller.StepIfDirty();
        _ = controller.HandleResize(metricsB);
        _ = controller.HandleResize(metricsA);

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
        {
            _ = controller.HandleResize((i & 1) == 0 ? metricsB : metricsA);
            _ = controller.HandleKeyDown(KeyCode.T);
            _ = controller.StepIfDirty();
            _ = controller.StepIfDirty(); // Idle
        }

        long allocatedDelta = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Assert.Equal(0L, allocatedDelta);
        Assert.Equal(203, controller.FullRenderCount);
        Assert.Equal(201, controller.CachedRedrawCount);
    }

    private sealed class ZeroGcScene : IRaviaScene
    {
        private bool _dark = true;
        private int _frame;

        public ThemePalette InitialPalette => ThemePalettes.Dark;

        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation)
        {
            if (key == KeyCode.T)
            {
                _dark = !_dark;
                invalidation.SwapThemePalette(_dark ? ThemePalettes.Dark : ThemePalettes.Light);
                return true;
            }

            return false;
        }

        public void Render(ref FrameBuilder b, ViewportMetrics viewport)
        {
            _frame++;
            b.OpenCol(Style.Default with
            {
                Width = Dimension.Px(viewport.LogicalWidth),
                Height = Dimension.Px(viewport.LogicalHeight),
            });
            b.Text(Style.Default, $"Frame #{_frame} ({viewport.LogicalWidth:F0}x{viewport.LogicalHeight:F0})");
            b.CloseCol();
        }
    }

    private sealed class ZeroGcRenderer : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight)
        {
            _ = physicalWidth;
            _ = physicalHeight;
        }

        public void SetTheme(in ThemePalette palette) => _ = palette;

        public RaviaRenderStats RenderFrame(FrameArena arena) =>
            new(1, arena.NodeCount, 1, 64);

        public RaviaRenderStats RedrawCached() => new(1, 2, 1, 64);
    }
}
