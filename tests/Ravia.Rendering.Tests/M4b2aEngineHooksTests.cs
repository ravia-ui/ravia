using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M4b2aEngineHooksTests
{
    private sealed class ScrollRefreshHostComponent : RaviaComponent
    {
        public const uint ScrollKey = 0x5343_5246u;
        public const ushort ScrollSlotId = 1;

        public bool IsRefreshing { get; set; }
        public float ContentHeight { get; set; } = 1200f;
        public float PullThreshold { get; set; } = 64f;
        public float EndThreshold { get; set; } = 120f;
        public bool HideSubtree { get; set; }
        public int RefreshCount { get; private set; }
        public int EndReachedCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Px(360f),
                Height = Dimension.Px(400f),
                Direction = FlexDirection.Column,
                Flags = HideSubtree ? StyleFlags.DisplayNone : StyleFlags.None,
            };
            _ = b.OpenBox(in root);

            Style scrollStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenScrollView(
                in scrollStyle,
                ScrollDirection.Vertical,
                showScrollbar: true,
                componentId: selfId.Value,
                stableKey: ScrollKey,
                interaction: InteractionFlags.Scrollable,
                eventSlotId: ScrollSlotId,
                scrollToEndKey: 0,
                enablePullToRefresh: true,
                isRefreshing: IsRefreshing,
                pullToRefreshThreshold: PullThreshold,
                hasEndReachedHandler: true,
                endReachedThreshold: EndThreshold);

            Style content = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(ContentHeight),
                FlexShrink = 0f,
            };
            _ = b.Box(in content);
            b.CloseScrollView();
            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId != ScrollSlotId)
            {
                return;
            }

            if (e.Kind == UiEventKind.ScrollRefresh)
            {
                RefreshCount++;
                IsRefreshing = true;
                StateHasChanged();
            }
            else if (e.Kind == UiEventKind.ScrollEndReached)
            {
                EndReachedCount++;
            }
        }
    }

    private sealed class BackTestComponent : RaviaComponent, IBackHandler
    {
        public bool CanHandle { get; set; } = true;
        public bool EscapeEnabled { get; set; }
        public int HandleCount { get; private set; }

        public bool CanHandleBack => CanHandle;
        public bool HandlesEscape => EscapeEnabled;

        public bool HandleBack()
        {
            if (!CanHandle)
            {
                return false;
            }

            HandleCount++;
            return true;
        }

        protected override void OnInitialized() => RegisterBackHandler(this);
        public override void OnUnmount() { UnregisterBackHandler(this); base.OnUnmount(); }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style s = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(200f) };
            _ = b.Box(in s);
        }
    }

    private sealed class RecordingEdgePanComponent : RaviaComponent, IEdgePanHandler
    {
        public int UpdateCount { get; private set; }
        public float LastDeltaX { get; private set; }
        public bool Ended { get; private set; }
        public bool WasCancelled { get; private set; }
        public int ButtonClickCount { get; private set; }

        public bool CanBeginEdgePan(float logicalX, float logicalY) => logicalX is >= 0f and <= 20f && logicalY >= 0f;

        public void OnEdgePanUpdate(float deltaX, float velocityX)
        {
            UpdateCount++;
            LastDeltaX = deltaX;
        }

        public void OnEdgePanEnd(float deltaX, float velocityX, bool cancelled)
        {
            Ended = true;
            WasCancelled = cancelled;
            LastDeltaX = deltaX;
        }

        protected override void OnInitialized() => RegisterEdgePanHandler(this);
        public override void OnUnmount() { UnregisterEdgePanHandler(this); base.OnUnmount(); }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(600f) };
            _ = b.OpenBox(in root);
            Style btn = Style.Default with
            {
                Width = Dimension.Px(48f),
                Height = Dimension.Px(48f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            _ = b.Box(in btn, selfId.Value, 10u, InteractionFlags.Clickable, 1);
            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                ButtonClickCount++;
            }
        }
    }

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

    [Theory]
    [InlineData(ScrollPhysicsProfile.AppleRubberBand, 1200f)]
    [InlineData(ScrollPhysicsProfile.AndroidSplineFling, 1200f)]
    [InlineData(ScrollPhysicsProfile.AndroidSplineFling, 200f)] // Short list maxY == 0
    public void ScrollView_PullToRefresh_Triggers_And_Survives_TouchFling_SnapBack(
        ScrollPhysicsProfile profile,
        float contentHeight)
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new ScrollRefreshHostComponent { ContentHeight = contentHeight };
        var scene = new ComponentScene<ScrollRefreshHostComponent>(root);
        scene.SetScrollPhysicsProfile(profile);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 400f, 1f));
        _ = controller.StepIfDirty();

        var recognizer = new TouchScrollGestureRecognizer(controller);
        // Touch down at y = 50, drag down past threshold (y = 260), then release with downward fling velocity.
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 100f, 50f, 0.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 100f, 90f, 0.02));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 100f, 180f, 0.04));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 100f, 290f, 0.06));
        _ = controller.StepIfDirty();
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 100f, 300f, 0.08));

        Assert.Equal(1, root.RefreshCount);
        Assert.True(root.IsRefreshing);
        // ApplyTouchFling must NOT have killed the pull-to-refresh snap-back spring!
        Assert.True(scene.Host.ScrollStates.HasActiveAnimations);

        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.True(scene.Host.ScrollStates.TryGetPullState(scene.RootId, ScrollRefreshHostComponent.ScrollKey, out float heldPull, out bool refreshing));
        Assert.True(refreshing);
        Assert.InRange(heldPull, ScrollStateTable.RefreshingHoldOffsetPx - 1f, ScrollStateTable.RefreshingHoldOffsetPx + 1f);

        // Completing refresh springs smoothly back to 0 and returns to 0% idle CPU.
        root.IsRefreshing = false;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        Assert.True(scene.Host.ScrollStates.HasActiveAnimations);
        for (int f = 0; f < 120 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.False(scene.Host.ScrollStates.HasActiveAnimations);
        Assert.True(scene.Host.ScrollStates.TryGetPullState(scene.RootId, ScrollRefreshHostComponent.ScrollKey, out float finalPull, out _));
        Assert.True(finalPull <= 0.5f);
    }

    [Fact]
    public void ScrollView_OnEndReached_FiresOnce_And_Rearms_On_ContentGrowth_Or_ScrollBack()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new ScrollRefreshHostComponent { ContentHeight = 1000f, EndThreshold = 120f };
        var scene = new ComponentScene<ScrollRefreshHostComponent>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 400f, 1f));
        _ = controller.StepIfDirty();

        // maxY = 600; scroll to offset 500 -> remaining = 100 <= 120 -> fires once.
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, ScrollRefreshHostComponent.ScrollKey, 0f, 500f, scene.Host);
        Assert.Equal(1, root.EndReachedCount);

        // Scrolling further to 550 stays disarmed (no duplicate spam).
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, ScrollRefreshHostComponent.ScrollKey, 0f, 550f, scene.Host);
        Assert.Equal(1, root.EndReachedCount);

        // Appending a new page re-arms once content grows.
        root.ContentHeight = 1600f;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        Assert.Equal(1, root.EndReachedCount);

        // Now scroll near the new end (maxY = 1200, offset = 1120 -> remaining = 80 <= 120) -> fires second time.
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, ScrollRefreshHostComponent.ScrollKey, 0f, 1120f, scene.Host);
        Assert.Equal(2, root.EndReachedCount);

        // Scrolling back away from the bottom (remaining > 120) also re-arms OnEndReached.
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, ScrollRefreshHostComponent.ScrollKey, 0f, 400f, scene.Host);
        Assert.Equal(2, root.EndReachedCount);
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, ScrollRefreshHostComponent.ScrollKey, 0f, 1130f, scene.Host);
        Assert.Equal(3, root.EndReachedCount);
    }

    private sealed class HorizontalScrollRefreshHost : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(200f) };
            _ = b.OpenScrollView(in s, ScrollDirection.Horizontal, true, selfId.Value, 0x4853_4352u, InteractionFlags.Scrollable, 1, 0, true, isRefreshing: true, 64f, false, 120f);
            Style c = Style.Default with { Width = Dimension.Px(900f), Height = Dimension.Percent(100f), FlexShrink = 0f };
            _ = b.Box(in c);
            b.CloseScrollView();
        }
    }

    [Fact]
    public void HorizontalScrollView_IsRefreshing_DoesNotSpinOrAnimateRefreshPill()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new HorizontalScrollRefreshHost();
        var scene = new ComponentScene<HorizontalScrollRefreshHost>(root);
        var controller = new FrameLoopController(scene, arena, new LayoutMockRenderer(ctx), ViewportMetrics.FromLogical(360f, 200f, 1f));
        _ = controller.StepIfDirty();
        Assert.False(controller.HasActiveAnimations);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
    }

    [Fact]
    public void ScrollView_DisplayNone_Preserves_ScrollOffset_Across_Hidden_Frames()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new ScrollRefreshHostComponent { ContentHeight = 1200f };
        var scene = new ComponentScene<ScrollRefreshHostComponent>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 400f, 1f));
        _ = controller.StepIfDirty();

        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, ScrollRefreshHostComponent.ScrollKey, 0f, 340f, scene.Host);
        _ = controller.StepIfDirty();

        // Hide under DisplayNone (layout box becomes 0x0) and verify offset is NOT clamped to 0.
        root.HideSubtree = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, ScrollRefreshHostComponent.ScrollKey, out _, out float offsetY, out _, out _, out _, out _));
        Assert.Equal(340f, offsetY, precision: 2);
    }

    [Fact]
    public void BackHandler_Escape_OptIn_And_CanHandleBackChanged_Work()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new BackTestComponent { CanHandle = true, EscapeEnabled = false };
        var scene = new ComponentScene<BackTestComponent>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 600f, 1f));

        bool? lastNotified = null;
        controller.CanHandleBackChanged += v => lastNotified = v;
        _ = controller.StepIfDirty();

        Assert.True(controller.CanHandleBack);
        Assert.Equal(true, lastNotified);

        // Escape does NOT trigger handler when HandlesEscape == false.
        Assert.False(controller.HandleKeyDown(KeyCode.Escape));
        Assert.Equal(0, root.HandleCount);

        // NavigateBack / HandleBack triggers handler.
        Assert.True(controller.HandleBack());
        Assert.Equal(1, root.HandleCount);

        // Opting into Escape invokes it cleanly.
        root.EscapeEnabled = true;
        Assert.True(controller.HandleKeyDown(KeyCode.Escape));
        Assert.Equal(2, root.HandleCount);

        // Turning CanHandle off updates CanHandleBackChanged to false.
        root.CanHandle = false;
        Assert.False(controller.HandleBack());
        Assert.Equal(false, lastNotified);
    }

    [Fact]
    public void DirectionalEdgePan_Ignores_LeftEdgeTap_And_VerticalDrag_Promotes_HorizontalSwipe()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new RecordingEdgePanComponent();
        var scene = new ComponentScene<RecordingEdgePanComponent>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 600f, 1f));
        _ = controller.StepIfDirty();

        var recognizer = new TouchScrollGestureRecognizer(controller);

        // 1. Tap inside left 20pt edge fires button Click without triggering edge pan.
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 10f, 10f, 0.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 11f, 11f, 0.05));
        Assert.Equal(1, root.ButtonClickCount);
        Assert.Equal(0, root.UpdateCount);

        // 2. Vertical drag inside left 20pt edge disarms pending edge pan cleanly.
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 10f, 20f, 0.10));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 2, 12f, 55f, 0.12));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, 12f, 80f, 0.15));
        Assert.Equal(0, root.UpdateCount);
        Assert.Equal(1, root.ButtonClickCount);

        // 3. Horizontal swipe from left edge promotes cleanly and cancels underlying button click!
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 3, 8f, 12f, 0.20));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 3, 28f, 13f, 0.22));
        Assert.True(controller.HasActiveEdgePan);
        Assert.True(root.UpdateCount >= 1);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 3, 140f, 14f, 0.24));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 3, 160f, 14f, 0.26));

        Assert.False(controller.HasActiveEdgePan);
        Assert.True(root.Ended);
        Assert.False(root.WasCancelled);
        Assert.Equal(1, root.ButtonClickCount); // No phantom click!
        Assert.True(root.LastDeltaX > 140f);
    }
}
