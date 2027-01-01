using Ravia.Samples.M7d.Web.Showcases;
using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneBW6bVirtualizeEventsAndAriaTests
{
    private sealed class RichEventsAndAriaFixture : RaviaComponent, IRaviaWebRenderable
    {
        public float LastWheelX { get; private set; }
        public float LastWheelY { get; private set; }
        public int ContextMenuCalls { get; private set; }
        public int PointerDownCalls { get; private set; }
        public int PointerMoveCalls { get; private set; }
        public int PointerUpCalls { get; private set; }
        public int PointerCancelCalls { get; private set; }
        public int FocusCalls { get; private set; }
        public int BlurCalls { get; private set; }
        public int KeyUpCalls { get; private set; }
        public bool LastKeyUpRepeat { get; private set; }
        public KeyCode LastKeyUpCode { get; private set; }
        public float SliderValue { get; set; } = 42f;
        public bool IndeterminateProgress { get; set; } = true;
        public bool RadioChecked { get; set; }
        public int TableRowSpan { get; set; } = 2;
        public int TableColSpan { get; set; } = 2;
        public int TableRowCount { get; set; } = 4;
        public int TableColCount { get; set; } = 3;
        public AccessibilityRole TableNodeRole { get; set; } = AccessibilityRole.TableCell;
        public bool AnchorToggleState { get; set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Text(Style.Default, "events"u8, selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "p-4 gap-2"u8);

            int targetIdx = b.OpenElement(
                WebNodeKind.Box,
                selfId.Value,
                10u,
                "p-2"u8,
                eventSlotId: 1,
                InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.Hoverable,
                ariaLabel: "Interactive surface",
                testId: "ev-surface");
            b.SetNodeEventMask(
                targetIdx,
                WebEventMask.Click |
                WebEventMask.Wheel |
                WebEventMask.ContextMenu |
                WebEventMask.PointerDown |
                WebEventMask.PointerMove |
                WebEventMask.PointerUp |
                WebEventMask.PointerCancel |
                WebEventMask.Focus |
                WebEventMask.Blur |
                WebEventMask.KeyUp);
            b.SetNodeSemantics(
                targetIdx,
                AccessibilityRole.Slider,
                AccessibilityStates.None,
                tabIndex: 0);
            b.SetNodeAriaRange(targetIdx, 0f, 100f, SliderValue);
            b.SetNodeAriaExtras(targetIdx, orientation: 1, hasPopupUtf8: "menu"u8, controlsUtf8: "panel-1"u8);
            b.AppendNodeInlineStyle(targetIdx, "opacity:0.9;"u8);
            b.TextSpan(selfId.Value, 11u, "Surface"u8);
            b.CloseElement();

            int progIdx = b.OpenElement(WebNodeKind.Box, selfId.Value, 20u, "p-1"u8, testId: "ev-progress");
            b.SetNodeSemantics(progIdx, AccessibilityRole.ProgressBar, AccessibilityStates.Busy);
            b.SetNodeAriaRange(progIdx, 0f, 100f, IndeterminateProgress ? float.NaN : 75f);
            b.CloseElement();

            // Node with Click ONLY (no ContextMenu handler).
            int plainIdx = b.OpenElement(WebNodeKind.Button, selfId.Value, 30u, "px-2"u8, eventSlotId: 2, InteractionFlags.Clickable, testId: "ev-plain");
            b.SetNodeEventMask(plainIdx, WebEventMask.Click);
            b.TextSpan(selfId.Value, 31u, "Plain"u8);
            b.CloseElement();

            // Custom role="radio" node (unchecked -> aria-checked="false", checked -> aria-checked="true").
            int radioIdx = b.OpenElement(WebNodeKind.Box, selfId.Value, 40u, "px-2"u8, testId: "ev-radio");
            b.SetNodeSemantics(
                radioIdx,
                AccessibilityRole.Group,
                RadioChecked ? AccessibilityStates.Checked : AccessibilityStates.None,
                customRoleUtf8: "radio"u8);
            b.CloseElement();

            // Dynamic table node for EmitTableAttrsOnUpdate stale attribute removal verification.
            int tblIdx = b.OpenElement(WebNodeKind.Box, selfId.Value, 50u, "px-2"u8, testId: "ev-table");
            var tblInfo = new AccessibilityTableCellInfo(
                RowIndex: 0,
                ColumnIndex: 1,
                RowCount: TableRowCount,
                ColumnCount: TableColCount,
                RowSpan: TableRowSpan,
                ColumnSpan: TableColSpan,
                IsHeader: false);
            b.SetNodeSemantics(tblIdx, TableNodeRole, AccessibilityStates.None, hasTableInfo: true, tableInfo: in tblInfo);
            b.CloseElement();

            // Disabled Anchor updated with semantic state change must keep tabindex="-1".
            int anchorIdx = b.OpenAnchor(
                selfId.Value,
                60u,
                "px-2"u8,
                href: "/disabled",
                isSpaLink: true,
                replace: false,
                isActive: false,
                isDisabled: true,
                eventSlotId: 0,
                target: null,
                ariaLabel: "Disabled link",
                testId: "ev-disabled-anchor");
            b.SetNodeSemantics(anchorIdx, AccessibilityRole.Link, AnchorToggleState ? AccessibilityStates.Busy : AccessibilityStates.None, tabIndex: AnchorToggleState ? (short)0 : WebNode.DefaultTabIndex);
            b.CloseElement();

            // Anchored Box + Popover + AppendNodeInlineStyle preserving anchor-name without clobbering.
            int anchoredBoxIdx = b.OpenElement(WebNodeKind.Box, selfId.Value, 70u, "relative"u8, testId: "ev-anchored");
            b.OpenOverlay(WebNodeKind.Popover, selfId.Value, 71u, "p-2"u8, OverlayPlacement.BottomStart, 6, isOpen: true, isTooltip: false);
            b.CloseOverlay();
            b.AppendNodeInlineStyle(anchoredBoxIdx, "background-color:var(--ravia-accent);"u8);
            b.CloseElement();

            // Explicit WebEventMask.None -> emits data-ravia-ev="0" (HasEventMask) so non-rich-delegated nodes never swallow bubbled events.
            int maskedZeroIdx = b.OpenElement(WebNodeKind.Box, selfId.Value, 80u, "p-1"u8, eventSlotId: 3, testId: "ev-mask-zero");
            b.SetNodeEventMask(maskedZeroIdx, WebEventMask.None);
            b.CloseElement();

            b.CloseElement();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId != 1)
            {
                return;
            }

            switch (e.Kind)
            {
                case UiEventKind.Wheel:
                    LastWheelX = e.ScrollDeltaX;
                    LastWheelY = e.ScrollDeltaY;
                    break;
                case UiEventKind.ContextMenu:
                    ContextMenuCalls++;
                    break;
                case UiEventKind.PointerDown:
                    PointerDownCalls++;
                    break;
                case UiEventKind.PointerMove:
                    PointerMoveCalls++;
                    break;
                case UiEventKind.PointerUp:
                    PointerUpCalls++;
                    break;
                case UiEventKind.PointerCancel:
                    PointerCancelCalls++;
                    break;
                case UiEventKind.Focus:
                    FocusCalls++;
                    break;
                case UiEventKind.Blur:
                    BlurCalls++;
                    break;
                case UiEventKind.KeyUp:
                    KeyUpCalls++;
                    LastKeyUpRepeat = e.IsRepeat;
                    LastKeyUpCode = (KeyCode)e.KeyCode;
                    break;
            }
        }
    }

    private sealed class MismatchedDragFixture : RaviaComponent, IRaviaWebRenderable
    {
        public int AcceptedDrops { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Text(Style.Default, "dnd"u8, selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Row, selfId.Value, 1u, "gap-2"u8);
            b.BeginDraggable(selfId.Value, 10u, "px-2"u8, "other-payload", eventSlotId: 1, testId: "bad-drag");
            b.Text(selfId.Value, 11u, "text-sm"u8, "Bad"u8);
            b.EndDraggable();

            b.BeginDropTarget<string>(selfId.Value, 20u, "px-2"u8, hasCanAccept: true, eventSlotId: 2, testId: "strict-drop");
            b.Text(selfId.Value, 21u, "text-sm"u8, "Drop"u8);
            b.EndDropTarget();
            b.CloseElement();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 2 && e.Kind == UiEventKind.DragCanAccept)
            {
                if (TryGetActiveDragPayload<string>(out string? s))
                {
                    SetDragCanAcceptResult(s.StartsWith("task-", StringComparison.Ordinal));
                }

                return;
            }

            if (slotId == 2 && e.Kind == UiEventKind.Drop)
            {
                AcceptedDrops++;
            }
        }
    }

    [Fact]
    public void Virtualize_TenThousandItems_Frame1AndScrollSync_WithGapAndEndReached_ZeroGc()
    {
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var showcase = new WebDomParityShowcase();

        host.MountRoot(showcase, "#app");
        host.RenderFrame();

        // Frame 1 MUST render <= 20 item nodes using compile-time h-[240px] hint (not 10,000 and not 720px default!).
        int frame1ItemRows = backend.CountTextNodesStartingWith("Row #");
        Assert.InRange(frame1ItemRows, 5, 20);

        string html1 = backend.RenderHtmlSnapshot();
        Assert.Contains("Row #0", html1, StringComparison.Ordinal);
        Assert.DoesNotContain("Row #50", html1, StringComparison.Ordinal);
        Assert.Contains("aria-hidden=\"true\"", html1, StringComparison.Ordinal);
        Assert.Contains("data-ravia-scroll=\"1\"", html1, StringComparison.Ordinal);

        Assert.True(backend.TryFindNodeByTestId("b6b-virtual-scroll", out uint scrollComp, out uint scrollKey, out _));

        // 10,000 items * 36px + 9,999 * 4px (gap-1) = 399,996px total content height; pitch = 40px.
        // Scroll to offsetY = 4000 -> ~Row #100.
        const float totalContentH = 399_996f;
        Assert.True(host.DispatchScrollSync(scrollComp, scrollKey, 0f, 4000f, 400f, 240f, 400f, totalContentH));
        host.RenderFrame();

        int scrolledItemRows = backend.CountTextNodesStartingWith("Row #");
        Assert.InRange(scrolledItemRows, 5, 20);
        string htmlScrolled = backend.RenderHtmlSnapshot();
        Assert.Contains("Row #100", htmlScrolled, StringComparison.Ordinal);
        Assert.DoesNotContain("Row #0", htmlScrolled, StringComparison.Ordinal);

        // Scroll near bottom -> triggers OnEndReached (EndReachedThreshold = 120).
        float nearBottomY = totalContentH - 240f - 40f;
        host.DispatchScrollSync(scrollComp, scrollKey, 0f, nearBottomY, 400f, 240f, 400f, totalContentH);
        host.RenderFrame();
        Assert.True(showcase.EndReachedCount >= 1);

        // RequestEnsureVisible(500) emits ASCII WebDomPatchOp.SetScrollOffset cleanly decoded by WebTreeDiffer.DecodePatches.
        int beforeScrollPatches = backend.SetScrollOffsetCount;
        showcase.RequestEnsureVisible(500);
        host.RenderFrame();

        Assert.True(backend.SetScrollOffsetCount > beforeScrollPatches);
        Assert.True(backend.TryGetNodeScrollOffset(scrollComp, scrollKey, out _, out float targetScrollTop));
        Assert.True(targetScrollTop > 15_000f, $"Expected target scrollTop near item 500 (~20000px), got {targetScrollTop}");

        // Confirm ASCII SetScrollOffset payload decodes cleanly through WebTreeDiffer.DecodePatches.
        var differ = new WebTreeDiffer();
        ReadOnlySpan<byte> patchSpan = differ.EncodeScrollOffsetPatch(42u, 12.5f, 19840.25f);
        var decoded = WebTreeDiffer.DecodePatches(patchSpan);
        Assert.Single(decoded);
        Assert.Equal(WebDomPatchOp.SetScrollOffset, decoded[0].Op);
        Assert.Equal("12.5|19840.25", decoded[0].Payload1);

        // Steady-state scroll windowing allocates 0 B GC!
        for (int i = 0; i < 4; i++)
        {
            host.DispatchScrollSync(scrollComp, scrollKey, 0f, 2000f + (i * 80f), 400f, 240f, 400f, totalContentH);
            host.RenderFrame();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 16; i++)
        {
            float y = 2000f + ((i & 3) * 120f);
            host.DispatchScrollSync(scrollComp, scrollKey, 0f, y, 400f, 240f, 400f, totalContentH);
            host.RenderFrame();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    [Fact]
    public void RichEvents_WheelContextMenuPointerFocusKeyUpAndDragDrop_AcrossArenaFlips()
    {
        // Part A: Rich events (Wheel, ContextMenu, Pointer*, Focus/Blur, KeyUp) + selective ContextMenu false return.
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var fixture = new RichEventsAndAriaFixture();

        host.MountRoot(fixture, "#app");
        host.RenderFrame();

        Assert.True(backend.TryFindNodeByTestId("ev-surface", out uint surfComp, out uint surfKey, out ushort surfSlot));
        Assert.True(backend.TryFindNodeByTestId("ev-plain", out uint plainComp, out uint plainKey, out ushort plainSlot));

        Assert.True(host.DispatchWebEvent(new WebInputEvent(surfComp, surfKey, surfSlot, UiEventKind.Wheel, scrollDeltaX: 4f, scrollDeltaY: -120f)));
        Assert.Equal(4f, fixture.LastWheelX);
        Assert.Equal(-120f, fixture.LastWheelY);

        Assert.True(host.DispatchWebEvent(new WebInputEvent(surfComp, surfKey, surfSlot, UiEventKind.ContextMenu, pointerX: 25f, pointerY: 40f)));
        Assert.Equal(1, fixture.ContextMenuCalls);

        // ContextMenu on node without WebEventMask.ContextMenu MUST return false (browser native menu allowed).
        Assert.False(host.DispatchWebEvent(new WebInputEvent(plainComp, plainKey, plainSlot, UiEventKind.ContextMenu)));

        Assert.True(host.DispatchWebEvent(new WebInputEvent(surfComp, surfKey, surfSlot, UiEventKind.PointerDown, pointerX: 10f, pointerY: 12f)));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(surfComp, surfKey, surfSlot, UiEventKind.PointerMove, pointerX: 18f, pointerY: 20f)));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(surfComp, surfKey, surfSlot, UiEventKind.PointerUp, pointerX: 18f, pointerY: 20f)));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(surfComp, surfKey, surfSlot, UiEventKind.PointerCancel)));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(surfComp, surfKey, surfSlot, UiEventKind.Focus)));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(surfComp, surfKey, surfSlot, UiEventKind.Blur)));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(surfComp, surfKey, surfSlot, UiEventKind.KeyUp, keyCode: (ushort)KeyCode.Down, isRepeat: true)));

        Assert.Equal(1, fixture.PointerDownCalls);
        Assert.Equal(1, fixture.PointerMoveCalls);
        Assert.Equal(1, fixture.PointerUpCalls);
        Assert.Equal(1, fixture.PointerCancelCalls);
        Assert.Equal(1, fixture.FocusCalls);
        Assert.Equal(1, fixture.BlurCalls);
        Assert.Equal(1, fixture.KeyUpCalls);
        Assert.True(fixture.LastKeyUpRepeat);
        Assert.Equal(KeyCode.Down, fixture.LastKeyUpCode);

        // Part B: HTML5 DnD transferring unboxed TPayload across mid-drag RenderFrame half-arena flips.
        var dndBackend = new InMemoryWebDomBackend();
        using var dndHost = new RaviaWebHost(dndBackend);
        var showcase = new WebDomParityShowcase();

        ComponentId dndRootId = dndHost.MountRoot(showcase, "#app");
        dndHost.RenderFrame();

        Assert.True(dndBackend.TryFindNodeByTestId("b6b-draggable", out uint dragComp, out uint dragKey, out _));
        Assert.True(dndBackend.TryFindNodeByTestId("b6b-droptarget", out uint dropComp, out uint dropKey, out _));

        Assert.True(dndHost.DispatchDragEvent(WebDragEventKind.DragStart, dragComp, dragKey, 20f, 20f, 0f, 0f, 120f, 40f));

        // Force 3 full RenderFrames mid-drag (flipping FrameArena halves multiple times!).
        for (int f = 0; f < 3; f++)
        {
            dndHost.Components.MarkComponentDirty(dndRootId);
            dndHost.RenderFrame();
        }

        Assert.True(dndHost.DispatchDragEvent(WebDragEventKind.DragOver, dropComp, dropKey, 160f, 20f, 140f, 0f, 140f, 40f));

        // Flip arena again before Drop.
        dndHost.Components.MarkComponentDirty(dndRootId);
        dndHost.RenderFrame();

        Assert.True(dndHost.DispatchDragEvent(WebDragEventKind.Drop, dropComp, dropKey, 160f, 20f, 140f, 0f, 140f, 40f));
        Assert.Equal("Dropped: task-1", showcase.DropStatus);
        Assert.False(dndHost.DispatchDragEvent(WebDragEventKind.DragEnd, dragComp, dragKey));

        // Part C: Mismatched payload rejected by CanAccept -> DragOver returns false and Drop does not fire.
        var badBackend = new InMemoryWebDomBackend();
        using var badHost = new RaviaWebHost(badBackend);
        var badFixture = new MismatchedDragFixture();
        badHost.MountRoot(badFixture, "#app");
        badHost.RenderFrame();

        Assert.True(badBackend.TryFindNodeByTestId("bad-drag", out uint badDragComp, out uint badDragKey, out _));
        Assert.True(badBackend.TryFindNodeByTestId("strict-drop", out uint strictDropComp, out uint strictDropKey, out _));

        Assert.True(badHost.DispatchDragEvent(WebDragEventKind.DragStart, badDragComp, badDragKey, 10f, 10f, 0f, 0f, 80f, 30f));
        Assert.False(badHost.DispatchDragEvent(WebDragEventKind.DragOver, strictDropComp, strictDropKey, 100f, 10f, 90f, 0f, 80f, 30f));
        badHost.DispatchDragEvent(WebDragEventKind.Drop, strictDropComp, strictDropKey, 100f, 10f, 90f, 0f, 80f, 30f);
        Assert.Equal(0, badFixture.AcceptedDrops);
    }

    [Fact]
    public void ZeroGc_SteadyState_FullParityLoop_WebDomParityShowcase()
    {
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var showcase = new WebDomParityShowcase();

        host.UpdateViewport(1280f, 800f, dpiScale: 2f, InputModality.Pointer);
        var steadyPrefs = new AccessibilityPreferences(
            prefersReducedMotion: false,
            prefersReducedTransparency: false,
            prefersHighContrast: false,
            invertColors: false,
            systemColorScheme: SystemColorScheme.Dark);
        host.UpdateMediaPreferences(in steadyPrefs);

        host.MountRoot(showcase, "#app");
        host.RenderFrame();

        Assert.True(backend.TryFindNodeByTestId("b6b-root", out uint rootComp, out uint rootKey, out ushort rootSlot));
        Assert.True(backend.TryFindNodeByTestId("b6b-virtual-scroll", out uint scrollComp, out uint scrollKey, out _));

        // Warm up slabs, scroll slots, and diff buffers.
        for (int w = 0; w < 6; w++)
        {
            host.DispatchScrollSync(scrollComp, scrollKey, 0f, 400f + (w * 40f), 400f, 240f, 400f, 399_996f);
            host.DispatchWebEvent(new WebInputEvent(rootComp, rootKey, rootSlot, UiEventKind.Wheel, scrollDeltaY: 20f));
            host.RenderFrame();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            host.UpdateViewport(1280f, 800f, dpiScale: 2f, InputModality.Pointer);
            host.UpdateMediaPreferences(in steadyPrefs);
            host.DispatchScrollSync(scrollComp, scrollKey, 0f, 400f + ((i & 3) * 80f), 400f, 240f, 400f, 399_996f);
            host.DispatchWebEvent(new WebInputEvent(rootComp, rootKey, rootSlot, UiEventKind.Wheel, scrollDeltaY: 16f));
            host.RenderFrame();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }
}
