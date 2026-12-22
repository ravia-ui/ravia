using System.Text;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Lane A5b (<c>M12a.2</c>) Must-Fail #1, #2, #5 and regression tests covering:
/// shared <see cref="InteractionController"/> wiring, nested <c>&lt;ScrollView&gt;</c> chaining,
/// scrollbar thumb drag, Frame-1 <c>SyncPostLayoutMetrics</c> settle + <c>Percent</c> <c>&lt;Image&gt;</c>
/// bucket upgrade, secondary click / <c>&lt;ContextMenu&gt;</c>, <c>&lt;Popover&gt;</c> dismiss &amp;
/// <c>DispatchPointerClick</c> semantics, focus-trapped <c>&lt;Dialog&gt;</c>, drag/drop, pinch,
/// demand-driven long-press timer (<c>0.0%</c> idle CPU), rounded-clipped <see cref="RippleEffect"/>,
/// <see cref="SelectionHighlight"/> emission, transition-only CSS cursor sync, <see cref="WebGpuTextMeasure"/>
/// caret hit-testing, <c>IsPassword</c> typing, browser IME preedit/commit/cancel, and clipboard copy/cut/paste.
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneAW5bInteractionAndImeTests
{
    private const string BadgeSvg =
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 64 64'>" +
        "<rect x='4' y='4' width='56' height='56' rx='8' fill='#2563eb' />" +
        "</svg>";

    private sealed class MF1InteractionScene : RaviaComponent
    {
        private readonly ImageSource _percentImg = ImageSource.FromSvgMarkup("a5b:mf1-svg", BadgeSvg);

        public int ContextMenuCount { get; private set; }
        public int ActionClicks { get; private set; }
        public int PopoverDismissCount { get; private set; }
        public bool PopoverOpen { get; set; } = true;
        public bool DialogOpen { get; set; }
        public int LastVirtualizeRenderedCount { get; private set; }

        public uint OuterScrollKey => 10u;
        public uint InnerScrollKey => 11u;
        public uint ActionButtonKey => 20u;
        public uint TextInputKey => 21u;
        public uint DialogBtn1Key => 41u;
        public uint DialogBtn2Key => 42u;

        public override bool AcceptsContextMenu(int slotId) => slotId == 1;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(640f),
                Height = Dimension.Px(480f),
                GapRow = 8f,
                Padding = Edges.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenCol(in root, selfId.Value, 1u);

            // Top action bar: button with ContextMenu + Click + TextInput + empty gap to the right.
            Style bar = Style.Default with { Direction = FlexDirection.Row, Width = Dimension.Px(620f), Height = Dimension.Px(40f), GapColumn = 10f };
            b.OpenRow(in bar, selfId.Value, 2u);

            Style btnStyle = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(36f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            b.OpenBox(in btnStyle, selfId.Value, ActionButtonKey, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable, eventSlotId: 1);
            b.Text(Style.Default with { FontSize = 14f, TextColor = ColorToken.FromHexRgba(0xFFFFFFFFu) }, "Action"u8, selfId.Value, 200u);
            b.CloseBox();

            Style inputStyle = Style.Default with
            {
                Width = Dimension.Px(180f),
                Height = Dimension.Px(36f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            b.TextInput(in inputStyle, placeholderUtf8: "Focus me"u8, componentId: selfId.Value, stableKey: TextInputKey, eventSlotId: 2);

            // Percent-sized <Image> verifying post-layout bucket upgrade settle.
            Style imgStyle = Style.Default with { Width = Dimension.Percent(20f), Height = Dimension.Px(36f) };
            b.Image(in imgStyle, in _percentImg, componentId: selfId.Value, stableKey: 22u);
            b.CloseRow();

            // Nested ScrollView (outer 220pt tall, inner 100pt tall with 400pt content, plus outer trailing items).
            Style outerScroll = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(300f),
                Height = Dimension.Px(200f),
                OverflowY = OverflowAxis.Scroll,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            b.OpenScrollView(in outerScroll, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, OuterScrollKey);

            Style innerScroll = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(260f),
                Height = Dimension.Px(100f),
                FlexShrink = 0f,
                OverflowY = OverflowAxis.Scroll,
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            };
            b.OpenScrollView(in innerScroll, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, InnerScrollKey);
            for (int i = 0; i < 10; i++)
            {
                Style row = Style.Default with { Width = Dimension.Px(240f), Height = Dimension.Px(30f), FlexShrink = 0f };
                b.OpenBox(in row, selfId.Value, (uint)(100 + i));
                b.Text(Style.Default with { FontSize = 12f }, "Inner row"u8, selfId.Value, (uint)(150 + i));
                b.CloseBox();
            }

            b.CloseScrollView();

            for (int i = 0; i < 12; i++)
            {
                Style outerRow = Style.Default with { Width = Dimension.Px(260f), Height = Dimension.Px(32f), FlexShrink = 0f };
                b.OpenBox(in outerRow, selfId.Value, (uint)(300 + i));
                b.Text(Style.Default with { FontSize = 12f }, "Outer row"u8, selfId.Value, (uint)(350 + i));
                b.CloseBox();
            }

            b.CloseScrollView();

            // Virtualize inside a ScrollView verifying Frame-1 SyncPostLayoutMetrics settle.
            Style virtScroll = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(300f),
                Height = Dimension.Px(120f),
                OverflowY = OverflowAxis.Scroll,
            };
            b.OpenScrollView(in virtScroll, ScrollDirection.Vertical, showScrollbar: false, selfId.Value, 30u);
            VirtualizeWindow win = b.BeginVirtualize(selfId.Value, 31u, itemCount: 50, estimatedItemSize: 24f, overscan: 2);
            int count = 0;
            for (int i = win.StartIndex; i < win.EndIndex; i++)
            {
                b.BeginVirtualizeItem(win.SlotIndex, i);
                b.OpenBox(Style.Default with { Width = Dimension.Px(280f), Height = Dimension.Px(24f), FlexShrink = 0f }, selfId.Value, (uint)(500 + i));
                b.CloseBox();
                b.EndVirtualizeItem();
                count++;
            }

            LastVirtualizeRenderedCount = count;
            b.EndVirtualize(in win);
            b.CloseScrollView();

            // Dismissible Popover (outside click + Escape).
            if (PopoverOpen)
            {
                Style popStyle = Style.Default with
                {
                    Width = Dimension.Px(140f),
                    Height = Dimension.Px(60f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    Inset = new Edges(100f, float.NaN, float.NaN, 420f),
                };
                b.OpenOverlay(
                    in popStyle,
                    placement: OverlayPlacement.ViewportPoint,
                    offsetPx: 0,
                    dismissOnOutsideClick: true,
                    trapFocus: false,
                    occludesPointer: true,
                    componentId: selfId.Value,
                    stableKey: 35u,
                    eventSlotId: 3);
                b.Text(Style.Default with { FontSize = 12f }, "Popover"u8, selfId.Value, 36u);
                b.CloseOverlay();
            }

            // Focus-trapped Dialog.
            if (DialogOpen)
            {
                Style dlgStyle = Style.Default with
                {
                    Direction = FlexDirection.Row,
                    Width = Dimension.Px(240f),
                    Height = Dimension.Px(80f),
                    GapColumn = 8f,
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                };
                b.OpenOverlay(
                    in dlgStyle,
                    placement: OverlayPlacement.ViewportCenter,
                    offsetPx: 0,
                    dismissOnOutsideClick: false,
                    trapFocus: true,
                    occludesPointer: true,
                    componentId: selfId.Value,
                    stableKey: 40u,
                    eventSlotId: 4);
                b.OpenBox(Style.Default with { Width = Dimension.Px(90f), Height = Dimension.Px(32f) }, selfId.Value, DialogBtn1Key, InteractionFlags.Clickable | InteractionFlags.Focusable, eventSlotId: 5);
                b.CloseBox();
                b.OpenBox(Style.Default with { Width = Dimension.Px(90f), Height = Dimension.Px(32f) }, selfId.Value, DialogBtn2Key, InteractionFlags.Clickable | InteractionFlags.Focusable, eventSlotId: 6);
                b.CloseBox();
                b.CloseOverlay();
            }

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.ContextMenu)
            {
                ContextMenuCount++;
                StateHasChanged();
                return;
            }

            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                ActionClicks++;
                StateHasChanged();
                return;
            }

            if (slotId == 3 && e.Kind == UiEventKind.Close)
            {
                PopoverOpen = false;
                PopoverDismissCount++;
                StateHasChanged();
                return;
            }

            if (slotId == 4 && e.Kind == UiEventKind.Close)
            {
                DialogOpen = false;
                StateHasChanged();
            }
        }
    }

    [Fact]
    public async Task MustFail01_SharedInteractionController_ScrollChaining_ThumbDrag_PostLayoutSettle_AndClickSemantics()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        host.ImageCache.SynchronousMode = true;
        Assert.True(await host.InitializeAsync("ravia-canvas", 640f, 480f, 1f));

        var scene = new MF1InteractionScene();
        ComponentId rootId = host.MountRoot(scene);

        // 1. Frame-1 post-layout settle populated <Virtualize> items AND upgraded Percent <Image> synchronously.
        Assert.True(scene.LastVirtualizeRenderedCount > 0, "Expected Frame-1 SyncPostLayoutMetrics to settle <Virtualize>.");
        Assert.True(host.Emitter.ImageInstanceCount >= 1, "Expected synchronous Percent <Image> bucket upgrade to render on Frame 1.");

        // 2. Outside click dismisses <Popover> and DispatchPointerClick returns true!
        Assert.True(scene.PopoverOpen);
        Assert.True(host.DispatchPointerClick(580f, 440f));
        Assert.False(scene.PopoverOpen);
        Assert.Equal(1, scene.PopoverDismissCount);
        host.RenderFrame();

        // 3. Re-open Popover and dismiss via Escape.
        scene.PopoverOpen = true;
        host.Components.MarkComponentDirty(rootId);
        host.RenderFrame();
        Assert.True(host.DispatchKeyDown(KeyCode.Escape));
        Assert.False(scene.PopoverOpen);
        host.RenderFrame();

        // 4. Secondary click fires ContextMenu on Action button at (40, 24).
        Assert.True(host.DispatchSecondaryPointerDown(40f, 24f));
        Assert.Equal(1, scene.ContextMenuCount);
        _ = host.DispatchSecondaryPointerUp(40f, 24f);

        // 5. Clicking Action button returns true; focusing TextInput then clicking empty background blurs and returns false!
        Assert.True(host.DispatchPointerClick(40f, 24f));
        Assert.Equal(1, scene.ActionClicks);

        Assert.True(host.DispatchPointerClick(200f, 24f)); // focuses TextInput
        host.RenderFrame();
        Assert.True(host.Interaction.IsTextInputFocused(host.Components));

        Assert.False(host.DispatchPointerClick(580f, 440f)); // empty-bg blur MUST return false!
        host.RenderFrame();
        Assert.False(host.Interaction.IsTextInputFocused(host.Components));

        // 6. Nested <ScrollView> wheel scroll chains from inner to outer once inner reaches bottom.
        // Outer starts at y=56, inner starts at (8, 56), height 100 -> probe at (60, 80).
        // Ravia ScrollStateTable sign convention: negative deltaY scrolls down (increases offsetY).
        Assert.True(host.DispatchWheel(60f, 80f, 0f, -120f, precise: true));
        host.RenderFrame();
        Assert.True(host.Components.ScrollStates.TryGetMetrics(rootId, scene.InnerScrollKey, out _, out float innerAfterFirst, out _, out _, out _, out _));
        Assert.True(innerAfterFirst > 0f, "Inner ScrollView should scroll first.");

        // Scroll past inner max (300 - 100 = 200) -> residual chains to outer!
        Assert.True(host.DispatchWheel(60f, 80f, 0f, -500f, precise: true));
        host.RenderFrame();
        Assert.True(host.Components.ScrollStates.TryGetMetrics(rootId, scene.OuterScrollKey, out _, out float outerAfterChain, out _, out _, out _, out _));
        Assert.True(outerAfterChain > 0f, $"Residual scroll should chain to outer ScrollView (got {outerAfterChain}).");

        // 7. Scrollbar thumb drag on outer ScrollView (scrolled near bottom -> thumb sits near x=300..306, y=175..254; drag UP!).
        Assert.True(host.Components.ScrollStates.TryGetMetrics(rootId, scene.OuterScrollKey, out _, out float outerBeforeDrag, out _, out _, out _, out _));
        Assert.True(host.DispatchPointerDown(303f, 220f));
        _ = host.DispatchPointerMove(303f, 90f);
        _ = host.DispatchPointerUp(303f, 90f);
        host.RenderFrame();
        Assert.True(host.Components.ScrollStates.TryGetMetrics(rootId, scene.OuterScrollKey, out _, out float outerAfterDrag, out _, out _, out _, out _));
        Assert.True(outerAfterDrag < outerBeforeDrag, $"Scrollbar thumb drag up should decrease outer scroll offset (before={outerBeforeDrag}, after={outerAfterDrag}).");

        // 8. Focus-trapped <Dialog>: Tab cycles strictly inside dialog and Escape restores prior focus.
        Assert.True(host.DispatchPointerClick(40f, 24f)); // focus Action button
        host.RenderFrame();
        Assert.Equal(scene.ActionButtonKey, host.InteractionSnapshot.FocusedStableKey);
        scene.DialogOpen = true;
        host.Components.MarkComponentDirty(rootId);
        host.RenderFrame();

        Assert.True(host.DispatchKeyDown(KeyCode.Tab));
        uint f1 = host.InteractionSnapshot.FocusedStableKey;
        Assert.True(f1 == scene.DialogBtn1Key || f1 == scene.DialogBtn2Key, $"Focus must stay trapped inside Dialog (got {f1}).");
        Assert.True(host.DispatchKeyDown(KeyCode.Tab));
        uint f2 = host.InteractionSnapshot.FocusedStableKey;
        Assert.True(f2 == scene.DialogBtn1Key || f2 == scene.DialogBtn2Key, $"Second Tab must stay trapped inside Dialog (got {f2}).");
        Assert.NotEqual(f1, f2);
        Assert.True(host.DispatchKeyDown(KeyCode.Tab, KeyModifiers.Shift));
        Assert.Equal(f1, host.InteractionSnapshot.FocusedStableKey);

        Assert.True(host.DispatchKeyDown(KeyCode.Escape));
        Assert.False(scene.DialogOpen);
        host.RenderFrame();
        Assert.Equal(scene.ActionButtonKey, host.InteractionSnapshot.FocusedStableKey);
    }

    private sealed class MF2GesturesVisualsScene : RaviaComponent
    {
        public int DragStarts { get; private set; }
        public int DragOvers { get; private set; }
        public int Drops { get; private set; }
        public int PinchStarts { get; private set; }
        public int PinchUpdates { get; private set; }
        public int PinchEnds { get; private set; }
        public int LongPresses { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(640f),
                Height = Dimension.Px(480f),
                GapRow = 12f,
                Padding = Edges.All(12f),
            };
            b.OpenCol(in root, selfId.Value, 1u);

            // Row 1: Draggable + DropTarget + Pinch + LongPress
            b.OpenRow(Style.Default with { Direction = FlexDirection.Row, Height = Dimension.Px(60f), GapColumn = 12f }, selfId.Value, 2u);

            int dragPayload = 42;
            uint dragNode = b.BeginDraggable(
                Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f), Background = ColorToken.FromTheme(ThemeColorId.Accent) },
                in dragPayload,
                DragTrigger.PointerMove,
                selfId.Value,
                10u,
                eventSlotId: 1);
            b.EndDraggable();
            _ = dragNode;

            _ = b.BeginDropTarget<int>(
                Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f), Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated) },
                hasCanAccept: false,
                selfId.Value,
                11u,
                eventSlotId: 2);
            b.CloseBox();

            uint pinchNode = b.OpenBox(
                Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f), Background = ColorToken.FromTheme(ThemeColorId.Surface) },
                selfId.Value,
                12u,
                InteractionFlags.Hoverable,
                eventSlotId: 3);
            b.RegisterGestureTarget(selfId.Value, 12u, pinchNode, eventSlotId: 3, GestureCapabilities.Pinch);
            b.TryAttachCursorStyle(pinchNode, CursorStyle.Crosshair);
            b.CloseBox();

            uint lpNode = b.OpenBox(
                Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f), Background = ColorToken.FromTheme(ThemeColorId.Surface) },
                selfId.Value,
                13u,
                InteractionFlags.Clickable,
                eventSlotId: 4);
            b.RegisterGestureTarget(selfId.Value, 13u, lpNode, eventSlotId: 4, GestureCapabilities.LongPress);
            b.CloseBox();

            b.CloseRow();

            // Row 2: Rounded Button (Overflow.Visible) with Ripple + TextInput (CursorStyle.Text)
            b.OpenRow(Style.Default with { Direction = FlexDirection.Row, Height = Dimension.Px(50f), GapColumn = 12f }, selfId.Value, 3u);
            Style rippleBtn = Style.Default with
            {
                Width = Dimension.Px(140f),
                Height = Dimension.Px(44f),
                BorderRadius = Corners.All(12f),
                Overflow = OverflowMode.Visible,
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            uint rippleNode = b.OpenBox(in rippleBtn, selfId.Value, 20u, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Ripple, eventSlotId: 5, rippleColorMode: RippleColorMode.Auto);
            b.TryAttachCursorStyle(rippleNode, CursorStyle.Pointer);
            b.Text(Style.Default with { FontSize = 14f }, "Ripple Btn"u8, selfId.Value, 21u);
            b.CloseBox();

            b.TextInput(
                Style.Default with { Width = Dimension.Px(180f), Height = Dimension.Px(40f), Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated) },
                placeholderUtf8: "Cursor text"u8,
                componentId: selfId.Value,
                stableKey: 22u,
                eventSlotId: 6);
            b.CloseRow();

            // Row 3: SelectionArea with multi-line selectable text
            b.BeginSelectionArea(Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(64f) }, selfId.Value, 30u, ColorToken.FromHexRgba(0x3B82F666u));
            b.Text(Style.Default with { FontSize = 16f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, "Selectable WebGPU\nSecond Line"u8, selfId.Value, 31u);
            b.EndSelectionArea();

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            switch (e.Kind)
            {
                case UiEventKind.DragStart: DragStarts++; break;
                case UiEventKind.DragOver: DragOvers++; break;
                case UiEventKind.Drop: Drops++; break;
                case UiEventKind.PinchStart: PinchStarts++; break;
                case UiEventKind.PinchUpdate: PinchUpdates++; break;
                case UiEventKind.PinchEnd: PinchEnds++; break;
                case UiEventKind.LongPress: LongPresses++; break;
            }
        }
    }

    [Fact]
    public async Task MustFail02_Gestures_Pinch_DragDrop_LongPressDemandTimer_RipplesHighlights_AndCssCursorSync()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-canvas", 640f, 480f, 1f));

        var scene = new MF2GesturesVisualsScene();
        host.MountRoot(scene);

        // 1. Drag & Drop: Draggable at (60, 35) -> DropTarget at (170, 35)
        _ = host.DispatchPointerDown(60f, 35f);
        _ = host.DispatchPointerMove(80f, 35f);  // crosses 8pt slop -> DragStart
        _ = host.DispatchPointerMove(170f, 35f); // over DropTarget -> DragOver
        _ = host.DispatchPointerUp(170f, 35f);   // Drop
        Assert.Equal(1, scene.DragStarts);
        Assert.True(scene.DragOvers >= 1);
        Assert.Equal(1, scene.Drops);

        // 2. Pinch at (280, 35)
        Assert.True(host.DispatchPinch(GesturePhase.Began, 280f, 35f, 1f, 0f, 0f, 0f));
        Assert.True(host.DispatchPinch(GesturePhase.Changed, 280f, 35f, 1.5f, 0.2f, 2f, -1f));
        Assert.True(host.DispatchPinch(GesturePhase.Ended, 280f, 35f, 1.5f, 0.2f, 0f, 0f));
        Assert.Equal(1, scene.PinchStarts);
        Assert.Equal(1, scene.PinchUpdates);
        Assert.Equal(1, scene.PinchEnds);

        // 3. LongPress demand timer: arms on PointerDown, fires via TickGestureTimers, returns -1f when idle (0.0% idle CPU).
        host.Interaction.UseManualGestureClock = true;
        Assert.True(host.Interaction.NextGestureTimerDelaySeconds < 0f);
        _ = host.DispatchPointerDown(390f, 35f);
        Assert.True(backend.LastScheduledGestureTimerDelay >= 0f, "Expected demand gesture timer to be armed on LongPress press.");
        Assert.True(host.TickGestureTimers(0.6f));
        Assert.Equal(1, scene.LongPresses);
        _ = host.DispatchPointerUp(390f, 35f);
        Assert.True(host.Interaction.NextGestureTimerDelaySeconds < 0f, "Gesture timer must return -1f when idle.");
        Assert.True(backend.LastScheduledGestureTimerDelay < 0f, "Backend demand gesture timer must cancel when idle.");

        // Re-arm regression: second LongPress with identical delay MUST re-call ScheduleGestureTimer!
        int timerCallsBeforeRearm = backend.ScheduleGestureTimerCallCount;
        _ = host.DispatchPointerDown(390f, 35f);
        Assert.True(backend.ScheduleGestureTimerCallCount > timerCallsBeforeRearm, "Expected one-shot timer to re-arm on next press.");
        Assert.True(host.TickGestureTimers(0.6f));
        Assert.Equal(2, scene.LongPresses);
        _ = host.DispatchPointerUp(390f, 35f);

        // 4. Rounded-lg Button (Overflow.Visible) ripple emits circular SDF KindQuad with rounded clip slot!
        Assert.True(host.DispatchPointerDown(60f, 100f));
        host.RenderFrame(0.032f);
        Assert.True(host.Emitter.RippleInstanceCount >= 1, "Expected active RippleEffect quad emitted.");
        Assert.True(host.Emitter.CanvasClipCount >= 1, "Expected target rounded clip registered for Overflow.Visible rounded button.");
        _ = host.DispatchPointerUp(60f, 100f);

        // 5. Multi-line SelectionArea drag emits >= 2 behind-text SelectionHighlight KindQuads!
        _ = host.DispatchPointerDown(16f, 150f);
        _ = host.DispatchPointerMove(120f, 174f);
        _ = host.DispatchPointerUp(120f, 174f);
        host.Components.MarkComponentDirty(host.Components.RootId);
        host.RenderFrame();
        Assert.True(host.Emitter.SelectionHighlightInstanceCount >= 2, $"Expected >= 2 multi-line SelectionHighlight quads (got {host.Emitter.SelectionHighlightInstanceCount}).");

        // 6. Transition-only CSS cursor sync (0 redundant SetCursor calls within same region!).
        _ = host.DispatchPointerMove(280f, 35f); // crosshair
        Assert.Equal(CursorStyle.Crosshair, backend.CurrentCursor);
        int callsAfterCrosshair = backend.SetCursorCallCount;
        _ = host.DispatchPointerMove(285f, 36f); // still crosshair -> 0 redundant calls!
        Assert.Equal(callsAfterCrosshair, backend.SetCursorCallCount);

        _ = host.DispatchPointerMove(60f, 100f); // pointer
        Assert.Equal(CursorStyle.Pointer, backend.CurrentCursor);
        Assert.Equal(callsAfterCrosshair + 1, backend.SetCursorCallCount);

        _ = host.DispatchPointerMove(200f, 100f); // TextInput -> text
        Assert.Equal(CursorStyle.Text, backend.CurrentCursor);

        _ = host.DispatchPointerLeave();
        Assert.Equal(CursorStyle.Default, backend.CurrentCursor);
    }

    private sealed class MF5ImeClipboardScene : RaviaComponent
    {
        public int PlainInputEvents { get; private set; }
        public int PlainSubmitEvents { get; private set; }
        public int PasswordInputEvents { get; private set; }
        public int TextAreaInputEvents { get; private set; }
        public uint PlainKey => 10u;
        public uint PasswordKey => 11u;
        public uint TextAreaKey => 12u;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style outerRoot = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(640f),
                Height = Dimension.Px(480f),
                GapRow = 24f,
            };
            b.OpenCol(in outerRoot, selfId.Value, 99u);

            // Wrap inputs in a translated VisualEffect container to verify TryLocalToGlobal caret offset mapping!
            var vfx = VisualEffect.Identity with { TranslateX = 30f, TranslateY = 20f };
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(560f),
                Height = Dimension.Px(220f),
                GapRow = 10f,
                Padding = Edges.All(10f),
            };
            b.AttachVisualEffect(ref root, in vfx);
            b.OpenCol(in root, selfId.Value, 1u);

            Style inputStyle = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(36f),
                FontSize = 14f,
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            b.TextInput(in inputStyle, placeholderUtf8: "Plain"u8, isPassword: false, componentId: selfId.Value, stableKey: PlainKey, eventSlotId: 1);
            b.TextInput(in inputStyle, placeholderUtf8: "Secret"u8, isPassword: true, componentId: selfId.Value, stableKey: PasswordKey, eventSlotId: 2);

            Style areaStyle = inputStyle with { Height = Dimension.Px(90f) };
            b.TextArea(in areaStyle, placeholderUtf8: "Multiline"u8, rows: 3, componentId: selfId.Value, stableKey: TextAreaKey, eventSlotId: 3);
            b.CloseCol();

            // Untranslated SelectionArea below the translated input panel (y = 220 + 24 = 244..276).
            b.BeginSelectionArea(Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(32f) }, selfId.Value, 20u);
            b.Text(Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, "ReadOnlyCopyText"u8, selfId.Value, 21u);
            b.EndSelectionArea();

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Input) { PlainInputEvents++; return; }
            if (slotId == 1 && e.Kind == UiEventKind.Submit) { PlainSubmitEvents++; return; }
            if (slotId == 2 && e.Kind == UiEventKind.Input) { PasswordInputEvents++; return; }
            if (slotId == 3 && e.Kind == UiEventKind.Input) { TextAreaInputEvents++; }
        }
    }

    [Fact]
    public async Task MustFail05_BrowserIme_PasswordTyping_MobileBeforeInput_PreeditCommitCancel_AndClipboardCopyCutPaste()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-canvas", 640f, 480f, 1f));
        Assert.False(host.Components.TextInputStates.UseNativeTextInputOverlay);

        var scene = new MF5ImeClipboardScene();
        ComponentId rootId = host.MountRoot(scene);

        // 1. Focus plain <TextInput> (root translated by +30, +20; padding +10, +10 -> global x=40..360, y=30..66).
        Assert.True(host.DispatchPointerClick(80f, 48f));
        host.RenderFrame();
        WebGpuImeOverlayState st = host.GetImeOverlayState();
        Assert.True(st.IsVisible);
        Assert.False(st.IsMultiline);
        Assert.False(st.IsPassword);
        Assert.True(st.CaretX >= 35f && st.CaretY >= 25f, $"Expected TryLocalToGlobal translated caret rect, got ({st.CaretX}, {st.CaretY}).");

        // 0 redundant SyncImeOverlay calls on idle frame or unchanged state!
        int syncCallsBefore = backend.SyncImeOverlayCallCount;
        host.Components.MarkComponentDirty(rootId);
        host.RenderFrame();
        Assert.Equal(syncCallsBefore, backend.SyncImeOverlayCallCount);

        // 2. Non-composing text input + mobile beforeinput Backspace/Delete + WebGpuTextMeasure caret hit-testing.
        Assert.True(host.DispatchTextInput("Hello"u8));
        Assert.Equal("Hello", host.Components.TextInputStates.GetTextString(rootId.Value, scene.PlainKey));
        Assert.True(host.DispatchKeyDown(KeyCode.Backspace)); // mobile beforeinput deleteContentBackward
        Assert.Equal("Hell", host.Components.TextInputStates.GetTextString(rootId.Value, scene.PlainKey));
        Assert.True(host.DispatchKeyDown(KeyCode.Left));
        Assert.True(host.DispatchKeyDown(KeyCode.Delete)); // mobile beforeinput deleteContentForward
        Assert.Equal("Hel", host.Components.TextInputStates.GetTextString(rootId.Value, scene.PlainKey));
        host.RenderFrame();

        // Click inside text to place caret via WebGpuTextMeasure.MeasureCaretX.
        Assert.True(host.DispatchPointerClick(52f, 48f));
        host.RenderFrame();

        // 3. CJK IME preedit suppresses UiEventKind.Input; commit fires UiEventKind.Input.
        int inputEventsBeforePreedit = scene.PlainInputEvents;
        Assert.True(host.DispatchImeSetMarkedText("にほん"u8, 3, 0));
        Assert.Equal(inputEventsBeforePreedit, scene.PlainInputEvents);
        Assert.True(host.GetImeOverlayState().HasMarkedText);

        Assert.True(host.DispatchImeCommitText("日本"u8));
        Assert.Equal(inputEventsBeforePreedit + 1, scene.PlainInputEvents);
        Assert.Contains("日本", host.Components.TextInputStates.GetTextString(rootId.Value, scene.PlainKey), StringComparison.Ordinal);

        // 4. Preedit + Escape cancels composition & calls backend.DiscardImeComposition without firing Input!
        int inputBeforeCancel = scene.PlainInputEvents;
        int discardsBefore = backend.DiscardImeCallCount;
        Assert.True(host.DispatchImeSetMarkedText("かんじ"u8, 3, 0));
        Assert.True(host.DispatchKeyDown(KeyCode.Escape));
        Assert.Equal(inputBeforeCancel, scene.PlainInputEvents);
        Assert.True(backend.DiscardImeCallCount > discardsBefore);

        // 5. Paste, Select-All, TryCopyFocusedSelectionUtf8, TryCutFocusedSelectionUtf8 (including truncation no-data-loss guard).
        Assert.True(host.DispatchImePaste("!"u8));
        Assert.True(host.DispatchKeyDown(KeyCode.A, KeyModifiers.Control)); // select all
        Span<byte> clipBuf = stackalloc byte[256];
        Assert.True(host.TryCopyFocusedSelectionUtf8(clipBuf, out int copiedLen));
        string copied = Encoding.UTF8.GetString(clipBuf[..copiedLen]);
        Assert.EndsWith("!", copied, StringComparison.Ordinal);

        // Undersized destination MUST fail without deleting text (zero data loss on > buffer cut)!
        Span<byte> tinyBuf = stackalloc byte[3];
        Assert.False(host.TryCutFocusedSelectionUtf8(tinyBuf, out int tinyCutLen));
        Assert.Equal(0, tinyCutLen);
        Assert.Equal(copied, host.Components.TextInputStates.GetTextString(rootId.Value, scene.PlainKey));

        int inputBeforeCut = scene.PlainInputEvents;
        Assert.True(host.TryCutFocusedSelectionUtf8(clipBuf, out int cutLen));
        Assert.Equal(copied, Encoding.UTF8.GetString(clipBuf[..cutLen]));
        Assert.Equal(string.Empty, host.Components.TextInputStates.GetTextString(rootId.Value, scene.PlainKey));
        Assert.Equal(inputBeforeCut + 1, scene.PlainInputEvents);

        // Submit via DispatchImeSubmit.
        Assert.True(host.DispatchImeSubmit(rootId.Value, scene.PlainKey));
        Assert.Equal(1, scene.PlainSubmitEvents);

        // 6. Focus IsPassword <TextInput> (y = 30 + 36 + 10 = 76..112): DispatchTextInput works, IME marked/commit & copy/cut rejected!
        Assert.True(host.DispatchPointerClick(80f, 94f));
        host.RenderFrame();
        Assert.True(host.GetImeOverlayState().IsPassword);
        Assert.True(host.DispatchTextInput("s3cr3t"u8));
        Assert.Equal("s3cr3t", host.Components.TextInputStates.GetTextString(rootId.Value, scene.PasswordKey));
        Assert.Equal(1, scene.PasswordInputEvents);
        Assert.False(host.DispatchImeSetMarkedText("あ"u8, 1, 0));
        Assert.False(host.DispatchImeCommitText("あ"u8));
        _ = host.DispatchKeyDown(KeyCode.A, KeyModifiers.Control);
        Assert.False(host.TryCopyFocusedSelectionUtf8(clipBuf, out _));
        Assert.False(host.TryCutFocusedSelectionUtf8(clipBuf, out _));

        // 7. Switch to <TextArea> (y = 76 + 36 + 10 = 122..212): IsMultiline == true, then blur hides proxy.
        Assert.True(host.DispatchPointerClick(80f, 140f));
        host.RenderFrame();
        Assert.True(host.GetImeOverlayState().IsMultiline);
        Assert.True(host.DispatchTextInput("Line1"u8));
        Assert.True(host.DispatchKeyDown(KeyCode.Enter));
        Assert.True(host.DispatchTextInput("Line2"u8));
        Assert.Contains("\n", host.Components.TextInputStates.GetTextString(rootId.Value, scene.TextAreaKey), StringComparison.Ordinal);

        Assert.True(host.DispatchImeBlur(rootId.Value, scene.TextAreaKey));
        Assert.False(host.GetImeOverlayState().IsVisible);

        // 8. SelectionArea fallback copy when no <TextInput> is focused (y = 244..276).
        host.RenderFrame();
        _ = host.DispatchPointerDown(0.5f, 252f);
        _ = host.DispatchPointerMove(220f, 252f);
        _ = host.DispatchPointerUp(220f, 252f);
        Assert.True(host.TryCopyFocusedSelectionUtf8(clipBuf, out int selCopiedLen));
        Assert.True(selCopiedLen > 0);
        Assert.Contains("ReadOnly", Encoding.UTF8.GetString(clipBuf[..selCopiedLen]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task InputHelpers_TouchFling_WindowBlur_KeyUp_Modifiers_AndScrolledAbsoluteCaretAlignment()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-canvas", 640f, 480f, 1f));

        var scene = new MF1InteractionScene();
        ComponentId rootId = host.MountRoot(scene);

        // Touch fling + momentum stop on outer ScrollView
        Assert.True(host.DispatchTouchFling(60f, 160f, 0f, 420f));
        Assert.True(host.Components.ScrollStates.HasActiveAnimations);
        Assert.True(host.DispatchTouchDownStopScrollMomentum(60f, 160f));
        Assert.False(host.Components.ScrollStates.HasActiveAnimations);

        // KeyUp, ModifiersChanged, PointerCancel, WindowBlur, TryHitTest, ResolveCursor
        _ = host.DispatchModifiersChanged(KeyModifiers.Shift);
        _ = host.DispatchKeyUp(KeyCode.Tab, KeyModifiers.Shift);
        _ = host.DispatchPointerCancel();
        Assert.True(host.TryHitTest(40f, 24f, InteractionFlags.Clickable, out uint compId, out uint stableKey, out ushort slotId, out _));
        Assert.Equal(rootId.Value, compId);
        Assert.Equal(scene.ActionButtonKey, stableKey);
        Assert.Equal((ushort)1, slotId);

        Assert.Equal(CursorStyle.Pointer, host.ResolveCursor(40f, 24f));
        _ = host.DispatchWindowBlur();
        Assert.Equal(CursorStyle.Default, backend.CurrentCursor);

        // Scrolled <TextInput> absolute caret alignment (-ScrollOffsetX via WebGpuFlexLayout.LayoutAbsoluteChildren).
        using var caretBackend = new MockWebGpuBackend();
        using var caretHost = new RaviaWebGpuHost(caretBackend);
        Assert.True(await caretHost.InitializeAsync("ravia-caret", 200f, 100f, 1f));
        caretHost.MountRoot(new ScrolledCaretInputScene());
        Assert.True(caretHost.DispatchPointerClick(20f, 20f));
        Assert.True(caretHost.DispatchTextInput("0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ"u8));
        caretHost.RenderFrame();
        caretHost.RenderFrame();

        bool foundScrolledParent = false;
        bool foundAlignedCaret = false;
        ReadOnlySpan<ElementNode> nodes = caretHost.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = caretHost.Arena.ActiveLayoutBoxes;
        for (int i = 0; i < caretHost.Arena.NodeCount; i++)
        {
            if (nodes[i].ScrollOffsetX > 10f)
            {
                foundScrolledParent = true;
                float parentRight = boxes[i].X + boxes[i].Width;
                uint child = nodes[i].FirstChildIndex;
                while (child != ElementNode.NoneIndex)
                {
                    if (nodes[(int)child].Style.Position == PositionMode.Absolute && boxes[(int)child].Width <= 3f)
                    {
                        foundAlignedCaret = true;
                        Assert.True(boxes[(int)child].X <= parentRight + 4f,
                            $"Scrolled absolute caret X ({boxes[(int)child].X}) must be shifted left by -ScrollOffsetX ({nodes[i].ScrollOffsetX}) inside parentRight ({parentRight}).");
                    }

                    child = nodes[(int)child].NextSiblingIndex;
                }
            }
        }

        Assert.True(foundScrolledParent, "Expected horizontally scrolled <TextInput> inner container.");
        Assert.True(foundAlignedCaret, "Expected laid-out absolute caret node inside scrolled <TextInput>.");
    }

    private sealed class ScrolledCaretInputScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(200f), Height = Dimension.Px(100f), Padding = Edges.All(8f) }, selfId.Value, 1u);
            Style inputStyle = Style.Default with
            {
                Width = Dimension.Px(64f),
                Height = Dimension.Px(32f),
                FontSize = 14f,
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            b.TextInput(in inputStyle, placeholderUtf8: "Long"u8, componentId: selfId.Value, stableKey: 10u, eventSlotId: 1);
            b.CloseCol();
        }
    }
}
