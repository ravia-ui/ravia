using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class HitTestingAndFocusTests
{
    [Fact]
    public void ClipAwareHitTest_RespectsOverflowClipPaddingBoxAndPainterOrder()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();

        // Empty / unrendered arena safely returns None.
        Assert.False(HitTester.HitTest(arena, 10f, 10f, InteractionFlags.Clickable).Found);

        var host = new ComponentHost();
        var comp = new ClipTestComponent();
        ComponentId cid = host.MountRoot(comp);

        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f);
        host.BeginRenderFrame();
        b.AttachContext(default, host);
        host.RenderRoot(ref b, cid);
        gpu.ComputeLayout(arena);

        // 1. Overlapping absolute siblings inside top container: sibling B (key 21) is painted after A (key 20) -> B wins.
        HitTestMatch overlapHit = HitTester.HitTest(arena, 50f, 50f, InteractionFlags.Clickable);
        Assert.True(overlapHit.Found);
        Assert.Equal(21u, overlapHit.StableKey);
        Assert.Equal((ushort)2, overlapHit.EventSlotId);

        // 2. OverflowMode.Clip box at (0..100, 100..180) with border=4px -> inner clip is (4..96, 104..176).
        // Child extends to x=140: inside inner clip (x=50, y=140) hits child (key 31);
        // on the border/clipped region (x=98, y=140) or outside (x=120, y=140) must NOT hit child!
        HitTestMatch insideClip = HitTester.HitTest(arena, 50f, 140f, InteractionFlags.Clickable);
        Assert.True(insideClip.Found);
        Assert.Equal(31u, insideClip.StableKey);

        HitTestMatch onBorderClipped = HitTester.HitTest(arena, 98f, 140f, InteractionFlags.Clickable);
        Assert.False(onBorderClipped.Found);

        HitTestMatch outsideClip = HitTester.HitTest(arena, 120f, 140f, InteractionFlags.Clickable);
        Assert.False(outsideClip.Found);

        // 3. OverflowMode.Visible box at (200..260, 100..150) with child overflowing to x=320:
        // Point at (290, 120) is outside parent's own box, yet MUST hit overflowing child (key 41).
        HitTestMatch overflowVisibleHit = HitTester.HitTest(arena, 290f, 120f, InteractionFlags.Clickable);
        Assert.True(overflowVisibleHit.Found);
        Assert.Equal(41u, overflowVisibleHit.StableKey);

        // 4. Outside viewport or NaN coordinates safely return None.
        Assert.False(HitTester.HitTest(arena, -1f, 10f, InteractionFlags.Clickable).Found);
        Assert.False(HitTester.HitTest(arena, 400f, 10f, InteractionFlags.Clickable).Found);
        Assert.False(HitTester.HitTest(arena, float.NaN, 10f, InteractionFlags.Clickable).Found);
        Assert.False(HitTester.HitTest(arena, 50f, 50f, InteractionFlags.None).Found);

        // HitTestMatch equality coverage
        Assert.Equal(overlapHit, overlapHit);
        Assert.True(overlapHit != insideClip);
        Assert.Equal(overlapHit.GetHashCode(), overlapHit.GetHashCode());
        Assert.False(overlapHit.Equals("not-a-match"));
    }

    [Fact]
    public void PointerCaptureHoverAndResignKey_DispatchesExactEventsAndDirtying()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var root = new TwoButtonSceneComponent();
        var scene = new ComponentScene<TwoButtonSceneComponent>(root);
        var metrics = ViewportMetrics.FromLogical(400f, 200f, 1f);

        RenderAndLayout(arena, gpu, scene, metrics);

        // Button A is at x=[20..120], y=[20..60]; Button B is at x=[140..240], y=[20..60]; Scroll box at x=[20..240], y=[80..140].
        SceneInvalidation inv = default;
        Assert.True(scene.OnPointerEvent(new PointerInputEvent(PointerEventKind.Move, 50f, 40f), arena, ref inv));
        Assert.True(scene.Interaction.IsHovered(scene.RootId.Value, 10u));
        Assert.Contains("Enter:10", root.Events);
        Assert.True(scene.Host.IsComponentDirty(scene.RootId));

        RenderAndLayout(arena, gpu, scene, metrics);
        Assert.False(scene.Host.IsComponentDirty(scene.RootId));

        // Down on Button A -> captures & focuses A, dispatches PointerDown + Focus.
        Assert.True(scene.OnPointerEvent(
            new PointerInputEvent(PointerEventKind.Down, 50f, 40f, PointerButton.Primary),
            arena,
            ref inv));
        Assert.True(scene.InteractionController.HasPointerCapture);
        Assert.True(scene.Interaction.IsPressed(scene.RootId.Value, 10u));
        Assert.True(scene.Interaction.IsFocused(scene.RootId.Value, 10u));
        Assert.Contains("Down:10", root.Events);
        Assert.Contains("Focus:10", root.Events);

        // Drag off Button A over Button B -> clears BOTH IsPressed and IsHovered (H1), does NOT hover B!
        Assert.True(scene.OnPointerEvent(
            new PointerInputEvent(PointerEventKind.Move, 180f, 40f, PointerButton.Primary),
            arena,
            ref inv));
        Assert.True(scene.InteractionController.HasPointerCapture);
        Assert.False(scene.Interaction.IsPressed(scene.RootId.Value, 10u));
        Assert.False(scene.Interaction.IsHovered(scene.RootId.Value, 10u));
        Assert.False(scene.Interaction.IsHovered(scene.RootId.Value, 20u));
        Assert.Contains("Leave:10", root.Events);

        // Release outside Button A -> fires PointerUp WITHOUT Click, releases capture, and now hovers B.
        Assert.True(scene.OnPointerEvent(
            new PointerInputEvent(PointerEventKind.Up, 180f, 40f, PointerButton.Primary),
            arena,
            ref inv));
        Assert.False(scene.InteractionController.HasPointerCapture);
        Assert.Contains("Up:10", root.Events);
        Assert.DoesNotContain("Click:10", root.Events);
        Assert.True(scene.Interaction.IsHovered(scene.RootId.Value, 20u));
        Assert.Contains("Enter:20", root.Events);

        // Full click on Button B (Down -> Up inside B) fires PointerDown, PointerUp, Click.
        Assert.True(scene.OnPointerEvent(
            new PointerInputEvent(PointerEventKind.Down, 180f, 40f, PointerButton.Primary),
            arena,
            ref inv));
        Assert.True(scene.OnPointerEvent(
            new PointerInputEvent(PointerEventKind.Up, 180f, 40f, PointerButton.Primary),
            arena,
            ref inv));
        Assert.Contains("Click:20", root.Events);

        // Scroll wheel over scroll box dispatches Scroll with exact deltas.
        Assert.True(scene.OnPointerEvent(
            new PointerInputEvent(PointerEventKind.Scroll, 60f, 100f, scrollDeltaX: 3f, scrollDeltaY: -12f),
            arena,
            ref inv));
        Assert.Contains("Scroll:30:3,-12", root.Events);

        // PointerLeave clears hover cleanly.
        Assert.True(scene.OnPointerEvent(new PointerInputEvent(PointerEventKind.Leave), arena, ref inv));
        Assert.Equal(0u, scene.Interaction.HoveredComponentId);

        // Window resign key cancels active capture, hover, and focus cleanly (Cmd+Tab guard).
        Assert.True(scene.OnPointerEvent(
            new PointerInputEvent(PointerEventKind.Down, 50f, 40f, PointerButton.Primary),
            arena,
            ref inv));
        Assert.True(scene.InteractionController.HasPointerCapture);
        scene.OnWindowResignKey(ref inv);
        Assert.False(scene.InteractionController.HasPointerCapture);
        Assert.Equal(default, scene.Interaction);

        // Regression: dragging inside a Clickable-only (non-Hoverable) captured element must NOT set Hovered.
        Assert.True(scene.OnPointerEvent(
            new PointerInputEvent(PointerEventKind.Down, 300f, 40f, PointerButton.Primary),
            arena,
            ref inv));
        Assert.True(scene.InteractionController.HasPointerCapture);
        Assert.False(scene.OnPointerEvent(
            new PointerInputEvent(PointerEventKind.Move, 310f, 40f, PointerButton.Primary),
            arena,
            ref inv));
        Assert.Equal(0u, scene.Interaction.HoveredComponentId);
        Assert.True(scene.OnPointerEvent(
            new PointerInputEvent(PointerEventKind.Up, 310f, 40f, PointerButton.Primary),
            arena,
            ref inv));
        Assert.Contains("Click:40", root.Events);
    }

    [Fact]
    public void FocusTraversal_TabShiftTabEnterSpaceKeyInputAndFocusRing_WorkEndToEnd()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var root = new TwoButtonSceneComponent();
        var scene = new ComponentScene<TwoButtonSceneComponent>(root);
        var metrics = ViewportMetrics.FromLogical(400f, 200f, 1f);

        RenderAndLayout(arena, gpu, scene, metrics);

        SceneInvalidation inv = default;
        // Tab from none -> focuses first Focusable (key 10).
        Assert.True(scene.OnKeyDown(KeyCode.Tab, KeyModifiers.None, ref inv, arena));
        Assert.True(scene.Interaction.IsFocused(scene.RootId.Value, 10u));

        // Render with focus on Button A (default focus ring enabled) -> emits crisp outer SDF FocusRing shadow!
        RenderAndLayout(arena, gpu, scene, metrics);
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 10u, out HitTestMatch btnA));
        Style focusedStyle = arena.ActiveNodes[(int)btnA.NodeIndex].Style;
        Assert.Equal(0f, focusedStyle.ShadowOffsetX);
        Assert.Equal(0f, focusedStyle.ShadowOffsetY);
        Assert.Equal(0f, focusedStyle.ShadowBlur);
        Assert.Equal(2f, focusedStyle.ShadowSpread);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusedStyle.ShadowColor);

        // Enter & Space activate focused Clickable button and deliver KeyDown on KeyInput!
        Assert.True(scene.OnKeyDown(KeyCode.Enter, KeyModifiers.None, ref inv, arena));
        Assert.Contains("Click:10", root.Events);
        Assert.Contains("KeyDown:10:Enter:None", root.Events);

        // Tab -> moves to Button B (key 20), firing Blur on 10 & Focus on 20.
        Assert.True(scene.OnKeyDown(KeyCode.Tab, KeyModifiers.None, ref inv, arena));
        Assert.True(scene.Interaction.IsFocused(scene.RootId.Value, 20u));
        Assert.Contains("Blur:10", root.Events);
        Assert.Contains("Focus:20", root.Events);

        // Tab again wraps back to Button A (key 10).
        Assert.True(scene.OnKeyDown(KeyCode.Tab, KeyModifiers.None, ref inv, arena));
        Assert.True(scene.Interaction.IsFocused(scene.RootId.Value, 10u));

        // Shift+Tab wraps backward to Button B (key 20).
        Assert.True(scene.OnKeyDown(KeyCode.Tab, KeyModifiers.Shift, ref inv, arena));
        Assert.True(scene.Interaction.IsFocused(scene.RootId.Value, 20u));

        // Button B has applyDefaultFocusRing: false -> does NOT inject FocusRing shadow.
        RenderAndLayout(arena, gpu, scene, metrics);
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 20u, out HitTestMatch btnB));
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[(int)btnB.NodeIndex].Style.ShadowColor);

        // Space activates Button B.
        Assert.True(scene.OnKeyDown(KeyCode.Space, KeyModifiers.None, ref inv, arena));
        Assert.Contains("Click:20", root.Events);

        // KeyCode.T with no focused KeyInput triggers O(1) theme swap (since Button B has no KeyInput flag).
        SceneInvalidation themeInv = default;
        Assert.True(scene.OnKeyDown(KeyCode.T, KeyModifiers.None, ref themeInv, arena));
        Assert.True(themeInv.ThemeDirty);
        Assert.False(themeInv.LayoutDirty);
    }

    private static void RenderAndLayout(
        FrameArena arena,
        RaviaGpuContext gpu,
        ComponentScene<TwoButtonSceneComponent> scene,
        ViewportMetrics metrics)
    {
        FrameBuilder b = arena.BeginFrame(metrics.LogicalWidth, metrics.LogicalHeight, metrics.DpiScale);
        scene.Render(ref b, metrics);
        gpu.ComputeLayout(arena);
        scene.OnAfterRender(arena);
    }

    private sealed class ClipTestComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenBox(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) }, selfId.Value, 1u);

            // Overlapping absolute siblings
            b.Box(
                Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(20f, float.NaN, float.NaN, 20f),
                    Width = Dimension.Px(80f),
                    Height = Dimension.Px(60f),
                },
                selfId.Value,
                20u,
                InteractionFlags.Clickable,
                eventSlotId: 1);

            b.Box(
                Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(30f, float.NaN, float.NaN, 30f),
                    Width = Dimension.Px(80f),
                    Height = Dimension.Px(60f),
                },
                selfId.Value,
                21u,
                InteractionFlags.Clickable,
                eventSlotId: 2);

            // OverflowMode.Clip container with 4px border
            b.OpenBox(
                Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(100f, float.NaN, float.NaN, 0f),
                    Width = Dimension.Px(100f),
                    Height = Dimension.Px(80f),
                    BorderWidth = 4f,
                    Overflow = OverflowMode.Clip,
                },
                selfId.Value,
                30u);
            b.Box(
                Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(0f, float.NaN, float.NaN, 0f),
                    Width = Dimension.Px(140f),
                    Height = Dimension.Px(80f),
                },
                selfId.Value,
                31u,
                InteractionFlags.Clickable,
                eventSlotId: 3);
            b.CloseBox();

            // OverflowMode.Visible container with child overflowing past right edge
            b.OpenBox(
                Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(100f, float.NaN, float.NaN, 200f),
                    Width = Dimension.Px(60f),
                    Height = Dimension.Px(50f),
                    Overflow = OverflowMode.Visible,
                },
                selfId.Value,
                40u);
            b.Box(
                Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(0f, float.NaN, float.NaN, 0f),
                    Width = Dimension.Px(120f),
                    Height = Dimension.Px(50f),
                },
                selfId.Value,
                41u,
                InteractionFlags.Clickable,
                eventSlotId: 4);
            b.CloseBox();

            b.CloseBox();
        }
    }

    [Fact]
    public void Depth64Leaf_IsReachableByHitTestAndFocus_AndClickableOnlyChildClearsParentHoverOnDown()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();

        // 1. Build 64 nested containers (depth 0..63) + 1 interactive leaf at depth 64 (valid, not truncated).
        FrameBuilder fb = arena.BeginFrame(200f, 100f, 1f);
        Style boxStyle = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f) };
        for (int i = 0; i < FrameBuilder.MaxDepth; i++)
        {
            fb.OpenBox(boxStyle);
        }

        fb.Box(
            boxStyle,
            componentId: 9u,
            stableKey: 64u,
            interaction: InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
            eventSlotId: 1);

        for (int i = 0; i < FrameBuilder.MaxDepth; i++)
        {
            fb.CloseBox();
        }

        Assert.False(fb.Truncated);
        gpu.ComputeLayout(arena);

        HitTestMatch hit = HitTester.HitTest(arena, 10f, 10f, InteractionFlags.Clickable);
        Assert.True(hit.Found);
        Assert.Equal(9u, hit.ComponentId);
        Assert.Equal(64u, hit.StableKey);

        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, 9u, 64u, out HitTestMatch found));
        Assert.Equal(64u, found.StableKey);

        HitTestMatch focused = FocusNavigator.StepFocus(arena.ActiveNodes, arena.RootNodeIndex, 0u, 0u, reverse: false);
        Assert.True(focused.Found);
        Assert.Equal(64u, focused.StableKey);

        // 2. Pressing a Clickable-only child inside a Hoverable parent immediately clears parent hover on PointerDown.
        var host = new ComponentHost();
        var comp = new HoverParentClickableChildComponent();
        ComponentId compId = host.MountRoot(comp);
        host.BeginRenderFrame();
        FrameBuilder fb2 = arena.BeginFrame(200f, 100f, 1f, default, host);
        host.RenderRoot(ref fb2, compId);
        host.PruneUnvisitedChildren();
        gpu.ComputeLayout(arena);

        var controller = new InteractionController();
        Assert.True(controller.HandlePointerMove(arena, host, 25f, 25f));
        Assert.Equal(10u, controller.Snapshot.HoveredStableKey);

        Assert.True(controller.HandlePointerDown(arena, host, 25f, 25f));
        Assert.Equal(20u, controller.Snapshot.PressedStableKey);
        Assert.Equal(0u, controller.Snapshot.HoveredStableKey);
        Assert.Contains("Leave:10", comp.Events);
        Assert.Contains("Down:20", comp.Events);

        // 3. Direct PointerDown on Clickable-only child without prior hover must NOT fire phantom Enter/Leave on parent!
        comp.Events.Clear();
        var freshController = new InteractionController();
        Assert.True(freshController.HandlePointerDown(arena, host, 25f, 25f));
        Assert.Equal(20u, freshController.Snapshot.PressedStableKey);
        Assert.Equal(0u, freshController.Snapshot.HoveredStableKey);
        Assert.DoesNotContain("Enter:10", comp.Events);
        Assert.DoesNotContain("Leave:10", comp.Events);
        Assert.Contains("Down:20", comp.Events);
    }

    private sealed class HoverParentClickableChildComponent : RaviaComponent
    {
        public List<string> Events { get; } = [];

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenBox(
                Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(60f) },
                selfId.Value,
                10u,
                InteractionFlags.Hoverable,
                eventSlotId: 1);
            b.Box(
                Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(40f) },
                selfId.Value,
                20u,
                InteractionFlags.Clickable,
                eventSlotId: 2);
            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            _ = slotId;
            if (e.Kind == UiEventKind.PointerLeave) Events.Add($"Leave:{e.StableKey}");
            if (e.Kind == UiEventKind.PointerDown) Events.Add($"Down:{e.StableKey}");
        }
    }

    private sealed class TwoButtonSceneComponent : RaviaComponent
    {
        public List<string> Events { get; } = [];

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenBox(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(200f) }, selfId.Value, 1u);

            b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(20f, float.NaN, float.NaN, 20f),
                    Width = Dimension.Px(100f),
                    Height = Dimension.Px(40f),
                },
                selfId.Value,
                10u,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput,
                eventSlotId: 1,
                applyDefaultFocusRing: true);
            b.Text(Style.Default, "A"u8, selfId.Value, 11u);
            b.CloseButton();

            b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(20f, float.NaN, float.NaN, 140f),
                    Width = Dimension.Px(100f),
                    Height = Dimension.Px(40f),
                },
                selfId.Value,
                20u,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                eventSlotId: 2,
                applyDefaultFocusRing: false);
            b.Text(Style.Default, "B"u8, selfId.Value, 21u);
            b.CloseButton();

            b.Box(
                Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(80f, float.NaN, float.NaN, 20f),
                    Width = Dimension.Px(220f),
                    Height = Dimension.Px(60f),
                },
                selfId.Value,
                30u,
                InteractionFlags.Scrollable,
                eventSlotId: 3);

            b.Box(
                Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(20f, float.NaN, float.NaN, 280f),
                    Width = Dimension.Px(80f),
                    Height = Dimension.Px(40f),
                },
                selfId.Value,
                40u,
                InteractionFlags.Clickable,
                eventSlotId: 4);

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            switch (e.Kind)
            {
                case UiEventKind.PointerEnter: Events.Add($"Enter:{e.StableKey}"); break;
                case UiEventKind.PointerLeave: Events.Add($"Leave:{e.StableKey}"); break;
                case UiEventKind.PointerDown: Events.Add($"Down:{e.StableKey}"); break;
                case UiEventKind.PointerUp: Events.Add($"Up:{e.StableKey}"); break;
                case UiEventKind.Click: Events.Add($"Click:{e.StableKey}"); break;
                case UiEventKind.Focus: Events.Add($"Focus:{e.StableKey}"); break;
                case UiEventKind.Blur: Events.Add($"Blur:{e.StableKey}"); break;
                case UiEventKind.KeyDown: Events.Add($"KeyDown:{e.StableKey}:{(KeyCode)e.KeyCode}:{e.ModifierFlags}"); break;
                case UiEventKind.Scroll: Events.Add($"Scroll:{e.StableKey}:{e.ScrollDeltaX:F0},{e.ScrollDeltaY:F0}"); break;
            }

            _ = slotId;
        }
    }
}
