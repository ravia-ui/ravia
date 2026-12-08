namespace Ravia;

/// <summary>Snapshot of the currently focused <c>&lt;TextInput&gt;</c>'s IME capabilities and composition state.</summary>
public readonly struct ImeFocusState
{
    /// <summary>True when a <c>&lt;TextInput&gt;</c> holds keyboard focus.</summary>
    public readonly bool IsFocused;

    /// <summary>True when the focused <c>&lt;TextInput&gt;</c> is masked (<c>IsPassword</c>).</summary>
    public readonly bool IsPassword;

    /// <summary>True when the focused <c>&lt;TextInput&gt;</c> is read-only.</summary>
    public readonly bool IsReadOnly;

    /// <summary>True while an uncommitted IME preedit composition is active.</summary>
    public readonly bool HasMarkedText;

    /// <summary>Creates an <see cref="ImeFocusState"/>.</summary>
    public ImeFocusState(bool isFocused, bool isPassword, bool isReadOnly, bool hasMarkedText)
    {
        IsFocused = isFocused;
        IsPassword = isPassword;
        IsReadOnly = isReadOnly;
        HasMarkedText = hasMarkedText;
    }
}

public sealed partial class InteractionController
{
    private Action? _onDiscardIme;

    /// <summary>Registers the host callback discarding native OS IME marked text (e.g., AppKit <c>discardMarkedText</c>).</summary>
    public void SetDiscardImeHandler(Action? handler) => _onDiscardIme = handler;

    /// <summary>Queries the focused <c>&lt;TextInput&gt;</c>'s IME focus/password/read-only/marked state (0 B GC).</summary>
    public ImeFocusState GetFocusedImeState(ComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        TextInputStateTable.TextInputSlot? slot = TryGetFocusedTextInputSlot(host);
        if (slot is null)
        {
            if (_snapshot.FocusedComponentId != 0 &&
                _snapshot.FocusedStableKey != 0 &&
                host.TryGetComponent(new ComponentId(_snapshot.FocusedComponentId), out RaviaComponent? comp) &&
                comp.AcceptsTextInput(_snapshot.FocusedStableKey))
            {
                return new ImeFocusState(true, isPassword: false, isReadOnly: false, hasMarkedText: false);
            }

            return default;
        }

        return new ImeFocusState(true, slot.IsPassword, slot.IsReadOnly, slot.Buffer.HasMarkedText);
    }

    /// <summary>
    /// Computes the view-local logical rectangle of the active IME marked text (or caret) clamped
    /// to the focused <c>&lt;TextInput&gt;</c>'s inner visible clip bounds (0 B GC).
    /// </summary>
    public bool TryGetImeCaretRect(
        ComponentHost host,
        out float x,
        out float y,
        out float width,
        out float height)
    {
        ArgumentNullException.ThrowIfNull(host);
        TextInputStateTable.TextInputSlot? slot = TryGetFocusedTextInputSlot(host);
        if (slot is null)
        {
            x = y = width = height = 0f;
            return false;
        }

        int startByte = slot.Buffer.HasMarkedText ? slot.Buffer.MarkedStartByte : slot.Buffer.CaretByteIndex;
        int endByte = slot.Buffer.HasMarkedText ? slot.Buffer.MarkedEndByte : startByte;
        float minX = slot.InnerLeftX;
        float maxX = slot.InnerLeftX + MathF.Max(0f, slot.InnerWidth);

        if (slot.IsMultiline)
        {
            MultilineCaretMetrics caret = TextInputStateTable.MeasureMultilineCaret(slot, endByte, host.TextMetrics);
            float minY = slot.InnerTopY;
            float maxY = slot.InnerTopY + MathF.Max(0f, slot.InnerHeight);
            x = Math.Clamp(slot.InnerLeftX + caret.X, minX, maxX);
            y = Math.Clamp(slot.InnerTopY + caret.Y - slot.Buffer.VerticalScrollY, minY, maxY);
            width = 1.5f;
            height = caret.LineHeight > 0f ? caret.LineHeight : (slot.LineHeight > 0f ? slot.LineHeight : slot.FontSize * 1.35f);
            return true;
        }

        float startLocalX = TextInputStateTable.MeasureCaretX(slot, startByte, host.TextMetrics) - slot.Buffer.HorizontalScrollX;
        float endLocalX = TextInputStateTable.MeasureCaretX(slot, endByte, host.TextMetrics) - slot.Buffer.HorizontalScrollX;

        float clampedStart = Math.Clamp(slot.InnerLeftX + startLocalX, minX, maxX);
        float clampedEnd = Math.Clamp(slot.InnerLeftX + endLocalX, clampedStart, maxX);

        x = clampedStart;
        y = slot.InnerTopY;
        width = MathF.Max(1.5f, clampedEnd - clampedStart);
        height = slot.InnerHeight > 0f ? slot.InnerHeight : (slot.LineHeight > 0f ? slot.LineHeight : slot.FontSize * 1.35f);
        return true;
    }

    /// <summary>Returns the current selection as a UTF-16 <c>(location, length)</c> range for OS IME queries (0 B GC).</summary>
    public bool TryGetImeSelectionUtf16(ComponentHost host, out int locationUtf16, out int lengthUtf16)
    {
        ArgumentNullException.ThrowIfNull(host);
        TextInputStateTable.TextInputSlot? slot = TryGetFocusedTextInputSlot(host);
        if (slot is null || slot.IsPassword)
        {
            locationUtf16 = 0;
            lengthUtf16 = 0;
            return false;
        }

        ReadOnlySpan<byte> utf8 = slot.Buffer.Utf8Span;
        int startByte = slot.Buffer.HasMarkedText
            ? slot.Buffer.MarkedStartByte + slot.Buffer.MarkedSelectedOffsetByte
            : slot.Buffer.SelectionStart;
        int endByte = slot.Buffer.HasMarkedText
            ? startByte + slot.Buffer.MarkedSelectedLengthByte
            : slot.Buffer.SelectionEnd;
        int start = TextInputBuffer.Utf8ByteToUtf16Index(utf8, startByte);
        int end = TextInputBuffer.Utf8ByteToUtf16Index(utf8, endByte);
        locationUtf16 = start;
        lengthUtf16 = Math.Max(0, end - start);
        return true;
    }

    /// <summary>Returns the active IME marked text range in UTF-16 code units, or <c>false</c> when inactive (0 B GC).</summary>
    public bool TryGetImeMarkedRangeUtf16(ComponentHost host, out int locationUtf16, out int lengthUtf16)
    {
        ArgumentNullException.ThrowIfNull(host);
        TextInputStateTable.TextInputSlot? slot = TryGetFocusedTextInputSlot(host);
        if (slot is null || slot.IsPassword || !slot.Buffer.HasMarkedText)
        {
            locationUtf16 = 0;
            lengthUtf16 = 0;
            return false;
        }

        ReadOnlySpan<byte> utf8 = slot.Buffer.Utf8Span;
        int start = TextInputBuffer.Utf8ByteToUtf16Index(utf8, slot.Buffer.MarkedStartByte);
        int end = TextInputBuffer.Utf8ByteToUtf16Index(utf8, slot.Buffer.MarkedEndByte);
        locationUtf16 = start;
        lengthUtf16 = Math.Max(0, end - start);
        return true;
    }

    /// <summary>
    /// Copies the UTF-8 substring corresponding to a requested UTF-16 <c>(location, length)</c> range
    /// into <paramref name="destination"/> with 0 B GC.
    /// </summary>
    public bool TryCopyImeSubstringUtf8(
        ComponentHost host,
        int locationUtf16,
        int lengthUtf16,
        Span<byte> destination,
        out int bytesWritten,
        out int actualLocationUtf16,
        out int actualLengthUtf16)
    {
        ArgumentNullException.ThrowIfNull(host);
        bytesWritten = 0;
        actualLocationUtf16 = 0;
        actualLengthUtf16 = 0;

        TextInputStateTable.TextInputSlot? slot = TryGetFocusedTextInputSlot(host);
        if (slot is null || slot.IsPassword || locationUtf16 < 0 || lengthUtf16 <= 0)
        {
            return false;
        }

        ReadOnlySpan<byte> utf8 = slot.Buffer.Utf8Span;
        int totalUtf16 = slot.Buffer.GetUtf16Length();
        if (locationUtf16 >= totalUtf16)
        {
            return false;
        }

        int requestedEndUtf16 = SaturatingAddNonNegative(locationUtf16, lengthUtf16);
        int clampedEndUtf16 = Math.Min(totalUtf16, requestedEndUtf16);
        int startByte = TextInputBuffer.Utf16IndexToUtf8Byte(utf8, locationUtf16);
        int endByte = TextInputBuffer.Utf16IndexToUtf8Byte(utf8, clampedEndUtf16);
        if (endByte - startByte > destination.Length)
        {
            int cappedEnd = startByte + destination.Length;
            while (cappedEnd > startByte && cappedEnd < utf8.Length && (utf8[cappedEnd] & 0xC0) == 0x80)
            {
                cappedEnd--;
            }

            endByte = cappedEnd;
        }

        int byteLen = endByte - startByte;
        if (byteLen <= 0 || byteLen > destination.Length)
        {
            return false;
        }

        utf8.Slice(startByte, byteLen).CopyTo(destination);
        bytesWritten = byteLen;
        actualLocationUtf16 = TextInputBuffer.Utf8ByteToUtf16Index(utf8, startByte);
        actualLengthUtf16 = TextInputBuffer.Utf8ByteToUtf16Index(utf8, endByte) - actualLocationUtf16;
        return true;
    }

    /// <summary>
    /// Updates IME preedit marked text on the focused <c>&lt;TextInput&gt;</c> with 0 B GC.
    /// Does not dispatch <see cref="UiEventKind.Input"/> until commit/unmark.
    /// </summary>
    public bool HandleImeSetMarkedText(
        ComponentHost host,
        ReadOnlySpan<byte> utf8,
        int selectedLocationUtf16,
        int selectedLengthUtf16,
        int replaceLocationUtf16 = -1,
        int replaceLengthUtf16 = 0)
    {
        ArgumentNullException.ThrowIfNull(host);
        TextInputStateTable.TextInputSlot? slot = TryGetFocusedTextInputSlot(host);
        if (slot is null)
        {
            // Custom AcceptsTextInput editors do not track an uncommitted marked range
            // (GetFocusedImeState reports hasMarkedText: false), so never forward preedit
            // updates as committed text; final text arrives via HandleImeCommitText.
            return false;
        }

        if (slot.IsReadOnly || slot.IsPassword)
        {
            return false;
        }

        int replaceStartByte = -1;
        int replaceLengthByte = 0;
        if (replaceLocationUtf16 >= 0)
        {
            ReadOnlySpan<byte> cur = slot.Buffer.Utf8Span;
            replaceStartByte = TextInputBuffer.Utf16IndexToUtf8Byte(cur, replaceLocationUtf16);
            int replaceEndUtf16 = SaturatingAddNonNegative(replaceLocationUtf16, replaceLengthUtf16);
            int replaceEndByte = TextInputBuffer.Utf16IndexToUtf8Byte(cur, replaceEndUtf16);
            replaceLengthByte = Math.Max(0, replaceEndByte - replaceStartByte);
        }

        int safeSelLoc = Math.Max(0, selectedLocationUtf16);
        int selStartByte = TextInputBuffer.Utf16IndexToUtf8Byte(utf8, safeSelLoc);
        int selEndByte = TextInputBuffer.Utf16IndexToUtf8Byte(utf8, SaturatingAddNonNegative(safeSelLoc, selectedLengthUtf16));

        bool changed = slot.Buffer.SetMarkedTextUtf8(
            utf8,
            selStartByte,
            Math.Max(0, selEndByte - selStartByte),
            replaceStartByte,
            replaceLengthByte);
        if (changed)
        {
            TextInputStateTable.EnsureCaretVisible(slot, host.TextMetrics);
            host.MarkComponentDirty(slot.OwnerId);
        }

        return changed;
    }

    /// <summary>
    /// Commits final IME text into the focused <c>&lt;TextInput&gt;</c> (honoring explicit UTF-16
    /// <paramref name="replaceLocationUtf16"/> for press-and-hold accents) and dispatches <see cref="UiEventKind.Input"/>.
    /// </summary>
    public bool HandleImeCommitText(
        ComponentHost host,
        ReadOnlySpan<byte> utf8,
        int replaceLocationUtf16 = -1,
        int replaceLengthUtf16 = 0)
    {
        ArgumentNullException.ThrowIfNull(host);
        TextInputStateTable.TextInputSlot? slot = TryGetFocusedTextInputSlot(host);
        if (slot is null)
        {
            if (!utf8.IsEmpty &&
                _snapshot.FocusedComponentId != 0 &&
                _snapshot.FocusedStableKey != 0 &&
                host.TryGetComponent(new ComponentId(_snapshot.FocusedComponentId), out RaviaComponent? comp) &&
                comp.AcceptsTextInput(_snapshot.FocusedStableKey))
            {
                return comp.HandleTextInput(_snapshot.FocusedStableKey, utf8);
            }

            return false;
        }

        if (slot.IsReadOnly || slot.IsPassword)
        {
            return false;
        }

        int replaceStartByte = -1;
        int replaceLengthByte = 0;
        if (replaceLocationUtf16 >= 0)
        {
            ReadOnlySpan<byte> cur = slot.Buffer.Utf8Span;
            replaceStartByte = TextInputBuffer.Utf16IndexToUtf8Byte(cur, replaceLocationUtf16);
            int replaceEndUtf16 = SaturatingAddNonNegative(replaceLocationUtf16, replaceLengthUtf16);
            int replaceEndByte = TextInputBuffer.Utf16IndexToUtf8Byte(cur, replaceEndUtf16);
            replaceLengthByte = Math.Max(0, replaceEndByte - replaceStartByte);
        }

        if (!slot.Buffer.CommitMarkedTextUtf8(utf8, replaceStartByte, replaceLengthByte))
        {
            return false;
        }

        TextInputStateTable.EnsureCaretVisible(slot, host.TextMetrics);
        host.MarkComponentDirty(slot.OwnerId);
        DispatchTextInputEvent(host, slot, UiEventKind.Input, KeyCode.Unknown, KeyModifiers.None);
        return true;
    }

    /// <summary>Commits the active marked preedit text in-place and dispatches <see cref="UiEventKind.Input"/>.</summary>
    public bool HandleImeUnmarkText(ComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        TextInputStateTable.TextInputSlot? slot = TryGetFocusedTextInputSlot(host);
        if (slot is null || !slot.Buffer.UnmarkText())
        {
            return false;
        }

        TextInputStateTable.EnsureCaretVisible(slot, host.TextMetrics);
        host.MarkComponentDirty(slot.OwnerId);
        DispatchTextInputEvent(host, slot, UiEventKind.Input, KeyCode.Unknown, KeyModifiers.None);
        return true;
    }

    /// <summary>Cancels active IME composition, deleting uncommitted preedit bytes without firing <see cref="UiEventKind.Input"/>.</summary>
    public bool HandleImeCancelComposition(ComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        TextInputStateTable.TextInputSlot? slot = TryGetFocusedTextInputSlot(host);
        if (slot is null || !slot.Buffer.CancelMarkedText())
        {
            return false;
        }

        TextInputStateTable.EnsureCaretVisible(slot, host.TextMetrics);
        host.MarkComponentDirty(slot.OwnerId);
        _onDiscardIme?.Invoke();
        return true;
    }

    private bool TryCancelImeOnEscape(ComponentHost host)
    {
        TextInputStateTable.TextInputSlot? slot = TryGetFocusedTextInputSlot(host);
        if (slot is null || !slot.Buffer.HasMarkedText)
        {
            return false;
        }

        return HandleImeCancelComposition(host);
    }

    private void CommitActiveImeForSlot(ComponentHost host, TextInputStateTable.TextInputSlot? slot)
    {
        if (slot is null || !slot.Buffer.HasMarkedText)
        {
            return;
        }

        if (slot.Buffer.UnmarkText())
        {
            TextInputStateTable.EnsureCaretVisible(slot, host.TextMetrics);
            host.MarkComponentDirty(slot.OwnerId);
            DispatchTextInputEvent(host, slot, UiEventKind.Input, KeyCode.Unknown, KeyModifiers.None);
        }

        _onDiscardIme?.Invoke();
    }

    private TextInputStateTable.TextInputSlot? TryGetFocusedTextInputSlot(ComponentHost host)
    {
        if (_snapshot.FocusedComponentId == 0 || _snapshot.FocusedStableKey == 0)
        {
            return null;
        }

        return host.TextInputStates.TryGetSlot(_snapshot.FocusedComponentId, _snapshot.FocusedStableKey);
    }

    private static int SaturatingAddNonNegative(int location, int length) =>
        (int)Math.Min(int.MaxValue, (long)Math.Max(0, location) + Math.Max(0, length));
}
