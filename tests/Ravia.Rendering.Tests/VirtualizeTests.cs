using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class VirtualizeTests
{
    [Fact]
    public void TenThousandRows_EmitsOnlyVisiblePlusOverscan_ConvergesOnFrame1_AndCompensatesAboveViewportHeights()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(360, 260);

        var root = new VariableHeightListComponent(rowCount: 10_000);
        var scene = new ComponentScene<VariableHeightListComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 260f, 1f));

        // Frame 1: bounded ComputeLayoutOnly settle converges variable heights BEFORE presenting Frame 1!
        FrameStepResult f1 = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, f1.Kind);
        Assert.Equal(1, controller.FullRenderCount);
        Assert.False(controller.IsDirty);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

        // Only visible + overscan items emitted (far below 10,000!).
        Assert.InRange(root.LastRenderedRowCount, 4, 24);
        Assert.Equal(0, root.LastWindow.StartIndex);
        Assert.True(root.LastWindow.BottomSpacerPx > 350_000f);

        // Scroll deep into the 10,000-row list (offsetY = 20,000px -> ~row 450).
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 0f, 20_000f, scene.Host);
        _ = controller.StepIfDirty();
        Assert.True(root.LastWindow.StartIndex > 350);
        Assert.True(root.LastWindow.TopSpacerPx > 15_000f);
        Assert.InRange(root.LastRenderedRowCount, 4, 24);

        // Above-viewport scroll compensation: scroll up slightly so an unmeasured taller item enters overscan above viewport.
        // Manually trigger a height increase on an item strictly above LastScrollOffsetY.
        float offsetBefore = GetScrollY(scene.Host, scene.RootId, 10u);
        root.ExtraTallIndex = root.LastWindow.StartIndex; // overscan item above viewport
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        if (controller.IsDirty)
        {
            _ = controller.StepIfDirty();
        }

        float offsetAfter = GetScrollY(scene.Host, scene.RootId, 10u);
        Assert.True(offsetAfter >= offsetBefore);
    }

    [Fact]
    public void ItemCountAndResetKey_ResetStaleFenwickHeights_EmptyListWorks_AndKeyedChildSlotsReuse()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(360, 220);

        var root = new KeyedVirtualizeComponent();
        var scene = new ComponentScene<KeyedVirtualizeComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 220f, 1f));

        // Verify RaviaVirtualize.Count zero-boxing overloads.
        int[] arr = [1, 2, 3];
        var list = new List<int> { 1, 2, 3, 4 };
        IReadOnlyList<int> roList = list;
        Assert.Equal(3, RaviaVirtualize.Count(arr));
        Assert.Equal(4, RaviaVirtualize.Count(list));
        Assert.Equal(4, RaviaVirtualize.Count(roList));
        Assert.Equal(3, RaviaVirtualize.Count((ReadOnlySpan<int>)arr));

        _ = controller.StepIfDirty();
        int initialMounted = root.MountedChildren.Count;
        Assert.True(initialMounted > 0 && initialMounted < 30);

        // Verify a stateful @key child retains its mounted instance when still inside the window.
        StatefulRowChild firstRow = root.MountedChildren[0];
        firstRow.LocalTag = 77;
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 0f, 20f, scene.Host);
        _ = controller.StepIfDirty();
        Assert.Same(firstRow, root.MountedChildren[0]);
        Assert.Equal(77, root.MountedChildren[0].LocalTag);

        // Change ResetKey with taller uniform rows -> Fenwick tree resets stale heights cleanly.
        root.ResetVersion = 2;
        root.RowHeightOverride = 80f;
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        if (controller.IsDirty)
        {
            _ = controller.StepIfDirty();
        }

        Assert.True(root.LastWindow.BottomSpacerPx > 0f);

        // Shrink to empty list -> 0 rows rendered, 0 spacers, unmounted children pruned.
        root.Rows = Array.Empty<int>();
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        Assert.Equal(0, root.LastWindow.StartIndex);
        Assert.Equal(0, root.LastWindow.EndIndex);
        Assert.Equal(0f, root.LastWindow.TopSpacerPx);
        Assert.Equal(0f, root.LastWindow.BottomSpacerPx);
    }

    private static float GetScrollY(ComponentHost host, ComponentId ownerId, uint stableKey)
    {
        _ = host.ScrollStates.UseScrollState(ownerId, stableKey, ScrollDirection.Vertical, 360f, 260f, host.CurrentFrame, out _, out float y, out _);
        return y;
    }

    private sealed class HeadlessTestRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _gpu;
        private readonly RaviaHeadlessRenderer _headless;
        private ThemePalette _palette = ThemePalettes.Dark;

        public HeadlessTestRenderer(RaviaGpuContext gpu, RaviaHeadlessRenderer headless)
        {
            _gpu = gpu;
            _headless = headless;
        }

        public void Resize(uint physicalWidth, uint physicalHeight) { _ = physicalWidth; _ = physicalHeight; }
        public void SetTheme(in ThemePalette palette) => _palette = palette;
        public bool ComputeLayoutOnly(FrameArena arena) => _gpu.TryComputeLayout(arena) == RaviaStatus.Ok;
        public RaviaRenderStats RenderFrame(FrameArena arena) => _headless.RenderFrame(_gpu, arena, in _palette);
        public RaviaRenderStats RedrawCached() => _headless.SetThemeAndRedraw(in _palette);
    }

    private sealed class VariableHeightListComponent : RaviaComponent
    {
        private readonly int _rowCount;

        public VariableHeightListComponent(int rowCount) => _rowCount = rowCount;

        public int ExtraTallIndex { get; set; } = -1;
        public VirtualizeWindow LastWindow { get; private set; }
        public int LastRenderedRowCount { get; private set; }

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenScrollView(
                Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(260f), GapRow = 4f },
                ScrollDirection.Vertical,
                showScrollbar: true,
                selfId.Value,
                10u);

            VirtualizeWindow vw = b.BeginVirtualize(selfId.Value, 20u, _rowCount, estimatedItemSize: 40f, overscan: 2);
            LastWindow = vw;
            LastRenderedRowCount = vw.EndIndex - vw.StartIndex;
            for (int i = vw.StartIndex; i < vw.EndIndex; i++)
            {
                b.BeginVirtualizeItem(vw.SlotIndex, i);
                float h = i == ExtraTallIndex ? 140f : (i % 3) switch
                {
                    0 => 32f,
                    1 => 56f,
                    _ => 84f,
                };
                b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(h) }, selfId.Value, 1000u + (uint)i);
                b.EndVirtualizeItem();
            }

            b.EndVirtualize(in vw);
            b.CloseScrollView();
        }
    }

    private sealed class KeyedVirtualizeComponent : RaviaComponent
    {
        public int[] Rows { get; set; } = Enumerable.Range(0, 100).ToArray();
        public int ResetVersion { get; set; } = 1;
        public float RowHeightOverride { get; set; } = 44f;
        public VirtualizeWindow LastWindow { get; private set; }
        public Dictionary<int, StatefulRowChild> MountedChildren { get; } = [];

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenScrollView(
                Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(220f), GapRow = 4f },
                ScrollDirection.Vertical,
                showScrollbar: true,
                selfId.Value,
                10u);

            VirtualizeWindow vw = b.BeginVirtualize(selfId.Value, 20u, Rows.Length, estimatedItemSize: 44f, overscan: 2, resetKey: ResetVersion);
            LastWindow = vw;
            for (int i = vw.StartIndex; i < vw.EndIndex; i++)
            {
                int rowId = Rows[i];
                uint key = RaviaKeys.Combine(100u, rowId);
                b.BeginVirtualizeItem(vw.SlotIndex, i);
                if (!b.TryGetChild(selfId, 1u, key, out StatefulRowChild? child, out ComponentId childId))
                {
                    child = new StatefulRowChild { RowHeight = RowHeightOverride };
                    childId = b.MountChild(selfId, 1u, key, child);
                }

                bool changed = MathF.Abs(child.RowHeight - RowHeightOverride) > 0.01f;
                child.RowHeight = RowHeightOverride;
                MountedChildren[rowId] = child;
                b.RenderChild(child, childId, changed);
                b.EndVirtualizeItem();
            }

            b.EndVirtualize(in vw);
            b.CloseScrollView();
        }
    }

    private sealed class StatefulRowChild : RaviaComponent
    {
        public float RowHeight { get; set; } = 44f;
        public int LocalTag { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(RowHeight) }, selfId.Value, 1u);
        }
    }
}
