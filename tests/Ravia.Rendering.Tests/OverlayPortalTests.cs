using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class OverlayPortalTests
{
    [Fact]
    public void OverlayInsideClippedScrollView_EscapesClip_FlipsAndClamps_NestedTooltip_SingleDrawCall()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(320, 220);

        var root = new OverlayHarnessComponent { PopoverOpen = true, NestedTooltipOpen = true };
        var scene = new ComponentScene<OverlayHarnessComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(320f, 220f, 1f));

        FrameStepResult step = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, step.Kind);
        Assert.Equal(1u, step.Stats.DrawCalls); // Single GPU draw call even with Pass-2 overlays!
        Assert.True(arena.HasOverlays);

        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 10u, out HitTestMatch scrollMatch));
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 200u, out HitTestMatch popoverMatch));
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 210u, out HitTestMatch popBtnMatch));
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 220u, out HitTestMatch tipMatch));

        LayoutBox scrollBox = arena.ActiveLayoutBoxes[(int)scrollMatch.NodeIndex];
        LayoutBox popBox = arena.ActiveLayoutBoxes[(int)popoverMatch.NodeIndex];
        LayoutBox popBtnBox = arena.ActiveLayoutBoxes[(int)popBtnMatch.NodeIndex];
        LayoutBox tipBox = arena.ActiveLayoutBoxes[(int)tipMatch.NodeIndex];

        // Popover escapes the clipped 90px-tall ScrollView and stays clamped inside 320x220 viewport!
        Assert.True(popBox.Y + popBox.Height > scrollBox.Y + scrollBox.Height || popBox.Y < scrollBox.Y);
        Assert.InRange(popBox.X, 0f, 320f - popBox.Width + 0.5f);
        Assert.InRange(popBox.Y, 0f, 220f - popBox.Height + 0.5f);

        // Nested Tooltip inside Popover is also placed and clamped inside viewport.
        Assert.True(tipBox.Width > 0f && tipBox.Height > 0f);
        Assert.InRange(tipBox.X, 0f, 320f - tipBox.Width + 0.5f);
        Assert.InRange(tipBox.Y, 0f, 220f - tipBox.Height + 0.5f);

        // Scroll anchor partially out of clipped ScrollView -> HasOverlays ClippedOut Pass-1 traversal still hits Popover button!
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 0f, 40f, scene.Host);
        _ = controller.StepIfDirty();
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 210u, out HitTestMatch popBtnAfter));
        LayoutBox popBtnAfterBox = arena.ActiveLayoutBoxes[(int)popBtnAfter.NodeIndex];
        HitTestMatch hit = HitTester.HitTest(arena, popBtnAfterBox.X + 8f, popBtnAfterBox.Y + 8f, InteractionFlags.Clickable);
        Assert.True(hit.Found);
        Assert.Equal(210u, hit.StableKey);
        _ = popBtnBox;
    }

    [Fact]
    public void PopoverOccludesPointer_DismissesOnOutsideClickAndEscape_AndTrapsRestoresFocus()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(320, 220);

        var root = new OverlayHarnessComponent { PopoverOpen = false, TrapFocus = true };
        var scene = new ComponentScene<OverlayHarnessComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(320f, 220f, 1f));

        // Frame 1: focus the trigger button (100u).
        _ = controller.StepIfDirty();
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 100u, out HitTestMatch triggerMatch));
        LayoutBox triggerBox = arena.ActiveLayoutBoxes[(int)triggerMatch.NodeIndex];
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, triggerBox.X + 10f, triggerBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, triggerBox.X + 10f, triggerBox.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.Equal(100u, scene.Interaction.FocusedStableKey);

        // Open focus-trapped Popover -> ReconcileAfterRender saves trigger focus and moves focus into Popover (210u).
        root.PopoverOpen = true;
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        Assert.Equal(210u, scene.Interaction.FocusedStableKey);

        // Tab & Shift+Tab cycle strictly inside the trapped Popover (210u <-> 215u), NEVER escaping to background!
        Assert.True(controller.HandleKeyDown(KeyCode.Tab));
        Assert.Equal(215u, scene.Interaction.FocusedStableKey);
        Assert.True(controller.HandleKeyDown(KeyCode.Tab));
        Assert.Equal(210u, scene.Interaction.FocusedStableKey);
        Assert.True(controller.HandleKeyDown(KeyCode.Tab, KeyModifiers.Shift));
        Assert.Equal(215u, scene.Interaction.FocusedStableKey);

        // Clicking empty space inside Popover MUST occlude the background button directly behind it!
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 200u, out HitTestMatch popMatch));
        LayoutBox popBox = arena.ActiveLayoutBoxes[(int)popMatch.NodeIndex];
        int bgClicksBefore = root.BackgroundClicks;
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, popBox.X + 4f, popBox.Y + 4f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, popBox.X + 4f, popBox.Y + 4f, PointerButton.Primary));
        Assert.Equal(bgClicksBefore, root.BackgroundClicks);
        Assert.True(root.PopoverOpen);

        // Clicking inside anchor button does NOT trigger outside-click dismissal.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, triggerBox.X + 10f, triggerBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, triggerBox.X + 10f, triggerBox.Y + 10f, PointerButton.Primary));
        Assert.True(root.PopoverOpen);

        // Clicking outside both Popover and anchor dismisses via UiEventKind.Close and consumes press.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 310f, 210f, PointerButton.Primary));
        Assert.False(root.PopoverOpen);
        Assert.Equal(1, root.CloseCount);
        _ = controller.StepIfDirty();
        // Focus restored cleanly back to trigger button (100u)!
        Assert.Equal(100u, scene.Interaction.FocusedStableKey);

        // Re-open with NestedTooltip ALSO open after Popover in DFS order, and dismiss with Escape:
        // Escape MUST dismiss Popover (skipping Tooltip with EventSlotId==0) and return true!
        root.PopoverOpen = true;
        root.NestedTooltipOpen = true;
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        // PageDown while focus-trapped without inner ScrollView MUST NOT scroll the background ScrollView!
        Assert.True(controller.HandleKeyDown(KeyCode.PageDown));
        Assert.True(controller.HandleKeyDown(KeyCode.Escape));
        Assert.False(root.PopoverOpen);
        Assert.Equal(2, root.CloseCount);
        _ = controller.StepIfDirty();
        Assert.Equal(100u, scene.Interaction.FocusedStableKey);

        // Zero-focusable-child focus trap: blurs background focus while trapped (preventing background typing/Enter),
        // Tab returns true (no-op trap), and closing restores focus to trigger (100u)!
        root.EmptyFocusTrapOpen = true;
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        Assert.Equal(0u, scene.Interaction.FocusedStableKey);
        Assert.True(controller.HandleKeyDown(KeyCode.Tab));
        Assert.Equal(0u, scene.Interaction.FocusedStableKey);
        Assert.True(controller.HandleKeyDown(KeyCode.Escape));
        Assert.False(root.EmptyFocusTrapOpen);
        _ = controller.StepIfDirty();
        Assert.Equal(100u, scene.Interaction.FocusedStableKey);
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

    private sealed class OverlayHarnessComponent : RaviaComponent
    {
        public bool PopoverOpen { get; set; }
        public bool NestedTooltipOpen { get; set; }
        public bool TrapFocus { get; set; }
        public bool EmptyFocusTrapOpen { get; set; }
        public int CloseCount { get; private set; }
        public int BackgroundClicks { get; private set; }

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(220f), Padding = Edges.All(8f), GapRow = 8f }, selfId.Value, 1u);

            // Clipped ScrollView at top containing anchor button + Popover (+ nested Tooltip)
            b.OpenScrollView(
                Style.Default with { Width = Dimension.Px(260f), Height = Dimension.Px(90f), Padding = Edges.All(6f), GapRow = 6f },
                ScrollDirection.Vertical,
                showScrollbar: true,
                selfId.Value,
                10u);

            b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(120f), Height = Dimension.Px(32f) },
                selfId.Value,
                100u,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                eventSlotId: 1);
            b.Text(Style.Default, "Trigger"u8, selfId.Value, 101u);

            if (PopoverOpen)
            {
                b.OpenOverlay(
                    Style.Default with
                    {
                        Direction = FlexDirection.Column,
                        Width = Dimension.Px(160f),
                        Height = Dimension.Px(90f),
                        Padding = Edges.All(8f),
                        GapRow = 6f,
                        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    },
                    OverlayPlacement.BottomStart,
                    offsetPx: 6,
                    dismissOnOutsideClick: true,
                    trapFocus: TrapFocus,
                    occludesPointer: true,
                    componentId: selfId.Value,
                    stableKey: 200u,
                    eventSlotId: 2);

                b.OpenButton(
                    FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(120f), Height = Dimension.Px(28f) },
                    selfId.Value,
                    210u,
                    InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                    eventSlotId: 3);
                b.Text(Style.Default, "Pop Action 1"u8, selfId.Value, 211u);
                if (NestedTooltipOpen)
                {
                    b.OpenOverlay(
                        Style.Default with { Width = Dimension.Px(90f), Height = Dimension.Px(24f), Padding = Edges.All(4f), Background = ColorToken.FromTheme(ThemeColorId.Surface) },
                        OverlayPlacement.TopCenter,
                        offsetPx: 4,
                        dismissOnOutsideClick: false,
                        trapFocus: false,
                        occludesPointer: false,
                        componentId: selfId.Value,
                        stableKey: 220u);
                    b.Text(Style.Default, "Hint"u8, selfId.Value, 221u);
                    b.CloseOverlay();
                }

                b.CloseButton();

                b.OpenButton(
                    FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(120f), Height = Dimension.Px(28f) },
                    selfId.Value,
                    215u,
                    InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                    eventSlotId: 3);
                b.Text(Style.Default, "Pop Action 2"u8, selfId.Value, 216u);
                b.CloseButton();

                b.CloseOverlay();
            }

            if (EmptyFocusTrapOpen)
            {
                b.OpenOverlay(
                    Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(50f), Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated) },
                    OverlayPlacement.BottomStart,
                    offsetPx: 4,
                    dismissOnOutsideClick: true,
                    trapFocus: true,
                    occludesPointer: true,
                    componentId: selfId.Value,
                    stableKey: 250u,
                    eventSlotId: 2);
                b.Text(Style.Default, "No focusable"u8, selfId.Value, 251u);
                b.CloseOverlay();
            }

            b.CloseButton();

            // Extra filler so ScrollView is scrollable
            b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(140f) }, selfId.Value, 150u);
            b.CloseScrollView();

            // Background button positioned right where the Popover opens below the ScrollView!
            b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(260f), Height = Dimension.Px(100f) },
                selfId.Value,
                300u,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                eventSlotId: 4);
            b.Text(Style.Default, "Background Button"u8, selfId.Value, 301u);
            b.CloseButton();

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 2 && e.Kind == UiEventKind.Close)
            {
                PopoverOpen = false;
                EmptyFocusTrapOpen = false;
                CloseCount++;
                StateHasChanged();
            }
            else if (slotId == 4 && e.Kind == UiEventKind.Click)
            {
                BackgroundClicks++;
            }
        }
    }
}
