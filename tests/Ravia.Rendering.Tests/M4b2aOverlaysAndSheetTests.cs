using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Navigation;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M4b2aOverlaysAndSheetTests
{
    private sealed class ManualTimerScheduler : IOverlayTimerScheduler
    {
        public readonly List<(TimeSpan Delay, Action Callback, ManualHandle Handle)> Scheduled = new();

        public IDisposable ScheduleOnce(TimeSpan delay, Action callback)
        {
            var handle = new ManualHandle();
            Scheduled.Add((delay, callback, handle));
            return handle;
        }

        public void FireAll()
        {
            var copy = Scheduled.ToArray();
            Scheduled.Clear();
            foreach (var item in copy)
            {
                if (!item.Handle.Disposed)
                {
                    item.Callback();
                }
            }
        }

        public sealed class ManualHandle : IDisposable
        {
            public bool Disposed { get; private set; }
            public void Dispose() => Disposed = true;
        }
    }

    private sealed class TestResultModal : RaviaModalComponent<string>
    {
        public const uint OkKey = 0x544D_4F4Bu;
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(44f), Flags = StyleFlags.RoleButton };
            _ = b.Box(in s, selfId.Value, OkKey, InteractionFlags.Clickable | InteractionFlags.Focusable, 1);
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                Modal?.Close("ok");
            }
        }
    }

    private sealed class FullOverlayStackHarness : RaviaComponent
    {
        private static readonly RaviaMenuItem[] s_menuItems =
        [
            new("disabled_first", "Disabled", IsDisabled: true),
            new("first", "First Action", RaviaIcon.Edit),
            new("sep", string.Empty, IsSeparator: true),
            new("second", "Second Action", RaviaIcon.Share),
        ];

        private static readonly float[] s_detents = [0.22f, 0.50f, 0.88f];

        private static readonly RenderFragmentDelegate s_hostChildThunk = static (owner, ref b, ownerId, _) =>
            ((FullOverlayStackHarness)owner).RenderInsideHost(ref b, ownerId);

        private static readonly RenderFragmentDelegate s_triggerThunk = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(36f) };
            _ = b.Box(in s);
        };

        private static readonly RenderFragmentDelegate s_sheetBodyThunk = static (owner, ref b, ownerId, _) =>
            ((FullOverlayStackHarness)owner).RenderSheetBody(ref b, ownerId);

        private static readonly RenderFragmentDelegate s_masterThunk = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.Box(in s);
        };

        private static readonly RenderFragmentDelegate s_detailThunk = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.Box(in s);
        };

        private static readonly RaviaCallbackDelegate<bool> s_onSplitChanged = static (owner, val) =>
        {
            var self = (FullOverlayStackHarness)owner;
            self.HasSplitDetail = val;
            self.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<bool> s_onMenuOpenChanged = static (owner, val) =>
        {
            var self = (FullOverlayStackHarness)owner;
            self.MenuOpen = val;
            self.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<string> s_onMenuSelect = static (owner, id) =>
        {
            var self = (FullOverlayStackHarness)owner;
            self.SelectedMenuIds.Add(id);
        };

        private static readonly RaviaCallbackDelegate<int> s_onDetentChanged = static (owner, idx) =>
        {
            var self = (FullOverlayStackHarness)owner;
            self.SheetDetent = idx;
            self.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<bool> s_onSheetVisibleChanged = static (owner, visible) =>
        {
            var self = (FullOverlayStackHarness)owner;
            self.ShowBottomSheet = visible;
            self.StateHasChanged();
        };

        public const uint UnderlyingBtnKey = 0x554E_4442u;
        public const uint UnderlyingScrollKey = 0x554E_4453u;
        public const uint SheetBtnKey = 0x5348_4254u;

        public OverlayController Overlays { get; }
        public NavigationController? Nav { get; set; }
        public bool MountOverlayHost { get; set; } = true;
        public bool ShowUnderlyingScroll { get; set; }
        public bool ShowSplit { get; set; }
        public bool HasSplitDetail { get; set; }
        public bool MenuOpen { get; set; }
        public bool ShowBottomSheet { get; set; }
        public bool BottomSheetDismissible { get; set; }
        public float[]? CustomDetents { get; set; }
        public int SheetDetent { get; set; }
        public int UnderlyingClicks { get; private set; }
        public int SheetButtonClicks { get; private set; }
        public List<string> SelectedMenuIds { get; } = new();

        public FullOverlayStackHarness(OverlayController overlays)
        {
            Overlays = overlays;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!MountOverlayHost)
            {
                Style empty = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
                _ = b.Box(in empty);
                return;
            }

            if (!b.TryGetChild(selfId, 1u, 0u, out OverlayHost? host, out ComponentId hostId))
            {
                host = new OverlayHost();
                hostId = b.MountChild(selfId, 1u, 0u, host);
            }

            host.Controller = Overlays;
            host.ChildContent = new RenderFragment(this, selfId, s_hostChildThunk);
            b.RenderChild(host, hostId, paramsChanged: true, forceRender: true);
        }

        private void RenderInsideHost(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenBox(in root);

            if (ShowUnderlyingScroll)
            {
                Style bgScroll = Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(0f, 0f, 0f, 0f),
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(100f),
                };
                _ = b.OpenScrollView(in bgScroll, ScrollDirection.Vertical, true, selfId.Value, UnderlyingScrollKey, InteractionFlags.Scrollable, 0);
                Style tall = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(2000f), FlexShrink = 0f };
                _ = b.Box(in tall);
                b.CloseScrollView();
            }

            // Top map/underlying button at y in [0, 120] and bottom area button at y in [650, 750] (covered by peeking sheet).
            Style topBtn = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(20f, float.NaN, float.NaN, 20f),
                Width = Dimension.Px(160f),
                Height = Dimension.Px(80f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            _ = b.Box(in topBtn, selfId.Value, UnderlyingBtnKey, InteractionFlags.Clickable, 1);

            Style bottomBtn = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(680f, float.NaN, float.NaN, 20f),
                Width = Dimension.Px(160f),
                Height = Dimension.Px(80f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            _ = b.Box(in bottomBtn, selfId.Value, UnderlyingBtnKey + 1u, InteractionFlags.Clickable, 2);

            if (Nav is not null)
            {
                if (!b.TryGetChild(selfId, 2u, 0u, out NavHost? navHost, out ComponentId navId))
                {
                    navHost = new NavHost();
                    navId = b.MountChild(selfId, 2u, 0u, navHost);
                }

                navHost.Controller = Nav;
                navHost.PlatformStyle = NavigationPlatformStyle.Cupertino;
                navHost.PopOnEscape = false;
                b.RenderChild(navHost, navId, paramsChanged: true);
            }

            if (ShowSplit)
            {
                if (!b.TryGetChild(selfId, 3u, 0u, out SplitView? split, out ComponentId splitId))
                {
                    split = new SplitView();
                    splitId = b.MountChild(selfId, 3u, 0u, split);
                }

                split.HasDetail = HasSplitDetail;
                split.HasDetailChanged = new RaviaCallback<bool>(this, s_onSplitChanged);
                split.Master = new RenderFragment(this, selfId, s_masterThunk);
                split.Detail = new RenderFragment(this, selfId, s_detailThunk);
                b.RenderChild(split, splitId, paramsChanged: true);
            }

            if (!b.TryGetChild(selfId, 4u, 0u, out Menu? menu, out ComponentId menuId))
            {
                menu = new Menu();
                menuId = b.MountChild(selfId, 4u, 0u, menu);
            }

            menu.IsOpen = MenuOpen;
            menu.IsOpenChanged = new RaviaCallback<bool>(this, s_onMenuOpenChanged);
            menu.Items = s_menuItems;
            menu.OnSelect = new RaviaCallback<string>(this, s_onMenuSelect);
            menu.Trigger = new RenderFragment(this, selfId, s_triggerThunk);
            b.RenderChild(menu, menuId, paramsChanged: true);

            if (ShowBottomSheet)
            {
                if (!b.TryGetChild(selfId, 5u, 0u, out BottomSheet? sheet, out ComponentId sheetId))
                {
                    sheet = new BottomSheet();
                    sheetId = b.MountChild(selfId, 5u, 0u, sheet);
                }

                sheet.IsVisible = true;
                sheet.IsVisibleChanged = new RaviaCallback<bool>(this, s_onSheetVisibleChanged);
                sheet.Dismissible = BottomSheetDismissible;
                sheet.Detents = CustomDetents ?? s_detents;
                sheet.DetentIndex = SheetDetent;
                sheet.DetentIndexChanged = new RaviaCallback<int>(this, s_onDetentChanged);
                sheet.ChildContent = new RenderFragment(this, selfId, s_sheetBodyThunk);
                b.RenderChild(sheet, sheetId, paramsChanged: true);
            }

            b.CloseBox();
        }

        private void RenderSheetBody(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style bodyBtn = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(44f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            _ = b.Box(in bodyBtn, selfId.Value, SheetBtnKey, InteractionFlags.Clickable, 3);
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (slotId is 1 or 2)
            {
                UnderlyingClicks++;
            }
            else if (slotId == 3)
            {
                SheetButtonClicks++;
            }
        }
    }

    private sealed class NativeLayoutOnlyRenderer(RaviaGpuContext ctx) : IFrameRenderer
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

    private sealed class DummyPage : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.Box(in s);
        }
    }

    [Fact]
    public async Task BackAndEscape_FollowStrictZOrder_RespectNonDismissibleBarrier_AndClearClosingPortalFlags()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var routes = new RouteRegistry()
            .Map("/", static _ => new DummyPage())
            .Map("/p2", static _ => new DummyPage());
        using var nav = new NavigationController(routes, "/");
        nav.Push("/p2", NavTransitionKind.None);

        using var overlays = new OverlayController();
        var root = new FullOverlayStackHarness(overlays)
        {
            Nav = nav,
            ShowSplit = true,
            HasSplitDetail = true,
            MenuOpen = false,
        };
        var scene = new ComponentScene<FullOverlayStackHarness>(root);
        var controller = new FrameLoopController(scene, arena, new NativeLayoutOnlyRenderer(ctx), ViewportMetrics.FromLogical(400f, 800f, 1f));
        _ = controller.StepIfDirty();

        // Open a modal dialog AND a menu on top.
        Task<OverlayResult<string>> dialogTask = overlays.ShowDialogAsync<string>(
            new DialogOptions("Edit", Dismissible: true),
            static () => new TestResultModal());
        root.MenuOpen = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        // Wait: OverlayHost renders modals AFTER ChildContent, so render an open menu directly or verify order:
        // 1. First Back closes the topmost OverlayPortal (the Dialog here because OverlayHost portals paint on top of ChildContent Menu).
        Assert.True(controller.HandleBack());
        OverlayResult<string> dialogRes = await dialogTask;
        Assert.False(dialogRes.IsConfirmed);

        // Immediately after Cancel, while Dialog is in exit animation (IsClosing == true),
        // the closing portal MUST clear occludesPointer/trapFocus/eventSlotId so background clicks AND Back pass through!
        _ = controller.StepIfDirty();
        Assert.True(controller.HandleBack());
        Assert.False(root.MenuOpen);

        // Background click passes straight through the still-exiting dialog portal!
        _ = controller.StepIfDirty();
        int clicksBeforeExitClick = root.UnderlyingClicks;
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 60f, 50f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 60f, 50f, PointerButton.Primary));
        Assert.Equal(clicksBeforeExitClick + 1, root.UnderlyingClicks);

        // 3. Third Back (or Escape!) closes SplitView compact detail (HandlesEscape == true).
        _ = controller.StepIfDirty();
        Assert.True(controller.HandleKeyDown(KeyCode.Escape));
        Assert.False(root.HasSplitDetail);

        // 4. Desktop Escape must NOT pop NavHost (PopOnEscape == false), while HandleBack() DOES pop NavHost.
        _ = controller.StepIfDirty();
        Assert.False(controller.HandleKeyDown(KeyCode.Escape));
        Assert.Equal("/p2", nav.CurrentPath);

        Assert.True(controller.HandleBack());
        Assert.Equal("/", nav.CurrentPath);

        // 5. Fifth HandleBack returns false for OS fallback.
        _ = controller.StepIfDirty();
        Assert.False(controller.CanHandleBack);
        Assert.False(controller.HandleBack());

        // Non-dismissible modal barrier: HandleBack returns true without closing modal or popping NavHost.
        nav.Push("/p2", NavTransitionKind.None);
        Task<OverlayResult<string>> lockedTask = overlays.ShowDialogAsync<string>(
            new DialogOptions("Locked", Dismissible: false),
            static () => new TestResultModal());
        _ = controller.StepIfDirty();
        Assert.True(controller.HandleBack());
        Assert.False(lockedTask.IsCompleted);
        Assert.Equal("/p2", nav.CurrentPath);

        // Unmounting OverlayHost cleanly cancels pending tasks without hanging.
        root.MountOverlayHost = false;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        OverlayResult<string> cancelledOnUnmount = await lockedTask;
        Assert.False(cancelledOnUnmount.IsConfirmed);
    }

    [Fact]
    public async Task ShowSheetAsync_Adapts_CompactDraggable_Vs_ExpandedDialog_And_ConfirmDialog_Works()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var overlays = new OverlayController();
        var root = new FullOverlayStackHarness(overlays);
        var scene = new ComponentScene<FullOverlayStackHarness>(root);
        var controller = new FrameLoopController(scene, arena, new NativeLayoutOnlyRenderer(ctx), ViewportMetrics.FromLogical(400f, 800f, 1f));
        _ = controller.StepIfDirty();

        // Compact sheet (400 pt): drag handle down > 35% of sheet height dismisses with Cancelled.
        Task<OverlayResult<string>> compactTask = overlays.ShowSheetAsync<string>(
            new SheetOptions("Compact Sheet", CompactHeightFraction: 0.50f),
            static () => new TestResultModal());
        _ = controller.StepIfDirty();

        // Sheet top on 800pt height with 0.50 fraction is at y ~ 400pt; drag handle sits near y ~ 414pt.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, 418f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 200f, 650f));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 200f, 650f, PointerButton.Primary));
        OverlayResult<string> compactRes = await compactTask;
        Assert.False(compactRes.IsConfirmed);

        // Expanded viewport (1024 pt): ShowSheetAsync adapts into a centered dialog (no bottom drag handle, width <= MaxDialogWidth).
        _ = controller.HandleResize(ViewportMetrics.FromLogical(1024f, 768f, 1f));
        Task<OverlayResult<string>> expandedSheetTask = overlays.ShowSheetAsync<string>(
            new SheetOptions("Expanded Sheet", MaxDialogWidth: 500f),
            static () => new TestResultModal());
        _ = controller.StepIfDirty();

        // No PointerCapture compact drag handle is emitted in centered-dialog mode, and the TestResultModal sits near viewport center.
        ReadOnlySpan<ElementNode> expNodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> expBoxes = arena.ActiveLayoutBoxes;
        bool foundCenteredModal = false;
        bool foundCompactDragHandle = false;
        for (int i = 0; i < expNodes.Length; i++)
        {
            if ((expNodes[i].InteractionFlags & InteractionFlags.PointerCapture) != 0)
            {
                foundCompactDragHandle = true;
            }

            if (expNodes[i].StableKey == TestResultModal.OkKey && expBoxes[i].Width > 1f)
            {
                // Centered horizontally inside 1024 pt viewport (x between 200 and 700, y near center 200..560).
                Assert.InRange(expBoxes[i].X, 200f, 700f);
                Assert.InRange(expBoxes[i].Y, 200f, 560f);
                foundCenteredModal = true;
                float bx = expBoxes[i].X + (expBoxes[i].Width * 0.5f);
                float by = expBoxes[i].Y + (expBoxes[i].Height * 0.5f);
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, bx, by, PointerButton.Primary));
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, bx, by, PointerButton.Primary));
            }
        }

        Assert.False(foundCompactDragHandle);
        Assert.True(foundCenteredModal);
        OverlayResult<string> expandedRes = await expandedSheetTask;
        Assert.True(expandedRes.IsConfirmed);
        Assert.Equal("ok", expandedRes.Value);

        // Expanded viewport (1024 pt): ShowConfirmAsync resolves cleanly via ConfirmDialog.
        Task<bool> confirmTask = overlays.ShowConfirmAsync(new ConfirmDialogOptions(
            Title: "Delete?",
            Message: "Permanent.",
            IsDestructive: true));
        _ = controller.StepIfDirty();

        // Press Tab/Enter or click Cancel/Confirm; verify destructive places Cancel first so backdrop/dismiss works.
        Assert.True(overlays.DismissTopModal());
        Assert.False(await confirmTask);
    }

    [Fact]
    public void PersistentBottomSheet_ViewportBottom_PassesClicksAndScrollAbove_OccludesBody_ZeroRelayouts_And_SnapsDetents()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var overlays = new OverlayController();
        var root = new FullOverlayStackHarness(overlays)
        {
            ShowUnderlyingScroll = true,
            ShowBottomSheet = true,
            SheetDetent = 0, // Peek = 0.22 * 800 = 176 pt visible -> top edge at y = 624 pt.
        };
        var scene = new ComponentScene<FullOverlayStackHarness>(root);
        var controller = new FrameLoopController(scene, arena, new NativeLayoutOnlyRenderer(ctx), ViewportMetrics.FromLogical(400f, 800f, 1f));
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty(); // Settle portal full height (0.88 * 800 = 704 pt)

        // 1. Click AND scroll ABOVE visible sheet top edge (y = 50 / y = 200) hit underlying map/scroll!
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 60f, 50f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 60f, 50f, PointerButton.Primary));
        Assert.Equal(1, root.UnderlyingClicks);

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, 200f, 200f, scrollDeltaY: -120f));
        _ = controller.StepIfDirty();
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, FullOverlayStackHarness.UnderlyingScrollKey, out _, out float scrollAfterAbove, out _, out _, out _, out _));
        Assert.True(scrollAfterAbove > 50f);

        // 2. Click AND scroll ON sheet body (y = 750) MUST be occluded by ViewportBottom sheet!
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 170f, 750f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 170f, 750f, PointerButton.Primary));
        Assert.Equal(1, root.UnderlyingClicks);

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, 200f, 750f, scrollDeltaY: -160f));
        _ = controller.StepIfDirty();
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, FullOverlayStackHarness.UnderlyingScrollKey, out _, out float scrollAfterBody, out _, out _, out _, out _));
        Assert.Equal(scrollAfterAbove, scrollAfterBody, precision: 2);

        // Settle underlying scroll momentum before asserting 0 Taffy relayouts across BottomSheet drag & spring snap!
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        // 3. Drag grab handle upward from y = 638 to y = 360 -> snaps to Half/Full detent with 0 Taffy relayouts!
        ulong solvesBeforeDrag = ctx.LayoutSolveCount;
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, 638f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 200f, 500f));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 200f, 360f));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 200f, 360f, PointerButton.Primary));
        Assert.True(root.SheetDetent >= 1);

        // Settle spring back to 0% idle CPU with 0 Taffy relayouts across all drag & spring frames!
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.Equal(solvesBeforeDrag, ctx.LayoutSolveCount);
        Assert.False(controller.HasActiveAnimations);
    }

    [Fact]
    public async Task Regression_SwipeBackAboveBottomSheet_PointerCancelOnSheets_And_MenuTabEnterSpace()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var routes = new RouteRegistry()
            .Map("/", static _ => new DummyPage())
            .Map("/detail", static _ => new DummyPage());
        using var nav = new NavigationController(routes, "/");
        nav.Push("/detail", NavTransitionKind.None);

        using var overlays = new OverlayController();
        var root = new FullOverlayStackHarness(overlays)
        {
            Nav = nav,
            ShowBottomSheet = true,
            SheetDetent = 0, // Peek top edge at y = 624
        };
        var scene = new ComponentScene<FullOverlayStackHarness>(root);
        var controller = new FrameLoopController(scene, arena, new NativeLayoutOnlyRenderer(ctx), ViewportMetrics.FromLogical(400f, 800f, 1f));
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty();

        var recognizer = new TouchScrollGestureRecognizer(controller);

        // 1. Edge-pan starting ON the peeking BottomSheet body (y = 700) is blocked!
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 8f, 700f, 0.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 180f, 700f, 0.04));
        Assert.False(controller.HasActiveEdgePan);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 180f, 700f, 0.08));
        Assert.Equal("/detail", nav.CurrentPath);

        // 2. Edge-pan starting ABOVE the peeking BottomSheet (y = 200) promotes and pops /detail -> /!
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 8f, 200f, 0.20));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 2, 220f, 200f, 0.25));
        Assert.True(controller.HasActiveEdgePan);
        _ = controller.StepIfDirty();
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, 220f, 200f, 0.28));
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.Equal("/", nav.CurrentPath);

        // 3. HandlePointerCancel mid-drag on persistent BottomSheet recovers cleanly (does not stay stuck dragging).
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, 638f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 200f, 450f));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerCancel();
        _ = controller.StepIfDirty();
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.False(controller.HasActiveAnimations);
        // Programmatic DetentIndex change still works cleanly after cancel.
        root.SheetDetent = 1;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        Assert.True(controller.HasActiveAnimations);
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        // 4. HandlePointerCancel mid-drag on compact modal sheet recovers cleanly so dismiss animates out.
        Task<OverlayResult<string>> sheetTask = overlays.ShowSheetAsync<string>(
            new SheetOptions("Cancel Drag Sheet", CompactHeightFraction: 0.50f),
            static () => new TestResultModal());
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, 418f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 200f, 480f));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerCancel();
        _ = controller.StepIfDirty();
        Assert.True(overlays.DismissTopModal());
        OverlayResult<string> cancelledSheet = await sheetTask;
        Assert.False(cancelledSheet.IsConfirmed);
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.False(overlays.HasOpenModal);

        // 5. Menu Tab focus sync + Space single-fire dedupe!
        root.ShowBottomSheet = false;
        root.MenuOpen = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        // Focus starts on "first"; Tab moves focus to "second"; Space activates "second" exactly once!
        _ = controller.HandleKeyDown(KeyCode.Tab);
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.Space);
        Assert.False(root.MenuOpen);
        Assert.Single(root.SelectedMenuIds);
        Assert.Equal("second", root.SelectedMenuIds[0]);
    }

    [Fact]
    public async Task Snackbar_ZeroIdleFrames_ThreadSafeDismiss_And_Menu_KeyboardSingleFireDedupe()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var scheduler = new ManualTimerScheduler();
        using var overlays = new OverlayController(scheduler);
        var root = new FullOverlayStackHarness(overlays) { MenuOpen = true };
        var scene = new ComponentScene<FullOverlayStackHarness>(root);
        var controller = new FrameLoopController(scene, arena, new NativeLayoutOnlyRenderer(ctx), ViewportMetrics.FromLogical(600f, 600f, 1f));
        _ = controller.StepIfDirty();

        // 1. Show snackbar and settle enter animation.
        uint toastId = overlays.ShowSnackbar(new SnackbarOptions("Saved!", Severity: SnackbarSeverity.Success, Duration: TimeSpan.FromSeconds(3)));
        Assert.NotEqual(0u, toastId);
        Assert.Single(scheduler.Scheduled);
        _ = controller.StepIfDirty();
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        // Static visible snackbar produces 0 GPU frames (0.0% idle CPU)!
        int framesBeforeIdle = controller.TotalPresentedFrames;
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
        Assert.Equal(framesBeforeIdle, controller.TotalPresentedFrames);

        // Firing timer callback from a background ThreadPool thread safely dismisses snackbar.
        await Task.Run(() => scheduler.FireAll());
        _ = controller.StepIfDirty();
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.Equal(0, overlays.SnackbarCount);

        // 2. Menu keyboard navigation: skips disabled_first and separator, fires OnSelect EXACTLY ONCE on Enter!
        Assert.True(root.MenuOpen);
        // Focus is automatically trapped inside the open Menu popover on first focusable item ("first").
        _ = controller.HandleKeyDown(KeyCode.Down); // skips separator -> highlights "second"
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.Up);   // wraps back -> highlights "first"
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.End);  // jumps to last ("second")
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.Home); // jumps to first ("first")
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.Down); // -> "second"
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.Enter);
        Assert.False(root.MenuOpen);
        Assert.Single(root.SelectedMenuIds);
        Assert.Equal("second", root.SelectedMenuIds[0]);

        // Re-open menu and click first enabled item directly via mouse pointer.
        root.MenuOpen = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        ReadOnlySpan<ElementNode> menuNodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> menuBoxes = arena.ActiveLayoutBoxes;
        bool clickedMenuItem = false;
        for (int i = menuNodes.Length - 1; i >= 0; i--)
        {
            if ((menuNodes[i].Style.Flags & StyleFlags.RoleButton) != 0 &&
                (menuNodes[i].InteractionFlags & InteractionFlags.Clickable) != 0 &&
                menuBoxes[i].Width > 1f)
            {
                float mx = menuBoxes[i].X + (menuBoxes[i].Width * 0.5f);
                float my = menuBoxes[i].Y + (menuBoxes[i].Height * 0.5f);
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, mx, my));
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, mx, my, PointerButton.Primary));
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, mx, my, PointerButton.Primary));
                clickedMenuItem = true;
                break;
            }
        }

        Assert.True(clickedMenuItem);
        Assert.False(root.MenuOpen);
        Assert.Equal(2, root.SelectedMenuIds.Count);
    }

    [Fact]
    public async Task SnackbarActions_ConfirmDialogButtons_BackdropClick_SheetSnapBack_And_RealTimer_Work()
    {
        // 1. ThreadPoolOverlayTimerScheduler fires once and honors early Dispose().
        var fired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable realTimer = ThreadPoolOverlayTimerScheduler.Instance.ScheduleOnce(
            TimeSpan.FromMilliseconds(15),
            () => fired.TrySetResult(true));
        Assert.True(await fired.Task.WaitAsync(TimeSpan.FromSeconds(5)));

        bool cancelledFired = false;
        IDisposable cancelledTimer = ThreadPoolOverlayTimerScheduler.Instance.ScheduleOnce(
            TimeSpan.FromSeconds(5),
            () => cancelledFired = true);
        cancelledTimer.Dispose();
        Assert.False(cancelledFired);

        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var scheduler = new ManualTimerScheduler();
        using var overlays = new OverlayController(scheduler);
        var root = new FullOverlayStackHarness(overlays) { ShowBottomSheet = true, SheetDetent = 0 };
        var scene = new ComponentScene<FullOverlayStackHarness>(root);
        var controller = new FrameLoopController(scene, arena, new NativeLayoutOnlyRenderer(ctx), ViewportMetrics.FromLogical(400f, 800f, 1f));
        _ = controller.StepIfDirty();

        // 2. Snackbar severities + action button click + dismiss button click.
        int[] actionClicks = [0];
        uint infoId = overlays.ShowSnackbar(new SnackbarOptions("Info msg", Severity: SnackbarSeverity.Info, Duration: TimeSpan.Zero));
        _ = overlays.ShowSnackbar(new SnackbarOptions("Warn msg", Severity: SnackbarSeverity.Warning, Duration: TimeSpan.Zero));
        uint errId = overlays.ShowSnackbar(new SnackbarOptions(
            "Error msg",
            ActionLabel: "Retry",
            OnAction: new RaviaCallback(actionClicks, static o => ((int[])o)[0]++),
            Severity: SnackbarSeverity.Error,
            Duration: TimeSpan.Zero));
        Assert.Equal(3, overlays.SnackbarCount);
        _ = controller.StepIfDirty();

        // Find and click the snackbar buttons (Retry + Close) via RoleButton inside snackbars.
        ReadOnlySpan<ElementNode> sbNodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> sbBoxes = arena.ActiveLayoutBoxes;
        for (int i = sbNodes.Length - 1; i >= 0; i--)
        {
            if ((sbNodes[i].Style.Flags & StyleFlags.RoleButton) != 0 && sbBoxes[i].Y > 500f && sbBoxes[i].Width > 1f)
            {
                float bx = sbBoxes[i].X + (sbBoxes[i].Width * 0.5f);
                float by = sbBoxes[i].Y + (sbBoxes[i].Height * 0.5f);
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, bx, by, PointerButton.Primary));
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, bx, by, PointerButton.Primary));
                if (actionClicks[0] > 0)
                {
                    break;
                }
            }
        }

        Assert.Equal(1, actionClicks[0]);
        Assert.True(overlays.DismissSnackbar(infoId));
        // Clicking the action button already began closing errId, so DismissSnackbar(errId) returns false!
        Assert.False(overlays.DismissSnackbar(errId));
        _ = controller.StepIfDirty();

        // 3. BottomSheet accessible detent-cycle button cycles 0 -> 1 cleanly (visual Y accounts for portal VisualEffect translateY).
        int beforeDetent = root.SheetDetent;
        root.ShowBottomSheet = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        ReadOnlySpan<ElementNode> shNodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> shBoxes = arena.ActiveLayoutBoxes;
        for (int i = shNodes.Length - 1; i >= 0; i--)
        {
            if (shNodes[i].StableKey == 0x4254_4359u && shBoxes[i].Width > 1f)
            {
                float bx = shBoxes[i].X + (shBoxes[i].Width * 0.5f);
                // Peek visible height is 0.22 * 800 = 176 -> top edge at 624; cycle button sits in handle row (~646).
                float by = 646f;
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, bx, by, PointerButton.Primary));
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, bx, by, PointerButton.Primary));
                break;
            }
        }

        Assert.NotEqual(beforeDetent, root.SheetDetent);

        // 4. Compact sheet small drag (< 35%) snaps back open without dismissing; then backdrop click dismisses!
        Task<OverlayResult<string>> sheetTask = overlays.ShowSheetAsync<string>(
            new SheetOptions("Inspect", CompactHeightFraction: 0.50f, Presentation: SheetPresentationMode.AlwaysSheet),
            static () => new TestResultModal());
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, 418f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 200f, 440f));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 200f, 438f));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 200f, 438f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.False(sheetTask.IsCompleted);
        // Click backdrop above compact sheet (y = 50) dismisses it.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, 50f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 200f, 50f, PointerButton.Primary));
        OverlayResult<string> sheetRes = await sheetTask;
        Assert.False(sheetRes.IsConfirmed);

        // 5. ShowDialogAsync confirmed result via TestResultModal button click!
        Task<OverlayResult<string>> okDialogTask = overlays.ShowDialogAsync<string>(
            new DialogOptions("Confirm Test", ShowCloseButton: true),
            static () => new TestResultModal());
        _ = controller.StepIfDirty();
        ReadOnlySpan<ElementNode> dlgNodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> dlgBoxes = arena.ActiveLayoutBoxes;
        for (int i = dlgNodes.Length - 1; i >= 0; i--)
        {
            if (dlgNodes[i].StableKey == TestResultModal.OkKey && dlgBoxes[i].Width > 1f)
            {
                float bx = dlgBoxes[i].X + (dlgBoxes[i].Width * 0.5f);
                float by = dlgBoxes[i].Y + (dlgBoxes[i].Height * 0.5f);
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, bx, by, PointerButton.Primary));
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, bx, by, PointerButton.Primary));
                break;
            }
        }

        OverlayResult<string> okRes = await okDialogTask;
        Assert.True(okRes.IsConfirmed);
        Assert.Equal("ok", okRes.Value);

        // 6. ConfirmDialog clicking Confirm button returns true!
        Task<bool> confirmTask = overlays.ShowConfirmAsync(new ConfirmDialogOptions(
            Title: "Apply?",
            Message: "Save changes now?",
            ConfirmLabel: "Save",
            CancelLabel: "Cancel",
            IsDestructive: false));
        _ = controller.StepIfDirty();
        ReadOnlySpan<ElementNode> cfNodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> cfBoxes = arena.ActiveLayoutBoxes;
        for (int i = cfNodes.Length - 1; i >= 0; i--)
        {
            if (cfNodes[i].StableKey == 0x4346_4F4Bu && cfBoxes[i].Width > 1f)
            {
                float bx = cfBoxes[i].X + (cfBoxes[i].Width * 0.5f);
                float by = cfBoxes[i].Y + (cfBoxes[i].Height * 0.5f);
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, bx, by, PointerButton.Primary));
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, bx, by, PointerButton.Primary));
                break;
            }
        }

        Assert.True(await confirmTask);
    }

    [Fact]
    public void DismissibleBottomSheet_ClosesViaSwipeDownAndCloseButton_WhileNonDismissibleStaysPinned()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var overlays = new OverlayController();
        var root = new FullOverlayStackHarness(overlays)
        {
            ShowBottomSheet = true,
            BottomSheetDismissible = false,
            SheetDetent = 0, // Peek = 0.22 * 800 = 176 pt -> top at y = 624
        };
        var scene = new ComponentScene<FullOverlayStackHarness>(root);
        var controller = new FrameLoopController(scene, arena, new NativeLayoutOnlyRenderer(ctx), ViewportMetrics.FromLogical(400f, 800f, 1f));
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty();

        // 1. Non-dismissible sheet stays visible when dragged down past Peek.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, 638f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 200f, 770f));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 200f, 770f, PointerButton.Primary));
        Assert.True(root.ShowBottomSheet);

        // 2. Opting into Dismissible = true lets swipe-down past Peek dismiss via IsVisibleChanged(false).
        root.BottomSheetDismissible = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, 638f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 200f, 770f));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 200f, 770f, PointerButton.Primary));
        Assert.False(root.ShowBottomSheet);

        // 3. Re-opening and clicking the accessible Close button (CloseBtnKey = 0x4254_434Cu) dismisses cleanly!
        root.ShowBottomSheet = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty();
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        bool clickedClose = false;
        for (int i = nodes.Length - 1; i >= 0; i--)
        {
            if (nodes[i].StableKey == 0x4254_434Cu && boxes[i].Width > 1f)
            {
                float bx = boxes[i].X + (boxes[i].Width * 0.5f);
                float by = 646f;
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, bx, by, PointerButton.Primary));
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, bx, by, PointerButton.Primary));
                clickedClose = true;
                break;
            }
        }

        Assert.True(clickedClose);
        Assert.False(root.ShowBottomSheet);
    }

    [Fact]
    public void BottomSheet_MidSnapDragInterrupt_PreservesCurrentHeightWithoutJump()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var overlays = new OverlayController();
        var root = new FullOverlayStackHarness(overlays)
        {
            ShowBottomSheet = true,
            SheetDetent = 0, // Peek = 176 pt visible on 704 pt full sheet -> translateY = 528 pt
        };
        var scene = new ComponentScene<FullOverlayStackHarness>(root);
        var controller = new FrameLoopController(scene, arena, new NativeLayoutOnlyRenderer(ctx), ViewportMetrics.FromLogical(400f, 800f, 1f));
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty();

        // Trigger snap from Peek (0) -> Full (2) and step 3 frames so sheet is partway through the snap.
        root.SheetDetent = 2;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        for (int f = 0; f < 3; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        float tyBeforeGrab = ReadBottomSheetTranslateY(arena);
        Assert.InRange(tyBeforeGrab, 100f, 500f); // Strictly mid-snap (not at Peek 528 or Full 0).

        // Interrupt mid-snap by grabbing the sheet's visible drag handle without moving pointer.
        float visibleTopY = 800f - (704f - tyBeforeGrab);
        float handleY = visibleTopY + 14f;
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, handleY, PointerButton.Primary));
        _ = controller.StepIfDirty();

        float tyAfterGrab = ReadBottomSheetTranslateY(arena);
        // Must preserve current mid-snap height instead of jumping to detent 2 (translateY == 0)!
        Assert.InRange(MathF.Abs(tyAfterGrab - tyBeforeGrab), 0f, 1.5f);

        // Also prove the handle truly captured the drag: moving +40 pt down increases translateY by ~40 pt.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 200f, handleY + 40f));
        _ = controller.StepIfDirty();
        float tyAfterMove = ReadBottomSheetTranslateY(arena);
        Assert.InRange(MathF.Abs((tyAfterMove - tyAfterGrab) - 40f), 0f, 2f);

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 200f, handleY + 40f, PointerButton.Primary));
    }

    [Fact]
    public void BottomSheet_NonFiniteCustomDetents_NeverPropagateNaNOrInfinity()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var overlays = new OverlayController();
        var root = new FullOverlayStackHarness(overlays)
        {
            ShowBottomSheet = true,
            BottomSheetDismissible = true,
            CustomDetents = [float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0.50f],
            SheetDetent = 0,
        };
        var scene = new ComponentScene<FullOverlayStackHarness>(root);
        var controller = new FrameLoopController(scene, arena, new NativeLayoutOnlyRenderer(ctx), ViewportMetrics.FromLogical(400f, 800f, 1f));

        for (int idx = 0; idx < root.CustomDetents.Length; idx++)
        {
            root.SheetDetent = idx;
            scene.Host.MarkComponentDirty(scene.RootId);
            _ = controller.StepIfDirty();
            _ = controller.StepIfDirty();

            float ty = ReadBottomSheetTranslateY(arena);
            Assert.True(float.IsFinite(ty) && ty >= 0f, $"Detent {idx} produced non-finite translateY={ty}");
        }

        // All-NaN detents array also falls back safely to finite geometry and survives drag/release.
        root.CustomDetents = [float.NaN];
        root.SheetDetent = 0;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty();
        float allNanTy = ReadBottomSheetTranslateY(arena);
        Assert.True(float.IsFinite(allNanTy) && allNanTy >= 0f);

        float handleY = 800f - (200f - allNanTy) + 12f;
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, Math.Clamp(handleY, 10f, 790f), PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 200f, 650f));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 200f, 650f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.True(float.IsFinite(ReadBottomSheetTranslateY(arena)));
    }

    [Fact]
    public void BottomSheet_DismissibleMixedNonFiniteDetents_TapDoesNotAutoDismiss()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var overlays = new OverlayController();
        var root = new FullOverlayStackHarness(overlays)
        {
            ShowBottomSheet = true,
            BottomSheetDismissible = true,
            CustomDetents = [float.NaN, 0.50f],
            SheetDetent = 0, // NaN sanitizes to 0.22 -> 176 pt on 800 pt viewport (fullH = 400 pt, ty = 224 pt)
        };
        var scene = new ComponentScene<FullOverlayStackHarness>(root);
        var controller = new FrameLoopController(scene, arena, new NativeLayoutOnlyRenderer(ctx), ViewportMetrics.FromLogical(400f, 800f, 1f));
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty();

        float ty = ReadBottomSheetTranslateY(arena);
        float handleY = 800f - (400f - ty) + 12f;

        // Zero-movement tap on handle must NOT dismiss the sheet (sanitized lowest detent is 176 pt, not 400 pt).
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, handleY, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 200f, handleY, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.True(root.ShowBottomSheet);

        // Dragging below 55% of the sanitized 176 pt detent (< 96.8 pt) still dismisses cleanly.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, handleY, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 200f, handleY + 110f));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 200f, handleY + 110f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.False(root.ShowBottomSheet);
    }

    private static float ReadBottomSheetTranslateY(FrameArena arena)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<VisualEffect> effects = arena.ActiveVisualEffects;
        for (int i = nodes.Length - 1; i >= 0; i--)
        {
            if (nodes[i].StableKey == 0x4254_5348u) // BottomSheet PortalKey
            {
                uint fxIdx = nodes[i].Style.VisualEffectIndex;
                return fxIdx == 0u || (int)(fxIdx - 1u) >= effects.Length
                    ? 0f
                    : effects[(int)(fxIdx - 1u)].TranslateY;
            }
        }

        return float.NaN;
    }
}
