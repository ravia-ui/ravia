using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Tests;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class SurfaceInputIsolationTests
{
    [Fact]
    public void FirstRepeatAfterFocusTransferDrainsWithoutWaking()
    {
        using var arena = new FrameArena();
        SurfaceTimeoutRecoveryTestsSupport.Display display = new() { Delay = 1250 };
        var loop = display.Create(arena);
        loop.StepIfDirty();
        loop.ResetHeldInput();
        Assert.True(loop.FilterHardwareKey(42, true, true));
        Assert.Equal(0, display.Posts);
        Assert.True(loop.RequestSurfaceProbe());
        display.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.True(loop.FilterHardwareKey(42, true, true));
        Assert.True(loop.FilterHardwareKey(42, false, false));
        Assert.False(loop.FilterHardwareKey(42, true, false));
    }

    [Fact]
    public void CancellingOneTouchPreservesOtherContactThroughRecovery()
    {
        using var arena = new FrameArena();
        SurfaceTimeoutRecoveryTestsSupport.Display display = new() { Delay = 1250 };
        var loop = display.Create(arena);
        var recognizer = new TouchScrollGestureRecognizer(loop);
        recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 2, 3, 0));
        recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 4, 5, 0));
        loop.StepIfDirty();
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Cancel, 1, 2, 3, 1)));
        Assert.True(loop.RequestSurfaceProbe());
        display.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.True(loop.InputBlocked);
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, 4, 5, 2)));
        Assert.False(loop.InputBlocked);
    }

    [Fact]
    public void AndroidCancelClearsAllContactsButPreservesHeldKeys()
    {
        using var arena = new FrameArena();
        SurfaceTimeoutRecoveryTestsSupport.Display display = new() { Delay = 1250 };
        var loop = display.Create(arena);
        loop.FilterHardwareKey(42, true, false);
        loop.FilterTouch(new TouchInputEvent(TouchEventKind.Down, 1, 2, 3, 0));
        loop.FilterTouch(new TouchInputEvent(TouchEventKind.Down, 2, 4, 5, 0));
        loop.StepIfDirty();
        Assert.True(loop.RequestSurfaceProbe());
        display.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(display.Ticket).Kind);
        loop.CancelAllTouches();
        Assert.True(loop.InputBlocked);
        Assert.True(loop.FilterHardwareKey(42, false, false));
        Assert.False(loop.InputBlocked);
    }

    [Fact]
    public void HeldKeysCannotWakeAndProbeKeyDrainsAfterSuccess()
    {
        using var arena = new FrameArena();
        SurfaceTimeoutRecoveryTestsSupport.Display display = new() { Delay = 1250 };
        var loop = display.Create(arena);
        Assert.False(loop.FilterHardwareKey(81, true, false));
        loop.StepIfDirty();
        Assert.Same(AccessibilityTree.Empty, loop.BuildAccessibilityTree());
        Assert.True(loop.HandleBack());
        Assert.True(loop.FilterHardwareKey(81, true, true));
        Assert.True(loop.FilterHardwareKey(81, false, false));
        Assert.Equal(0, display.Posts);
        Assert.True(loop.FilterHardwareKey(99, true, false));
        display.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.True(loop.FilterHardwareKey(99, true, true));
        Assert.True(loop.FilterHardwareKey(99, false, false));
        Assert.False(loop.FilterHardwareKey(99, true, false));
    }

    [Fact]
    public void ProbeFailureCoalescesAccessibilityDemandWithoutOrdinaryFrames()
    {
        using var arena = new FrameArena();
        SurfaceTimeoutRecoveryTestsSupport.Display display = new() { Delay = 1250 };
        var loop = display.Create(arena);
        loop.StepIfDirty();
        Assert.True(loop.PerformAccessibilityPress(42, 8, 3));
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepScheduledFrame(display.Ticket).Kind);
        for (int i = 0; i < 10; i++)
        {
            Assert.True(loop.RequestSurfaceProbe());
            Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(display.Ticket).Kind);
            Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);
        }

        Assert.Equal(2, display.Posts);
        Assert.Equal(1000, loop.Recovery.DelayMilliseconds);
        display.Now += 1000;
        Assert.Equal(0, loop.Recovery.DelayMilliseconds);
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.Equal(3, display.Attempts);
    }

    [Fact]
    public void TouchAndPredictiveBackDrainThroughCommit()
    {
        using var arena = new FrameArena();
        SurfaceTimeoutRecoveryTestsSupport.Display display = new() { Delay = 1250 };
        var loop = display.Create(arena);
        var recognizer = new TouchScrollGestureRecognizer(loop);
        recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 2, 3, 0));
        loop.HandlePredictiveBack(new PredictiveBackEvent(PredictiveBackPhase.Started));
        loop.StepIfDirty();
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 4, 5, 1)));
        Assert.Equal(0, display.Posts);
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 4, 5, 2)));
        display.Status = RaviaStatus.Ok;
        loop.StepScheduledFrame(display.Ticket);
        Assert.True(loop.CanHandleBack);
        Assert.True(loop.HandlePredictiveBack(new PredictiveBackEvent(PredictiveBackPhase.Committed)));
        Assert.False(loop.BackBlocked);
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 2, 3, 3)));
        Assert.True(loop.InputBlocked);
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, 4, 5, 4)));
        Assert.False(loop.InputBlocked);
        Assert.Equal(1, display.Posts);
    }

    [Fact]
    public void FirstRepeatBeyondThirtyTwoKeysDrainsOnlyOnItsOwnRelease()
    {
        using var arena = new FrameArena();
        SurfaceTimeoutRecoveryTestsSupport.Display display = new();
        var loop = display.Create(arena);
        for (int id = 0; id < 33; id++) loop.FilterHardwareKey(id, true, false);
        loop.StepIfDirty();
        display.Status = RaviaStatus.Ok;
        loop.StepScheduledFrame(display.Ticket);
        for (int repeat = 0; repeat < 10; repeat++) Assert.True(loop.FilterHardwareKey(33, true, true));
        for (int id = 0; id < 33; id++) Assert.True(loop.FilterHardwareKey(id, false, false));
        Assert.True(loop.InputBlocked);
        Assert.True(loop.FilterHardwareKey(33, false, false));
        Assert.False(loop.InputBlocked);
    }

    [Fact]
    public void UnidentifiedOverflowHoldsRequireFocusReset()
    {
        using var arena = new FrameArena();
        SurfaceTimeoutRecoveryTestsSupport.Display display = new();
        var loop = display.Create(arena);
        for (int id = 0; id <= 256; id++) loop.FilterHardwareKey(id, true, false);
        loop.StepIfDirty();
        display.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.True(loop.FilterHardwareKey(256, true, true));
        Assert.True(loop.FilterHardwareKey(300, false, false));
        for (int id = 0; id <= 256; id++) Assert.True(loop.FilterHardwareKey(id, false, false));
        Assert.True(loop.InputBlocked);
        loop.HandleWindowResignKey();
        Assert.False(loop.InputBlocked);
        Assert.False(loop.FilterHardwareKey(42, true, false));
    }

    [Fact]
    public void ZeroBoundsDoesNotEndPhysicalHoldsOrPredictiveBack()
    {
        using var arena = new FrameArena();
        SurfaceTimeoutRecoveryTestsSupport.Display display = new();
        var loop = display.Create(arena);
        loop.FilterHardwareKey(42, true, false);
        loop.FilterTouch(new TouchInputEvent(TouchEventKind.Down, 1, 2, 3, 0));
        loop.HandlePredictiveBack(new PredictiveBackEvent(PredictiveBackPhase.Started));
        loop.StepIfDirty();
        loop.HandleResize(default);
        display.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.HandleResize(ViewportMetrics.FromLogical(120, 80, 1)).Kind);
        Assert.True(loop.BackBlocked);
        Assert.True(loop.HandlePredictiveBack(new PredictiveBackEvent(PredictiveBackPhase.Committed)));
        Assert.True(loop.FilterHardwareKey(42, false, false));
        Assert.True(loop.FilterTouch(new TouchInputEvent(TouchEventKind.Up, 1, 2, 3, 1)));
        Assert.False(loop.InputBlocked);
    }

    [Fact]
    public void ControlClickDrainsOnPhysicalLeftRelease()
    {
        using var arena = new FrameArena();
        SurfaceTimeoutRecoveryTestsSupport.Display display = new();
        var loop = display.Create(arena);
        Assert.False(loop.FilterPointer(PointerEventKind.Down, PointerButton.Primary));
        loop.DispatchFilteredPointer(new PointerInputEvent(PointerEventKind.Down, 2, 3, PointerButton.Secondary));
        loop.StepIfDirty();
        display.Status = RaviaStatus.Ok;
        loop.StepScheduledFrame(display.Ticket);
        Assert.True(loop.FilterPointer(PointerEventKind.Up, PointerButton.Primary));
        Assert.False(loop.InputBlocked);
        Assert.False(loop.FilterPointer(PointerEventKind.Down, PointerButton.Primary));
    }

    [Fact]
    public void ParkedInputAndTextQueriesCannotReachTheFailedFrame()
    {
        using var arena = new FrameArena();
        SurfaceTimeoutRecoveryTestsSupport.Display display = new() { Delay = 1250 };
        var loop = display.Create(arena);
        using var coordinator = new NativeTextInputOverlayCoordinator(loop, new InMemoryTextInputOverlayHost());
        coordinator.NotifyTouchDownBegin();
        long generation = coordinator.EditingGeneration;
        loop.StepIfDirty();
        Assert.NotEqual(generation, coordinator.EditingGeneration);
        Assert.False(coordinator.SuppressActivationDuringTouch);
        Assert.False(loop.TryGetNativeTextInputOverlaySpec(out _));
        Assert.False(loop.TryGetNativeTextInputOverlaySpec(out _, out bool proxy));
        Assert.False(proxy);
        loop.GetFocusedTarget(out uint component, out uint key);
        Assert.Equal(0u, component);
        Assert.Equal(0u, key);
        Assert.False(loop.TryGetFocusedTextInputTextAndPlaceholder(out _, out _));
        Assert.False(loop.HandleNativeOverlayEdit(1, 2, "stale"u8, 0, 0, out _));
        Assert.False(loop.HandleNativeOverlaySelectionChanged(1, 2, 0, 0));
        Assert.False(loop.HandleNativeOverlayBlur(1, 2));
        Assert.False(loop.HandleNativeOverlaySubmit(1, 2));
        Assert.False(loop.TryGetImeCaretRect(out _, out _, out _, out _));
        Assert.False(loop.TryGetImeSelectionUtf16(out _, out _));
        Assert.False(loop.TryGetImeMarkedRangeUtf16(out _, out _));
        Assert.False(loop.TryCopyImeSubstringUtf8(0, 1, stackalloc byte[4], out _, out _, out _));
        Assert.True(loop.HandleImeSetMarkedText("lost"u8, 0, 4, -1, 0));
        Assert.True(loop.HandleImeCommitText("lost"u8, -1, 0));
        Assert.True(loop.HandleImeUnmarkText());
        Assert.False(loop.PerformAccessibilityAdjust(1, 2, 3, true));
        Assert.False(loop.PerformAccessibilitySetValue(1, 2, "old"));
        Assert.False(loop.PerformAccessibilitySetSelectedTextRange(1, 2, 0, 1));
        Assert.Equal(-1f, loop.NextGestureTimerDelaySeconds);
        Assert.False(loop.TickGestureTimers(1));
        Assert.True(loop.HandlePinchEvent(default));
        Assert.True(loop.HandleTouchFling(1, 2, 3, 4));
        Assert.True(loop.HandleTouchDownStopScrollMomentum(1, 2));
        Assert.True(loop.HandleKeyDown(default));
        Assert.True(loop.HandleKeyUp(default));
        Assert.True(loop.HandleTextInput("lost"u8));
        Assert.True(loop.HandleModifiersChanged(KeyModifiers.Control));
        Assert.False(loop.HasMatchingShortcut(default, KeyModifiers.Control));
        Assert.Equal(0, display.Posts);
    }

    private sealed class Editor : RaviaComponent
    {
        internal int Inputs;
        internal int Changes;
        internal int Blurs;
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var style = Style.Default with { Width = Dimension.Px(100), Height = Dimension.Px(40) };
            b.OpenCol(in style, selfId.Value, 1);
            b.TextInput(in style, componentId: selfId.Value, stableKey: 10, eventSlotId: 1);
            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (e.Kind == UiEventKind.Input) Inputs++;
            if (e.Kind == UiEventKind.Change) Changes++;
            if (e.Kind == UiEventKind.Blur) Blurs++;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancelPreeditBeforeBlur(bool committed)
    {
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();
        Editor editor = new();
        var scene = new ComponentScene<Editor>(editor);
        scene.AttachPlatformServices(context, new InMemoryClipboard());
        SurfaceTimeoutRecoveryTestsSupport.Display display = new() { Status = RaviaStatus.Ok, Layout = context };
        var loop = new FrameLoopController(scene, arena, display, ViewportMetrics.FromLogical(160, 80, 1));
        loop.StepIfDirty();
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 20, 20, PointerButton.Primary));
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 20, 20, PointerButton.Primary));
        loop.StepIfDirty();
        if (committed) Assert.True(loop.HandleImeCommitText("a"u8, -1, 0));
        Assert.True(loop.HandleImeSetMarkedText("draft"u8, 0, 5, -1, 0));
        display.Status = RaviaStatus.SurfaceTimeout;
        loop.MarkDirty();
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        Assert.Equal(committed ? 1 : 0, editor.Inputs);
        Assert.Equal(committed ? 1 : 0, editor.Changes);
        Assert.Equal(1, editor.Blurs);
        Assert.False(loop.GetImeFocusState().IsFocused);
        Assert.Equal(committed ? "a" : "", scene.Host.TextInputStates.GetTextString(scene.RootId.Value, 10));
    }

    private sealed class Surface(NativeHostLayer layer) : INativeHostSurface, INativeHostLayerSurface
    {
        public NativeHostLayer Layer => layer;
        public ulong NodeKey => layer == NativeHostLayer.Underlay ? 3UL : 2UL;
        public nint NativeLayerHandle => 1;
        public bool Visible { get; private set; }
        public void OnAttached(nint parentContainerHandle) { }
        internal Action<bool>? PlacementChanged;
        public void OnPlacementUpdated(in NativeHostPlacement placement)
        {
            Visible = placement.IsVisible;
            PlacementChanged?.Invoke(Visible);
        }
        public void OnDetached() => Visible = false;
    }

    private sealed class Layers : RaviaComponent, INativeOverlayFrameSink, ISurfaceFailureSink
    {
        internal readonly Surface Overlay = new(NativeHostLayer.InteractiveOverlay);
        internal readonly Surface Underlay = new(NativeHostLayer.Underlay);
        internal bool Hidden;
        internal int Syncs;
        private bool _transparent;
        internal bool MetalUsesAlpha => MetalLayerPolicy.ResolveAlpha(
            Hidden, _transparent, !Hidden && Underlay.Visible && _transparent);
        public int VisibleTrueUnderlayCount => Underlay.Visible ? 1 : 0;
        internal Action<bool>? VisibilityChanged;
        public void SetSurfaceHidden(bool hidden)
        {
            Hidden = hidden;
            VisibilityChanged?.Invoke(hidden);
        }
        public void OnNativeHostsSynced(FrameArena arena, bool transparentSwapchainActive)
        {
            _transparent = transparentSwapchainActive;
            if (Syncs != 0) Assert.True(Hidden);
            Syncs++;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var box = Style.Default with { Width = Dimension.Px(80), Height = Dimension.Px(60) };
            var child = Style.Default with { Width = Dimension.Px(40), Height = Dimension.Px(20) };
            b.OpenCol(in box, selfId.Value, 1);
            b.OpenNativeHost(in child, Overlay, selfId.Value, 2);
            b.CloseNativeHost();
            b.OpenNativeHost(in child, Underlay, selfId.Value, 3);
            b.CloseNativeHost();
            b.CloseCol();
        }
    }

    private sealed class PlacementBackend : INativeHostBackend
    {
        internal readonly HashSet<uint> Visible = new();
        internal bool Active;
        internal Action<bool>? Updating;

        internal readonly HashSet<uint> Attached = new();
        internal Action<uint>? Attaching;
        public void AttachUnderlay(uint hostId, INativeHostSurface surface)
        {
            Assert.True(Attached.Add(hostId));
            Attaching?.Invoke(hostId);
        }

        public void DetachUnderlay(uint hostId, INativeHostSurface surface)
        {
            Attached.Remove(hostId);
            Visible.Remove(hostId);
        }
        internal Action<bool>? ModeChanged;
        public void SetUnderlayModeActive(bool active)
        {
            Active = active;
            ModeChanged?.Invoke(active);
        }
        public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement)
        {
            if (placement.IsVisible) Visible.Add(hostId);
            else Visible.Remove(hostId);
            Updating?.Invoke(placement.IsVisible);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RecoveryPlacementFailureHidesEverySlotAndPreservesOriginalError(bool useBackend, bool failInBackend)
    {
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();
        PlacementBackend? backend = useBackend ? new() : null;
        using var manager = new NativeHostManager(backend);
        Layers layers = new();
        var scene = new ComponentScene<Layers>(layers);
        scene.AttachNativeHostManager(manager);
        SurfaceTimeoutRecoveryTestsSupport.Display d = new() { Layout = context };
        var loop = new FrameLoopController(scene, arena, d, ViewportMetrics.FromLogical(160, 80, 1));
        loop.Recovery.Bind((ticket, _) => d.Ticket = ticket, () => d.Ticket = 0, () => true, d);
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        d.Status = RaviaStatus.Ok;
        var original = new InvalidOperationException("Failed after showing the second slot");
        int shown = 0;
        int hidden = 0;
        void FailSecondShow(bool visible)
        {
            if (visible && ++shown == 2) throw original;
        }
        void OnPlacement(bool visible)
        {
            if (!failInBackend) FailSecondShow(visible);
            if (!visible && ++hidden == 1) throw new InvalidOperationException("First cleanup failed");
        }
        if (failInBackend) backend!.Updating = FailSecondShow;
        layers.Overlay.PlacementChanged = layers.Underlay.PlacementChanged = OnPlacement;

        Assert.Same(original, Assert.Throws<InvalidOperationException>(() => loop.StepScheduledFrame(d.Ticket)));
        Assert.True(loop.IsSurfaceIsolated);
        Assert.Equal(SurfaceParkReason.Error, loop.ParkReason);
        Assert.Equal(2, hidden);
        Assert.False(manager.HasVisibleUnderlays);
        Assert.False(layers.Overlay.Visible);
        Assert.False(layers.Underlay.Visible);
        if (backend is not null)
        {
            Assert.Empty(backend.Visible);
            Assert.False(backend.Active);
        }

        Assert.True(loop.RequestSurfaceProbe());
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(d.Ticket).Kind);
        Assert.False(loop.IsSurfaceIsolated);
        Assert.True(layers.Overlay.Visible);
        Assert.True(layers.Underlay.Visible);
        if (backend is not null) Assert.Equal(2, backend.Visible.Count);
        scene.AttachNativeHostManager(null);
    }

    [Fact]
    public void RecoveryDetachesPartiallyMountedSurfaceBeforeRetry()
    {
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();
        using var manager = new NativeHostManager();
        Layers layers = new();
        var scene = new ComponentScene<Layers>(layers);
        scene.AttachNativeHostManager(manager);
        SurfaceTimeoutRecoveryTestsSupport.Display d = new() { Layout = context };
        var loop = new FrameLoopController(scene, arena, d, ViewportMetrics.FromLogical(160, 80, 1));
        loop.Recovery.Bind((ticket, _) => d.Ticket = ticket, () => d.Ticket = 0, () => true, d);
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        PlacementBackend backend = new();
        manager.RebindBackend(backend);
        d.Status = RaviaStatus.Ok;
        var original = new InvalidOperationException("Failed after mounting");
        backend.Attaching = id =>
        {
            backend.Visible.Add(id);
            if (backend.Attached.Count == 2) throw original;
        };
        Assert.Same(original, Assert.Throws<InvalidOperationException>(() => loop.StepScheduledFrame(d.Ticket)));
        Assert.True(loop.IsSurfaceIsolated);
        Assert.Single(backend.Attached);
        Assert.Empty(backend.Visible);

        backend.Attaching = null;
        Assert.True(loop.RequestSurfaceProbe());
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(d.Ticket).Kind);
        Assert.Equal(2, backend.Attached.Count);
        Assert.Equal(2, backend.Visible.Count);
        scene.AttachNativeHostManager(null);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void RecoveryPublicationFailureRestoresHiddenState(bool failMode, bool failExit)
    {
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();
        PlacementBackend backend = new();
        using var manager = new NativeHostManager(backend);
        Layers layers = new();
        var scene = new ComponentScene<Layers>(layers);
        scene.AttachNativeHostManager(manager);
        SurfaceTimeoutRecoveryTestsSupport.Display d = new() { Layout = context };
        var loop = new FrameLoopController(scene, arena, d, ViewportMetrics.FromLogical(160, 80, 1))
        {
            NativeOverlaySink = layers,
        };
        loop.Recovery.Bind((ticket, _) => d.Ticket = ticket, () => d.Ticket = 0, () => true, d);
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        d.Status = RaviaStatus.Ok;
        var original = new InvalidOperationException("Native state changed before failure");
        void FailExit(bool _)
        {
            if (!loop.IsSurfaceIsolated) throw original;
        }
        if (failExit) loop.CanHandleBackChanged += FailExit;
        else if (failMode) backend.ModeChanged = active => { if (active) throw original; };
        else layers.VisibilityChanged = hidden => { if (!hidden) throw original; };

        Assert.Same(original, Assert.Throws<InvalidOperationException>(() => loop.StepScheduledFrame(d.Ticket)));
        Assert.True(layers.Hidden);
        Assert.True(loop.InputBlocked);
        Assert.Equal(SurfaceParkReason.Error, loop.ParkReason);
        Assert.Empty(backend.Visible);
        Assert.False(backend.Active);
        Assert.False(manager.HasVisibleUnderlays);

        loop.CanHandleBackChanged -= FailExit;
        backend.ModeChanged = layers.VisibilityChanged = null;
        Assert.True(loop.RequestSurfaceProbe());
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(d.Ticket).Kind);
        Assert.False(layers.Hidden);
        Assert.True(backend.Active);
        Assert.Equal(2, backend.Visible.Count);
        scene.AttachNativeHostManager(null);
    }

    [Fact]
    public void TouchWakeAfterCachedAndFullTimeoutKeepsMetalAlphaThroughFirstPresent()
    {
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();
        using var manager = new NativeHostManager();
        Layers layers = new();
        var scene = new ComponentScene<Layers>(layers);
        scene.AttachNativeHostManager(manager);
        SurfaceTimeoutRecoveryTestsSupport.Display d = new() { Layout = context, Status = RaviaStatus.Ok };
        var loop = new FrameLoopController(scene, arena, d, ViewportMetrics.FromLogical(160, 80, 1))
        {
            NativeOverlaySink = layers,
        };
        loop.Recovery.Bind((ticket, _) => d.Ticket = ticket, () => d.Ticket = 0, () => true, d);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        loop.SwapThemePalette(ThemePalettes.Light);
        d.Status = RaviaStatus.SurfaceTimeout;
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        Assert.True(loop.LastTimeoutCached);
        Assert.True(layers.MetalUsesAlpha);
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepScheduledFrame(d.Ticket).Kind);
        Assert.Equal(SurfaceParkReason.Timeout, loop.ParkReason);
        Assert.True(loop.FilterTouch(new TouchInputEvent(TouchEventKind.Down, 1, 2, 3, 0)));
        d.Status = RaviaStatus.Ok;
        d.DuringPresent = () =>
        {
            Assert.True(layers.Hidden);
            Assert.False(layers.Underlay.Visible);
            Assert.False(layers.Overlay.Visible);
            Assert.True(layers.MetalUsesAlpha);
        };
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(d.Ticket).Kind);
        Assert.True(layers.Hidden);
        Assert.True(loop.FilterTouch(new TouchInputEvent(TouchEventKind.Up, 1, 2, 3, 1)));
        Assert.False(layers.Hidden);
        Assert.True(layers.Underlay.Visible);
        Assert.True(layers.Overlay.Visible);
        Assert.True(layers.MetalUsesAlpha);
        Assert.Equal(2, loop.TotalPresentedFrames);
        scene.AttachNativeHostManager(null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RecoveryComputesTransparencyWhileBothLayersRemainHidden(bool held)
    {
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();
        using var manager = new NativeHostManager();
        Layers layers = new();
        var scene = new ComponentScene<Layers>(layers);
        scene.AttachNativeHostManager(manager);
        SurfaceTimeoutRecoveryTestsSupport.Display d = new() { Layout = context };
        var loop = new FrameLoopController(scene, arena, d, ViewportMetrics.FromLogical(160, 80, 1))
        {
            NativeOverlaySink = layers,
        };
        loop.Recovery.Bind((ticket, _) => d.Ticket = ticket, () => d.Ticket = 0, () => true, d);
        if (held) loop.FilterHardwareKey(42, true, false);
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        d.Status = RaviaStatus.Ok;
        d.DuringPresent = () =>
        {
            Assert.True(layers.Hidden);
            // HideAll dropped both placements. The recovery drawable still needs alpha.
            Assert.True(layers.MetalUsesAlpha);
            Assert.False(layers.Overlay.Visible);
            Assert.False(layers.Underlay.Visible);
            Assert.True(loop.IsTransparentSwapchainActive);
            Assert.Equal(1, manager.DesiredUnderlays);
            Assert.Equal(1, layers.Syncs);
        };
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(d.Ticket).Kind);
        Assert.Equal(held, layers.Hidden);
        Assert.True(layers.MetalUsesAlpha);
        if (held) Assert.True(loop.FilterHardwareKey(42, false, false));
        Assert.False(layers.Hidden);
        Assert.True(layers.MetalUsesAlpha);
        Assert.True(layers.Overlay.Visible);
        Assert.True(layers.Underlay.Visible);
        Assert.Equal(2, layers.Syncs);
        scene.AttachNativeHostManager(null);
    }

    [Fact]
    public void SuspensionDuringInputDrainDetachesBeforeThrowingSync()
    {
        using var arena = new FrameArena();
        SurfaceTimeoutRecoveryTestsSupport.Display display = new();
        var loop = display.Create(arena);
        Assert.False(loop.FilterHardwareKey(42, true, false));
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        display.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.True(loop.InputBlocked);
        int hides = display.Hides;
        int syncs = 0;
        var failure = new InvalidOperationException();
        loop.SetAfterRenderSyncHandler(() => { syncs++; throw failure; });
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(loop.SuspendSurface));
        Assert.False(loop.IsSurfaceAttached);
        Assert.False(loop.InputBlocked);
        Assert.Equal(hides + 1, display.Hides);
        Assert.Equal(1, syncs);
    }

    private sealed class ChangingLayer : RaviaComponent
    {
        private readonly Surface _surface = new(NativeHostLayer.Underlay);
        private bool _show;

        internal void Show(bool value)
        {
            _show = value;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var box = Style.Default with { Width = Dimension.Px(80), Height = Dimension.Px(60) };
            b.OpenCol(in box, selfId.Value, 1);
            if (_show)
            {
                b.OpenNativeHost(in box, _surface, selfId.Value, 3);
                b.CloseNativeHost();
            }
            b.CloseCol();
        }
    }

    [Fact]
    public void RecoveryDropsRemovedStagedUnderlay()
    {
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();
        using var manager = new NativeHostManager();
        var layer = new ChangingLayer();
        var scene = new ComponentScene<ChangingLayer>(layer);
        scene.AttachNativeHostManager(manager);
        SurfaceTimeoutRecoveryTestsSupport.Display d = new() { Layout = context };
        var loop = new FrameLoopController(scene, arena, d, ViewportMetrics.FromLogical(160, 80, 1));
        loop.Recovery.Bind((ticket, _) => d.Ticket = ticket, () => d.Ticket = 0, () => true, d);
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        layer.Show(true);
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepScheduledFrame(d.Ticket).Kind);
        Assert.True(loop.IsTransparentSwapchainActive);
        Assert.Equal(1, manager.DesiredUnderlays);
        layer.Show(false);
        d.Status = RaviaStatus.Ok;
        d.DuringPresent = () =>
        {
            Assert.False(scene.HasNativeHosts);
            Assert.False(loop.IsTransparentSwapchainActive);
        };
        Assert.True(loop.RequestSurfaceProbe());
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(d.Ticket).Kind);
        scene.AttachNativeHostManager(null);
    }
}
