namespace Ravia;

public abstract partial class RaviaComponent
{
    internal IComponentHost? OwningHost => _host;

    /// <summary>Returns <c>true</c> when the <c>&lt;TextInput&gt;</c> or <c>&lt;TextArea&gt;</c> identified by <paramref name="inputKey"/> can Undo (0 B GC).</summary>
    protected bool CanUndoInput(uint inputKey) =>
        _host is not null && _id.IsValid && inputKey != 0 &&
        _host.TextInputStates.CanUndo(_id.Value, inputKey);

    /// <summary>Returns <c>true</c> when the <c>&lt;TextInput&gt;</c> or <c>&lt;TextArea&gt;</c> identified by <paramref name="inputKey"/> can Redo (0 B GC).</summary>
    protected bool CanRedoInput(uint inputKey) =>
        _host is not null && _id.IsValid && inputKey != 0 &&
        _host.TextInputStates.CanRedo(_id.Value, inputKey);

    /// <summary>Undoes the last edit on the <c>&lt;TextInput&gt;</c> or <c>&lt;TextArea&gt;</c> identified by <paramref name="inputKey"/> (0 B steady-state GC).</summary>
    protected bool TryUndoInput(uint inputKey) =>
        _host is not null && _id.IsValid && inputKey != 0 &&
        _host.TextInputStates.TryUndo(_id, inputKey, _host);

    /// <summary>Re-applies the last undone edit on the <c>&lt;TextInput&gt;</c> or <c>&lt;TextArea&gt;</c> identified by <paramref name="inputKey"/> (0 B steady-state GC).</summary>
    protected bool TryRedoInput(uint inputKey) =>
        _host is not null && _id.IsValid && inputKey != 0 &&
        _host.TextInputStates.TryRedo(_id, inputKey, _host);

    /// <summary>Pastes <paramref name="utf8"/> as a discrete Undoable step into the <c>&lt;TextInput&gt;</c> or <c>&lt;TextArea&gt;</c> identified by <paramref name="inputKey"/> (0 B steady-state GC).</summary>
    protected bool TryPasteInputUtf8(uint inputKey, ReadOnlySpan<byte> utf8) =>
        _host is not null && _id.IsValid && inputKey != 0 &&
        _host.TextInputStates.TryPasteUtf8(_id, inputKey, utf8, _host);

    /// <summary>Steps the caret left (<c>&lt; 0</c>) or right (<c>&gt; 0</c>) by one UAX #29 grapheme cluster or Unicode word on <paramref name="inputKey"/> (0 B GC).</summary>
    protected bool TryMoveInputCaret(uint inputKey, int direction, bool word = false, bool extendSelection = false) =>
        _host is not null && _id.IsValid && inputKey != 0 &&
        _host.TextInputStates.TryMoveCaret(_id, inputKey, direction, word, extendSelection, _host);

    /// <summary>Reads live byte and UAX #29 grapheme caret metrics for <paramref name="inputKey"/> (0 B GC).</summary>
    protected bool TryGetInputCaretInfo(
        uint inputKey,
        out int lengthBytes,
        out int caretByteIndex,
        out int graphemeCount,
        out int caretGraphemeIndex)
    {
        if (_host is not null && _id.IsValid && inputKey != 0)
        {
            return _host.TextInputStates.TryGetCaretInfo(
                _id.Value,
                inputKey,
                out lengthBytes,
                out caretByteIndex,
                out graphemeCount,
                out caretGraphemeIndex);
        }

        lengthBytes = 0;
        caretByteIndex = 0;
        graphemeCount = 0;
        caretGraphemeIndex = 0;
        return false;
    }
}
