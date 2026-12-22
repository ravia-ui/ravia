using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class M5b1GesturesAndDndTests
{
    private sealed class GestureAndNestedScrollPage : RaviaComponent
    {
        public int PinchStartCount;
        public int PinchUpdateCount;
        public int PinchEndCount;
        public float LastPinchScale = 1f;
        public float CumulativePinchRotation;
        public float TotalPinchFocalDx;
        public float TotalPinchFocalDy;
        public int PanStartCount;
        public int PanUpdateCount;
        public int PanEndCount;
        public float TotalPanDx;
        public float TotalPanDy;
        public int DoubleTapCount;
        public int LongPressCount;
        public bool EagerPan = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style outerScroll = Style.Default with
            {
                Width = Dimension.Px(400f),
                Height = Dimension.Px(300f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenScrollView(in outerScroll, ScrollDirection.Vertical, showScrollbar: false, componentId: selfId.Value, stableKey: 10u);

            // Eager-pan + pinch + double-tap + long-press box inside outer ScrollView.
            Style gestureBox = Style.Default with
            {
                Width = Dimension.Px(380f),
                Height = Dimension.Px(140f),
                Background = ColorToken.FromHexRgba(0x1E293BFFu),
            };
            uint gNode = b.OpenBox(in gestureBox, selfId.Value, 20u, InteractionFlags.Clickable, eventSlotId: 1);
            GestureCapabilities caps = GestureCapabilities.Pinch | GestureCapabilities.Pan | GestureCapabilities.DoubleTap | GestureCapabilities.LongPress;
            if (EagerPan)
            {
                caps |= GestureCapabilities.PanEager;
            }

            b.RegisterGestureTarget(selfId.Value, 20u, gNode, eventSlotId: 1, caps);
            b.CloseBox();

            // Inner vertical ScrollView nested inside outer vertical ScrollView.
            Style innerScroll = Style.Default with
            {
                Width = Dimension.Px(380f),
                Height = Dimension.Px(120f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenScrollView(in innerScroll, ScrollDirection.Vertical, showScrollbar: false, componentId: selfId.Value, stableKey: 30u);
            Style innerContent = Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(200f) };
            _ = b.Box(in innerContent, selfId.Value, 31u);
            b.CloseScrollView();

            // Extra outer height so outer ScrollView has 400+ pt of scroll travel.
            Style tail = Style.Default with { Width = Dimension.Px(380f), Height = Dimension.Px(500f) };
            _ = b.Box(in tail, selfId.Value, 40u);

            b.CloseScrollView();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId != 1)
            {
                return;
            }

            switch (e.Kind)
            {
                case UiEventKind.PinchStart:
                    PinchStartCount++;
                    LastPinchScale = 1f;
                    CumulativePinchRotation = 0f;
                    TotalPinchFocalDx = 0f;
                    TotalPinchFocalDy = 0f;
                    break;
                case UiEventKind.PinchUpdate:
                    PinchUpdateCount++;
                    LastPinchScale *= e.Scale;
                    CumulativePinchRotation += e.RotationRadians;
                    TotalPinchFocalDx += e.DeltaX;
                    TotalPinchFocalDy += e.DeltaY;
                    break;
                case UiEventKind.PinchEnd:
                    PinchEndCount++;
                    LastPinchScale *= e.Scale;
                    CumulativePinchRotation += e.RotationRadians;
                    break;
                case UiEventKind.PanStart:
                    PanStartCount++;
                    break;
                case UiEventKind.PanUpdate:
                    PanUpdateCount++;
                    TotalPanDx += e.DeltaX;
                    TotalPanDy += e.DeltaY;
                    break;
                case UiEventKind.PanEnd:
                    PanEndCount++;
                    break;
                case UiEventKind.DoubleTap:
                    DoubleTapCount++;
                    break;
                case UiEventKind.LongPress:
                    LongPressCount++;
                    break;
            }
        }
    }

    private sealed class DragAndDropPage : RaviaComponent
    {
        public string Payload = "card-ok";
        public bool ShowSource = true;
        public bool RotateTarget;
        public bool UseDefaultGhost;
        public int DragStartCount;
        public int DragEndCount;
        public bool LastDragCancelled;
        public int DragEnterCount;
        public int DragLeaveCount;
        public int DropCount;
        public string? DroppedPayload;
        public DropEventArgs LastDropArgs;
        public bool FeedbackWasRendered;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f), Direction = FlexDirection.Row, GapColumn = 20f, Padding = new Edges(20f, 20f, 20f, 20f) };
            _ = b.OpenRow(in root, selfId.Value, 1u);

            if (ShowSource)
            {
                Style srcStyle = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(80f), Background = ColorToken.FromHexRgba(0x3B82F6FFu) };
                _ = b.BeginDraggable(in srcStyle, in Payload, DragTrigger.PointerMove, selfId.Value, 10u, InteractionFlags.None, eventSlotId: 1);
                if (b.IsActiveDragSource(selfId.Value, 10u))
                {
                    FeedbackWasRendered = true;
                    if (UseDefaultGhost)
                    {
                        using InteractionSuppressionScope suppress = b.PushSuppressInteraction();
                        _ = b.BeginDragFeedbackOverlay(in srcStyle, selfId.Value, 11u);
                        b.EndDragFeedbackOverlay();
                    }
                    else
                    {
                        _ = b.BeginDragFeedbackOverlay(selfId.Value, 11u);
                        Style ghost = Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(40f), Background = ColorToken.FromHexRgba(0x60A5FAFFu) };
                        _ = b.Box(in ghost, selfId.Value, 12u);
                        b.EndDragFeedbackOverlay();
                    }
                }

                b.EndDraggable();
            }

            Style dstStyle = Style.Default with { Width = Dimension.Px(160f), Height = Dimension.Px(120f), Background = ColorToken.FromHexRgba(0x1E293BFFu) };
            if (RotateTarget)
            {
                b.AttachVisualEffect(ref dstStyle, VisualEffect.Identity with { ScaleX = 2f, ScaleY = 2f, OriginX = 0f, OriginY = 0f });
            }

            _ = b.BeginDropTarget<string>(in dstStyle, hasCanAccept: true, selfId.Value, 20u, InteractionFlags.None, eventSlotId: 2);
            b.EndDropTarget();

            b.CloseRow();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1)
            {
                if (e.Kind == UiEventKind.DragStart) DragStartCount++;
                else if (e.Kind == UiEventKind.DragEnd) { DragEndCount++; LastDragCancelled = e.IsRepeat; }
            }
            else if (slotId == 2)
            {
                if (e.Kind == UiEventKind.DragCanAccept && TryGetActiveDragPayload(out string payload))
                {
                    SetDragCanAcceptResult(!payload.StartsWith("reject", StringComparison.Ordinal));
                }
                else if (e.Kind == UiEventKind.DragEnter) DragEnterCount++;
                else if (e.Kind == UiEventKind.DragLeave) DragLeaveCount++;
                else if (e.Kind == UiEventKind.Drop && TryGetActiveDragPayload(out string dropped))
                {
                    DropCount++;
                    DroppedPayload = dropped;
                    LastDropArgs = CurrentDropArgs;
                }
            }
        }
    }

    [Theory]
    [InlineData(InputModality.Touch)]
    [InlineData(InputModality.Pointer)]
    public async Task PinchAsync_DeliversPinchStartUpdateEnd_OnBothTouchAndPointer(InputModality modality)
    {
        var page = new GestureAndNestedScrollPage();
        using RaviaTestHost<GestureAndNestedScrollPage> host = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f, InputModality = modality });

        await host.PinchAsync(new UiPoint(150f, 60f), scaleDelta: 2.0f, steps: 6);

        Assert.Equal(1, page.PinchStartCount);
        Assert.True(page.PinchUpdateCount >= 6);
        Assert.Equal(1, page.PinchEndCount);
        Assert.InRange(page.LastPinchScale, 1.95f, 2.05f);
    }

    [Fact]
    public async Task Disambiguator_EagerPanWinsInsideScrollView_AndNestedScrollHandsOffResidualDelta()
    {
        var page = new GestureAndNestedScrollPage { EagerPan = true };
        using RaviaTestHost<GestureAndNestedScrollPage> host = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f, InputModality = InputModality.Touch });

        // 1. Eager pan inside ScrollView wins over touch scroll promotion.
        await host.DragAsync(new UiPoint(120f, 60f), new UiPoint(180f, 100f), steps: 5);
        Assert.Equal(1, page.PanStartCount);
        Assert.True(page.PanUpdateCount >= 1);
        Assert.Equal(1, page.PanEndCount);
        Assert.True(page.TotalPanDx > 30f);

        // 2. Nested ScrollView boundary handoff (inner maxY = 200 - 120 = 80pt).
        // Scrolling inner by 140pt must consume 80pt on inner and hand off remaining 60pt to outer without inner rubber-banding!
        host.ComponentHost.ScrollPhysicsProfile = ScrollPhysicsProfile.AppleRubberBand;
        var wheel = new PointerInputEvent(
            PointerEventKind.Scroll,
            x: 150f,
            y: 180f,
            scrollDeltaX: 0f,
            scrollDeltaY: -140f,
            scrollPhase: ScrollPhase.Changed,
            precise: true,
            modality: InputModality.Touch);
        _ = host.Controller.HandlePointerEvent(in wheel);
        _ = host.Pump();

        Assert.True(host.ComponentHost.ScrollStates.TryGetMetrics(host.ComponentHost.RootId, 30u, out _, out float innerOffsetY, out _, out _, out _, out _));
        Assert.True(host.ComponentHost.ScrollStates.TryGetMetrics(host.ComponentHost.RootId, 10u, out _, out float outerOffsetY, out _, out _, out _, out _));
        Assert.Equal(80f, innerOffsetY, precision: 1);
        Assert.Equal(60f, outerOffsetY, precision: 1);
    }

    [Fact]
    public async Task DoubleTap_AndDemandDrivenLongPressTimer_MaintainZeroIdleCpuWhenUnarmed()
    {
        var page = new GestureAndNestedScrollPage();
        using RaviaTestHost<GestureAndNestedScrollPage> host = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });

        // Idle: no timer armed => NextGestureTimerDelaySeconds == -1f (0.0% idle CPU).
        Assert.True(host.Controller.NextGestureTimerDelaySeconds < 0f);

        // DoubleTap
        await host.DoubleTapAsync(UiTarget.At(120f, 60f));
        Assert.Equal(1, page.DoubleTapCount);
        Assert.True(host.Controller.NextGestureTimerDelaySeconds < 0f);

        // Demand-driven LongPress
        await host.LongPressAsync(UiTarget.At(120f, 60f), TimeSpan.FromMilliseconds(550));
        Assert.Equal(1, page.LongPressCount);
        Assert.True(host.Controller.NextGestureTimerDelaySeconds < 0f);
    }

    [Fact]
    public async Task DragAndDrop_DeliversUnboxedPayloadWithInverseTransformedLocalCoords_AndAutoCancelsOnUnmount()
    {
        var page = new DragAndDropPage { Payload = "card-ok", RotateTarget = true };
        using RaviaTestHost<DragAndDropPage> host = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });

        // Source is at (20..120, 20..100). Target is at (140..300, 20..140) scaled 2x around top-left (140, 20).
        // Dropping at (220, 100) => local = ((220 - 140)/2, (100 - 20)/2) = (40, 40)!
        await host.DragAsync(new UiPoint(50f, 50f), new UiPoint(220f, 100f), steps: 6);
        Assert.Equal(1, page.DragStartCount);
        Assert.Equal(1, page.DragEndCount);
        Assert.False(page.LastDragCancelled);
        Assert.True(page.FeedbackWasRendered);
        Assert.Equal(1, page.DropCount);
        Assert.Equal("card-ok", page.DroppedPayload);
        Assert.Equal(40f, page.LastDropArgs.LocalX, precision: 1);
        Assert.Equal(40f, page.LastDropArgs.LocalY, precision: 1);
        Assert.Equal(20u, page.LastDropArgs.TargetStableKey);

        // Rejected payload shows NotAllowed cursor during hover and does not invoke OnDrop.
        page.Payload = "reject-locked";
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 50f, 50f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 220f, 100f, PointerButton.Primary));
        _ = host.Pump();
        Assert.Equal(CursorStyle.NotAllowed, host.CurrentCursor);

        // Auto-cancel when source unmounts/virtualizes out mid-drag!
        page.ShowSource = false;
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        Assert.False(host.ComponentHost.DragSession.IsDragging);
        Assert.Equal(2, page.DragEndCount);
        Assert.True(page.LastDragCancelled);
    }

    [Fact]
    public void TouchRecognizer_PinchLifecycleCancelReset_AndInteractionControllerGestureEdgeCases()
    {
        var page = new GestureAndNestedScrollPage();
        using RaviaTestHost<GestureAndNestedScrollPage> host = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });
        var recognizer = new TouchScrollGestureRecognizer(host.Controller);

        // LongPressDurationSeconds validation (valid + invalid fallback).
        var ic = new InteractionController { LongPressDurationSeconds = 0.25f };
        Assert.Equal(0.25f, ic.LongPressDurationSeconds);
        ic.LongPressDurationSeconds = -1f;
        Assert.Equal(0.50f, ic.LongPressDurationSeconds);
        Assert.False(ic.HasActivePinch);

        // 2-finger pinch directly through TouchScrollGestureRecognizer onto pinchable target (y=60).
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 100f, 60f, 1.0)));
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 160f, 60f, 1.01)));
        Assert.True(recognizer.IsPinching);
        Assert.Equal(1, page.PinchStartCount);
        // Third finger & duplicate pointer id ignored while pinching.
        Assert.False(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 3, 200f, 60f, 1.02)));
        Assert.False(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 3, 210f, 60f, 1.03)));
        // Rotate across +-pi boundary to exercise WrapAngleRadians + scale update.
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 80f, 55f, 1.04)));
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 2, 190f, 65f, 1.05)));
        Assert.True(page.PinchUpdateCount >= 2);
        // Lifting one finger ends pinch cleanly and hands back single-finger tracking.
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, 190f, 65f, 1.06)));
        Assert.False(recognizer.IsPinching);
        Assert.Equal(1, page.PinchEndCount);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 80f, 55f, 1.07));

        // Reset() while pinching cancels cleanly.
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 10, 100f, 60f, 2.0)));
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 11, 160f, 60f, 2.01)));
        Assert.True(recognizer.IsPinching);
        recognizer.Reset();
        Assert.False(recognizer.IsPinching);
        Assert.False(recognizer.HasActivePointer);

        // Cancel while pinching also cleans up.
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 20, 100f, 60f, 3.0)));
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 21, 160f, 60f, 3.01)));
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Cancel, 20, 100f, 60f, 3.02)));
        Assert.False(recognizer.IsPinching);

        // HandlePinch None is a no-op; active pan is preempted by pinch and CancelAllGestures cancels active pan/pinch.
        var nonePinch = new PinchInputEvent(GesturePhase.None, 120f, 60f, 1f);
        Assert.False(host.Controller.HandlePinchEvent(in nonePinch));

        // Start active pan, then PointerCancel cancels active pan cleanly (PanEnd with isRepeat=true).
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 120f, 60f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 145f, 75f, PointerButton.Primary));
        Assert.True(host.Controller.HasActivePan);
        int panEndsBefore = page.PanEndCount;
        Assert.True(host.Controller.HandlePointerCancel());
        Assert.False(host.Controller.HasActivePan);
        Assert.Equal(panEndsBefore + 1, page.PanEndCount);

        // Start active pan again, then preempt with Pinch directly on Changed (exercises Pinch-on-Changed start + CancelCompetingGesturesForPinch while _panActive).
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 120f, 60f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 145f, 75f, PointerButton.Primary));
        Assert.True(host.Controller.HasActivePan);
        int startsBefore = page.PinchStartCount;
        var pinchChangedDirect = new PinchInputEvent(GesturePhase.Changed, 120f, 60f, 1.25f, modality: InputModality.Pointer);
        Assert.True(host.Controller.HandlePinchEvent(in pinchChangedDirect));
        Assert.False(host.Controller.HasActivePan);
        Assert.Equal(startsBefore + 1, page.PinchStartCount);
        // CancelAllGestures via PointerCancel terminates active pinch cleanly.
        int endsBefore = page.PinchEndCount;
        Assert.True(host.Controller.HandlePointerCancel());
        Assert.Equal(endsBefore + 1, page.PinchEndCount);
    }

    [Fact]
    public async Task RemoteDriver_PinchAsync_WorksForBothPointerAndTouchModalities_AndDragChannelEdgeCases()
    {
        var page = new GestureAndNestedScrollPage();
        await using DiagnosticsLoopbackRig<GestureAndNestedScrollPage> rig = await DiagnosticsLoopbackRig<GestureAndNestedScrollPage>.StartAsync(
            () => page,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });
        await using Ravia.Diagnostics.RaviaRemoteDriver remote = await Ravia.Diagnostics.RaviaRemoteDriver.ConnectAsync(rig.Endpoint);

        // Pointer modality pinch over HTTP RPC (multiplicative ScaleDelta product == 1.5x).
        await remote.SetViewportAsync(400f, 300f, modality: InputModality.Pointer);
        await remote.PinchAsync(new UiPoint(120f, 60f), scaleDelta: 1.5f, steps: 4);
        Assert.True(page.PinchStartCount >= 1);
        Assert.InRange(page.LastPinchScale, 1.45f, 1.55f);

        // Touch modality 2-finger pinch over HTTP RPC (multiplicative ScaleDelta product == 0.7x).
        await remote.SetViewportAsync(400f, 300f, modality: InputModality.Touch);
        await remote.PinchAsync(new UiPoint(120f, 60f), scaleDelta: 0.7f, steps: 4);
        Assert.True(page.PinchStartCount >= 2);
        Assert.InRange(page.LastPinchScale, 0.65f, 0.75f);

        // Must-Fail #4: mid-pinch RPC cancellation cleans up active touch & pointer pinch without wedging state.
        await using DiagnosticsLoopbackRig<GestureAndNestedScrollPage> liveRig = await DiagnosticsLoopbackRig<GestureAndNestedScrollPage>.StartAsync(
            static () => new GestureAndNestedScrollPage(),
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f },
            isLiveClockHost: true);
        await using Ravia.Diagnostics.RaviaRemoteDriver liveRemote = await Ravia.Diagnostics.RaviaRemoteDriver.ConnectAsync(liveRig.Endpoint);
        foreach (InputModality mod in new[] { InputModality.Touch, InputModality.Pointer })
        {
            await liveRemote.SetViewportAsync(400f, 300f, modality: mod);
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(35));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await liveRemote.PinchAsync(new UiPoint(120f, 60f), scaleDelta: 2.0f, steps: 20, duration: TimeSpan.FromMilliseconds(400), ct: cts.Token));
            // Subsequent pinch succeeds cleanly, proving touch/pinch state was cancelled by finally block.
            await liveRemote.PinchAsync(new UiPoint(120f, 60f), scaleDelta: 1.25f, steps: 2, duration: TimeSpan.FromMilliseconds(20));
        }

        // Invalid scaleDelta guard.
        Assert.Throws<ArgumentOutOfRangeException>(() => Ravia.Diagnostics.RaviaDiagnosticsAgent.ValidatePinchScaleDelta(0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => Ravia.Diagnostics.RaviaDiagnosticsAgent.ValidatePinchScaleDelta(float.NaN));

        // DragSessionManager & HitTester.TryGlobalToLocal edge paths (grow channel table past 4, release active drag component, type mismatch).
        var compHost = new ComponentHost();
        var mgr = new DragSessionManager();
        int chInt = mgr.StagePayload(1u, 10u, 42, currentFrame: 1u);
        int chLong = mgr.StagePayload(1u, 11u, 99L, currentFrame: 1u);
        int chFloat = mgr.StagePayload(1u, 12u, 1.5f, currentFrame: 1u);
        int chDouble = mgr.StagePayload(1u, 13u, 2.5d, currentFrame: 1u);
        int chStr = mgr.StagePayload(1u, 14u, "alpha", currentFrame: 1u);
        Assert.NotEqual(chInt, chStr);
        Assert.True(chLong > 0 && chFloat > 0 && chDouble > 0);
        // Activate drag on component 1u, verify wrong-type TryGetActivePayload returns false, then ReleaseForComponent cancels active drag cleanly.
        using var arena = new FrameArena();
        var srcEntry = new GestureTargetTable.Entry
        {
            InUse = true,
            ComponentId = 1u,
            StableKey = 10u,
            NodeIndex = ElementNode.NoneIndex,
            EventSlotId = ElementNode.NoEventSlot,
            Capabilities = GestureCapabilities.Draggable,
            PayloadChannelId = chInt,
        };
        Assert.True(mgr.BeginDrag(arena, compHost, in srcEntry, startX: 10f, startY: 10f, pointerX: 10f, pointerY: 10f, modifiers: KeyModifiers.None));
        Assert.True(mgr.IsDragging);
        Assert.False(mgr.TryGetActivePayload(out double _));
        Assert.True(mgr.TryGetActivePayload(out int activeVal) && activeVal == 42);
        mgr.TouchForComponent(1u, currentFrame: 2u);
        mgr.PruneUnvisited(currentFrame: 2u);
        mgr.ReleaseForComponent(1u, compHost);
        Assert.False(mgr.IsDragging);
        Assert.False(mgr.CompleteDrag(null, compHost, 0f, 0f, KeyModifiers.None, cancelled: true));
        mgr.Clear();
        Assert.False(mgr.TryGetActivePayload(out int _));

        // HitTester.TryGlobalToLocal out-of-range node returns false cleanly.
        Assert.False(HitTester.TryGlobalToLocal(arena, ElementNode.NoneIndex, 10f, 10f, out _, out _));
        Assert.False(HitTester.TryGlobalToLocal(arena, 99999u, 10f, 10f, out _, out _));
    }

    [Fact]
    public void DragTriggerLongPress_DragOverLeaveCancel_GestureTargetTable_AndRotatedScrolledGlobalToLocal()
    {
        var page = new LongPressDragAndTransformPage();
        using RaviaTestHost<LongPressDragAndTransformPage> host = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });

        // Hold on LongPress draggable at (50, 50), advance past 500 ms => drag activates!
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 50f, 50f, PointerButton.Primary));
        Assert.True(host.Controller.NextGestureTimerDelaySeconds > 0f);
        Assert.True(host.Controller.TickGestureTimers(0.55f));
        _ = host.Pump();
        Assert.True(host.ComponentHost.DragSession.IsDragging);
        Assert.Equal(1, page.DragStartCount);

        // Move into target (200, 70) => DragEnter + DragOver; move again inside => DragOver; move out => DragLeave;
        // re-enter target and PointerCancel mid-hover => cancelled DragLeave + cancelled DragEnd!
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 200f, 70f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 210f, 75f, PointerButton.Primary));
        Assert.Equal(1, page.DragEnterCount);
        Assert.True(page.DragOverCount >= 1);
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 30f, 250f, PointerButton.Primary));
        Assert.Equal(1, page.DragLeaveCount);
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 200f, 70f, PointerButton.Primary));
        Assert.Equal(2, page.DragEnterCount);
        _ = host.Controller.HandlePointerCancel();
        Assert.False(host.ComponentHost.DragSession.IsDragging);
        Assert.Equal(2, page.DragLeaveCount);
        Assert.Equal(1, page.DragEndCount);
        Assert.True(page.LastCancelled);

        // ScrollStateTable.Physics nested boundary handoff & rubber-band capacity queries directly.
        var scrollPage = new GestureAndNestedScrollPage();
        using RaviaTestHost<GestureAndNestedScrollPage> scrollHost = RaviaTestHost.Create(
            scrollPage,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });
        uint rootComp = scrollHost.ComponentHost.RootId.Value;
        ScrollStateTable scrollTable = scrollHost.ComponentHost.ScrollStates;
        scrollTable.QueryAxisScrollCapacity(rootComp, 30u, deltaX: 0f, deltaY: -40f, out bool canXDown, out bool canYDown);
        Assert.False(canXDown);
        Assert.True(canYDown);
        scrollTable.QueryAxisScrollCapacity(rootComp, 30u, deltaX: 0f, deltaY: 40f, out _, out bool canYUp);
        Assert.False(canYUp);
        // Scroll inner past maxY (80pt) while outer still has Y capacity => residualY handed off cleanly.
        bool moved = scrollTable.ApplyWheelDeltaWithResidual(
            rootComp,
            30u,
            deltaX: 0f,
            deltaY: -150f,
            ScrollPhase.Changed,
            precise: true,
            hasOuterScrollableX: false,
            hasOuterScrollableY: true,
            scrollHost.ComponentHost,
            out float resX,
            out float resY,
            out bool consumed);
        Assert.True(moved);
        Assert.False(consumed);
        Assert.Equal(0f, resX);
        Assert.True(resY < 0f);
        // When outer has NO capacity, Apple rubber-band engages past maxY and consumes the delta, then Ended arms snap-back.
        scrollTable.PhysicsProfile = ScrollPhysicsProfile.AppleRubberBand;
        _ = scrollTable.ApplyWheelDeltaWithResidual(
            rootComp,
            30u,
            deltaX: 0f,
            deltaY: -40f,
            ScrollPhase.Changed,
            precise: true,
            hasOuterScrollableX: false,
            hasOuterScrollableY: false,
            scrollHost.ComponentHost,
            out _,
            out float rubberResY,
            out bool rubberConsumed);
        Assert.True(rubberConsumed);
        Assert.Equal(0f, rubberResY);
        _ = scrollTable.ApplyWheelDeltaWithResidual(
            rootComp,
            30u,
            deltaX: 0f,
            deltaY: 0f,
            ScrollPhase.Ended,
            precise: true,
            hasOuterScrollableX: true,
            hasOuterScrollableY: false,
            scrollHost.ComponentHost,
            out _,
            out _,
            out _);

        // Horizontal scroll capacity + residual handoff on ScrollDirection.Both.
        var horizPage = new BothAxisScrollPage();
        using RaviaTestHost<BothAxisScrollPage> horizHost = RaviaTestHost.Create(
            horizPage,
            new RaviaTestHostOptions { LogicalWidth = 200f, LogicalHeight = 200f });
        uint hComp = horizHost.ComponentHost.RootId.Value;
        ScrollStateTable hTable = horizHost.ComponentHost.ScrollStates;
        hTable.PhysicsProfile = ScrollPhysicsProfile.AppleRubberBand;
        hTable.QueryAxisScrollCapacity(hComp, 10u, deltaX: -50f, deltaY: 0f, out bool hCanX, out _);
        Assert.True(hCanX);
        _ = hTable.ApplyWheelDeltaWithResidual(
            hComp,
            10u,
            deltaX: -350f,
            deltaY: 0f,
            ScrollPhase.Changed,
            precise: true,
            hasOuterScrollableX: true,
            hasOuterScrollableY: false,
            horizHost.ComponentHost,
            out float hResX,
            out _,
            out _);
        Assert.True(hResX < 0f);
        _ = hTable.ApplyWheelDeltaWithResidual(
            hComp,
            10u,
            deltaX: -40f,
            deltaY: 0f,
            ScrollPhase.Changed,
            precise: true,
            hasOuterScrollableX: false,
            hasOuterScrollableY: true,
            horizHost.ComponentHost,
            out float hRubberResX,
            out _,
            out _);
        Assert.Equal(0f, hRubberResX);
        _ = hTable.ApplyWheelDeltaWithResidual(
            hComp,
            10u,
            deltaX: 0f,
            deltaY: 0f,
            ScrollPhase.Ended,
            precise: true,
            hasOuterScrollableX: false,
            hasOuterScrollableY: true,
            horizHost.ComponentHost,
            out _,
            out _,
            out _);

        // Rotated node TryGlobalToLocal <-> TryLocalToGlobal round-trip verification (90 deg around center (200, 180) of 80x40 box).
        Assert.True(page.RotatedNodeIndex != ElementNode.NoneIndex);
        Assert.True(HitTester.TryGlobalToLocal(host.Arena, page.RotatedNodeIndex, 200f, 180f, out float lx, out float ly));
        Assert.InRange(lx, 35f, 45f);
        Assert.InRange(ly, 15f, 25f);
        Assert.True(HitTester.TryLocalToGlobal(host.Arena, page.RotatedNodeIndex, lx, ly, out float gx, out float gy));
        Assert.Equal(200f, gx, precision: 2);
        Assert.Equal(180f, gy, precision: 2);
        // Identity node TryLocalToGlobal & invalid node / NaN guards.
        Assert.True(HitTester.TryLocalToGlobal(host.Arena, host.Arena.RootNodeIndex, 12f, 34f, out float rx, out float ry));
        Assert.Equal(12f, rx, precision: 2);
        Assert.Equal(34f, ry, precision: 2);
        Assert.False(HitTester.TryLocalToGlobal(host.Arena, ElementNode.NoneIndex, 0f, 0f, out _, out _));
        Assert.False(HitTester.TryLocalToGlobal(host.Arena, host.Arena.RootNodeIndex, float.NaN, 0f, out _, out _));
        Assert.False(HitTester.TryGlobalToLocal(host.Arena, host.Arena.RootNodeIndex, float.NaN, 0f, out _, out _));
        // HitTestNodeChain on populated arena returns innermost-to-outermost chain.
        Span<uint> hitChain = stackalloc uint[16];
        int hitCount = HitTester.HitTestNodeChain(host.Arena, 200f, 180f, hitChain);
        Assert.True(hitCount >= 2);
        Assert.Equal(page.RotatedNodeIndex, hitChain[0]);

        // GestureTargetTable lifecycle (register, update, rebase, prune, release, clear).
        var table = new GestureTargetTable();
        for (uint i = 1; i <= 10; i++)
        {
            table.Register(1u, i, i, 1, GestureCapabilities.Pan, 0, currentFrame: 1u);
        }

        table.Register(1u, 1u, 5u, 1, GestureCapabilities.Pinch, 0, currentFrame: 2u);
        table.RebaseForComponent(1u, nodeDelta: 2, currentFrame: 2u);
        table.PruneUnvisited(currentFrame: 2u);
        table.ReleaseForComponent(1u);
        table.Clear();
        Assert.Equal(0, table.Count);
    }

    private sealed class LongPressDragAndTransformPage : RaviaComponent
    {
        public int Payload = 123;
        public int DragStartCount;
        public int DragEndCount;
        public bool LastCancelled;
        public int DragEnterCount;
        public int DragOverCount;
        public int DragLeaveCount;
        public uint RotatedNodeIndex = ElementNode.NoneIndex;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f), Direction = FlexDirection.Column };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            Style row = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(140f), Direction = FlexDirection.Row, Padding = new Edges(20f, 20f, 20f, 20f), GapColumn = 20f };
            _ = b.OpenRow(in row, selfId.Value, 2u);

            Style src = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(80f) };
            _ = b.BeginDraggable(in src, in Payload, DragTrigger.LongPress, selfId.Value, 10u, InteractionFlags.None, eventSlotId: 1);
            b.EndDraggable();

            Style dst = Style.Default with { Width = Dimension.Px(160f), Height = Dimension.Px(100f) };
            _ = b.BeginDropTarget<int>(in dst, hasCanAccept: false, selfId.Value, 20u, InteractionFlags.None, eventSlotId: 2);
            b.EndDropTarget();

            b.CloseRow();

            Style rotBox = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(160f, float.NaN, float.NaN, 160f),
                Width = Dimension.Px(80f),
                Height = Dimension.Px(40f),
            };
            b.AttachVisualEffect(ref rotBox, VisualEffect.Identity with { RotationRadians = MathF.PI * 0.5f, OriginX = 0.5f, OriginY = 0.5f });
            RotatedNodeIndex = b.Box(in rotBox, selfId.Value, 30u);

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1)
            {
                if (e.Kind == UiEventKind.DragStart) DragStartCount++;
                else if (e.Kind == UiEventKind.DragEnd) { DragEndCount++; LastCancelled = e.IsRepeat; }
            }
            else if (slotId == 2)
            {
                if (e.Kind == UiEventKind.DragEnter) DragEnterCount++;
                else if (e.Kind == UiEventKind.DragOver) DragOverCount++;
                else if (e.Kind == UiEventKind.DragLeave) DragLeaveCount++;
            }
        }
    }

    private sealed class BothAxisScrollPage : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(200f) };
            _ = b.OpenScrollView(in s, ScrollDirection.Horizontal, showScrollbar: false, componentId: selfId.Value, stableKey: 10u);
            Style child = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(180f), FlexShrink = 0f };
            _ = b.Box(in child, selfId.Value, 11u);
            b.CloseScrollView();
        }
    }

    [Fact]
    public async Task MustFail_DisambiguatorNonEagerDefer_LongPressDragCancel_DoubleTap330ms_FocalPanRotation_AndMemoizedGestureSurvival()
    {
        // 1. Non-eager child defers to enclosing <ScrollView> on touch drag.
        var nonEagerPage = new GestureAndNestedScrollPage { EagerPan = false };
        using RaviaTestHost<GestureAndNestedScrollPage> nonEagerHost = RaviaTestHost.Create(
            nonEagerPage,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f, InputModality = InputModality.Touch });
        await nonEagerHost.DragAsync(new UiPoint(120f, 100f), new UiPoint(120f, 30f), steps: 6);
        Assert.Equal(0, nonEagerPage.PanStartCount);
        Assert.True(nonEagerHost.ComponentHost.ScrollStates.TryGetMetrics(nonEagerHost.ComponentHost.RootId, 10u, out _, out float outerScrolledY, out _, out _, out _, out _));
        Assert.True(outerScrolledY > 20f);

        // 2. Long-press cancelled cleanly on > 8pt drag (must NOT fire after advancing past 550 ms).
        var lpPage = new GestureAndNestedScrollPage();
        using RaviaTestHost<GestureAndNestedScrollPage> lpHost = RaviaTestHost.Create(
            lpPage,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });
        _ = lpHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 120f, 60f, PointerButton.Primary));
        _ = lpHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 135f, 60f, PointerButton.Primary));
        Assert.True(lpHost.Controller.NextGestureTimerDelaySeconds < 0f);
        _ = lpHost.Controller.TickGestureTimers(0.60f);
        Assert.Equal(0, lpPage.LongPressCount);
        _ = lpHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 135f, 60f, PointerButton.Primary));

        // 3. DoubleTap in 0.30-0.35s window (0.33s) fires cleanly.
        _ = lpHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 120f, 60f, PointerButton.Primary));
        _ = lpHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 120f, 60f, PointerButton.Primary));
        _ = lpHost.Controller.TickGestureTimers(0.33f);
        _ = lpHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 122f, 61f, PointerButton.Primary));
        _ = lpHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 122f, 61f, PointerButton.Primary));
        Assert.Equal(1, lpPage.DoubleTapCount);

        // 4. 2-finger pinch focal pan delta (DeltaX/DeltaY) and rotation radians delivery.
        var rec = new TouchScrollGestureRecognizer(lpHost.Controller);
        Assert.True(rec.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 100f, 60f, 1.0)));
        Assert.True(rec.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 160f, 60f, 1.0)));
        // Shift midpoint +20pt X, +10pt Y and rotate 90 degrees around new focal point.
        Assert.True(rec.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 150f, 40f, 1.02)));
        Assert.True(rec.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 2, 150f, 100f, 1.02)));
        Assert.True(MathF.Abs(lpPage.TotalPinchFocalDx - 20f) < 1f);
        Assert.True(MathF.Abs(lpPage.TotalPinchFocalDy - 10f) < 1f);
        Assert.True(MathF.Abs(lpPage.CumulativePinchRotation - (MathF.PI * 0.5f)) < 0.05f);
        _ = rec.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, 150f, 100f, 1.04));
        _ = rec.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 150f, 40f, 1.04));

        // 5. Memoized child gesture target survives clean frames when parent re-renders.
        var memoParent = new MemoizedGestureAndDropParent();
        using RaviaTestHost<MemoizedGestureAndDropParent> memoHost = RaviaTestHost.Create(
            memoParent,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });
        memoParent.HeaderCounter++;
        memoHost.ComponentHost.MarkComponentDirty(memoHost.ComponentHost.RootId);
        _ = memoHost.Pump();
        Assert.True(memoHost.ComponentHost.MemoizedSubtreeHitCount > 0);
        // DoubleTap on memoized child still fires cleanly.
        await memoHost.DoubleTapAsync(UiTarget.At(60f, 70f));
        Assert.Equal(1, memoParent.Child!.DoubleTapCount);
        // Drag value-type <int> onto rotated+scaled memoized <DropTarget<int>> (asserting Grabbing cursor mid-drag + zero-boxing drop).
        _ = memoHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 60f, 70f, PointerButton.Primary));
        _ = memoHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 240f, 100f, PointerButton.Primary));
        _ = memoHost.Pump();
        Assert.Equal(CursorStyle.Grabbing, memoHost.CurrentCursor);
        _ = memoHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 240f, 100f, PointerButton.Primary));
        _ = memoHost.Pump();
        Assert.Equal(1, memoParent.Child!.IntDropCount);
        Assert.Equal(777, memoParent.Child!.LastIntPayload);

        // Live-drag mismatched TPayload (<Draggable<string>> over <DropTarget<int>>) is rejected cleanly.
        _ = memoHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 60f, 170f, PointerButton.Primary));
        _ = memoHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 240f, 100f, PointerButton.Primary));
        _ = memoHost.Pump();
        Assert.Equal(CursorStyle.NotAllowed, memoHost.CurrentCursor);
        _ = memoHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 240f, 100f, PointerButton.Primary));
        _ = memoHost.Pump();
        Assert.Equal(1, memoParent.Child!.IntDropCount);
    }

    [Fact]
    public void MustFail3_ZeroGcSteadyState_PinchEagerPanNestedScrollAndValueTypeIntDnd()
    {
        // 1. Steady-state 0 B GC on 2-finger pinch updates.
        var gPage = new GestureAndNestedScrollPage { EagerPan = true };
        using RaviaTestHost<GestureAndNestedScrollPage> gHost = RaviaTestHost.Create(
            gPage,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f, InputModality = InputModality.Touch });
        var rec = new TouchScrollGestureRecognizer(gHost.Controller);
        _ = rec.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 100f, 60f, 1.0));
        _ = rec.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 160f, 60f, 1.0));
        bool toggle = false;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            toggle = !toggle;
            float span = toggle ? 40f : 50f;
            _ = rec.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 130f - span, 60f, 1.02));
            _ = rec.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 2, 130f + span, 60f, 1.02));
        }, warmupIterations: 3, measuredIterations: 15);
        _ = rec.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, 180f, 60f, 1.04));
        _ = rec.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 80f, 60f, 1.04));

        // 2. Steady-state 0 B GC on eager-pan move & nested scroll boundary handoff.
        _ = gHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 120f, 60f, PointerButton.Primary));
        _ = gHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 135f, 60f, PointerButton.Primary));
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            toggle = !toggle;
            float px = toggle ? 140f : 150f;
            _ = gHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, px, 65f, PointerButton.Primary));
        }, warmupIterations: 3, measuredIterations: 15);
        _ = gHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 150f, 65f, PointerButton.Primary));

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            toggle = !toggle;
            var scroll = new PointerInputEvent(PointerEventKind.Scroll, 150f, 180f, scrollDeltaX: 0f, scrollDeltaY: toggle ? -20f : 20f, scrollPhase: ScrollPhase.Changed, precise: true, modality: InputModality.Touch);
            _ = gHost.Controller.HandlePointerEvent(in scroll);
        }, warmupIterations: 3, measuredIterations: 15);

        // 3. Steady-state 0 B GC on value-type <Draggable<int>> -> <DropTarget<int>> renders & drag moves (zero boxing!).
        var intDnd = new MemoizedGestureAndDropParent();
        using RaviaTestHost<MemoizedGestureAndDropParent> dndHost = RaviaTestHost.Create(
            intDnd,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });
        _ = dndHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 60f, 70f, PointerButton.Primary));
        _ = dndHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 220f, 90f, PointerButton.Primary));
        _ = dndHost.StepFrame();
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            toggle = !toggle;
            _ = dndHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, toggle ? 230f : 240f, 95f, PointerButton.Primary));
            dndHost.ComponentHost.MarkComponentDirty(dndHost.ComponentHost.RootId);
            _ = dndHost.StepFrame();
        }, warmupIterations: 3, measuredIterations: 12);
        _ = dndHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 240f, 95f, PointerButton.Primary));
    }

    [Fact]
    public void DragFeedbackOverlay_PositionsAtPointerMinusGrabOffsetInsideViewport_AndTracksMovement()
    {
        var page = new DragAndDropPage { Payload = "accept:layer" };
        using RaviaTestHost<DragAndDropPage> host = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });

        // Source card is at (20..120, 20..100). Grab at (50, 45) => grabOffset = (30, 25).
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 50f, 45f, PointerButton.Primary));
        // Move past slop to (150, 120) => FeedbackX = 120, FeedbackY = 95 (within 400x300 viewport).
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 150f, 120f, PointerButton.Primary));
        _ = host.Pump();

        Assert.True(host.ComponentHost.DragSession.IsDragging);
        Assert.True(TryFindLayoutBoxByKey(host.Arena, 11u, out LayoutBox overlayBox1));
        Assert.True(TryFindLayoutBoxByKey(host.Arena, 12u, out LayoutBox ghostBox1));
        Assert.Equal(80f, ghostBox1.Width, precision: 1);
        Assert.Equal(40f, ghostBox1.Height, precision: 1);
        Assert.InRange(overlayBox1.X, 118f, 122f);
        Assert.InRange(overlayBox1.Y, 93f, 97f);
        Assert.InRange(ghostBox1.X, 118f, 122f);
        Assert.InRange(ghostBox1.Y, 93f, 97f);

        // Move again to (230, 175) => FeedbackX = 200, FeedbackY = 150.
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 230f, 175f, PointerButton.Primary));
        _ = host.Pump();

        Assert.True(TryFindLayoutBoxByKey(host.Arena, 12u, out LayoutBox ghostBox2));
        Assert.InRange(ghostBox2.X, 198f, 202f);
        Assert.InRange(ghostBox2.Y, 148f, 152f);

        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 230f, 175f, PointerButton.Primary));
        _ = host.Pump();
        Assert.False(host.ComponentHost.DragSession.IsDragging);
        Assert.False(TryFindLayoutBoxByKey(host.Arena, 11u, out _));
    }

    [Fact]
    public void DragFeedbackDefaultGhost_MatchesSourceSize_StaysAttachedAtRightEdge_AndClampsWithoutFlipping()
    {
        var page = new DragAndDropPage { Payload = "accept:layer", UseDefaultGhost = true };
        using RaviaTestHost<DragAndDropPage> host = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });

        // Source card is at (20..120, 20..100) (100x80). Grab near the right edge at (110, 60) => grabOffset = (90, 40).
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 110f, 60f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 220f, 110f, PointerButton.Primary));
        _ = host.Pump();

        Assert.True(host.ComponentHost.DragSession.IsDragging);
        Assert.Equal(100f, host.ComponentHost.DragSession.SourceWidth, precision: 1);
        Assert.Equal(80f, host.ComponentHost.DragSession.SourceHeight, precision: 1);

        Assert.True(TryFindLayoutBoxByKey(host.Arena, 11u, out LayoutBox ghostBox));
        Assert.Equal(100f, ghostBox.Width, precision: 1);
        Assert.Equal(80f, ghostBox.Height, precision: 1);
        // Pointer at x=220, grabOffsetX=90 => ghost spans [130..230], cursor stays strictly inside at its grabbed point!
        Assert.InRange(ghostBox.X, 128f, 132f);
        Assert.InRange(ghostBox.Y, 68f, 72f);
        Assert.True(220f >= ghostBox.X && 220f <= ghostBox.X + ghostBox.Width);

        // Verify ghost is translucent (Opacity ~0.82) and in-place source is dimmed (Opacity ~0.40).
        Assert.True(TryGetVisualOpacityByKey(host.Arena, 11u, out float ghostOpacity));
        Assert.InRange(ghostOpacity, 0.75f, 0.90f);
        Assert.True(TryGetVisualOpacityByKey(host.Arena, 10u, out float sourceOpacity));
        Assert.InRange(sourceOpacity, 0.35f, 0.45f);

        // Dragging past right viewport edge (pointerX=395 => FeedbackX=305, 305+100 > 400) clamps flush to 300 without flipping left.
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 395f, 110f, PointerButton.Primary));
        _ = host.Pump();

        Assert.True(TryFindLayoutBoxByKey(host.Arena, 11u, out LayoutBox clampedGhost));
        Assert.InRange(clampedGhost.X, 298f, 302f);

        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 395f, 110f, PointerButton.Primary));
        _ = host.Pump();
    }

    private static bool TryGetVisualOpacityByKey(FrameArena arena, uint stableKey, out float opacity)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<VisualEffect> effects = arena.ActiveVisualEffects;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].StableKey == stableKey)
            {
                uint fxIdx = nodes[i].Style.VisualEffectIndex;
                if (fxIdx > 0 && fxIdx <= (uint)effects.Length)
                {
                    opacity = effects[(int)(fxIdx - 1)].Opacity;
                    return true;
                }
            }
        }

        opacity = 1f;
        return false;
    }

    private static bool TryFindLayoutBoxByKey(FrameArena arena, uint stableKey, out LayoutBox box)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].StableKey == stableKey)
            {
                box = boxes[i];
                return true;
            }
        }

        box = default;
        return false;
    }

    private sealed class MemoizedGestureAndDropChild : RaviaComponent
    {
        public int IntPayload = 777;
        public string StringPayload = "wrong-type";
        public int DoubleTapCount;
        public int IntDropCount;
        public int LastIntPayload;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style row = Style.Default with { Width = Dimension.Px(380f), Height = Dimension.Px(220f), Direction = FlexDirection.Row, GapColumn = 20f };
            _ = b.OpenRow(in row, selfId.Value, 1u);

            Style col = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(200f), Direction = FlexDirection.Column, GapRow = 20f };
            _ = b.OpenCol(in col, selfId.Value, 2u);

            Style intSrc = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(80f) };
            _ = b.BeginDraggable(in intSrc, in IntPayload, DragTrigger.PointerMove, selfId.Value, 10u, InteractionFlags.None, eventSlotId: 1);
            Style tapInner = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(80f) };
            uint tapNode = b.Box(in tapInner, selfId.Value, 11u, InteractionFlags.Clickable, eventSlotId: 3);
            b.RegisterGestureTarget(selfId.Value, 11u, tapNode, eventSlotId: 3, GestureCapabilities.DoubleTap);
            b.EndDraggable();

            Style strSrc = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(80f) };
            _ = b.BeginDraggable(in strSrc, in StringPayload, DragTrigger.PointerMove, selfId.Value, 12u, InteractionFlags.None, eventSlotId: 1);
            b.EndDraggable();
            b.CloseCol();

            Style dst = Style.Default with { Width = Dimension.Px(160f), Height = Dimension.Px(120f) };
            b.AttachVisualEffect(ref dst, VisualEffect.Identity with { ScaleX = 1.5f, ScaleY = 1.5f, RotationRadians = 0.1f, OriginX = 0f, OriginY = 0f });
            _ = b.BeginDropTarget<int>(in dst, hasCanAccept: false, selfId.Value, 20u, InteractionFlags.None, eventSlotId: 2);
            b.EndDropTarget();

            b.CloseRow();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 3 && e.Kind == UiEventKind.DoubleTap)
            {
                DoubleTapCount++;
            }
            else if (slotId == 2 && e.Kind == UiEventKind.Drop && TryGetActiveDragPayload(out int dropped))
            {
                IntDropCount++;
                LastIntPayload = dropped;
            }
        }
    }

    private sealed class MemoizedGestureAndDropParent : RaviaComponent
    {
        public int HeaderCounter;
        public MemoizedGestureAndDropChild? Child { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f), Direction = FlexDirection.Column, Padding = new Edges(10f, 10f, 10f, 10f) };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            for (int i = 0; i <= (HeaderCounter % 2); i++)
            {
                Style bar = Style.Default with { Height = Dimension.Px(10f) };
                _ = b.Box(in bar, selfId.Value, (uint)(100 + i));
            }

            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 50u, out MemoizedGestureAndDropChild? child, out ComponentId childId))
            {
                child = new MemoizedGestureAndDropChild();
                childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 50u, child);
            }

            Child = child;
            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseCol();
        }
    }
}
