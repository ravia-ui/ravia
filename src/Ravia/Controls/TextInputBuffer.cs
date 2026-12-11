using System.Runtime.InteropServices;
using System.Text;
using System.Text.Unicode;

namespace Ravia;

/// <summary>
/// Reusable zero-GC UTF-8 editing buffer supporting UAX #29 extended grapheme cluster caret motion,
/// selection, Unicode word navigation, bounded Undo/Redo history, password masking (<c>·</c> U+00B7),
/// and controlled external value sync.
/// </summary>
public sealed partial class TextInputBuffer
{
    private const int InitialCapacity = 256;

    /// <summary>UTF-8 bytes of the portable password mask glyph (<c>·</c> U+00B7, present in RaviaFallback).</summary>
    public static ReadOnlySpan<byte> PasswordMaskGlyphUtf8 => "\u00B7"u8;

    private byte[] _bytes = new byte[InitialCapacity];
    private int _length;
    private int _caret;
    private int _selectionAnchor;
    private uint _textRevision = 1;
    private string? _lastExternalValue;
    private bool _hasExternalValue;

    /// <summary>Monotonic non-zero revision bumped whenever UTF-8 text bytes mutate.</summary>
    public uint TextRevision => _textRevision;

    /// <summary>Current UTF-8 byte length.</summary>
    public int LengthBytes => _length;

    /// <summary>Current caret position as a valid UTF-8 scalar boundary byte offset (<c>0..LengthBytes</c>).</summary>
    public int CaretByteIndex => _caret;

    /// <summary>Selection anchor byte offset (<c>== CaretByteIndex</c> when no selection is active).</summary>
    public int SelectionAnchorByteIndex => _selectionAnchor;

    /// <summary>True when a non-empty text selection is active.</summary>
    public bool HasSelection => _caret != _selectionAnchor;

    /// <summary>Start byte offset of the active selection (or caret when empty).</summary>
    public int SelectionStart => Math.Min(_caret, _selectionAnchor);

    /// <summary>End byte offset of the active selection (or caret when empty).</summary>
    public int SelectionEnd => Math.Max(_caret, _selectionAnchor);

    /// <summary>Current horizontal scroll offset (in logical points) keeping the caret visible.</summary>
    public float HorizontalScrollX { get; set; }

    /// <summary>True when the buffer was edited since gaining keyboard focus.</summary>
    public bool IsDirtySinceFocus { get; set; }

    /// <summary>Current UTF-8 byte span (valid until the next mutation).</summary>
    public ReadOnlySpan<byte> Utf8Span => _bytes.AsSpan(0, _length);

    /// <summary>Currently selected UTF-8 byte span.</summary>
    public ReadOnlySpan<byte> SelectedUtf8Span =>
        HasSelection ? _bytes.AsSpan(SelectionStart, SelectionEnd - SelectionStart) : ReadOnlySpan<byte>.Empty;

    /// <summary>Decodes the current buffer contents into a managed <see cref="string"/>.</summary>
    public string GetString() => _length == 0 ? string.Empty : Encoding.UTF8.GetString(_bytes, 0, _length);

    /// <summary>
    /// Synchronizes external controlled <paramref name="value"/> into this buffer only when the caller
    /// explicitly changed <paramref name="value"/> since the previous sync (0 B GC when unchanged).
    /// Returns <c>true</c> if a programmatic value change interrupted an active IME composition.
    /// </summary>
    public bool SyncExternalValue(string? value)
    {
        if (_hasExternalValue)
        {
            if (ReferenceEquals(value, _lastExternalValue))
            {
                return false;
            }

            if (value is not null && _lastExternalValue is not null &&
                string.Equals(value, _lastExternalValue, StringComparison.Ordinal))
            {
                _lastExternalValue = value;
                return false;
            }
        }

        bool interruptedIme = HasMarkedText;
        _hasExternalValue = true;
        _lastExternalValue = value;

        // Check if current UTF-8 buffer (or committed non-marked portion while composing) already matches `value`
        // BEFORE clearing (prevents empty-string echo-back from wiping an active IME composition).
        string normalized = value ?? string.Empty;
        if (HasMarkedText && Utf8WithoutMarkedEqualsString(normalized))
        {
            return false;
        }

        if (normalized.Length == 0)
        {
            if (!HasMarkedText && _length == 0)
            {
                return false;
            }

            ClearCore();
            ClearHistory();
            return interruptedIme;
        }

        if (!HasMarkedText && NormalizedUtf8EqualsString(Utf8Span, normalized))
        {
            return false;
        }

        ClearMarkedStateCore();
        int byteCount = Encoding.UTF8.GetByteCount(normalized);
        EnsureCapacity(byteCount);
        int written = Encoding.UTF8.GetBytes(normalized, _bytes);
        _length = SanitizeForLineModeInPlace(_bytes.AsSpan(0, written));
        _caret = Math.Min(_caret, _length);
        _caret = Utf8TextSegmentation.ClampToGraphemeBoundary(_bytes.AsSpan(0, _length), _caret);
        _selectionAnchor = _caret;
        HorizontalScrollX = 0f;
        PreferredCaretX = -1f;
        ClearHistory();
        BumpTextRevision();
        return interruptedIme;
    }

    /// <summary>Replaces buffer contents with sanitized UTF-8 bytes (0 B GC in steady state).</summary>
    public void SetUtf8(ReadOnlySpan<byte> utf8)
    {
        _hasExternalValue = false;
        _lastExternalValue = null;
        if (utf8.IsEmpty)
        {
            ClearCore();
            ClearHistory();
            return;
        }

        if (!Utf8.IsValid(utf8))
        {
            return;
        }

        int normalizedLen = CountNormalizedUtf8Length(utf8);
        bool unchanged = !HasMarkedText && _length == normalizedLen && NormalizedUtf8EqualsCurrent(utf8);
        ClearMarkedStateCore();
        EnsureCapacity(normalizedLen);
        _length = CopyNormalizedUtf8(utf8, _bytes.AsSpan(0, normalizedLen));
        _caret = _length;
        _selectionAnchor = _length;
        HorizontalScrollX = 0f;
        VerticalScrollY = 0f;
        PreferredCaretX = -1f;
        ClearHistory();
        if (!unchanged)
        {
            BumpTextRevision();
        }
    }

    /// <summary>
    /// Synchronizes buffer contents from an external UTF-8 span with zero managed heap allocations,
    /// returning <c>true</c> when an active IME composition was interrupted.
    /// </summary>
    public bool SyncExternalUtf8(ReadOnlySpan<byte> utf8)
    {
        _hasExternalValue = false;
        _lastExternalValue = null;

        if (utf8.IsEmpty)
        {
            if (!HasMarkedText && _length == 0)
            {
                return false;
            }

            bool interruptedEmpty = HasMarkedText;
            ClearCore();
            ClearHistory();
            return interruptedEmpty;
        }

        if (!Utf8.IsValid(utf8))
        {
            return false;
        }

        int normalizedLen = CountNormalizedUtf8Length(utf8);
        if (!HasMarkedText && _length == normalizedLen && NormalizedUtf8EqualsCurrent(utf8))
        {
            return false;
        }

        bool interrupted = HasMarkedText;
        ClearMarkedStateCore();
        EnsureCapacity(normalizedLen);
        _length = CopyNormalizedUtf8(utf8, _bytes.AsSpan(0, normalizedLen));
        _caret = Math.Min(_caret, _length);
        _caret = Utf8TextSegmentation.ClampToGraphemeBoundary(_bytes.AsSpan(0, _length), _caret);
        _selectionAnchor = _caret;
        HorizontalScrollX = 0f;
        VerticalScrollY = 0f;
        PreferredCaretX = -1f;
        ClearHistory();
        BumpTextRevision();
        return interrupted;
    }

    /// <summary>
    /// Replaces buffer contents and UTF-16 selection from a pooled native mobile overlay edit with 0 B GC,
    /// returning <c>true</c> if text bytes or selection changed.
    /// </summary>
    public bool ApplyNativeOverlayUtf8(ReadOnlySpan<byte> utf8, int selectionStartUtf16, int selectionLengthUtf16)
    {
        if (!utf8.IsEmpty && !Utf8.IsValid(utf8))
        {
            return false;
        }

        int clampedRawLen = ClampRawToNormalizedMaxBytes(utf8, _maxLengthBytes, out int sanitizedLen);
        bool textChanged = ApplyNativeOverlayUtf8WithDiffAndUndo(utf8, clampedRawLen, sanitizedLen, out bool recordedUndo);

        int clampedStartUtf16 = Math.Max(0, selectionStartUtf16);
        int clampedEndUtf16 = clampedStartUtf16 + Math.Max(0, selectionLengthUtf16);
        ReadOnlySpan<byte> span = Utf8Span;
        int startByte = Utf8TextSegmentation.ClampToGraphemeBoundary(span, Utf16IndexToUtf8Byte(span, clampedStartUtf16));
        int endByte = Utf8TextSegmentation.ClampToGraphemeBoundary(span, Utf16IndexToUtf8Byte(span, clampedEndUtf16));
        bool selectionChanged = _selectionAnchor != startByte || _caret != endByte;
        _selectionAnchor = startByte;
        _caret = endByte;

        if (textChanged)
        {
            if (recordedUndo)
            {
                UpdateTopUndoAfterSelection(_caret, _selectionAnchor);
            }

            _hasExternalValue = false;
            _lastExternalValue = null;
            IsDirtySinceFocus = true;
        }
        else if (selectionChanged)
        {
            BreakUndoCoalescing();
        }

        return textChanged || selectionChanged;
    }

    /// <summary>Clears all text, selection, and horizontal scroll state with 0 B GC.</summary>
    public void Clear()
    {
        ClearCore();
        ClearHistory();
        _hasExternalValue = false;
        _lastExternalValue = null;
    }

    private void ClearCore()
    {
        bool hadContent = _length > 0 || HasMarkedText;
        _length = 0;
        _caret = 0;
        _selectionAnchor = 0;
        HorizontalScrollX = 0f;
        VerticalScrollY = 0f;
        PreferredCaretX = -1f;
        ClearMarkedStateCore();
        DiscardPreImeBaseline();
        if (hadContent)
        {
            BumpTextRevision();
        }
    }

    private void BumpTextRevision()
    {
        unchecked
        {
            _textRevision++;
            if (_textRevision == 0)
            {
                _textRevision = 1;
            }
        }
    }

    private bool SanitizedUtf8EqualsCurrent(ReadOnlySpan<byte> utf8)
    {
        int idx = 0;
        for (int i = 0; i < utf8.Length; i++)
        {
            byte b = utf8[i];
            if (b == (byte)'\r' || b == (byte)'\n')
            {
                continue;
            }

            if (idx >= _length || _bytes[idx] != b)
            {
                return false;
            }

            idx++;
        }

        return idx == _length;
    }

    /// <summary>Inserts valid UTF-8 bytes at the caret, replacing any active selection.</summary>
    public bool InsertUtf8(ReadOnlySpan<byte> utf8) => InsertUtf8Core(utf8, allowCoalescing: true);

    private unsafe bool InsertUtf8Core(ReadOnlySpan<byte> utf8, bool allowCoalescing)
    {
        if (utf8.IsEmpty || !Utf8.IsValid(utf8))
        {
            return false;
        }

        if (_markedLengthByte > 0)
        {
            _ = UnmarkText();
        }

        int selStart = SelectionStart;
        int selLen = SelectionEnd - selStart;
        int remainingBytes = _length - selLen;
        int availableBytes = Math.Max(0, _maxLengthBytes - remainingBytes);
        int clampedRawLen = ClampRawToNormalizedMaxBytes(utf8, availableBytes, out int sanitizedLen);
        if (sanitizedLen == 0)
        {
            return false;
        }

        int beforeCaret = _caret;
        int beforeAnchor = _selectionAnchor;

        if (selLen == 0)
        {
            int insertAt = _caret;
            int newLen = _length + sanitizedLen;
            EnsureCapacity(newLen);

            int tailLen = _length - insertAt;
            if (tailLen > 0)
            {
                _bytes.AsSpan(insertAt, tailLen).CopyTo(_bytes.AsSpan(insertAt + sanitizedLen, tailLen));
            }

            _ = CopyNormalizedUtf8(utf8[..clampedRawLen], _bytes.AsSpan(insertAt, sanitizedLen));
            _length = newLen;
            _caret = insertAt + sanitizedLen;
            _selectionAnchor = _caret;

            ReadOnlySpan<byte> insertedSlice = _bytes.AsSpan(insertAt, sanitizedLen);
            bool singleCluster = allowCoalescing && !ContainsNewline(insertedSlice) &&
                Utf8TextSegmentation.CountGraphemes(insertedSlice) == 1;
            _ = RecordUndoDelta(
                insertAt,
                ReadOnlySpan<byte>.Empty,
                insertedSlice,
                beforeCaret,
                beforeAnchor,
                _caret,
                _selectionAnchor,
                singleCluster ? UndoEditKind.TypingInsert : UndoEditKind.Other,
                allowCoalescing: singleCluster);
        }
        else
        {
            const int StackRemovedCap = 512;
            byte* unmanagedRemoved = null;
            try
            {
                Span<byte> savedRemoved = selLen <= StackRemovedCap
                    ? stackalloc byte[selLen]
                    : new Span<byte>(unmanagedRemoved = (byte*)NativeMemory.Alloc((nuint)selLen), selLen);

                _bytes.AsSpan(selStart, selLen).CopyTo(savedRemoved);
                DeleteSelectionCore();

                int newLen = _length + sanitizedLen;
                EnsureCapacity(newLen);
                int tailLen = _length - selStart;
                if (tailLen > 0)
                {
                    _bytes.AsSpan(selStart, tailLen).CopyTo(_bytes.AsSpan(selStart + sanitizedLen, tailLen));
                }

                _ = CopyNormalizedUtf8(utf8[..clampedRawLen], _bytes.AsSpan(selStart, sanitizedLen));
                _length = newLen;
                _caret = selStart + sanitizedLen;
                _selectionAnchor = _caret;

                _ = RecordUndoDelta(
                    selStart,
                    savedRemoved,
                    _bytes.AsSpan(selStart, sanitizedLen),
                    beforeCaret,
                    beforeAnchor,
                    _caret,
                    _selectionAnchor,
                    UndoEditKind.Other,
                    allowCoalescing: false);
            }
            finally
            {
                if (unmanagedRemoved != null)
                {
                    NativeMemory.Free(unmanagedRemoved);
                }
            }
        }

        _hasExternalValue = false;
        _lastExternalValue = null;
        IsDirtySinceFocus = true;
        PreferredCaretX = -1f;
        BumpTextRevision();
        return true;
    }

    /// <summary>Deletes the active selection or the UAX #29 extended grapheme cluster (or Unicode word) immediately preceding the caret.</summary>
    public bool DeleteBackward(bool word = false)
    {
        if (_markedLengthByte > 0)
        {
            _ = UnmarkText();
        }

        if (HasSelection)
        {
            return DeleteSelection();
        }

        if (_caret == 0)
        {
            return false;
        }

        int beforeCaret = _caret;
        int beforeAnchor = _selectionAnchor;
        ReadOnlySpan<byte> cur = Utf8Span;
        int start = word
            ? Utf8TextSegmentation.FindPrevWordBoundary(cur, _caret)
            : Utf8TextSegmentation.FindPrevGraphemeBoundary(cur, _caret);
        int count = _caret - start;
        if (count <= 0)
        {
            return false;
        }

        ReadOnlySpan<byte> removed = _bytes.AsSpan(start, count);
        bool canCoalesce = !word && !ContainsNewline(removed);
        _ = RecordUndoDelta(
            start,
            removed,
            ReadOnlySpan<byte>.Empty,
            beforeCaret,
            beforeAnchor,
            start,
            start,
            canCoalesce ? UndoEditKind.DeleteBackward : UndoEditKind.Other,
            allowCoalescing: canCoalesce);

        RemoveRange(start, count);
        _caret = start;
        _selectionAnchor = start;
        _hasExternalValue = false;
        _lastExternalValue = null;
        IsDirtySinceFocus = true;
        PreferredCaretX = -1f;
        BumpTextRevision();
        return true;
    }

    /// <summary>Deletes the active selection or the UAX #29 extended grapheme cluster (or Unicode word) immediately following the caret.</summary>
    public bool DeleteForward(bool word = false)
    {
        if (_markedLengthByte > 0)
        {
            _ = UnmarkText();
        }

        if (HasSelection)
        {
            return DeleteSelection();
        }

        if (_caret >= _length)
        {
            return false;
        }

        int beforeCaret = _caret;
        int beforeAnchor = _selectionAnchor;
        ReadOnlySpan<byte> cur = Utf8Span;
        int end = word
            ? Utf8TextSegmentation.FindNextWordBoundary(cur, _caret)
            : Utf8TextSegmentation.FindNextGraphemeBoundary(cur, _caret);
        int count = end - _caret;
        if (count <= 0)
        {
            return false;
        }

        ReadOnlySpan<byte> removed = _bytes.AsSpan(_caret, count);
        bool canCoalesce = !word && !ContainsNewline(removed);
        _ = RecordUndoDelta(
            _caret,
            removed,
            ReadOnlySpan<byte>.Empty,
            beforeCaret,
            beforeAnchor,
            _caret,
            _caret,
            canCoalesce ? UndoEditKind.DeleteForward : UndoEditKind.Other,
            allowCoalescing: canCoalesce);

        RemoveRange(_caret, count);
        _selectionAnchor = _caret;
        _hasExternalValue = false;
        _lastExternalValue = null;
        IsDirtySinceFocus = true;
        PreferredCaretX = -1f;
        BumpTextRevision();
        return true;
    }

    /// <summary>Deletes the active selection if non-empty.</summary>
    public bool DeleteSelection()
    {
        if (_markedLengthByte > 0)
        {
            _ = UnmarkText();
        }

        if (!HasSelection)
        {
            return false;
        }

        int beforeCaret = _caret;
        int beforeAnchor = _selectionAnchor;
        int start = SelectionStart;
        int count = SelectionEnd - start;
        _ = RecordUndoDelta(
            start,
            _bytes.AsSpan(start, count),
            ReadOnlySpan<byte>.Empty,
            beforeCaret,
            beforeAnchor,
            start,
            start,
            UndoEditKind.Other,
            allowCoalescing: false);

        DeleteSelectionCore();
        _hasExternalValue = false;
        _lastExternalValue = null;
        IsDirtySinceFocus = true;
        PreferredCaretX = -1f;
        BumpTextRevision();
        return true;
    }

    /// <summary>Moves the caret one UAX #29 extended grapheme cluster or Unicode word left, optionally extending the selection.</summary>
    public bool MoveLeft(bool extendSelection, bool word = false)
    {
        if (_markedLengthByte > 0)
        {
            _ = UnmarkText();
        }

        BreakUndoCoalescing();
        int prevCaret = _caret;
        int prevAnchor = _selectionAnchor;

        if (!extendSelection && HasSelection)
        {
            _caret = SelectionStart;
            _selectionAnchor = _caret;
        }
        else
        {
            ReadOnlySpan<byte> cur = Utf8Span;
            _caret = word
                ? Utf8TextSegmentation.FindPrevWordBoundary(cur, _caret)
                : Utf8TextSegmentation.FindPrevGraphemeBoundary(cur, _caret);
            if (!extendSelection)
            {
                _selectionAnchor = _caret;
            }
        }

        return _caret != prevCaret || _selectionAnchor != prevAnchor;
    }

    /// <summary>Moves the caret one UAX #29 extended grapheme cluster or Unicode word right, optionally extending the selection.</summary>
    public bool MoveRight(bool extendSelection, bool word = false)
    {
        if (_markedLengthByte > 0)
        {
            _ = UnmarkText();
        }

        BreakUndoCoalescing();
        int prevCaret = _caret;
        int prevAnchor = _selectionAnchor;

        if (!extendSelection && HasSelection)
        {
            _caret = SelectionEnd;
            _selectionAnchor = _caret;
        }
        else
        {
            ReadOnlySpan<byte> cur = Utf8Span;
            _caret = word
                ? Utf8TextSegmentation.FindNextWordBoundary(cur, _caret)
                : Utf8TextSegmentation.FindNextGraphemeBoundary(cur, _caret);
            if (!extendSelection)
            {
                _selectionAnchor = _caret;
            }
        }

        return _caret != prevCaret || _selectionAnchor != prevAnchor;
    }

    /// <summary>Moves the caret to byte offset <c>0</c>, optionally extending the selection.</summary>
    public bool MoveHome(bool extendSelection) => SetCaret(0, extendSelection);

    /// <summary>Moves the caret to <see cref="LengthBytes"/>, optionally extending the selection.</summary>
    public bool MoveEnd(bool extendSelection) => SetCaret(_length, extendSelection);

    /// <summary>Selects the entire buffer contents.</summary>
    public bool SelectAll()
    {
        if (_markedLengthByte > 0)
        {
            _ = UnmarkText();
        }

        BreakUndoCoalescing();
        if (_length == 0 || (_selectionAnchor == 0 && _caret == _length))
        {
            return false;
        }

        _selectionAnchor = 0;
        _caret = _length;
        return true;
    }

    /// <summary>Selects the contiguous Unicode word (or CJK ideograph, emoji, punctuation, or whitespace run) containing <paramref name="byteIndex"/>.</summary>
    public bool SelectWordAt(int byteIndex)
    {
        if (_markedLengthByte > 0)
        {
            _ = UnmarkText();
        }

        BreakUndoCoalescing();
        if (_length == 0)
        {
            return false;
        }

        Utf8TextSegmentation.FindWordBoundsAt(Utf8Span, byteIndex, out int start, out int end);
        int prevCaret = _caret;
        int prevAnchor = _selectionAnchor;
        _selectionAnchor = start;
        _caret = end;
        return _caret != prevCaret || _selectionAnchor != prevAnchor;
    }

    /// <summary>Sets the caret to a clamped UAX #29 extended grapheme cluster boundary, optionally extending the selection.</summary>
    public bool SetCaret(int byteIndex, bool extendSelection)
    {
        if (_markedLengthByte > 0)
        {
            _ = UnmarkText();
        }

        BreakUndoCoalescing();
        int clamped = Utf8TextSegmentation.ClampToGraphemeBoundary(Utf8Span, Math.Clamp(byteIndex, 0, _length));
        int prevCaret = _caret;
        int prevAnchor = _selectionAnchor;
        _caret = clamped;
        if (!extendSelection)
        {
            _selectionAnchor = clamped;
        }

        return _caret != prevCaret || _selectionAnchor != prevAnchor;
    }

    /// <summary>Counts UTF-8 scalar values in <c>Utf8Span[0..byteIndex]</c> (for password masking caret math).</summary>
    public int CountScalarsUpTo(int byteIndex)
    {
        int limit = Math.Clamp(byteIndex, 0, _length);
        int count = 0;
        for (int i = 0; i < limit; i++)
        {
            if ((_bytes[i] & 0xC0) != 0x80)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Maps a UTF-8 scalar index to its byte offset (for password hit-testing).</summary>
    public int ScalarIndexToByteOffset(int scalarIndex)
    {
        if (scalarIndex <= 0)
        {
            return 0;
        }

        int seen = 0;
        for (int i = 0; i < _length; i++)
        {
            if ((_bytes[i] & 0xC0) != 0x80)
            {
                if (seen == scalarIndex)
                {
                    return i;
                }

                seen++;
            }
        }

        return _length;
    }

    /// <summary>Writes masked password glyphs (<c>·</c> U+00B7, one per UAX #29 extended grapheme cluster) into <paramref name="destination"/>.</summary>
    public int WritePasswordMaskUtf8(Span<byte> destination)
    {
        if (_length == 0 || destination.IsEmpty)
        {
            return 0;
        }

        ReadOnlySpan<byte> mask = PasswordMaskGlyphUtf8;
        int written = 0;
        Utf8TextSegmentation.Utf8GraphemeEnumerator e = Utf8TextSegmentation.EnumerateGraphemes(Utf8Span);
        while (e.MoveNext())
        {
            if (written + mask.Length > destination.Length)
            {
                break;
            }

            mask.CopyTo(destination.Slice(written, mask.Length));
            written += mask.Length;
        }

        return written;
    }

    /// <summary>Returns the exact byte length of the password-masked UTF-8 representation (one <c>·</c> per extended grapheme cluster).</summary>
    public int GetPasswordMaskByteLength() => CountGraphemesUpTo(_length) * PasswordMaskGlyphUtf8.Length;

    private void DeleteSelectionCore()
    {
        if (!HasSelection)
        {
            return;
        }

        int start = SelectionStart;
        int count = SelectionEnd - start;
        RemoveRange(start, count);
        _caret = start;
        _selectionAnchor = start;
    }

    private void RemoveRange(int start, int count)
    {
        if (count <= 0)
        {
            return;
        }

        int tailStart = start + count;
        int tailLen = _length - tailStart;
        if (tailLen > 0)
        {
            _bytes.AsSpan(tailStart, tailLen).CopyTo(_bytes.AsSpan(start, tailLen));
        }

        _length -= count;
    }

    private void EnsureCapacity(int required)
    {
        if (required <= _bytes.Length)
        {
            return;
        }

        int next = _bytes.Length;
        while (next < required)
        {
            next *= 2;
        }

        var resized = new byte[next];
        if (_length > 0)
        {
            _bytes.AsSpan(0, _length).CopyTo(resized);
        }

        _bytes = resized;
    }

    private static int SanitizeSingleLineInPlace(Span<byte> data)
    {
        int write = 0;
        for (int read = 0; read < data.Length; read++)
        {
            byte b = data[read];
            if (b != (byte)'\r' && b != (byte)'\n')
            {
                data[write++] = b;
            }
        }

        return write;
    }

    private bool NormalizedUtf8EqualsString(ReadOnlySpan<byte> utf8, string value)
    {
        Span<byte> encoded = stackalloc byte[4];
        int byteIdx = 0;
        for (int i = 0; i < value.Length;)
        {
            char ch = value[i];
            if (!IsMultiline)
            {
                if (ch is '\r' or '\n')
                {
                    i++;
                    continue;
                }
            }
            else if (ch == '\r')
            {
                if (i + 1 < value.Length && value[i + 1] == '\n')
                {
                    i++;
                    continue;
                }

                if (byteIdx >= utf8.Length || utf8[byteIdx] != (byte)'\n')
                {
                    return false;
                }

                byteIdx++;
                i++;
                continue;
            }

            int len;
            if (Rune.TryGetRuneAt(value, i, out Rune rune))
            {
                i += rune.Utf16SequenceLength;
                len = rune.EncodeToUtf8(encoded);
            }
            else
            {
                i++;
                len = Rune.ReplacementChar.EncodeToUtf8(encoded);
            }

            if (byteIdx + len > utf8.Length || !utf8.Slice(byteIdx, len).SequenceEqual(encoded[..len]))
            {
                return false;
            }

            byteIdx += len;
        }

        return byteIdx == utf8.Length;
    }
}
