using Xunit;

namespace Ravia.Web.Tests;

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

    private sealed class NativeAriaV2AndStyleComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default, selfId.Value, 1u);

            // 1. Table header cell (0-based 0,0 -> 1-based aria-rowindex="1" aria-colindex="1", role="columnheader")
            var styledCell = Style.Default;
            styledCell.Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated);
            styledCell.BorderWidth = 1f;
            styledCell.BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle);
            var cellFx = new VisualEffect(0f, 0f, 1f, 1f, 0.85f, 0f, 0.5f, 0.5f);
            b.AttachVisualEffect(ref styledCell, in cellFx);
            uint hdrNode = b.OpenBox(in styledCell, selfId.Value, 10u);
            b.SetAccessibilityRole(hdrNode, selfId.Value, 10u, AccessibilityRole.TableCell);
            b.SetAccessibilityLabel(hdrNode, selfId.Value, 10u, "Name Header");
            var cellInfo = new AccessibilityTableCellInfo(
                RowIndex: 0,
                ColumnIndex: 0,
                RowCount: 4,
                ColumnCount: 3,
                RowSpan: 2,
                ColumnSpan: 2,
                IsHeader: true);
            b.SetAccessibilityTableInfo(hdrNode, selfId.Value, 10u, in cellInfo);
            b.SetTestId(hdrNode, selfId.Value, 10u, "aria-hdr");
            b.CloseBox();

            // 2. Collapsed ComboBox -> aria-expanded="false"
            uint comboNode = b.OpenBox(Style.Default, selfId.Value, 20u);
            b.SetAccessibilityRole(comboNode, selfId.Value, 20u, AccessibilityRole.ComboBox);
            b.SetAccessibilityState(comboNode, selfId.Value, 20u, AccessibilityStates.Collapsed);
            b.SetAccessibilityLabel(comboNode, selfId.Value, 20u, "Folder");
            b.SetTestId(comboNode, selfId.Value, 20u, "aria-tree");
            b.CloseBox();

            // 3. Mixed CheckBox -> aria-checked="mixed", Unchecked CheckBox -> aria-checked="false"
            uint mixedNode = b.OpenBox(Style.Default, selfId.Value, 30u);
            b.SetAccessibilityRole(mixedNode, selfId.Value, 30u, AccessibilityRole.CheckBox);
            b.SetAccessibilityState(mixedNode, selfId.Value, 30u, AccessibilityStates.Mixed);
            b.SetAccessibilityLabel(mixedNode, selfId.Value, 30u, "Select all");
            b.SetTestId(mixedNode, selfId.Value, 30u, "aria-mixed");
            b.CloseBox();

            uint uncheckedNode = b.OpenBox(Style.Default, selfId.Value, 31u);
            b.SetAccessibilityRole(uncheckedNode, selfId.Value, 31u, AccessibilityRole.CheckBox);
            b.SetAccessibilityLabel(uncheckedNode, selfId.Value, 31u, "Option A");
            b.SetTestId(uncheckedNode, selfId.Value, 31u, "aria-unchecked");
            b.CloseBox();

            // 4. FocusScope Trap container -> tabindex="-1" on non-interactive scope container
            uint scopeNode = b.OpenBox(Style.Default, selfId.Value, 40u);
            b.SetFocusScope(scopeNode, selfId.Value, 40u, FocusScopeMode.Trap | FocusScopeMode.Directional2D);
            b.SetTestId(scopeNode, selfId.Value, 40u, "aria-skip");
            b.CloseBox();

            // 5. TextInput via FrameArena (RoleTextInput + TextInputStates UTF-8 zero-GC read)
            Style inputStyle = Style.Default;
            uint inputNode = b.TextInput(
                in inputStyle,
                value: "hello-utf8",
                hasControlledValue: true,
                placeholderUtf8: "placeholder-utf8"u8,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 50u,
                eventSlotId: 1);
            b.SetTestId(inputNode, selfId.Value, 50u, "aria-input");

            // 6. Tier-3 interactive control with PointerCapture + Focusable + KeyInput (verifies data-ravia-ev mask without Wheel/ContextMenu).
            uint tier3Ctrl = b.OpenBox(
                Style.Default,
                selfId.Value,
                60u,
                InteractionFlags.Clickable | InteractionFlags.PointerCapture | InteractionFlags.Focusable | InteractionFlags.KeyInput,
                eventSlotId: 2);
            b.SetTestId(tier3Ctrl, selfId.Value, 60u, "aria-tier3-ctrl");
            b.CloseBox();

            b.CloseCol();
        }
    }

    [Fact]
    public void FrameArenaTranslator_ProjectsAriaV2_1BasedTables_FocusScope_And_MergedStyles()
    {
        // Part A: RenderWeb ARIA range, extras, and merged inline styles + 0 B steady-state GC.
        var webBackend = new InMemoryWebDomBackend();
        using var webHost = new RaviaWebHost(webBackend);
        var ariaFixture = new RichEventsAndAriaFixture();

        webHost.MountRoot(ariaFixture, "#app");
        webHost.RenderFrame();

        Assert.True(webBackend.TryFindNodeByTestId("ev-surface", out uint surfComp, out uint surfKey, out _));
        Assert.True(webBackend.TryFindNodeByTestId("ev-progress", out uint progComp, out uint progKey, out _));

        Assert.True(webBackend.TryGetNodeAttribute(surfComp, surfKey, "role", out string surfRole));
        Assert.Equal("slider", surfRole);
        Assert.True(webBackend.TryGetNodeAttribute(surfComp, surfKey, "aria-valuemin", out string vMin));
        Assert.Equal("0", vMin);
        Assert.True(webBackend.TryGetNodeAttribute(surfComp, surfKey, "aria-valuemax", out string vMax));
        Assert.Equal("100", vMax);
        Assert.True(webBackend.TryGetNodeAttribute(surfComp, surfKey, "aria-valuenow", out string vNow));
        Assert.Equal("42", vNow);
        Assert.True(webBackend.TryGetNodeAttribute(surfComp, surfKey, "aria-orientation", out string orient));
        Assert.Equal("horizontal", orient);
        Assert.True(webBackend.TryGetNodeAttribute(surfComp, surfKey, "aria-haspopup", out string hasPopup));
        Assert.Equal("menu", hasPopup);
        Assert.True(webBackend.TryGetNodeAttribute(surfComp, surfKey, "aria-controls", out string controls));
        Assert.Equal("panel-1", controls);

        // Indeterminate ProgressBar (ValueNow = NaN) omits aria-valuenow and sets aria-busy="true".
        Assert.True(webBackend.TryGetNodeAttribute(progComp, progKey, "role", out string progRole));
        Assert.Equal("progressbar", progRole);
        Assert.True(webBackend.TryGetNodeAttribute(progComp, progKey, "aria-busy", out string busy));
        Assert.Equal("true", busy);
        Assert.False(webBackend.TryGetNodeAttribute(progComp, progKey, "aria-valuenow", out _));

        // Unchecked CustomRoleUtf8="radio" emits aria-checked="false" and updates to "true".
        Assert.True(webBackend.TryFindNodeByTestId("ev-radio", out uint radioComp, out uint radioKey, out _));
        Assert.True(webBackend.TryGetNodeAttribute(radioComp, radioKey, "role", out string radioRole));
        Assert.Equal("radio", radioRole);
        Assert.True(webBackend.TryGetNodeAttribute(radioComp, radioKey, "aria-checked", out string radioChecked0));
        Assert.Equal("false", radioChecked0);

        // EmitTableAttrsOnUpdate: shrinking spans/counts and changing TableCell -> TableRow removes stale ARIA attributes.
        Assert.True(webBackend.TryFindNodeByTestId("ev-table", out uint tblComp, out uint tblKey, out _));
        Assert.True(webBackend.TryGetNodeAttribute(tblComp, tblKey, "aria-rowspan", out string rs0));
        Assert.Equal("2", rs0);
        Assert.True(webBackend.TryGetNodeAttribute(tblComp, tblKey, "aria-colspan", out string cs0));
        Assert.Equal("2", cs0);
        Assert.True(webBackend.TryGetNodeAttribute(tblComp, tblKey, "aria-colindex", out string ci0));
        Assert.Equal("2", ci0);

        // Disabled Anchor preserves tabindex="-1" across semantic updates, and anchored node preserves anchor-name + var(--ravia-accent).
        Assert.True(webBackend.TryFindNodeByTestId("ev-disabled-anchor", out uint ancComp, out uint ancKey, out _));
        string webHtmlBefore = webBackend.RenderHtmlSnapshot();
        Assert.Contains("anchor-name:", webHtmlBefore, StringComparison.Ordinal);
        Assert.Contains("background-color:var(--ravia-accent);", webHtmlBefore, StringComparison.Ordinal);

        ariaFixture.RadioChecked = true;
        ariaFixture.TableRowSpan = 1;
        ariaFixture.TableColSpan = 1;
        ariaFixture.TableRowCount = 0;
        ariaFixture.TableColCount = 0;
        ariaFixture.TableNodeRole = AccessibilityRole.TableRow;
        ariaFixture.AnchorToggleState = true;
        ariaFixture.TriggerRender();
        webHost.RenderFrame();

        Assert.True(webBackend.TryGetNodeAttribute(radioComp, radioKey, "aria-checked", out string radioChecked1));
        Assert.Equal("true", radioChecked1);
        Assert.False(webBackend.TryGetNodeAttribute(tblComp, tblKey, "aria-rowspan", out _));
        Assert.False(webBackend.TryGetNodeAttribute(tblComp, tblKey, "aria-colspan", out _));
        Assert.False(webBackend.TryGetNodeAttribute(tblComp, tblKey, "aria-rowcount", out _));
        Assert.False(webBackend.TryGetNodeAttribute(tblComp, tblKey, "aria-colcount", out _));
        Assert.False(webBackend.TryGetNodeAttribute(tblComp, tblKey, "aria-colindex", out _));
        Assert.True(webBackend.TryGetNodeAttribute(tblComp, tblKey, "aria-rowindex", out string ri1));
        Assert.Equal("1", ri1);
        Assert.True(webBackend.TryGetNodeAttribute(ancComp, ancKey, "aria-busy", out string ancBusy));
        Assert.Equal("true", ancBusy);
        Assert.Contains("data-testid=\"ev-disabled-anchor\"", webBackend.RenderHtmlSnapshot(), StringComparison.Ordinal);
        Assert.Contains("tabindex=\"-1\"", webBackend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        Assert.True(webBackend.TryFindNodeByTestId("ev-mask-zero", out uint mzComp, out uint mzKey, out _));
        Assert.True(webBackend.TryGetNodeAttribute(mzComp, mzKey, "data-ravia-ev", out string mzVal));
        Assert.Equal("0", mzVal);

        // 0 B GC on RenderWeb ARIA range/extras/style setters.
        for (int i = 0; i < 4; i++)
        {
            ariaFixture.SliderValue = 40f + i;
            ariaFixture.TriggerRender();
            webHost.RenderFrame();
        }

        long beforeWeb = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 16; i++)
        {
            ariaFixture.SliderValue = 10f + i;
            ariaFixture.TriggerRender();
            webHost.RenderFrame();
        }

        long deltaWeb = GC.GetAllocatedBytesForCurrentThread() - beforeWeb;
        Assert.Equal(0L, deltaWeb);

        // Part B: FrameArena Tier-3 translation of 1-based table headers, Collapsed, Mixed, unchecked CheckBox, FocusScope, TextInput, and Style.
        var nativeBackend = new InMemoryWebDomBackend();
        using var nativeHost = new RaviaWebHost(nativeBackend);
        var nativeComp = new NativeAriaV2AndStyleComponent();

        nativeHost.MountRoot(nativeComp, "#app");
        nativeHost.RenderFrame();

        Assert.True(nativeBackend.TryFindNodeByTestId("aria-hdr", out uint hdrComp, out uint hdrKey, out _));
        Assert.True(nativeBackend.TryFindNodeByTestId("aria-tree", out uint treeComp, out uint treeKey, out _));
        Assert.True(nativeBackend.TryFindNodeByTestId("aria-mixed", out uint mixComp, out uint mixKey, out _));
        Assert.True(nativeBackend.TryFindNodeByTestId("aria-unchecked", out uint unchComp, out uint unchKey, out _));
        Assert.True(nativeBackend.TryFindNodeByTestId("aria-skip", out uint skipComp, out uint skipKey, out _));

        // Table header cell: 1-based row/col coords + role="columnheader".
        Assert.True(nativeBackend.TryGetNodeAttribute(hdrComp, hdrKey, "role", out string hdrRole));
        Assert.Equal("columnheader", hdrRole);
        Assert.True(nativeBackend.TryGetNodeAttribute(hdrComp, hdrKey, "aria-rowindex", out string rowIdx));
        Assert.Equal("1", rowIdx);
        Assert.True(nativeBackend.TryGetNodeAttribute(hdrComp, hdrKey, "aria-colindex", out string colIdx));
        Assert.Equal("1", colIdx);
        Assert.True(nativeBackend.TryGetNodeAttribute(hdrComp, hdrKey, "aria-rowcount", out string rowCnt));
        Assert.Equal("4", rowCnt);
        Assert.True(nativeBackend.TryGetNodeAttribute(hdrComp, hdrKey, "aria-colcount", out string colCnt));
        Assert.Equal("3", colCnt);
        Assert.True(nativeBackend.TryGetNodeAttribute(hdrComp, hdrKey, "aria-rowspan", out string rowSpan));
        Assert.Equal("2", rowSpan);
        Assert.True(nativeBackend.TryGetNodeAttribute(hdrComp, hdrKey, "aria-colspan", out string colSpan));
        Assert.Equal("2", colSpan);

        // Collapsed -> aria-expanded="false".
        Assert.True(nativeBackend.TryGetNodeAttribute(treeComp, treeKey, "aria-expanded", out string expanded));
        Assert.Equal("false", expanded);

        // Mixed -> aria-checked="mixed"; unchecked CheckBox -> aria-checked="false".
        Assert.True(nativeBackend.TryGetNodeAttribute(mixComp, mixKey, "aria-checked", out string mixedChecked));
        Assert.Equal("mixed", mixedChecked);
        Assert.True(nativeBackend.TryGetNodeAttribute(unchComp, unchKey, "aria-checked", out string uncheckedVal));
        Assert.Equal("false", uncheckedVal);

        // FocusScope SkipFromTabOrder -> tabindex="-1".
        Assert.True(nativeBackend.TryGetNodeAttribute(skipComp, skipKey, "tabindex", out string tabIdx));
        Assert.Equal("-1", tabIdx);

        // Tier-3 FrameArenaTranslator emits pointer/focus/key bits on data-ravia-ev without Wheel/ContextMenu.
        Assert.True(nativeBackend.TryFindNodeByTestId("aria-tier3-ctrl", out uint t3Comp, out uint t3Key, out _));
        Assert.True(nativeBackend.TryGetNodeAttribute(t3Comp, t3Key, "data-ravia-ev", out string t3EvStr));
        WebEventMask t3Mask = (WebEventMask)ushort.Parse(t3EvStr, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True((t3Mask & (WebEventMask.Click | WebEventMask.PointerDown | WebEventMask.PointerUp | WebEventMask.PointerCancel | WebEventMask.Focus | WebEventMask.Blur | WebEventMask.KeyDown | WebEventMask.KeyUp)) ==
            (WebEventMask.Click | WebEventMask.PointerDown | WebEventMask.PointerUp | WebEventMask.PointerCancel | WebEventMask.Focus | WebEventMask.Blur | WebEventMask.KeyDown | WebEventMask.KeyUp));
        Assert.Equal(WebEventMask.None, t3Mask & (WebEventMask.Wheel | WebEventMask.ContextMenu));

        // Merged --ravia-* theme inline styles + TextInput UTF-8 value in HTML snapshot.
        string html = nativeBackend.RenderHtmlSnapshot();
        Assert.Contains("background-color:var(--ravia-surface-elevated);", html, StringComparison.Ordinal);
        Assert.Contains("border:1px solid var(--ravia-border-subtle);", html, StringComparison.Ordinal);
        Assert.Contains("opacity:0.85;", html, StringComparison.Ordinal);
        Assert.Contains("value=\"hello-utf8\"", html, StringComparison.Ordinal);
    }
}
