namespace Ravia;

public sealed partial class TextInputStateTable
{
    /// <summary>Returns <c>true</c> when the editing buffer for (<paramref name="componentId"/>, <paramref name="key"/>) has at least one Undo step (0 B GC).</summary>
    public bool CanUndo(uint componentId, uint key)
    {
        TextInputSlot? slot = FindByStableOrUserKey(componentId, key);
        return slot is { IsReadOnly: false } && (slot.Buffer.CanUndo || slot.Buffer.HasMarkedText);
    }

    /// <summary>Returns <c>true</c> when the editing buffer for (<paramref name="componentId"/>, <paramref name="key"/>) has at least one Redo step (0 B GC).</summary>
    public bool CanRedo(uint componentId, uint key)
    {
        TextInputSlot? slot = FindByStableOrUserKey(componentId, key);
        return slot is { IsReadOnly: false } && slot.Buffer.CanRedo;
    }

    /// <summary>
    /// Programmatically triggers <see cref="TextInputBuffer.Undo"/> on (<paramref name="ownerId"/>, <paramref name="key"/>),
    /// scrolling the restored caret into view and dispatching <see cref="UiEventKind.Input"/> so <c>@bind-Value</c> stays synchronized (0 B steady-state GC).
    /// </summary>
    public bool TryUndo(ComponentId ownerId, uint key, IComponentHost? host)
    {
        TextInputSlot? slot = FindByStableOrUserKey(ownerId.Value, key);
        if (slot is null || slot.IsReadOnly)
        {
            return false;
        }

        if (slot.Buffer.HasMarkedText)
        {
            _ = slot.Buffer.UnmarkText();
            _onExternalImeReset?.Invoke();
        }

        if (!slot.Buffer.Undo())
        {
            return false;
        }

        NotifyProgrammaticBufferEdit(slot, host);
        return true;
    }

    /// <summary>
    /// Programmatically triggers <see cref="TextInputBuffer.Redo"/> on (<paramref name="ownerId"/>, <paramref name="key"/>),
    /// scrolling the restored caret into view and dispatching <see cref="UiEventKind.Input"/> so <c>@bind-Value</c> stays synchronized (0 B steady-state GC).
    /// </summary>
    public bool TryRedo(ComponentId ownerId, uint key, IComponentHost? host)
    {
        TextInputSlot? slot = FindByStableOrUserKey(ownerId.Value, key);
        if (slot is null || slot.IsReadOnly)
        {
            return false;
        }

        if (slot.Buffer.HasMarkedText)
        {
            _ = slot.Buffer.UnmarkText();
            _onExternalImeReset?.Invoke();
        }

        if (!slot.Buffer.Redo())
        {
            return false;
        }

        NotifyProgrammaticBufferEdit(slot, host);
        return true;
    }

    /// <summary>
    /// Programmatically inserts <paramref name="utf8"/> as a discrete Undoable paste step on (<paramref name="ownerId"/>, <paramref name="key"/>),
    /// clamping to <see cref="TextInputBuffer.MaxLengthBytes"/> on a UAX #29 grapheme boundary and dispatching <see cref="UiEventKind.Input"/> (0 B steady-state GC).
    /// </summary>
    public bool TryPasteUtf8(ComponentId ownerId, uint key, ReadOnlySpan<byte> utf8, IComponentHost? host)
    {
        TextInputSlot? slot = FindByStableOrUserKey(ownerId.Value, key);
        if (slot is null || slot.IsReadOnly)
        {
            return false;
        }

        if (slot.Buffer.HasMarkedText)
        {
            _ = slot.Buffer.UnmarkText();
            _onExternalImeReset?.Invoke();
        }

        if (!slot.Buffer.InsertPasteUtf8(utf8))
        {
            return false;
        }

        NotifyProgrammaticBufferEdit(slot, host);
        return true;
    }

    /// <summary>
    /// Moves the caret one UAX #29 extended grapheme cluster (or Unicode word when <paramref name="word"/> is <c>true</c>)
    /// left (<c>direction &lt; 0</c>) or right (<c>direction &gt; 0</c>) on (<paramref name="ownerId"/>, <paramref name="key"/>) (0 B GC).
    /// </summary>
    public bool TryMoveCaret(
        ComponentId ownerId,
        uint key,
        int direction,
        bool word,
        bool extendSelection,
        IComponentHost? host)
    {
        if (direction == 0)
        {
            return false;
        }

        TextInputSlot? slot = FindByStableOrUserKey(ownerId.Value, key);
        if (slot is null)
        {
            return false;
        }

        if (slot.Buffer.HasMarkedText)
        {
            _ = slot.Buffer.UnmarkText();
            _onExternalImeReset?.Invoke();
        }

        bool moved = direction < 0
            ? slot.Buffer.MoveLeft(extendSelection, word)
            : slot.Buffer.MoveRight(extendSelection, word);
        slot.Buffer.ResetPreferredCaretX();
        if (moved)
        {
            EnsureCaretVisible(slot, host?.TextMetrics);
            host?.MarkComponentDirty(slot.OwnerId);
        }

        return moved;
    }

    /// <summary>
    /// Reads live byte and UAX #29 extended grapheme cluster caret metrics for (<paramref name="componentId"/>, <paramref name="key"/>) with 0 B GC.
    /// </summary>
    public bool TryGetCaretInfo(
        uint componentId,
        uint key,
        out int lengthBytes,
        out int caretByteIndex,
        out int graphemeCount,
        out int caretGraphemeIndex)
    {
        TextInputSlot? slot = FindByStableOrUserKey(componentId, key);
        if (slot is null)
        {
            lengthBytes = 0;
            caretByteIndex = 0;
            graphemeCount = 0;
            caretGraphemeIndex = 0;
            return false;
        }

        lengthBytes = slot.Buffer.LengthBytes;
        caretByteIndex = slot.Buffer.CaretByteIndex;
        graphemeCount = slot.Buffer.CountGraphemesUpTo(lengthBytes);
        caretGraphemeIndex = slot.Buffer.CountGraphemesUpTo(caretByteIndex);
        return true;
    }

    private static void NotifyProgrammaticBufferEdit(TextInputSlot slot, IComponentHost? host)
    {
        EnsureCaretVisible(slot, host?.TextMetrics);
        host?.MarkComponentDirty(slot.OwnerId);
        if (host is ComponentHost concreteHost && slot.EventSlotId != 0)
        {
            _ = concreteHost.DispatchEvent(
                slot.OwnerId,
                slot.EventSlotId,
                new UiEvent(
                    UiEventKind.Input,
                    nodeIndex: slot.ContainerNodeIndex,
                    stableKey: slot.StableKey));
        }
    }
}
