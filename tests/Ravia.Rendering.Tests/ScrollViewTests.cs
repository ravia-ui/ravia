using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class ScrollViewTests
{
    [Fact]
    public void TwoNodeScrollView_LayoutGpuHitTestParity_NoSquashing_AndThumbNeverScrollsOffscreen()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(320, 200);

        var root = new VerticalScrollListComponent();
        var scene = new ComponentScene<VerticalScrollListComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(320f, 200f, 1f));

        FrameStepResult f1 = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, f1.Kind);
        Assert.Equal(1u, f1.Stats.DrawCalls);
        Assert.False(controller.IsDirty);

        // Verify 2-node structure: children did NOT squash (each row is 40px tall, 10 rows + gaps + padding > 400px).
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 100u, out HitTestMatch row0));
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 109u, out HitTestMatch row9));
        LayoutBox row0BoxInitial = arena.ActiveLayoutBoxes[(int)row0.NodeIndex];
        LayoutBox row9BoxInitial = arena.ActiveLayoutBoxes[(int)row9.NodeIndex];
        Assert.Equal(40f, row0BoxInitial.Height, precision: 1);
        Assert.Equal(40f, row9BoxInitial.Height, precision: 1);
        Assert.True(row9BoxInitial.Y > row0BoxInitial.Y + 350f);

        // Verify scrollbar thumb is a direct child of outer viewport (sibling of inner content) and stays inside viewport.
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 10u, out HitTestMatch vpMatch));
        LayoutBox vpBox = arena.ActiveLayoutBoxes[(int)vpMatch.NodeIndex];
        uint thumbIdx = FindLastChild(arena.ActiveNodes, vpMatch.NodeIndex);
        LayoutBox thumbBoxBefore = arena.ActiveLayoutBoxes[(int)thumbIdx];
        Assert.Equal(8f, thumbBoxBefore.Width, precision: 1);
        Assert.InRange(thumbBoxBefore.Y, vpBox.Y, vpBox.Y + vpBox.Height - thumbBoxBefore.Height + 0.5f);

        // Scroll down by 160px programmatically via ScrollStateTable.SetScrollOffset and re-render.
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 0f, 160f, scene.Host);
        Assert.True(controller.IsDirty);
        FrameStepResult f2 = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, f2.Kind);
        Assert.Equal(1u, f2.Stats.DrawCalls);

        // Row 0 moved up by 160px (clipped above viewport), Row 4 is now inside the viewport.
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 100u, out HitTestMatch row0After));
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 104u, out HitTestMatch row4After));
        LayoutBox row0BoxAfter = arena.ActiveLayoutBoxes[(int)row0After.NodeIndex];
        LayoutBox row4BoxAfter = arena.ActiveLayoutBoxes[(int)row4After.NodeIndex];
        Assert.Equal(row0BoxInitial.Y - 160f, row0BoxAfter.Y, precision: 1);

        // HitTester parity: clicking where row4 is now hits row4; clicking clipped row0 outside viewport misses.
        HitTestMatch hitRow4 = HitTester.HitTest(arena, row4BoxAfter.X + 10f, row4BoxAfter.Y + 10f, InteractionFlags.Clickable);
        Assert.True(hitRow4.Found);
        Assert.Equal(104u, hitRow4.StableKey);

        HitTestMatch missAbove = HitTester.HitTest(arena, vpBox.X + 10f, vpBox.Y - 20f, InteractionFlags.Clickable);
        Assert.False(missAbove.Found);

        // Scrollbar thumb moved down but remains strictly inside outer viewport bounds (never scrolls off-screen).
        uint thumbIdxAfter = FindLastChild(arena.ActiveNodes, vpMatch.NodeIndex);
        LayoutBox thumbBoxAfter = arena.ActiveLayoutBoxes[(int)thumbIdxAfter];
        Assert.True(thumbBoxAfter.Y > thumbBoxBefore.Y);
        Assert.InRange(thumbBoxAfter.Y + thumbBoxAfter.Height, vpBox.Y, vpBox.Y + vpBox.Height + 0.5f);

        // Clamping past max scroll stays within contentHeight - viewportHeight.
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 999f, 9999f, scene.Host);
        _ = controller.StepIfDirty();
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 109u, out HitTestMatch row9Bottom));
        LayoutBox row9BottomBox = arena.ActiveLayoutBoxes[(int)row9Bottom.NodeIndex];
        Assert.True(row9BottomBox.Y + row9BottomBox.Height <= vpBox.Y + vpBox.Height + 1f);
    }

    [Fact]
    public void IndependentAxisClipping_HorizontalAndBothDirectionScrollViews_ScrollAndClipPerAxis()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(320, 220);

        var root = new HorizontalAndBothScrollComponent();
        var scene = new ComponentScene<HorizontalAndBothScrollComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(320f, 220f, 1f));

        _ = controller.StepIfDirty();
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 200u, out HitTestMatch hItem0));
        LayoutBox hItem0Before = arena.ActiveLayoutBoxes[(int)hItem0.NodeIndex];

        // Scroll horizontal view by 80px.
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 20u, 80f, 50f, scene.Host);
        // Scroll Both-direction view by (60, 40).
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 30u, 60f, 40f, scene.Host);
        _ = controller.StepIfDirty();

        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 200u, out HitTestMatch hItem0After));
        LayoutBox hItem0AfterBox = arena.ActiveLayoutBoxes[(int)hItem0After.NodeIndex];
        Assert.Equal(hItem0Before.X - 80f, hItem0AfterBox.X, precision: 1);
        Assert.Equal(hItem0Before.Y, hItem0AfterBox.Y, precision: 1);

        // Verify independent X/Y clipping: a container with Overflow=Clip, OverflowY=Visible clips X but NOT Y!
        FrameBuilder b = arena.BeginFrame(300f, 200f, 1f);
        b.OpenCol(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, 1u, 1u);
        b.OpenCol(Style.Default with
        {
            Width = Dimension.Px(100f),
            Height = Dimension.Px(50f),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Visible,
        }, 1u, 2u);
        b.Box(Style.Default with { Width = Dimension.Px(180f), Height = Dimension.Px(120f), FlexShrink = 0f }, 1u, 3u, InteractionFlags.Clickable);
        b.CloseCol();
        b.CloseCol();
        gpu.ComputeLayout(arena);

        // Below Y=50 (e.g. x=50, y=90) is NOT clipped because OverflowY=Visible!
        HitTestMatch belowHit = HitTester.HitTest(arena, 50f, 90f, InteractionFlags.Clickable);
        Assert.True(belowHit.Found);
        Assert.Equal(3u, belowHit.StableKey);

        // Right of X=100 (e.g. x=140, y=25) IS clipped because Overflow (X)=Clip!
        HitTestMatch rightClip = HitTester.HitTest(arena, 140f, 25f, InteractionFlags.Clickable);
        Assert.False(rightClip.Found);
    }

    [Fact]
    public void NestedScrollViews_ChainOverflowDeltas_AndPageUpPageDownScrollBy85Percent()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(320, 300);

        var root = new NestedScrollComponent();
        var scene = new ComponentScene<NestedScrollComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(320f, 300f, 1f));

        _ = controller.StepIfDirty();
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 20u, out HitTestMatch innerVp));
        LayoutBox innerBox = arena.ActiveLayoutBoxes[(int)innerVp.NodeIndex];
        float px = innerBox.X + 20f;
        float py = innerBox.Y + 20f;

        // Wheel inside inner ScrollView: inner consumes first, outer stays at 0.
        Assert.True(controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Scroll, px, py, scrollDeltaY: -60f, scrollPhase: ScrollPhase.None, precise: false)));
        _ = controller.StepIfDirty();
        Assert.True(GetScrollY(scene.Host, scene.RootId, 20u) > 0f);
        Assert.Equal(0f, GetScrollY(scene.Host, scene.RootId, 10u));

        // Drive inner to its bottom limit, then send another downward wheel -> must chain to outer ScrollView!
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 20u, 0f, 9999f, scene.Host);
        _ = controller.StepIfDirty();
        Assert.True(controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Scroll, px, py, scrollDeltaY: -80f, scrollPhase: ScrollPhase.None, precise: false)));
        _ = controller.StepIfDirty();
        Assert.True(GetScrollY(scene.Host, scene.RootId, 10u) > 0f);

        // Hover outer viewport (outside inner) and test PageDown / PageUp (0.85 * ViewportHeight).
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 0f, 0f, scene.Host);
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 10f, 250f));
        Assert.True(controller.HandleKeyDown(KeyCode.PageDown));
        _ = controller.StepIfDirty();
        float afterPageDown = GetScrollY(scene.Host, scene.RootId, 10u);
        Assert.InRange(afterPageDown, 200f, 260f); // 0.85 * 300 = 255

        Assert.True(controller.HandleKeyDown(KeyCode.PageUp));
        _ = controller.StepIfDirty();
        Assert.Equal(0f, GetScrollY(scene.Host, scene.RootId, 10u), precision: 1);
    }

    [Fact]
    public void TrackpadRubberBandAndDiscreteMomentum_SnapBackAndAutoSleepToZeroIdleAnimations()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(320, 200);

        var root = new VerticalScrollListComponent();
        var scene = new ComponentScene<VerticalScrollListComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(320f, 200f, 1f));

        _ = controller.StepIfDirty();

        // Precise trackpad overscroll past top (positive deltaY pulls content down -> negative offsetY).
        _ = controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Scroll, 40f, 40f, scrollDeltaY: 40f, scrollPhase: ScrollPhase.Began, precise: true));
        _ = controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Scroll, 40f, 40f, scrollDeltaY: 40f, scrollPhase: ScrollPhase.Changed, precise: true));
        _ = controller.StepIfDirty();
        Assert.True(GetScrollY(scene.Host, scene.RootId, 10u) < 0f);

        // Release finger -> arms rubber-band snap-back animation and marks ActiveMotionNoSnap.
        _ = controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Scroll, 40f, 40f, scrollDeltaY: 0f, scrollPhase: ScrollPhase.Ended, precise: true));
        Assert.True(controller.HasActiveAnimations);
        _ = controller.StepIfDirty();

        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 10u, out HitTestMatch vp));
        uint innerIdx = arena.ActiveNodes[(int)vp.NodeIndex].FirstChildIndex;
        Assert.True((arena.ActiveNodes[(int)innerIdx].Style.Flags & StyleFlags.ActiveMotionNoSnap) != 0);

        // Step animations until auto-sleep (0.0% idle CPU invariant).
        int steps = 0;
        while (controller.HasActiveAnimations && steps < 400)
        {
            _ = controller.TickAnimations(1f / 120f);
            _ = controller.StepIfDirty();
            steps++;
        }

        Assert.False(controller.HasActiveAnimations);
        Assert.Equal(0f, GetScrollY(scene.Host, scene.RootId, 10u), precision: 2);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

        // Discrete mouse wheel triggers smooth deceleration and also auto-sleeps cleanly.
        Assert.True(controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Scroll, 40f, 40f, scrollDeltaY: -30f, scrollPhase: ScrollPhase.None, precise: false)));
        Assert.True(controller.HasActiveAnimations);
        steps = 0;
        while (controller.HasActiveAnimations && steps < 400)
        {
            _ = controller.TickAnimations(1f / 120f);
            _ = controller.StepIfDirty();
            steps++;
        }

        Assert.False(controller.HasActiveAnimations);
        Assert.True(GetScrollY(scene.Host, scene.RootId, 10u) > 30f);

        // Regression (neon-r1 & neon-r2): MomentumChanged after Ended cancels IsRubberBanding AND preserves
        // overscroll across SyncFromLayout until MomentumEnded arms rubber-band snap-back cleanly.
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 0f, 0f, scene.Host);
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Scroll, 40f, 40f, scrollDeltaY: 40f, scrollPhase: ScrollPhase.Began, precise: true));
        _ = controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Scroll, 40f, 40f, scrollDeltaY: 0f, scrollPhase: ScrollPhase.Ended, precise: true));
        Assert.True(controller.HasActiveAnimations);
        _ = controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Scroll, 40f, 40f, scrollDeltaY: 15f, scrollPhase: ScrollPhase.MomentumChanged, precise: true));
        Assert.False(controller.HasActiveAnimations);
        _ = controller.StepIfDirty(); // SyncFromLayout MUST NOT hard-clamp momentum overscroll!
        Assert.True(GetScrollY(scene.Host, scene.RootId, 10u) < 0f);
        _ = controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Scroll, 40f, 40f, scrollDeltaY: 0f, scrollPhase: ScrollPhase.MomentumEnded, precise: true));
        Assert.True(controller.HasActiveAnimations);
    }

    [Fact]
    public void Round1Regressions_JustifyCenterScrollView_HiddenControlPrune_AndAncestorPageScroll()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(360, 260);

        var root = new ScrollRegressionComponent { ShowFirst = true };
        var scene = new ComponentScene<ScrollRegressionComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 260f, 1f));

        _ = controller.StepIfDirty();

        // Outer viewport with JustifyContent=Center must NOT shift overflowing first item negative at offset 0.
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 10u, out HitTestMatch vp1));
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 101u, out HitTestMatch firstItem));
        Assert.True(arena.ActiveLayoutBoxes[(int)firstItem.NodeIndex].Y >= arena.ActiveLayoutBoxes[(int)vp1.NodeIndex].Y - 0.5f);

        // Focus a button inside the SECOND ScrollView (20u) -> PageDown must scroll ScrollView 20u, NOT 10u!
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 201u, out HitTestMatch secondBtn));
        LayoutBox secondBtnBox = arena.ActiveLayoutBoxes[(int)secondBtn.NodeIndex];
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, secondBtnBox.X + 8f, secondBtnBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, secondBtnBox.X + 8f, secondBtnBox.Y + 8f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.True(controller.HandleKeyDown(KeyCode.PageDown));
        _ = controller.StepIfDirty();
        Assert.Equal(0f, GetScrollY(scene.Host, scene.RootId, 10u), precision: 1);
        Assert.True(GetScrollY(scene.Host, scene.RootId, 20u) > 40f);

        // Regression (neon-r2): PageUp when focused ScrollView 20u is already at 0 MUST NOT fall through to ScrollView 10u!
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 0f, 80f, scene.Host);
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 20u, 0f, 0f, scene.Host);
        _ = controller.StepIfDirty();
        Assert.False(controller.HandleKeyDown(KeyCode.PageUp));
        Assert.Equal(80f, GetScrollY(scene.Host, scene.RootId, 10u), precision: 1);

        // Start a scroll animation on ScrollView 10u, then conditionally hide it -> PruneUnvisited must stop animation!
        LayoutBox vp1Box = arena.ActiveLayoutBoxes[(int)vp1.NodeIndex];
        _ = controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Scroll, vp1Box.X + 10f, vp1Box.Y + 10f, scrollDeltaY: -30f, scrollPhase: ScrollPhase.None, precise: false));
        Assert.True(controller.HasActiveAnimations);

        root.ShowFirst = false;
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        Assert.False(controller.HasActiveAnimations);

        // Non-phased precise scroll (smooth mouse wheel with ScrollPhase.None) MUST NOT overscroll/flicker at top or bottom!
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 20u, 0f, 0f, scene.Host);
        _ = controller.StepIfDirty();
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 20u, out HitTestMatch vp2));
        LayoutBox vp2Box = arena.ActiveLayoutBoxes[(int)vp2.NodeIndex];
        Assert.False(controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Scroll, vp2Box.X + 20f, vp2Box.Y + 20f, scrollDeltaY: 40f, scrollPhase: ScrollPhase.None, precise: true)));
        Assert.Equal(0f, GetScrollY(scene.Host, scene.RootId, 20u));
        Assert.False(controller.IsDirty);

        // Scroll to bottom and spin down with precise+None -> strictly clamped, 0 dirty frames, 0 flicker!
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 20u, 0f, 9999f, scene.Host);
        _ = controller.StepIfDirty();
        float bottomY = GetScrollY(scene.Host, scene.RootId, 20u);
        Assert.False(controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Scroll, vp2Box.X + 20f, vp2Box.Y + 20f, scrollDeltaY: -40f, scrollPhase: ScrollPhase.None, precise: true)));
        Assert.Equal(bottomY, GetScrollY(scene.Host, scene.RootId, 20u), precision: 2);
        Assert.False(controller.IsDirty);

        // Draggable vertical scrollbar thumb scrubs cleanly from top to bottom.
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 20u, 0f, 0f, scene.Host);
        _ = controller.StepIfDirty();
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 20u, out HitTestMatch vp2Top));
        uint thumbIdx = FindLastChild(arena.ActiveNodes, vp2Top.NodeIndex);
        LayoutBox thumbBox = arena.ActiveLayoutBoxes[(int)thumbIdx];
        Assert.True(controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Down, thumbBox.X + 4f, thumbBox.Y + 8f, PointerButton.Primary)));
        Assert.True(controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Move, thumbBox.X + 4f, vp2Box.Y + vp2Box.Height - 4f, PointerButton.Primary)));
        Assert.True(controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Up, thumbBox.X + 4f, vp2Box.Y + vp2Box.Height - 4f, PointerButton.Primary)));
        _ = controller.StepIfDirty();
        Assert.Equal(bottomY, GetScrollY(scene.Host, scene.RootId, 20u), precision: 1);
    }

    private sealed class ScrollRegressionComponent : RaviaComponent
    {
        public bool ShowFirst { get; set; } = true;
        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenRow(Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(260f), GapColumn = 8f }, selfId.Value, 1u);

            if (ShowFirst)
            {
                b.OpenScrollView(
                    Style.Default with { Width = Dimension.Px(160f), Height = Dimension.Px(120f), JustifyContent = JustifyContent.Center },
                    ScrollDirection.Vertical,
                    showScrollbar: true,
                    selfId.Value,
                    10u);
                for (uint i = 0; i < 8; i++)
                {
                    b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(40f) }, selfId.Value, 101u + i);
                }

                b.CloseScrollView();
            }

            b.OpenScrollView(
                Style.Default with { Width = Dimension.Px(160f), Height = Dimension.Px(120f) },
                ScrollDirection.Vertical,
                showScrollbar: true,
                selfId.Value,
                20u);
            b.OpenButton(FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Percent(100f), Height = Dimension.Px(40f) }, selfId.Value, 201u);
            b.Text(Style.Default, "Second"u8, selfId.Value, 202u);
            b.CloseButton();
            for (uint i = 1; i < 8; i++)
            {
                b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(40f) }, selfId.Value, 210u + i);
            }

            b.CloseScrollView();
            b.CloseRow();
        }
    }

    [Fact]
    public void ReverseFlexDirections_WorkOnCol_Row_And_ScrollView()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();

        uint colFirstIdx;
        uint colSecondIdx;
        uint rowFirstIdx;
        uint rowSecondIdx;
        uint vScrollFirstIdx;
        uint vScrollSecondIdx;
        uint hScrollFirstIdx;
        uint hScrollSecondIdx;
        uint bothScrollContentIdx;

        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f);
        b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) });

        // 1. <Col Class="flex-col-reverse">
        b.OpenCol(Style.Default with
        {
            Direction = FlexDirection.ColumnReverse,
            Width = Dimension.Px(120f),
            Height = Dimension.Px(60f),
        });
        colFirstIdx = b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(20f) });
        colSecondIdx = b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(20f) });
        b.CloseCol();

        // 2. <Row Class="flex-row-reverse">
        b.OpenRow(Style.Default with
        {
            Direction = FlexDirection.RowReverse,
            Width = Dimension.Px(120f),
            Height = Dimension.Px(30f),
        });
        rowFirstIdx = b.Box(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(20f) });
        rowSecondIdx = b.Box(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(20f) });
        b.CloseRow();

        // 3. <ScrollView Class="flex-col-reverse"> (Vertical)
        b.OpenScrollView(
            Style.Default with
            {
                Direction = FlexDirection.ColumnReverse,
                Width = Dimension.Px(120f),
                Height = Dimension.Px(80f),
            },
            ScrollDirection.Vertical,
            showScrollbar: false);
        vScrollFirstIdx = b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(25f) });
        vScrollSecondIdx = b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(25f) });
        b.CloseScrollView();

        // 4. <ScrollView Direction="Horizontal" Class="flex-row-reverse">
        b.OpenScrollView(
            Style.Default with
            {
                Direction = FlexDirection.RowReverse,
                Width = Dimension.Px(120f),
                Height = Dimension.Px(40f),
            },
            ScrollDirection.Horizontal,
            showScrollbar: false);
        hScrollFirstIdx = b.Box(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Percent(100f) });
        hScrollSecondIdx = b.Box(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Percent(100f) });
        b.CloseScrollView();

        // 5. <ScrollView Direction="Both" Class="flex-col-reverse">
        uint bothVpIdx = b.OpenScrollView(
            Style.Default with
            {
                Direction = FlexDirection.ColumnReverse,
                Width = Dimension.Px(120f),
                Height = Dimension.Px(40f),
            },
            ScrollDirection.Both,
            showScrollbar: false);
        bothScrollContentIdx = arena.ActiveNodes[(int)bothVpIdx].FirstChildIndex;
        b.Box(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(20f) });
        b.CloseScrollView();

        b.CloseCol();

        Assert.Equal(RaviaStatus.Ok, gpu.TryComputeLayout(arena));
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;

        // ColumnReverse places child 0 below child 1.
        Assert.True(boxes[(int)colFirstIdx].Y > boxes[(int)colSecondIdx].Y);
        Assert.True(boxes[(int)vScrollFirstIdx].Y > boxes[(int)vScrollSecondIdx].Y);

        // RowReverse places child 0 to the right of child 1.
        Assert.True(boxes[(int)rowFirstIdx].X > boxes[(int)rowSecondIdx].X);
        Assert.True(boxes[(int)hScrollFirstIdx].X > boxes[(int)hScrollSecondIdx].X);

        // Direction="Both" preserves ColumnReverse on the inner scroll content box.
        Assert.Equal(FlexDirection.ColumnReverse, nodes[(int)bothScrollContentIdx].Style.Direction);
    }

    private static float GetScrollY(ComponentHost host, ComponentId ownerId, uint stableKey)
    {
        for (int i = 0; i < 64; i++)
        {
            if (host.ScrollStates.TryGetMetrics(i, out _, out float oy, out _, out _, out _, out _))
            {
                // Match via helper by querying UseScrollState with no-op frame (safe in tests).
                _ = oy;
            }
        }

        _ = host.ScrollStates.UseScrollState(ownerId, stableKey, ScrollDirection.Vertical, 320f, 200f, host.CurrentFrame, out _, out float y, out _);
        return y;
    }

    private static uint FindLastChild(ReadOnlySpan<ElementNode> nodes, uint parentIdx)
    {
        uint child = nodes[(int)parentIdx].FirstChildIndex;
        uint last = child;
        while (child != ElementNode.NoneIndex)
        {
            last = child;
            child = nodes[(int)child].NextSiblingIndex;
        }

        return last;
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

    private sealed class VerticalScrollListComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(200f), Padding = Edges.All(10f) }, selfId.Value, 1u);
            b.OpenScrollView(
                Style.Default with
                {
                    Width = Dimension.Px(240f),
                    Height = Dimension.Px(120f),
                    BorderWidth = 1f,
                    Padding = Edges.All(8f),
                    GapRow = 4f,
                    Background = ColorToken.FromTheme(ThemeColorId.Surface),
                },
                ScrollDirection.Vertical,
                showScrollbar: true,
                selfId.Value,
                10u);

            for (uint i = 0; i < 10; i++)
            {
                // Intentionally omit FlexShrink=0 to verify 2-node ScrollView prevents Taffy squashing!
                b.OpenButton(
                    Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(40f), Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated) },
                    selfId.Value,
                    100u + i,
                    InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                    eventSlotId: 1);
                b.Text(Style.Default, $"Row {i}", selfId.Value, 200u + i);
                b.CloseButton();
            }

            b.CloseScrollView();
            b.CloseCol();
        }
    }

    private sealed class HorizontalAndBothScrollComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(220f), GapRow = 8f }, selfId.Value, 1u);

            b.OpenScrollView(
                Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(80f), GapColumn = 8f },
                ScrollDirection.Horizontal,
                showScrollbar: true,
                selfId.Value,
                20u);
            for (uint i = 0; i < 5; i++)
            {
                b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(60f) }, selfId.Value, 200u + i);
            }

            b.CloseScrollView();

            b.OpenScrollView(
                Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) },
                ScrollDirection.Both,
                showScrollbar: true,
                selfId.Value,
                30u);
            b.Box(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) }, selfId.Value, 300u);
            b.CloseScrollView();

            b.CloseCol();
        }
    }

    private sealed class NestedScrollComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenScrollView(
                Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(300f), Padding = Edges.All(8f), GapRow = 8f },
                ScrollDirection.Vertical,
                showScrollbar: true,
                selfId.Value,
                10u);

            b.OpenScrollView(
                Style.Default with { Width = Dimension.Px(260f), Height = Dimension.Px(100f), GapRow = 4f },
                ScrollDirection.Vertical,
                showScrollbar: true,
                selfId.Value,
                20u);
            for (uint i = 0; i < 6; i++)
            {
                b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(40f) }, selfId.Value, 200u + i);
            }

            b.CloseScrollView();

            for (uint i = 0; i < 12; i++)
            {
                b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(50f) }, selfId.Value, 300u + i);
            }

            b.CloseScrollView();
        }
    }
}
