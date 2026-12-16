namespace Ravia.WebGpu;

public sealed partial class RaviaWebGpuHost
{
    /// <summary>Returns the last synchronized hidden browser IME overlay snapshot (0 B GC).</summary>
    public WebGpuImeOverlayState GetImeOverlayState() => _lastImeOverlay;

    /// <summary>Updates uncommitted IME preedit marked text on the focused <c>&lt;TextInput&gt;</c>/<c>&lt;TextArea&gt;</c> (0 B GC).</summary>
    public bool DispatchImeSetMarkedText(
        ReadOnlySpan<byte> utf8,
        int selectedLocationUtf16,
        int selectedLengthUtf16,
        int replaceLocationUtf16 = -1,
        int replaceLengthUtf16 = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot)
        {
            return false;
        }

        bool handled = _interaction.HandleImeSetMarkedText(
            _componentHost,
            utf8,
            selectedLocationUtf16,
            selectedLengthUtf16,
            replaceLocationUtf16,
            replaceLengthUtf16);
        SyncImeOverlay();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Commits final IME composition UTF-8 text and dispatches <see cref="UiEventKind.Input"/> (0 B GC).</summary>
    public bool DispatchImeCommitText(
        ReadOnlySpan<byte> utf8,
        int replaceLocationUtf16 = -1,
        int replaceLengthUtf16 = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot)
        {
            return false;
        }

        bool handled = _interaction.HandleImeCommitText(
            _componentHost,
            utf8,
            replaceLocationUtf16,
            replaceLengthUtf16);
        SyncImeOverlay();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Commits any active IME marked text in-place and dispatches <see cref="UiEventKind.Input"/> (0 B GC).</summary>
    public bool DispatchImeUnmarkText()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot)
        {
            return false;
        }

        bool handled = _interaction.HandleImeUnmarkText(_componentHost);
        SyncImeOverlay();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Cancels active IME preedit composition without firing <see cref="UiEventKind.Input"/> (0 B GC).</summary>
    public bool DispatchImeCancelComposition()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot)
        {
            return false;
        }

        bool handled = _interaction.HandleImeCancelComposition(_componentHost);
        SyncImeOverlay();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Pastes UTF-8 text from the browser <c>paste</c> event into the focused <c>&lt;TextInput&gt;</c>/<c>&lt;TextArea&gt;</c> (0 B GC).</summary>
    public bool DispatchImePaste(ReadOnlySpan<byte> utf8)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || utf8.IsEmpty)
        {
            return false;
        }

        InteractionSnapshot snap = _interaction.Snapshot;
        if (snap.FocusedComponentId == 0 || snap.FocusedStableKey == 0)
        {
            return false;
        }

        bool handled = _componentHost.TextInputStates.TryPasteUtf8(
            new ComponentId(snap.FocusedComponentId),
            snap.FocusedStableKey,
            utf8,
            _componentHost);
        if (!handled)
        {
            handled = _interaction.HandleTextInput(_arena, _componentHost, utf8);
        }
        SyncImeOverlay();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Notifies Ravia that the hidden browser IME proxy lost DOM focus for (<paramref name="componentId"/>, <paramref name="stableKey"/>).</summary>
    public bool DispatchImeBlur(uint componentId, uint stableKey)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || componentId == 0 || stableKey == 0)
        {
            return false;
        }

        bool handled = _interaction.HandleNativeOverlayBlur(_componentHost, componentId, stableKey);
        SyncImeOverlay();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Notifies Ravia that the hidden browser IME proxy submitted (<c>Enter</c>) for (<paramref name="componentId"/>, <paramref name="stableKey"/>).</summary>
    public bool DispatchImeSubmit(uint componentId, uint stableKey)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || componentId == 0 || stableKey == 0)
        {
            return false;
        }

        bool handled = _interaction.HandleNativeOverlaySubmit(_componentHost, componentId, stableKey);
        SyncImeOverlay();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>
    /// Copies the currently selected UTF-8 text from the focused non-password <c>&lt;TextInput&gt;</c>/<c>&lt;TextArea&gt;</c>,
    /// or falls back to any active <c>&lt;SelectionArea&gt;</c> selection when no text input is focused (0 B GC).
    /// </summary>
    public bool TryCopyFocusedSelectionUtf8(Span<byte> destination, out int bytesWritten)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        bytesWritten = 0;
        if (!_hasMountedRoot || destination.IsEmpty)
        {
            return false;
        }

        ImeFocusState imeState = _interaction.GetFocusedImeState(_componentHost);
        if (imeState.IsFocused)
        {
            if (imeState.IsPassword)
            {
                return false;
            }

            if (_interaction.TryGetImeSelectionUtf16(_componentHost, out int selLoc, out int selLen) &&
                selLen > 0 &&
                _interaction.TryCopyImeSubstringUtf8(_componentHost, selLoc, selLen, destination, out bytesWritten, out _, out _))
            {
                return bytesWritten > 0;
            }

            return false;
        }

        // No <TextInput> focused: fall back to active <SelectionArea> selection.
        if (_componentHost.SelectionAreas.TryExtractSelectedUtf8(_arena, out ReadOnlySpan<byte> selected) &&
            !selected.IsEmpty)
        {
            int copyLen = Math.Min(selected.Length, destination.Length);
            while (copyLen > 0 && copyLen < selected.Length && (selected[copyLen] & 0xC0) == 0x80)
            {
                copyLen--;
            }

            if (copyLen <= 0)
            {
                return false;
            }

            selected[..copyLen].CopyTo(destination);
            bytesWritten = copyLen;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Atomically copies the focused non-password, non-read-only <c>&lt;TextInput&gt;</c>/<c>&lt;TextArea&gt;</c>
    /// selection into <paramref name="destination"/> and deletes it (firing <see cref="UiEventKind.Input"/>, 0 B GC).
    /// </summary>
    public bool TryCutFocusedSelectionUtf8(Span<byte> destination, out int bytesWritten)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        bytesWritten = 0;
        if (!_hasMountedRoot || destination.IsEmpty)
        {
            return false;
        }

        ImeFocusState imeState = _interaction.GetFocusedImeState(_componentHost);
        if (!imeState.IsFocused || imeState.IsPassword || imeState.IsReadOnly)
        {
            return false;
        }

        if (!_interaction.TryGetImeSelectionUtf16(_componentHost, out int selLoc, out int selLen) ||
            selLen <= 0 ||
            !_interaction.TryCopyImeSubstringUtf8(
                _componentHost,
                selLoc,
                selLen,
                destination,
                out bytesWritten,
                out int actualLocUtf16,
                out int actualLenUtf16) ||
            bytesWritten <= 0 ||
            actualLocUtf16 != selLoc ||
            actualLenUtf16 < selLen)
        {
            bytesWritten = 0;
            return false;
        }

        _ = _interaction.HandleKeyDown(_arena, _componentHost, KeyCode.Backspace, KeyModifiers.None);
        SyncImeOverlay();
        if (NeedsFrame)
        {
            NotifyWakeup();
        }

        return true;
    }

    private void SyncImeOverlay()
    {
        WebGpuImeOverlayState next;
        if (_disposed || _isHidden || _isDeviceLost || !_hasMountedRoot)
        {
            next = default;
        }
        else
        {
            ImeFocusState imeState = _interaction.GetFocusedImeState(_componentHost);
            if (!imeState.IsFocused)
            {
                next = default;
            }
            else
            {
                InteractionSnapshot snap = _interaction.Snapshot;
                bool hasMeta = _componentHost.TextInputStates.TryGetInputMetadata(
                    snap.FocusedComponentId,
                    snap.FocusedStableKey,
                    out TextInputMetadataSnapshot meta);
                _ = _interaction.TryGetImeCaretRect(_componentHost, out float cx, out float cy, out float cw, out float ch);
                _ = _interaction.TryGetImeSelectionUtf16(_componentHost, out int selStart, out int selLen);

                float fontSizePx = 14f;
                if (hasMeta && meta.TextNodeIndex < _arena.NodeCount)
                {
                    ReadOnlySpan<ElementNode> nodes = _arena.ActiveNodes;
                    ReadOnlySpan<LayoutBox> boxes = _arena.ActiveLayoutBoxes;
                    if (meta.TextNodeIndex < (uint)nodes.Length)
                    {
                        float fs = nodes[(int)meta.TextNodeIndex].Style.FontSize;
                        if (float.IsFinite(fs) && fs > 0f)
                        {
                            fontSizePx = fs;
                        }
                    }

                    if (meta.TextNodeIndex < (uint)boxes.Length)
                    {
                        LayoutBox textBox = boxes[(int)meta.TextNodeIndex];
                        if (HitTester.TryLocalToGlobal(_arena, meta.TextNodeIndex, cx - textBox.X, cy - textBox.Y, out float gx, out float gy))
                        {
                            cx = gx;
                            cy = gy;
                        }
                    }
                }

                next = new WebGpuImeOverlayState(
                    isVisible: true,
                    isMultiline: hasMeta ? meta.IsMultiline : true,
                    isPassword: imeState.IsPassword,
                    isReadOnly: imeState.IsReadOnly,
                    hasMarkedText: imeState.HasMarkedText,
                    componentId: snap.FocusedComponentId,
                    stableKey: snap.FocusedStableKey,
                    caretX: cx,
                    caretY: cy,
                    caretWidth: cw,
                    caretHeight: ch,
                    selectionStartUtf16: selStart,
                    selectionLengthUtf16: selLen,
                    fontSizePx: fontSizePx);
            }
        }

        if (!_lastImeOverlay.Equals(in next, caretEpsilon: 0.5f))
        {
            _lastImeOverlay = next;
            _backend.SyncImeOverlay(in next);
        }
    }

    private void OnDiscardBrowserIme()
    {
        if (!_disposed)
        {
            _backend.DiscardImeComposition();
        }
    }
}
