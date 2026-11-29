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

    [Fact]
    public void ReactiveFrameHitTestFocusMemoizationAndSpring_AllocateZeroGcBytes()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var root = new ReactiveZeroGcRoot();
        var scene = new ComponentScene<ReactiveZeroGcRoot>(root);
        var renderer = new LayoutZeroGcRenderer(gpu);
        var metrics = ViewportMetrics.FromLogical(640f, 320f, 1f);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);

        // Warmup initial mounts, memoization slices, interaction paths, and spring pool.
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 40f, 30f));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 40f, 30f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 40f, 30f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.Tab, KeyModifiers.None);
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.Tab, KeyModifiers.Shift);
        _ = controller.StepIfDirty();
        _ = controller.TickAnimations(1f / 120f);
        _ = controller.StepIfDirty();

        long memoHitsBefore = scene.Host.MemoizedSubtreeHitCount;
        int cleanRendersBefore = root.CleanChild!.RenderCalls;

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            float px = (i & 1) == 0 ? 40f : 350f;
            _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, px, 30f));
            if ((i % 4) == 0)
            {
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 40f, 30f, PointerButton.Primary));
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 40f, 30f, PointerButton.Primary));
            }

            _ = controller.HandleKeyDown(KeyCode.Tab, (i & 1) == 0 ? KeyModifiers.None : KeyModifiers.Shift);
            _ = controller.TickAnimations(1f / 120f);
            _ = controller.StepIfDirty();
        }

        long allocatedDelta = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Assert.Equal(0L, allocatedDelta);
        Assert.True(scene.Host.MemoizedSubtreeHitCount > memoHitsBefore);
        Assert.Equal(cleanRendersBefore, root.CleanChild.RenderCalls);
    }

    private sealed class LayoutZeroGcRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _gpu;

        public LayoutZeroGcRenderer(RaviaGpuContext gpu) => _gpu = gpu;

        public void Resize(uint physicalWidth, uint physicalHeight) { _ = physicalWidth; _ = physicalHeight; }
        public void SetTheme(in ThemePalette palette) => _ = palette;

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            _gpu.ComputeLayout(arena);
            return new RaviaRenderStats(1, arena.NodeCount, 1, 64);
        }

        public RaviaRenderStats RedrawCached() => new(1, 2, 1, 64);
    }

    private sealed class ReactiveZeroGcRoot : RaviaComponent
    {
        private int _clicks;
        public CleanZeroGcChild? CleanChild { get; private set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            float springVal = UseSpring(ref b, 1u, (_clicks & 1) == 0 ? 20f : 100f, SpringConfig.Snappy, out bool animating);
            b.OpenCol(Style.Default with { Width = Dimension.Px(640f), Height = Dimension.Px(320f), GapRow = 8f }, selfId.Value, 1u);

            b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with
                {
                    Width = Dimension.Px(120f),
                    Height = Dimension.Px(40f),
                    Flags = animating ? StyleFlags.ActiveMotionNoSnap : StyleFlags.None,
                },
                selfId.Value,
                10u,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                eventSlotId: 1);
            b.Text(Style.Default, $"Clicks:{_clicks} S:{springVal:F1}", selfId.Value, 11u);
            b.CloseButton();

            if (!b.TryGetChild(selfId, 1u, 0u, out CleanZeroGcChild? child, out ComponentId childId))
            {
                child = new CleanZeroGcChild();
                childId = b.MountChild(selfId, 1u, 0u, child);
            }

            CleanChild = child;
            b.RenderChild(child, childId, paramsChanged: false);

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                _clicks++;
                StateHasChanged();
            }
        }
    }

    private sealed class CleanZeroGcChild : RaviaComponent
    {
        public int RenderCalls { get; private set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            RenderCalls++;
            b.OpenRow(Style.Default with { Height = Dimension.Px(30f) }, selfId.Value, 1u);
            b.Text(Style.Default, "Memoized Zero-GC Child"u8, selfId.Value, 2u);
            b.CloseRow();
        }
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
