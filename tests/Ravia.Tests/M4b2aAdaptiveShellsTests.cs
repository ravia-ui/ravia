using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

public sealed class M4b2aAdaptiveShellsTests
{
    private sealed class AdaptiveTestShell : RaviaComponent
    {
        private static readonly AdaptiveDestination[] s_destinations =
        [
            new("home", "Home", RaviaIcon.Home),
            new("explore", "Explore", RaviaIcon.Search, BadgeCount: 4),
            new("settings", "Settings", RaviaIcon.Settings, BadgeCount: 120),
        ];

        private static readonly RenderFragmentDelegate s_bodyThunk = static (owner, ref b, ownerId, _) =>
            ((AdaptiveTestShell)owner).RenderBody(ref b, ownerId);

        private static readonly RenderFragmentDelegate s_masterThunk = static (owner, ref b, ownerId, _) =>
            ((AdaptiveTestShell)owner).RenderMaster(ref b, ownerId);

        private static readonly RenderFragmentDelegate s_detailThunk = static (owner, ref b, _, _) =>
        {
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenBox(in s);
            Style t = Style.Default with { FontSize = 16f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, "Detail Pane"u8);
            b.CloseBox();
        };

        private static readonly RenderFragmentDelegate s_emptyThunk = static (_, ref b, _, _) =>
        {
            Style t = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted) };
            _ = b.Text(in t, "Empty Detail"u8);
        };

        private static readonly RenderFragmentDelegate s_headerThunk = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with { Width = Dimension.Px(180f), Height = Dimension.Px(28f) };
            _ = b.Box(in s, componentId: 0, stableKey: HeaderMarkKey);
        };

        private static readonly RenderFragmentDelegate s_railHeaderThunk = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with { Width = Dimension.Px(24f), Height = Dimension.Px(24f) };
            _ = b.Box(in s, componentId: 0, stableKey: RailHeaderMarkKey);
        };

        public const uint HeaderMarkKey = 0x4844_524Du;
        public const uint RailHeaderMarkKey = 0x5248_4452u;

        private static readonly RaviaCallbackDelegate<int> s_onTabChanged = static (owner, idx) =>
        {
            var self = (AdaptiveTestShell)owner;
            self.SelectedTab = idx;
            self.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<bool> s_onHasDetailChanged = static (owner, next) =>
        {
            var self = (AdaptiveTestShell)owner;
            self.HasDetail = next;
            self.StateHasChanged();
        };

        public const uint MasterScrollKey = 0x4D53_5452u;
        public int SelectedTab { get; set; }
        public bool HasDetail { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out AdaptiveScaffold? scaffold, out ComponentId scaffoldId))
            {
                scaffold = new AdaptiveScaffold();
                scaffoldId = b.MountChild(selfId, 1u, 0u, scaffold);
            }

            scaffold.Destinations = s_destinations;
            scaffold.SelectedIndex = SelectedTab;
            scaffold.SelectedIndexChanged = new RaviaCallback<int>(this, s_onTabChanged);
            scaffold.Header = new RenderFragment(this, selfId, s_headerThunk);
            scaffold.RailHeader = new RenderFragment(this, selfId, s_railHeaderThunk);
            scaffold.Body = new RenderFragment(this, selfId, s_bodyThunk);
            b.RenderChild(scaffold, scaffoldId, paramsChanged: true);
        }

        private void RenderBody(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 2u, 0u, out SplitView? split, out ComponentId splitId))
            {
                split = new SplitView();
                splitId = b.MountChild(selfId, 2u, 0u, split);
            }

            split.HasDetail = HasDetail;
            split.HasDetailChanged = new RaviaCallback<bool>(this, s_onHasDetailChanged);
            split.Master = new RenderFragment(this, selfId, s_masterThunk);
            split.Detail = new RenderFragment(this, selfId, s_detailThunk);
            split.EmptyDetail = new RenderFragment(this, selfId, s_emptyThunk);
            b.RenderChild(split, splitId, paramsChanged: true);
        }

        private void RenderMaster(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), Direction = FlexDirection.Column };
            _ = b.OpenScrollView(in s, ScrollDirection.Vertical, true, selfId.Value, MasterScrollKey, InteractionFlags.Scrollable, 0);
            Style inner = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(1200f), FlexShrink = 0f };
            _ = b.Box(in inner);
            b.CloseScrollView();
        }
    }

    private sealed class SizingMockRenderer(RaviaGpuContext ctx) : IFrameRenderer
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

    [Fact]
    public void AdaptiveScaffold_Switches_Compact_Medium_Expanded_And_TouchTargets_Are_AtLeast_44pt()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new AdaptiveTestShell();
        var scene = new ComponentScene<AdaptiveTestShell>(root);
        var controller = new FrameLoopController(
            scene,
            arena,
            new SizingMockRenderer(ctx),
            ViewportMetrics.FromLogical(400f, 800f, 1f, SafeAreaInsets.Zero, InputModality.Touch));

        // 1. Compact (< 600 pt): root direction is Column (Body + Bottom Bar) and SplitView is single-pane (Column).
        _ = controller.StepIfDirty();
        Assert.Equal(FlexDirection.Column, arena.ActiveNodes[(int)arena.RootNodeIndex].Style.Direction);
        AssertHasSplitDirection(arena, FlexDirection.Column);
        AssertAllButtonsMeetTouchMinHeight(arena, ControlMetrics.MinTouchTargetPt);

        // 2. Medium (700 pt): root direction switches to Row (NavigationRail 76 pt + Body) with RailHeader (clipped, <= 76 pt) and SplitView two-pane Row.
        _ = controller.HandleResize(ViewportMetrics.FromLogical(700f, 900f, 1f, SafeAreaInsets.Zero, InputModality.Touch));
        _ = controller.StepIfDirty();
        Assert.Equal(FlexDirection.Row, arena.ActiveNodes[(int)arena.RootNodeIndex].Style.Direction);
        AssertHasBoxWidth(arena, 76f); // NavigationRail width
        AssertHasKey(arena, AdaptiveTestShell.RailHeaderMarkKey, expectedPresent: true);
        AssertHasKey(arena, AdaptiveTestShell.HeaderMarkKey, expectedPresent: false);
        AssertHasSplitDirection(arena, FlexDirection.Row);
        AssertAllButtonsMeetTouchMinHeight(arena, ControlMetrics.MinTouchTargetPt);

        // 3. Expanded (1024 pt): root direction stays Row (Sidebar 248 pt + Body) with full Header and SplitView renders two-pane Row with 320 pt Master.
        _ = controller.HandleResize(ViewportMetrics.FromLogical(1024f, 800f, 1f, SafeAreaInsets.Zero, InputModality.Touch));
        _ = controller.StepIfDirty();
        Assert.Equal(FlexDirection.Row, arena.ActiveNodes[(int)arena.RootNodeIndex].Style.Direction);
        AssertHasBoxWidth(arena, 248f); // Expanded Sidebar width
        AssertHasBoxWidth(arena, 320f); // SplitView MasterWidth
        AssertHasKey(arena, AdaptiveTestShell.HeaderMarkKey, expectedPresent: true);
        AssertHasKey(arena, AdaptiveTestShell.RailHeaderMarkKey, expectedPresent: false);
        AssertHasSplitDirection(arena, FlexDirection.Row);
        AssertAllButtonsMeetTouchMinHeight(arena, ControlMetrics.MinTouchTargetPt);
    }

    private sealed class TouchSizingAllControlsHarness(OverlayController overlays) : RaviaComponent
    {
        private static readonly RaviaMenuItem[] s_items =
        [
            new("a", "Alpha", RaviaIcon.Edit),
            new("b", "Beta", RaviaIcon.Share),
        ];

        private static readonly float[] s_detents = [0.25f, 0.55f, 0.85f];
        private static readonly RenderFragmentDelegate s_hostChild = static (o, ref b, id, _) => ((TouchSizingAllControlsHarness)o).RenderBody(ref b, id);
        private static readonly RenderFragmentDelegate s_trigger = static (_, ref b, _, _) => { Style s = Style.Default with { Width = Dimension.Px(60f), Height = Dimension.Px(44f) }; _ = b.Box(in s); };
        private static readonly RenderFragmentDelegate s_sheetChild = static (_, ref b, _, _) => { Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(40f) }; _ = b.Box(in s); };
        private static readonly RaviaCallbackDelegate<bool> s_noopBool = static (_, _) => { };
        private static readonly RaviaCallbackDelegate<string> s_noopStr = static (_, _) => { };
        private static readonly RaviaCallbackDelegate<int> s_noopInt = static (_, _) => { };

        public bool ShowMenu { get; set; }
        public bool ShowSheet { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out OverlayHost? host, out ComponentId hostId))
            {
                host = new OverlayHost();
                hostId = b.MountChild(selfId, 1u, 0u, host);
            }

            host.Controller = overlays;
            host.ChildContent = new RenderFragment(this, selfId, s_hostChild);
            b.RenderChild(host, hostId, paramsChanged: true, forceRender: true);
        }

        private void RenderBody(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), Direction = FlexDirection.Column };
            _ = b.OpenBox(in root);

            if (ShowMenu)
            {
                if (!b.TryGetChild(selfId, 2u, 0u, out Menu? menu, out ComponentId menuId))
                {
                    menu = new Menu();
                    menuId = b.MountChild(selfId, 2u, 0u, menu);
                }

                menu.IsOpen = true;
                menu.IsOpenChanged = new RaviaCallback<bool>(this, s_noopBool);
                menu.Items = s_items;
                menu.OnSelect = new RaviaCallback<string>(this, s_noopStr);
                menu.Trigger = new RenderFragment(this, selfId, s_trigger);
                b.RenderChild(menu, menuId, paramsChanged: true, forceRender: true);
            }

            if (ShowSheet)
            {
                if (!b.TryGetChild(selfId, 3u, 0u, out BottomSheet? sheet, out ComponentId sheetId))
                {
                    sheet = new BottomSheet();
                    sheetId = b.MountChild(selfId, 3u, 0u, sheet);
                }

                sheet.IsVisible = true;
                sheet.Detents = s_detents;
                sheet.DetentIndex = 0;
                sheet.DetentIndexChanged = new RaviaCallback<int>(this, s_noopInt);
                sheet.ChildContent = new RenderFragment(this, selfId, s_sheetChild);
                b.RenderChild(sheet, sheetId, paramsChanged: true, forceRender: true);
            }

            b.CloseBox();
        }
    }

    [Fact]
    public void InputModalityTouch_Enforces_AtLeast_44pt_On_MenuRows_ConfirmDialogButtons_And_SheetHandles()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var overlays = new OverlayController();
        var root = new TouchSizingAllControlsHarness(overlays) { ShowMenu = true, ShowSheet = true };
        var scene = new ComponentScene<TouchSizingAllControlsHarness>(root);
        var controller = new FrameLoopController(
            scene,
            arena,
            new SizingMockRenderer(ctx),
            ViewportMetrics.FromLogical(400f, 800f, 1f, SafeAreaInsets.Zero, InputModality.Touch));

        // 1. Open Menu + Persistent BottomSheet under Touch modality.
        _ = controller.StepIfDirty();
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        int menuRowsChecked = 0;
        bool bottomSheetHandleChecked = false;
        for (int i = 0; i < nodes.Length; i++)
        {
            if ((nodes[i].Style.Flags & StyleFlags.RoleButton) != 0 && boxes[i].Width > 1f)
            {
                Assert.True(boxes[i].Height >= ControlMetrics.MinTouchTargetPt, $"Menu/Sheet button node {i} height {boxes[i].Height} < 44pt");
                menuRowsChecked++;
            }

            if (nodes[i].StableKey == 0x4254_484Eu) // BottomSheet HandleKey
            {
                Assert.True(boxes[i].Height >= ControlMetrics.MinTouchTargetPt, $"BottomSheet handle height {boxes[i].Height} < 44pt");
                bottomSheetHandleChecked = true;
            }
        }

        Assert.True(menuRowsChecked >= 2);
        Assert.True(bottomSheetHandleChecked);

        // 2. Open ConfirmDialog under Touch modality -> Cancel & Confirm buttons >= 44 pt.
        root.ShowMenu = false;
        root.ShowSheet = false;
        _ = overlays.ShowConfirmAsync(new ConfirmDialogOptions("Delete?", "Permanent.", IsDestructive: true));
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        int dialogButtonsChecked = 0;
        nodes = arena.ActiveNodes;
        boxes = arena.ActiveLayoutBoxes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].StableKey is 0x4346_434Eu or 0x4346_4F4Bu) // ConfirmDialog CancelKey / ConfirmKey
            {
                Assert.True(boxes[i].Height >= ControlMetrics.MinTouchTargetPt, $"ConfirmDialog button height {boxes[i].Height} < 44pt");
                dialogButtonsChecked++;
            }
        }

        Assert.Equal(2, dialogButtonsChecked);
        Assert.True(overlays.DismissTopModal());

        // 3. Open compact modal sheet under Touch modality -> drag handle >= 44 pt.
        _ = overlays.ShowSheetAsync<int>(new SheetOptions("Touch Sheet"), static () => new AdaptiveTestShell());
        _ = controller.StepIfDirty();
        bool modalHandleChecked = false;
        nodes = arena.ActiveNodes;
        boxes = arena.ActiveLayoutBoxes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if ((nodes[i].InteractionFlags & InteractionFlags.PointerCapture) != 0 && boxes[i].Width >= 300f)
            {
                Assert.True(boxes[i].Height >= ControlMetrics.MinTouchTargetPt, $"Modal sheet handle height {boxes[i].Height} < 44pt");
                modalHandleChecked = true;
            }
        }

        Assert.True(modalHandleChecked);
        Assert.True(overlays.DismissTopModal());
    }

    private static void AssertHasBoxWidth(FrameArena arena, float expectedWidth)
    {
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        for (int i = 0; i < boxes.Length; i++)
        {
            if (MathF.Abs(boxes[i].Width - expectedWidth) < 1f)
            {
                return;
            }
        }

        Assert.Fail($"Expected a laid-out box with width ~{expectedWidth} pt.");
    }

    private static void AssertHasSplitDirection(FrameArena arena, FlexDirection expected)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].StableKey == 0x5350_4C56u) // SplitView HostBoxKey
            {
                Assert.Equal(expected, nodes[i].Style.Direction);
                return;
            }
        }

        Assert.Fail("Expected SplitView host node in arena.");
    }

    [Fact]
    public void SplitView_Compact_Escape_And_Back_Dismiss_Detail_While_Preserving_MasterScroll()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new AdaptiveTestShell { HasDetail = false };
        var scene = new ComponentScene<AdaptiveTestShell>(root);
        var controller = new FrameLoopController(
            scene,
            arena,
            new SizingMockRenderer(ctx),
            ViewportMetrics.FromLogical(400f, 800f, 1f));
        _ = controller.StepIfDirty();

        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, AdaptiveTestShell.MasterScrollKey, 0f, 210f, scene.Host);
        _ = controller.StepIfDirty();

        // Open detail in compact mode and settle animation.
        root.HasDetail = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.True(controller.CanHandleBack);
        // Desktop Escape closes SplitView compact detail (HandlesEscape == true).
        Assert.True(controller.HandleKeyDown(KeyCode.Escape));
        Assert.False(root.HasDetail);

        // Re-open and dismiss with HandleBack().
        root.HasDetail = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        Assert.True(controller.HandleBack());
        Assert.False(root.HasDetail);

        // Re-open and dismiss with left-edge swipe right (interactive IEdgePanHandler)!
        root.HasDetail = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        // Low-progress swipe (< 35%) with slight backtrack cancels smoothly without closing Detail.
        var recognizer = new TouchScrollGestureRecognizer(controller);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 8f, 300f, 0.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 60f, 300f, 0.10));
        _ = controller.StepIfDirty();
        Assert.True(controller.HasActiveEdgePan);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 56f, 300f, 0.20));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 56f, 300f, 0.25));
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.True(root.HasDetail);

        // Full swipe >= 35% (220 / 400 = 55%) dismisses SplitView compact Detail back to Master!
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 8f, 300f, 1.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 2, 220f, 300f, 1.05));
        _ = controller.StepIfDirty();
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, 220f, 300f, 1.08));
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.False(root.HasDetail);
        Assert.False(controller.HasActiveAnimations);

        // Master scroll offset remained intact across DisplayNone hide/show.
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, AdaptiveTestShell.MasterScrollKey, out _, out float y, out _, out _, out _, out _));
        Assert.Equal(210f, y, precision: 2);
    }

    private static void AssertHasKey(FrameArena arena, uint stableKey, bool expectedPresent)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        bool found = false;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].StableKey == stableKey)
            {
                found = true;
                break;
            }
        }

        Assert.Equal(expectedPresent, found);
    }

    [Fact]
    public void AdaptiveScaffold_HeaderFooter_Badges_And_DestinationClick_Work()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new AdaptiveTestShell { SelectedTab = 0 };
        var scene = new ComponentScene<AdaptiveTestShell>(root);
        var controller = new FrameLoopController(
            scene,
            arena,
            new SizingMockRenderer(ctx),
            ViewportMetrics.FromLogical(1024f, 768f, 1f, SafeAreaInsets.Zero, InputModality.Pointer));
        _ = controller.StepIfDirty();

        // Click the second destination button in the expanded sidebar.
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        int btnIdx = 0;
        float clickX = 0f;
        float clickY = 0f;
        for (int i = 0; i < nodes.Length; i++)
        {
            if ((nodes[i].Style.Flags & StyleFlags.RoleButton) != 0 && boxes[i].Width > 1f)
            {
                if (btnIdx == 1)
                {
                    clickX = boxes[i].X + (boxes[i].Width * 0.5f);
                    clickY = boxes[i].Y + (boxes[i].Height * 0.5f);
                    break;
                }

                btnIdx++;
            }
        }

        Assert.True(clickX > 0f && clickY > 0f);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, clickX, clickY));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, clickX, clickY, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, clickX, clickY, PointerButton.Primary));
        Assert.Equal(1, root.SelectedTab);

        var d1 = new AdaptiveDestination("x", "Explore", RaviaIcon.Home, BadgeCount: 120);
        Assert.Equal("Explore", d1.Label);
        Assert.Equal(120, d1.BadgeCount);
    }

    [Fact]
    public void ControlMetrics_Resolves_Touch_And_Pointer_Dimensions()
    {
        Assert.Equal(44f, ControlMetrics.ResolveMinHeight(InputModality.Touch, 32f));
        Assert.Equal(48f, ControlMetrics.ResolveMinHeight(InputModality.Touch, 32f, 48f));
        Assert.Equal(32f, ControlMetrics.ResolveMinHeight(InputModality.Pointer, 32f));
        Assert.Equal(44f, ControlMetrics.ResolveMinWidth(InputModality.Touch, 30f));
        Assert.Equal(10f, ControlMetrics.ResolveHitPadding(InputModality.Touch));
        Assert.Equal(6f, ControlMetrics.ResolveHitPadding(InputModality.Pointer));
    }

    private static void AssertAllButtonsMeetTouchMinHeight(FrameArena arena, float minPt)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        int checkedCount = 0;
        for (int i = 0; i < nodes.Length; i++)
        {
            if ((nodes[i].Style.Flags & StyleFlags.RoleButton) != 0 &&
                (nodes[i].Style.Flags & StyleFlags.DisplayNone) == 0)
            {
                checkedCount++;
                Assert.True(boxes[i].Height >= minPt, $"Touch button node {i} height {boxes[i].Height} < {minPt}");
            }
        }

        Assert.True(checkedCount >= 3, "Expected at least 3 rendered AdaptiveScaffold destination buttons.");
    }
}
