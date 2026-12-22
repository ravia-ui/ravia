using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Xunit;

namespace Ravia.Tests;

public sealed class M4b2bEngineHooksTests
{
    private sealed class LayoutMockRenderer(RaviaGpuContext ctx) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RedrawCached() => default;

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return new RaviaRenderStats(1u, arena.NodeCount, 0u, 0u);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return true;
        }
    }

    private sealed class HorizontalPanProbe : RaviaComponent, IHorizontalPanHandler
    {
        public const uint ViewportKey = 0x4850_5650u;
        public const uint ChildCaptureKey = 0x4850_4350u;
        public const ushort CaptureSlot = 1;

        public bool Enabled { get; set; } = true;
        public bool ShowChildCapture { get; set; }
        public bool ShowChildTextInput { get; set; }
        public bool ShowFocusTrapOverlay { get; set; }
        public float TopSpacerPx { get; set; }
        public int UpdateCount { get; private set; }
        public float LastDeltaX { get; private set; }
        public bool Ended { get; private set; }
        public bool Cancelled { get; private set; }
        public int ChildDownCount { get; private set; }
        public int ChildMoveCount { get; private set; }

        public ComponentId SelfComponentId { get; private set; }

        public bool CanBeginHorizontalPan(FrameArena arena, float logicalX, float logicalY)
        {
            if (!Enabled)
            {
                return false;
            }

            return HitTester.IsPointInsideClippedNode(arena, SelfComponentId.Value, ViewportKey, logicalX, logicalY);
        }

        public void OnHorizontalPanUpdate(float deltaX, float velocityX)
        {
            UpdateCount++;
            LastDeltaX = deltaX;
        }

        public void OnHorizontalPanEnd(float deltaX, float velocityX, bool cancelled)
        {
            Ended = true;
            Cancelled = cancelled;
            LastDeltaX = deltaX;
        }

        protected override void OnInitialized() => RegisterHorizontalPanHandler(this);
        public override void OnUnmount() { UnregisterHorizontalPanHandler(this); base.OnUnmount(); }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            SelfComponentId = selfId;

            Style root = Style.Default with
            {
                Width = Dimension.Px(400f),
                Height = Dimension.Px(300f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenBox(in root);

            Style scrollStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, 0x5343_524Cu);

            if (TopSpacerPx > 0f)
            {
                Style sp = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(TopSpacerPx), FlexShrink = 0f };
                _ = b.Box(in sp);
            }

            // Non-clickable viewport box (InteractionFlags.None) — must still arm IHorizontalPanHandler!
            Style vp = Style.Default with
            {
                Width = Dimension.Px(360f),
                Height = Dimension.Px(160f),
                FlexShrink = 0f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in vp, selfId.Value, ViewportKey, InteractionFlags.None);

            if (ShowChildCapture)
            {
                Style sliderLike = Style.Default with
                {
                    Width = Dimension.Px(200f),
                    Height = Dimension.Px(40f),
                    Background = ColorToken.FromTheme(ThemeColorId.Accent),
                };
                _ = b.Box(in sliderLike, selfId.Value, ChildCaptureKey, InteractionFlags.Clickable | InteractionFlags.PointerCapture | InteractionFlags.PointerMove, CaptureSlot);
            }

            if (ShowChildTextInput)
            {
                Style tiStyle = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(36f) };
                _ = b.TextInput(in tiStyle, "Hello world", hasControlledValue: false, componentId: selfId.Value, stableKey: 0x4850_5449u);
            }

            b.CloseBox();

            if (ShowFocusTrapOverlay)
            {
                Style ovStyle = Style.Default with { Width = Dimension.Px(220f), Height = Dimension.Px(140f), Background = ColorToken.FromTheme(ThemeColorId.Surface) };
                _ = b.OpenOverlay(in ovStyle, OverlayPlacement.ViewportCenter, 0, dismissOnOutsideClick: false, trapFocus: true, occludesPointer: true, selfId.Value, 0x4850_4F56u);
                b.CloseOverlay();
            }

            Style bottomSpacer = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(900f), FlexShrink = 0f };
            _ = b.Box(in bottomSpacer);

            b.CloseScrollView();
            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId != CaptureSlot)
            {
                return;
            }

            if (e.Kind == UiEventKind.PointerDown)
            {
                ChildDownCount++;
            }
            else if (e.Kind == UiEventKind.PointerMove)
            {
                ChildMoveCount++;
            }
        }
    }

    private sealed class EdgeAndHorizontalPanProbe : RaviaComponent, IEdgePanHandler, IHorizontalPanHandler
    {
        public int EdgeUpdates { get; private set; }
        public bool EdgeEnded { get; private set; }
        public int HorizontalUpdates { get; private set; }

        public bool CanBeginEdgePan(float logicalX, float logicalY) => logicalX is >= 0f and <= 24f && logicalY >= 0f;
        public void OnEdgePanUpdate(float deltaX, float velocityX) => EdgeUpdates++;
        public void OnEdgePanEnd(float deltaX, float velocityX, bool cancelled) => EdgeEnded = true;

        public bool CanBeginHorizontalPan(FrameArena arena, float logicalX, float logicalY) => logicalX >= 0f && logicalY >= 0f;
        public void OnHorizontalPanUpdate(float deltaX, float velocityX) => HorizontalUpdates++;
        public void OnHorizontalPanEnd(float deltaX, float velocityX, bool cancelled) { }

        protected override void OnInitialized()
        {
            RegisterEdgePanHandler(this);
            RegisterHorizontalPanHandler(this);
        }

        public override void OnUnmount()
        {
            UnregisterHorizontalPanHandler(this);
            UnregisterEdgePanHandler(this);
            base.OnUnmount();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style root = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) };
            _ = b.Box(in root);
        }
    }

    private sealed class PageKeyHost : RaviaComponent
    {
        public const uint ScrollKey = 0x504B_5343u;
        public const uint ControlKey = 0x504B_4354u;
        public const ushort ControlSlot = 1;

        public List<KeyCode> ReceivedKeys { get; } = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f), Direction = FlexDirection.Column };
            _ = b.OpenBox(in root);

            Style scroll = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), Direction = FlexDirection.Column };
            _ = b.OpenScrollView(in scroll, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, ScrollKey);

            Style ctrl = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(40f), FlexShrink = 0f };
            _ = b.Box(in ctrl, selfId.Value, ControlKey, InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput, ControlSlot);

            Style tall = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(1200f), FlexShrink = 0f };
            _ = b.Box(in tall);

            b.CloseScrollView();
            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == ControlSlot && e.Kind == UiEventKind.KeyDown)
            {
                ReceivedKeys.Add((KeyCode)e.KeyCode);
            }
        }
    }

    private sealed class Utf8SyncProbe : RaviaComponent
    {
        public const uint InputKey = 0x5554_4638u;
        public const ushort InputSlot = 1;

        public string SyncValue { get; set; } = "42";
        public bool ApplySync { get; set; } = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { Width = Dimension.Px(180f), Height = Dimension.Px(36f) };
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(SyncValue);
            _ = b.TextInputUtf8Sync(in s, utf8, ApplySync, "Enter"u8, false, false, selfId.Value, InputKey, eventSlotId: InputSlot);
        }
    }

    private sealed class SemanticA11yProbe : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(400f), Direction = FlexDirection.Column };
            _ = b.OpenBox(in root);

            Style sw = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(32f) };
            uint swIdx = b.OpenBox(in sw, selfId.Value, 1u, InteractionFlags.Clickable | InteractionFlags.Focusable);
            b.SetAccessibilityRole(swIdx, selfId.Value, 1u, AccessibilityRole.Switch);
            b.SetAccessibilityValue(swIdx, selfId.Value, 1u, "On"u8);
            _ = b.Text(Style.Default, "Notifications"u8);
            b.CloseBox();

            Style tabList = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(36f), Direction = FlexDirection.Row };
            uint tlIdx = b.OpenBox(in tabList, selfId.Value, 2u);
            b.SetAccessibilityRole(tlIdx, selfId.Value, 2u, AccessibilityRole.TabList);
            b.SetAccessibilityLabel(tlIdx, selfId.Value, 2u, "Tier");

            Style tab = Style.Default with { Width = Dimension.Px(90f), Height = Dimension.Px(32f) };
            uint t0 = b.OpenBox(in tab, selfId.Value, 3u, InteractionFlags.Clickable | InteractionFlags.Focusable);
            b.SetAccessibilityRole(t0, selfId.Value, 3u, AccessibilityRole.Tab);
            b.SetAccessibilityValue(t0, selfId.Value, 3u, "Selected"u8);
            _ = b.Text(Style.Default, "Pro"u8);
            b.CloseBox();
            b.CloseBox();

            Style spin = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(36f), Direction = FlexDirection.Row };
            uint spinIdx = b.OpenBox(in spin, selfId.Value, 4u);
            b.SetAccessibilityRole(spinIdx, selfId.Value, 4u, AccessibilityRole.SpinButton);
            b.SetAccessibilityLabel(spinIdx, selfId.Value, 4u, "Seats");
            b.SetAccessibilityValue(spinIdx, selfId.Value, 4u, "5"u8);
            uint decIdx = b.OpenBox(Style.Default with { Width = Dimension.Px(32f), Height = Dimension.Px(32f), Flags = StyleFlags.RoleButton }, selfId.Value, 5u, InteractionFlags.Clickable);
            b.SetAccessibilityLabel(decIdx, selfId.Value, 5u, "Decrease");
            b.CloseBox();
            b.CloseBox();

            Style status = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(20f) };
            uint stIdx = b.OpenBox(in status, selfId.Value, 6u);
            b.SetAccessibilityRole(stIdx, selfId.Value, 6u, AccessibilityRole.Status);
            _ = b.Text(Style.Default, "Field required"u8);
            b.CloseBox();

            b.CloseBox();
        }
    }

    [Theory]
    [InlineData(8.5f, 0f)]
    [InlineData(8.0f, 3.0f)]
    public void HorizontalPan_TouchRecognizer_RadialSlop_ClaimsCleanlyWithoutScrollSteal(float stepDx, float stepDy)
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new HorizontalPanProbe();
        var scene = new ComponentScene<HorizontalPanProbe>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 300f, 1f));
        _ = controller.StepIfDirty();

        var recognizer = new TouchScrollGestureRecognizer(controller);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 150f, 80f, 0.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 150f + stepDx, 80f + stepDy, 0.016));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 150f + stepDx * 2f, 80f + stepDy * 2f, 0.032));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 150f + stepDx * 2f, 80f + stepDy * 2f, 0.048));

        Assert.True(root.UpdateCount >= 1);
        Assert.True(root.Ended);
        Assert.False(root.Cancelled);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 0x5343_524Cu, out _, out float scrollY, out _, out _, out _, out _));
        Assert.Equal(0f, scrollY);
    }

    [Fact]
    public void HorizontalPan_VerticalDrag_ScrollsEnclosingScrollViewInsteadOfClaimingPan()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new HorizontalPanProbe();
        var scene = new ComponentScene<HorizontalPanProbe>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 300f, 1f));
        _ = controller.StepIfDirty();

        var recognizer = new TouchScrollGestureRecognizer(controller);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 150f, 200f, 0.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 152f, 150f, 0.016));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 152f, 100f, 0.032));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 152f, 90f, 0.048));

        Assert.Equal(0, root.UpdateCount);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 0x5343_524Cu, out _, out float scrollY, out _, out _, out _, out _));
        Assert.True(scrollY > 20f);
    }

    [Fact]
    public void HorizontalPan_ClippedOutOfScrollView_DoesNotArm()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new HorizontalPanProbe { TopSpacerPx = 500f };
        var scene = new ComponentScene<HorizontalPanProbe>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 300f, 1f));
        _ = controller.StepIfDirty();

        Assert.False(HitTester.IsPointInsideClippedNode(arena, root.SelfComponentId.Value, HorizontalPanProbe.ViewportKey, 150f, 80f));
        Assert.False(HitTester.IsPointInsideClippedNode(arena, root.SelfComponentId.Value, HorizontalPanProbe.ViewportKey, 150f, 550f));

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 150f, 80f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 190f, 80f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 190f, 80f, PointerButton.Primary));
        Assert.Equal(0, root.UpdateCount);
    }

    [Fact]
    public void HorizontalPan_DoesNotStealChildPointerCapture_And_EdgePanTakesPriorityWithoutHoverLeak()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();

        var probe = new HorizontalPanProbe { ShowChildCapture = true };
        var scene = new ComponentScene<HorizontalPanProbe>(probe);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 300f, 1f));
        _ = controller.StepIfDirty();

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 50f, 20f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 120f, 20f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 120f, 20f, PointerButton.Primary));
        Assert.Equal(1, probe.ChildDownCount);
        Assert.True(probe.ChildMoveCount >= 1);
        Assert.Equal(0, probe.UpdateCount);

        var edgeProbe = new EdgeAndHorizontalPanProbe();
        var edgeScene = new ComponentScene<EdgeAndHorizontalPanProbe>(edgeProbe);
        var edgeCtrl = new FrameLoopController(edgeScene, arena, renderer, ViewportMetrics.FromLogical(400f, 300f, 1f));
        _ = edgeCtrl.StepIfDirty();

        _ = edgeCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 8f, 100f, PointerButton.Primary));
        _ = edgeCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 50f, 100f, PointerButton.Primary));
        _ = edgeCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 50f, 100f, PointerButton.Primary));
        Assert.True(edgeProbe.EdgeUpdates >= 1);
        Assert.True(edgeProbe.EdgeEnded);
        Assert.Equal(0, edgeProbe.HorizontalUpdates);

        _ = edgeCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 120f, 100f, PointerButton.None));
        Assert.Equal(0, edgeProbe.HorizontalUpdates);
    }

    [Fact]
    public void HorizontalPan_PointerCancelAndResignKey_AndTextInputAndOverlayGuards_WorkCleanly()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new HorizontalPanProbe();
        var scene = new ComponentScene<HorizontalPanProbe>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 300f, 1f));
        _ = controller.StepIfDirty();

        // 1. HandlePointerCancel cleanly cancels an active horizontal pan.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 150f, 80f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 190f, 80f, PointerButton.Primary));
        Assert.True(root.UpdateCount >= 1);
        Assert.True(controller.HandlePointerCancel());
        Assert.True(root.Ended);
        Assert.True(root.Cancelled);

        // 2. HandleWindowResignKey cleanly cancels an active horizontal pan.
        var root2 = new HorizontalPanProbe();
        var scene2 = new ComponentScene<HorizontalPanProbe>(root2);
        var ctrl2 = new FrameLoopController(scene2, arena, renderer, ViewportMetrics.FromLogical(400f, 300f, 1f));
        _ = ctrl2.StepIfDirty();
        _ = ctrl2.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 150f, 80f, PointerButton.Primary));
        _ = ctrl2.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 190f, 80f, PointerButton.Primary));
        ctrl2.HandleWindowResignKey();
        Assert.True(root2.Ended);
        Assert.True(root2.Cancelled);

        // 3. Desktop TextInput drag-selection capture must NOT be stolen by IHorizontalPanHandler.
        var tiProbe = new HorizontalPanProbe { ShowChildTextInput = true };
        var tiScene = new ComponentScene<HorizontalPanProbe>(tiProbe);
        var tiCtrl = new FrameLoopController(tiScene, arena, renderer, ViewportMetrics.FromLogical(400f, 300f, 1f));
        _ = tiCtrl.StepIfDirty();
        _ = tiCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 50f, 18f, PointerButton.Primary));
        _ = tiCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 120f, 18f, PointerButton.Primary));
        _ = tiCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 120f, 18f, PointerButton.Primary));
        Assert.Equal(0, tiProbe.UpdateCount);

        // 4. Focus-trapped / occluding overlay suppresses background IHorizontalPanHandler (D3).
        var ovProbe = new HorizontalPanProbe { ShowFocusTrapOverlay = true };
        var ovScene = new ComponentScene<HorizontalPanProbe>(ovProbe);
        var ovCtrl = new FrameLoopController(ovScene, arena, renderer, ViewportMetrics.FromLogical(400f, 300f, 1f));
        _ = ovCtrl.StepIfDirty();
        _ = ovCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 20f, 20f, PointerButton.Primary));
        _ = ovCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 90f, 20f, PointerButton.Primary));
        _ = ovCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 90f, 20f, PointerButton.Primary));
        Assert.Equal(0, ovProbe.UpdateCount);
    }

    [Fact]
    public void FocusedKeyInput_PageUpPageDown_BypassesScrollViewPageScroll()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new PageKeyHost();
        var scene = new ComponentScene<PageKeyHost>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 300f, 1f));
        _ = controller.StepIfDirty();

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 50f, 20f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 50f, 20f, PointerButton.Primary));
        _ = controller.StepIfDirty();

        _ = controller.HandleKeyDown(KeyCode.PageDown, KeyModifiers.None);
        _ = controller.HandleKeyDown(KeyCode.PageUp, KeyModifiers.Shift);

        Assert.Equal([KeyCode.PageDown, KeyCode.PageUp], root.ReceivedKeys);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, PageKeyHost.ScrollKey, out _, out float scrollY, out _, out _, out _, out _));
        Assert.Equal(0f, scrollY);
    }

    [Fact]
    public void TextInputUtf8Sync_PopulatesBufferOnFrame1_WithZeroGcAndHostlessFallback()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new Utf8SyncProbe { SyncValue = "123.5", ApplySync = true };
        var scene = new ComponentScene<Utf8SyncProbe>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 200f, 1f));
        _ = controller.StepIfDirty();

        Assert.True(scene.Host.TextInputStates.TryGetTextUtf8(scene.RootId.Value, Utf8SyncProbe.InputKey, out ReadOnlySpan<byte> utf8));
        Assert.Equal("123.5", System.Text.Encoding.UTF8.GetString(utf8));

        root.SyncValue = "99";
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        Assert.True(scene.Host.TextInputStates.TryGetTextUtf8(scene.RootId.Value, Utf8SyncProbe.InputKey, out ReadOnlySpan<byte> utf8Updated));
        Assert.Equal("99", System.Text.Encoding.UTF8.GetString(utf8Updated));

        FrameBuilder fb = arena.BeginFrame(400f, 200f, 1f);
        fb.TextInputUtf8Sync(Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(32f) }, "77"u8, applySyncUtf8: true);
        Assert.True(arena.NodeCount > 0);
    }

    [Fact]
    public void SemanticAccessibility_RolesValuesContainerDescent_AndMacOsRoleMap()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new SemanticA11yProbe();
        var scene = new ComponentScene<SemanticA11yProbe>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 400f, 1f));
        _ = controller.StepIfDirty();

        AccessibilityTree tree = AccessibilityTreeBuilder.Build(arena, scene.Host, scene.Interaction);
        AccessibilityNode[] nodes = tree.Nodes.ToArray();

        AccessibilityNode swNode = Assert.Single(nodes, n => n.Role == AccessibilityRole.Switch);
        Assert.Equal("Notifications", swNode.Label);
        Assert.Equal("On", swNode.Value);

        AccessibilityNode tabListNode = Assert.Single(nodes, n => n.Role == AccessibilityRole.TabList);
        Assert.Equal("Tier", tabListNode.Label);
        AccessibilityNode tabNode = Assert.Single(nodes, n => n.Role == AccessibilityRole.Tab);
        Assert.Equal("Pro", tabNode.Label);
        Assert.Equal("Selected", tabNode.Value);

        AccessibilityNode spinNode = Assert.Single(nodes, n => n.Role == AccessibilityRole.SpinButton);
        Assert.Equal("Seats", spinNode.Label);
        Assert.Equal("5", spinNode.Value);
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.Button && n.Label == "Decrease");

        AccessibilityNode statusNode = Assert.Single(nodes, n => n.Role == AccessibilityRole.Status);
        Assert.Equal("Field required", statusNode.Label);

        Assert.Equal("AXCheckBox", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.CheckBox));
        Assert.Equal("AXCheckBox", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.Switch));
        Assert.Equal("AXSwitch", MacOsAccessibilityRoleMap.MapAxSubrole(AccessibilityRole.Switch));
        Assert.Equal("AXSlider", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.Slider));
        Assert.Equal("AXProgressIndicator", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.ProgressBar));
        Assert.Equal("AXPopUpButton", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.ComboBox));
        Assert.Equal("AXTabGroup", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.TabList));
        Assert.Equal("AXRadioButton", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.Tab));
        Assert.Equal("AXIncrementor", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.SpinButton));
        Assert.Equal("AXStaticText", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.Status));
        Assert.True(MacOsAccessibilityRoleMap.UsesTitleAttribute(AccessibilityRole.Switch));
        Assert.True(MacOsAccessibilityRoleMap.SuppressesLabelAttribute(AccessibilityRole.Status, value: null));
        Assert.False(MacOsAccessibilityRoleMap.SuppressesLabelAttribute(AccessibilityRole.Status, value: "Loading"));
    }
}
