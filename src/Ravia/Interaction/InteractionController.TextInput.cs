namespace Ravia;

public sealed partial class InteractionController
{
    /// <summary>
    /// Inserts printable UTF-8 text into the currently focused <c>&lt;TextInput&gt;</c> with 0 B GC,
    /// updating caret visibility and dispatching <see cref="UiEventKind.Input"/>.
    /// </summary>
    public bool HandleTextInput(
        FrameArena arena,
        ComponentHost host,
        ReadOnlySpan<byte> utf8)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);
        if (utf8.IsEmpty || _snapshot.FocusedComponentId == 0 || _snapshot.FocusedStableKey == 0)
        {
            return false;
        }

        if (!HitTester.TryFindNodeByKey(
            arena.ActiveNodes,
            arena.RootNodeIndex,
            _snapshot.FocusedComponentId,
            _snapshot.FocusedStableKey,
            out _))
        {
            return false;
        }

        TextInputStateTable.TextInputSlot? slot = host.TextInputStates.TryGetSlot(
            _snapshot.FocusedComponentId,
            _snapshot.FocusedStableKey);
        if (slot is null)
        {
            return host.TryGetComponent(new ComponentId(_snapshot.FocusedComponentId), out RaviaComponent? comp) &&
                comp.AcceptsTextInput(_snapshot.FocusedStableKey) &&
                comp.HandleTextInput(_snapshot.FocusedStableKey, utf8);
        }

        if (slot.IsReadOnly)
        {
            return false;
        }

        if (!slot.Buffer.InsertUtf8(utf8))
        {
            return false;
        }

        TextInputStateTable.EnsureCaretVisible(slot, host.TextMetrics);
        host.MarkComponentDirty(slot.OwnerId);
        DispatchTextInputEvent(host, slot, UiEventKind.Input, KeyCode.Unknown, KeyModifiers.None);
        return true;
    }

    private bool HandleTextInputKeyDown(
        ComponentHost host,
        TextInputStateTable.TextInputSlot slot,
        HitTestMatch focusedNode,
        KeyCode key,
        KeyModifiers modifiers)
    {
        bool shift = (modifiers & KeyModifiers.Shift) != 0;
        bool alt = (modifiers & KeyModifiers.Alt) != 0;
        bool primaryShortcut = (modifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0;

        bool edited = false;
        bool caretMoved = false;
        bool consumed = false;

        if (primaryShortcut)
        {
            if (slot.Buffer.HasMarkedText &&
                (key == KeyCode.Backspace || (!shift && !alt && key is KeyCode.A or KeyCode.V or KeyCode.X)))
            {
                CommitActiveImeForSlot(host, slot);
            }

            switch (key)
            {
                case KeyCode.A when !shift && !alt:
                    caretMoved = slot.Buffer.SelectAll();
                    consumed = true;
                    break;

                case KeyCode.C when !shift && !alt:
                    if (!slot.IsPassword && slot.Buffer.HasSelection)
                    {
                        host.Clipboard?.WriteUtf8(slot.Buffer.SelectedUtf8Span);
                    }

                    consumed = true;
                    break;

                case KeyCode.X when !shift && !alt:
                    if (!slot.IsPassword && slot.Buffer.HasSelection)
                    {
                        host.Clipboard?.WriteUtf8(slot.Buffer.SelectedUtf8Span);
                        if (!slot.IsReadOnly)
                        {
                            edited = slot.Buffer.DeleteSelection();
                        }
                    }

                    consumed = true;
                    break;

                case KeyCode.V when !shift && !alt:
                    if (!slot.IsReadOnly && host.Clipboard is not null)
                    {
                        Span<byte> pasteBuf = stackalloc byte[2048];
                        if (host.Clipboard.TryReadUtf8(pasteBuf, out int written) && written > 0)
                        {
                            edited = slot.Buffer.InsertUtf8(pasteBuf[..written]);
                        }
                    }

                    consumed = true;
                    break;

                case KeyCode.Left:
                    caretMoved = slot.IsMultiline
                        ? slot.Buffer.MoveLineStart(shift)
                        : slot.Buffer.MoveHome(shift);
                    slot.Buffer.ResetPreferredCaretX();
                    consumed = true;
                    break;

                case KeyCode.Right:
                    caretMoved = slot.IsMultiline
                        ? slot.Buffer.MoveLineEnd(shift)
                        : slot.Buffer.MoveEnd(shift);
                    slot.Buffer.ResetPreferredCaretX();
                    consumed = true;
                    break;

                case KeyCode.Up when slot.IsMultiline:
                case KeyCode.Home when slot.IsMultiline:
                    caretMoved = slot.Buffer.MoveHome(shift);
                    slot.Buffer.ResetPreferredCaretX();
                    consumed = true;
                    break;

                case KeyCode.Down when slot.IsMultiline:
                case KeyCode.End when slot.IsMultiline:
                    caretMoved = slot.Buffer.MoveEnd(shift);
                    slot.Buffer.ResetPreferredCaretX();
                    consumed = true;
                    break;

                case KeyCode.Enter when slot.IsMultiline:
                    if (slot.Buffer.IsDirtySinceFocus)
                    {
                        slot.Buffer.IsDirtySinceFocus = false;
                        DispatchTextInputEvent(host, slot, UiEventKind.Change, key, modifiers);
                    }

                    DispatchTextInputEvent(host, slot, UiEventKind.Submit, key, modifiers);
                    consumed = true;
                    break;

                case KeyCode.Backspace:
                    if (!slot.IsReadOnly)
                    {
                        if (!slot.Buffer.HasSelection && slot.Buffer.CaretByteIndex > 0)
                        {
                            _ = slot.Buffer.SetCaret(0, extendSelection: true);
                        }

                        edited = slot.Buffer.DeleteSelection();
                        slot.Buffer.ResetPreferredCaretX();
                    }

                    consumed = true;
                    break;
            }
        }
        else
        {
            switch (key)
            {
                case KeyCode.Backspace:
                    if (!slot.IsReadOnly)
                    {
                        edited = slot.Buffer.DeleteBackward(word: alt);
                        slot.Buffer.ResetPreferredCaretX();
                    }

                    consumed = true;
                    break;

                case KeyCode.Delete:
                    if (!slot.IsReadOnly)
                    {
                        edited = slot.Buffer.DeleteForward(word: alt);
                        slot.Buffer.ResetPreferredCaretX();
                    }

                    consumed = true;
                    break;

                case KeyCode.Left:
                    caretMoved = slot.Buffer.MoveLeft(shift, word: alt);
                    slot.Buffer.ResetPreferredCaretX();
                    consumed = true;
                    break;

                case KeyCode.Right:
                    caretMoved = slot.Buffer.MoveRight(shift, word: alt);
                    slot.Buffer.ResetPreferredCaretX();
                    consumed = true;
                    break;

                case KeyCode.Home:
                    caretMoved = slot.IsMultiline
                        ? slot.Buffer.MoveLineStart(shift)
                        : slot.Buffer.MoveHome(shift);
                    slot.Buffer.ResetPreferredCaretX();
                    consumed = true;
                    break;

                case KeyCode.End:
                    caretMoved = slot.IsMultiline
                        ? slot.Buffer.MoveLineEnd(shift)
                        : slot.Buffer.MoveEnd(shift);
                    slot.Buffer.ResetPreferredCaretX();
                    consumed = true;
                    break;

                case KeyCode.Enter:
                    if (slot.IsMultiline)
                    {
                        if (!slot.IsReadOnly)
                        {
                            edited = slot.Buffer.InsertUtf8("\n"u8);
                        }
                    }
                    else
                    {
                        if (slot.Buffer.IsDirtySinceFocus)
                        {
                            slot.Buffer.IsDirtySinceFocus = false;
                            DispatchTextInputEvent(host, slot, UiEventKind.Change, key, modifiers);
                        }

                        DispatchTextInputEvent(host, slot, UiEventKind.Submit, key, modifiers);
                    }

                    consumed = true;
                    break;

                case KeyCode.Up when slot.IsMultiline:
                case KeyCode.Down when slot.IsMultiline:
                case KeyCode.PageUp when slot.IsMultiline:
                case KeyCode.PageDown when slot.IsMultiline:
                    caretMoved = MoveMultilineVertical(host, slot, key, shift);
                    consumed = true;
                    break;

                case KeyCode.Up:
                case KeyCode.Down:
                case KeyCode.Escape:
                    if (focusedNode.EventSlotId != 0)
                    {
                        consumed = true;
                    }

                    break;
            }
        }

        if (edited || caretMoved)
        {
            TextInputStateTable.EnsureCaretVisible(slot, host.TextMetrics);
            host.MarkComponentDirty(slot.OwnerId);
        }

        if (edited)
        {
            DispatchTextInputEvent(host, slot, UiEventKind.Input, key, modifiers);
        }

        if (consumed && focusedNode.EventSlotId != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(focusedNode.ComponentId),
                focusedNode.EventSlotId,
                new UiEvent(
                    UiEventKind.KeyDown,
                    keyCode: (ushort)key,
                    modifiers: (byte)modifiers,
                    nodeIndex: focusedNode.NodeIndex,
                    stableKey: focusedNode.StableKey));
        }

        // Return false for non-Meta/Ctrl printable keys (T/A/C/V/X/Z/Space) so they flow to HandleTextInput.
        return consumed;
    }

    private static bool MoveMultilineVertical(
        ComponentHost host,
        TextInputStateTable.TextInputSlot slot,
        KeyCode key,
        bool extendSelection)
    {
        MultilineCaretMetrics caret = TextInputStateTable.MeasureMultilineCaret(
            slot,
            slot.Buffer.CaretByteIndex,
            host.TextMetrics);
        if (slot.Buffer.PreferredCaretX < 0f)
        {
            slot.Buffer.PreferredCaretX = caret.X;
        }

        float prefX = slot.Buffer.PreferredCaretX;
        int targetByte;
        switch (key)
        {
            case KeyCode.Up:
                targetByte = caret.VisualLineIndex == 0
                    ? 0
                    : TextInputStateTable.HitTestMultiline(
                        slot,
                        prefX,
                        MathF.Max(0f, caret.Y - (caret.LineHeight * 0.5f)),
                        host.TextMetrics);
                break;

            case KeyCode.Down:
                targetByte = caret.VisualLineIndex + 1 >= caret.LineCount
                    ? slot.Buffer.LengthBytes
                    : TextInputStateTable.HitTestMultiline(
                        slot,
                        prefX,
                        caret.Y + (caret.LineHeight * 1.5f),
                        host.TextMetrics);
                break;

            case KeyCode.PageUp:
                {
                    float page = MathF.Max(caret.LineHeight, slot.InnerHeight);
                    float targetY = caret.Y - page + (caret.LineHeight * 0.5f);
                    targetByte = targetY <= 0f
                        ? 0
                        : TextInputStateTable.HitTestMultiline(slot, prefX, targetY, host.TextMetrics);
                    break;
                }

            default: // PageDown
                {
                    float page = MathF.Max(caret.LineHeight, slot.InnerHeight);
                    float targetY = caret.Y + page + (caret.LineHeight * 0.5f);
                    targetByte = targetY >= caret.ContentHeight
                        ? slot.Buffer.LengthBytes
                        : TextInputStateTable.HitTestMultiline(slot, prefX, targetY, host.TextMetrics);
                    break;
                }
        }

        return slot.Buffer.SetCaret(targetByte, extendSelection);
    }

    private bool TryHandleTextInputPointerDown(
        ComponentHost host,
        uint componentId,
        uint stableKey,
        float pointerX,
        float pointerY,
        KeyModifiers modifiers,
        byte clickCount)
    {
        TextInputStateTable.TextInputSlot? slot = host.TextInputStates.TryGetSlot(componentId, stableKey);
        if (slot is null)
        {
            _suppressTextDragSelection = false;
            return false;
        }

        if (slot.Buffer.HasMarkedText)
        {
            CommitActiveImeForSlot(host, slot);
        }

        slot.Buffer.ResetPreferredCaretX();

        bool changed;
        if (clickCount >= 3)
        {
            _suppressTextDragSelection = true;
            changed = slot.Buffer.SelectAll();
        }
        else if (clickCount == 2)
        {
            _suppressTextDragSelection = true;
            int targetByte = HitTestSlotPointer(host, slot, pointerX, pointerY);
            changed = slot.Buffer.SelectWordAt(targetByte);
        }
        else
        {
            _suppressTextDragSelection = false;
            int targetByte = HitTestSlotPointer(host, slot, pointerX, pointerY);
            bool extend = (modifiers & KeyModifiers.Shift) != 0;
            changed = slot.Buffer.SetCaret(targetByte, extend);
        }

        if (changed)
        {
            TextInputStateTable.EnsureCaretVisible(slot, host.TextMetrics);
            host.MarkComponentDirty(slot.OwnerId);
        }

        return true;
    }

    private static int HitTestSlotPointer(
        ComponentHost host,
        TextInputStateTable.TextInputSlot slot,
        float pointerX,
        float pointerY)
    {
        if (slot.IsMultiline)
        {
            float textLocalX = pointerX - slot.InnerLeftX;
            float textLocalY = (pointerY - slot.InnerTopY) + slot.Buffer.VerticalScrollY;
            return TextInputStateTable.HitTestMultiline(slot, textLocalX, textLocalY, host.TextMetrics);
        }

        float singleX = (pointerX - slot.InnerLeftX) + slot.Buffer.HorizontalScrollX;
        return TextInputStateTable.HitTestX(slot, singleX, host.TextMetrics);
    }

    private bool TryHandleTextInputDrag(FrameArena arena, ComponentHost host, float pointerX, float pointerY)
    {
        if (!HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, _capturedComponentId, _capturedStableKey, out _))
        {
            return false;
        }

        TextInputStateTable.TextInputSlot? slot = host.TextInputStates.TryGetSlot(_capturedComponentId, _capturedStableKey);
        if (slot is null)
        {
            return false;
        }

        if (_suppressTextDragSelection)
        {
            return true;
        }

        slot.Buffer.ResetPreferredCaretX();

        int targetByte;
        if (slot.IsMultiline)
        {
            float localViewportY = pointerY - slot.InnerTopY;
            float maxScroll = MathF.Max(0f, slot.MultilineContentHeight - slot.InnerHeight);
            if (localViewportY < 0f)
            {
                slot.Buffer.VerticalScrollY = Math.Clamp(slot.Buffer.VerticalScrollY + localViewportY, 0f, maxScroll);
            }
            else if (slot.InnerHeight > 0f && localViewportY > slot.InnerHeight)
            {
                float overshoot = localViewportY - slot.InnerHeight;
                slot.Buffer.VerticalScrollY = Math.Clamp(slot.Buffer.VerticalScrollY + overshoot, 0f, maxScroll);
            }

            float textLocalX = pointerX - slot.InnerLeftX;
            float textLocalY = localViewportY + slot.Buffer.VerticalScrollY;
            targetByte = TextInputStateTable.HitTestMultiline(slot, textLocalX, textLocalY, host.TextMetrics);
        }
        else
        {
            // Allow dragging past left/right edges to select to start/end and pan HorizontalScrollX smoothly.
            float localViewportX = pointerX - slot.InnerLeftX;
            if (localViewportX <= 0f)
            {
                float panX = MathF.Max(0f, slot.Buffer.HorizontalScrollX + localViewportX);
                slot.Buffer.HorizontalScrollX = panX;
                targetByte = TextInputStateTable.HitTestX(slot, panX, host.TextMetrics);
            }
            else if (slot.InnerWidth > 0f && localViewportX >= slot.InnerWidth)
            {
                float overshoot = localViewportX - slot.InnerWidth;
                float textLocalX = slot.Buffer.HorizontalScrollX + slot.InnerWidth + overshoot;
                targetByte = TextInputStateTable.HitTestX(slot, textLocalX, host.TextMetrics);
            }
            else
            {
                float textLocalX = localViewportX + slot.Buffer.HorizontalScrollX;
                targetByte = TextInputStateTable.HitTestX(slot, textLocalX, host.TextMetrics);
            }
        }

        if (slot.Buffer.SetCaret(targetByte, extendSelection: true))
        {
            TextInputStateTable.EnsureCaretVisible(slot, host.TextMetrics);
            host.MarkComponentDirty(slot.OwnerId);
        }

        return true;
    }

    private void FlushTextInputBlurChange(
        ComponentHost host,
        uint prevFocusedComp,
        uint prevFocusedKey,
        ushort prevFocusedSlot,
        KeyModifiers modifiers)
    {
        if (prevFocusedComp == 0 || prevFocusedKey == 0)
        {
            return;
        }

        TextInputStateTable.TextInputSlot? slot = host.TextInputStates.TryGetSlot(prevFocusedComp, prevFocusedKey);
        if (slot is null)
        {
            return;
        }

        if (slot.Buffer.HasMarkedText)
        {
            CommitActiveImeForSlot(host, slot);
        }
        else
        {
            _onDiscardIme?.Invoke();
        }

        if (!slot.Buffer.IsDirtySinceFocus)
        {
            return;
        }

        slot.Buffer.IsDirtySinceFocus = false;
        ushort eventSlot = slot.EventSlotId != 0 ? slot.EventSlotId : prevFocusedSlot;
        if (eventSlot != 0)
        {
            _ = host.DispatchEvent(
                slot.OwnerId,
                eventSlot,
                new UiEvent(
                    UiEventKind.Change,
                    modifiers: (byte)modifiers,
                    nodeIndex: slot.ContainerNodeIndex,
                    stableKey: slot.StableKey));
        }
    }

    private static void DispatchTextInputEvent(
        ComponentHost host,
        TextInputStateTable.TextInputSlot slot,
        UiEventKind kind,
        KeyCode key,
        KeyModifiers modifiers)
    {
        if (slot.EventSlotId == 0)
        {
            return;
        }

        _ = host.DispatchEvent(
            slot.OwnerId,
            slot.EventSlotId,
            new UiEvent(
                kind,
                keyCode: (ushort)key,
                modifiers: (byte)modifiers,
                nodeIndex: slot.ContainerNodeIndex,
                stableKey: slot.StableKey));
    }
}
