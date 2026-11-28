using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

public sealed class ZeroGcAllocationGateTests
{
    [Fact]
    public void SteadyState_1000Frames_AllocatesZeroGcBytes()
    {
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();

        // Two warmup frames to settle JIT, static caches, and native scratch buffers.
        for (int i = 0; i < 2; i++)
        {
            Render20NodeFrame(arena, context, i, 2.0f);
        }

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 1000; frame++)
        {
            Render20NodeFrame(arena, context, frame, 2.0f);
        }

        long allocatedDelta = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Assert.Equal(0L, allocatedDelta);
        Assert.Equal(21u, arena.NodeCount);
        Assert.Equal(21, arena.ActiveLayoutBoxes.Length);
    }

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

    [Fact]
    public void HeadlessGpuSubmission_SteadyStateFramesAndThemeSwaps_AllocateZeroGcBytes()
    {
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(240, 140);
        ThemePalette dark = ThemePalettes.Dark;
        ThemePalette light = ThemePalettes.Light;

        // Warmup GPU submission & glyph atlas upload.
        for (int i = 0; i < 2; i++)
        {
            Render20NodeFrame(arena, context, i, 1.0f);
            _ = headless.RenderFrame(context, arena, in dark);
            _ = headless.SetThemeAndRedraw(in light);
        }

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 12; frame++)
        {
            Render20NodeFrame(arena, context, frame, 1.0f);
            _ = headless.RenderFrame(context, arena, in dark);
            _ = headless.SetThemeAndRedraw(in light);
        }

        long allocatedDelta = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Assert.Equal(0L, allocatedDelta);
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

    private static void Render20NodeFrame(FrameArena arena, RaviaGpuContext context, int frameIndex, float dpiScale)
    {
        FrameBuilder b = arena.BeginFrame(960f, 620f, dpiScale);

        b.OpenCol(Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(24f),
            GapRow = 20f,
            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
        });

        b.OpenRow(Style.Default with { Width = Dimension.Percent(100f), AlignItems = AlignItems.Center });
        b.Text(Style.Default with { FontSize = 20f }, "Ravia UI · M0 Direct Metal Skeleton"u8);
        b.Box(Style.Default with { FlexGrow = 1f });
        b.Text(Style.Default with { FontSize = 13f }, $"Scale {dpiScale:F2}x · Frame #{frameIndex}");
        b.CloseRow();

        b.OpenRow(Style.Default with { Width = Dimension.Percent(100f), FlexGrow = 1f, GapColumn = 16f });
        for (int card = 0; card < 3; card++)
        {
            b.OpenCol(Style.Default with
            {
                FlexGrow = 1f,
                Padding = Edges.All(16f),
                GapRow = 8f,
                BorderRadius = Corners.All(12f),
                BorderWidth = 1f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                ShadowOffsetY = 6f,
                ShadowBlur = 16f,
                ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
            });
            b.Text(Style.Default with { FontSize = 12f }, $"Metric #{card + 1}");
            b.Text(Style.Default with { FontSize = 24f }, $"{frameIndex * 10 + card} ms");
            b.Text(Style.Default with { FontSize = 12f }, "0 Bytes GC Allocation"u8);
            b.CloseCol();
        }

        b.CloseRow();

        b.OpenRow(Style.Default with { Width = Dimension.Percent(100f), GapColumn = 8f });
        b.Box(Style.Default with { Width = Dimension.Px(10f), Height = Dimension.Px(10f) });
        b.Text(Style.Default with { FontSize = 13f }, $"Viewport 960x620 · Frame {frameIndex}");
        b.CloseRow();

        b.CloseCol();

        RaviaStatus status = context.TryComputeLayout(arena);
        if (status != RaviaStatus.Ok)
        {
            throw new RaviaNativeException("ravia_layout_compute", status);
        }
    }
}
