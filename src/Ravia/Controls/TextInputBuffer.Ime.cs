using System.Buffers;
using System.Text;
using System.Text.Unicode;

namespace Ravia;

public sealed partial class TextInputBuffer
{
    private int _markedStartByte;
    private int _markedLengthByte;
    private int _markedSelectedOffsetByte;
    private int _markedSelectedLengthByte;

    /// <summary>True while an uncommitted IME preedit (marked text) composition is active.</summary>
    public bool HasMarkedText => _markedLengthByte > 0;

    /// <summary>Start UTF-8 byte offset of the active IME marked text (<c>0</c> when inactive).</summary>
    public int MarkedStartByte => _markedLengthByte > 0 ? _markedStartByte : 0;

    /// <summary>UTF-8 byte length of the active IME marked text (<c>0</c> when inactive).</summary>
    public int MarkedLengthByte => _markedLengthByte;

    /// <summary>End UTF-8 byte offset of the active IME marked text.</summary>
    public int MarkedEndByte => _markedLengthByte > 0 ? _markedStartByte + _markedLengthByte : 0;

    /// <summary>Byte offset of the active IME selected sub-clause relative to <see cref="MarkedStartByte"/>.</summary>
    public int MarkedSelectedOffsetByte => _markedLengthByte > 0 ? _markedSelectedOffsetByte : 0;

    /// <summary>Byte length of the active IME selected sub-clause within the marked range.</summary>
    public int MarkedSelectedLengthByte => _markedLengthByte > 0 ? _markedSelectedLengthByte : 0;

    /// <summary>Active marked UTF-8 byte span (empty when not composing).</summary>
    public ReadOnlySpan<byte> MarkedUtf8Span =>
        _markedLengthByte > 0 ? _bytes.AsSpan(_markedStartByte, _markedLengthByte) : ReadOnlySpan<byte>.Empty;

    /// <summary>
    /// Updates or starts IME preedit composition with <paramref name="utf8"/> (0 B GC in steady state).
    /// Passing an empty span cancels and clears the active marked range cleanly.
    /// </summary>
    public bool SetMarkedTextUtf8(
        ReadOnlySpan<byte> utf8,
        int selectedOffsetBytes,
        int selectedLengthBytes,
        int replaceStartByte = -1,
        int replaceLengthByte = 0)
    {
        if (!utf8.IsEmpty && !Utf8.IsValid(utf8))
        {
            return false;
        }

        if (utf8.IsEmpty)
        {
            if (replaceStartByte >= 0 && replaceLengthByte > 0)
            {
                ApplyExplicitReplacementRange(replaceStartByte, replaceLengthByte);
                ClearMarkedStateCore();
                BumpTextRevision();
                return true;
            }

            return CancelMarkedText();
        }

        int sanitizedLen = CountSingleLineUtf8Length(utf8);
        if (sanitizedLen == 0)
        {
            return CancelMarkedText();
        }

        int insertAt = PrepareReplacementForIme(replaceStartByte, replaceLengthByte);
        InsertSanitizedAt(insertAt, utf8, sanitizedLen);

        _markedStartByte = insertAt;
        _markedLengthByte = sanitizedLen;

        ReadOnlySpan<byte> markedSpan = _bytes.AsSpan(_markedStartByte, _markedLengthByte);
        int selStart = ClampToScalarBoundary(markedSpan, Math.Clamp(selectedOffsetBytes, 0, _markedLengthByte));
        int selEnd = ClampToScalarBoundary(markedSpan, Math.Clamp(selectedOffsetBytes + Math.Max(0, selectedLengthBytes), selStart, _markedLengthByte));
        _markedSelectedOffsetByte = selStart;
        _markedSelectedLengthByte = selEnd - selStart;

        _caret = _markedStartByte + selEnd;
        _selectionAnchor = _caret;
        BumpTextRevision();
        return true;
    }

    /// <summary>
    /// Commits final composed UTF-8 text (replacing explicit <paramref name="replaceStartByte"/> when
    /// supplied, otherwise the active marked range or selection) and clears marked state (0 B GC).
    /// </summary>
    public bool CommitMarkedTextUtf8(
        ReadOnlySpan<byte> utf8,
        int replaceStartByte = -1,
        int replaceLengthByte = 0)
    {
        if (!utf8.IsEmpty && !Utf8.IsValid(utf8))
        {
            return false;
        }

        int sanitizedLen = CountSingleLineUtf8Length(utf8);
        int insertAt = PrepareReplacementForIme(replaceStartByte, replaceLengthByte);
        ClearMarkedStateCore();

        if (sanitizedLen > 0)
        {
            InsertSanitizedAt(insertAt, utf8, sanitizedLen);
        }

        _caret = insertAt + sanitizedLen;
        _selectionAnchor = _caret;
        _hasExternalValue = false;
        _lastExternalValue = null;
        IsDirtySinceFocus = true;
        BumpTextRevision();
        return true;
    }

    /// <summary>Commits the active marked text in-place without modifying bytes and clears marked state.</summary>
    public bool UnmarkText()
    {
        if (_markedLengthByte <= 0)
        {
            return false;
        }

        int end = _markedStartByte + _markedLengthByte;
        ClearMarkedStateCore();
        _caret = Math.Min(end, _length);
        _selectionAnchor = _caret;
        _hasExternalValue = false;
        _lastExternalValue = null;
        IsDirtySinceFocus = true;
        return true;
    }

    /// <summary>Deletes the uncommitted marked range in-place and restores the caret to its origin.</summary>
    public bool CancelMarkedText()
    {
        if (_markedLengthByte <= 0)
        {
            return false;
        }

        int start = _markedStartByte;
        int end = Math.Min(_length, _markedStartByte + _markedLengthByte);
        int tail = _length - end;
        if (tail > 0)
        {
            _bytes.AsSpan(end, tail).CopyTo(_bytes.AsSpan(start, tail));
        }

        _length -= (end - start);
        _caret = start;
        _selectionAnchor = start;
        ClearMarkedStateCore();
        BumpTextRevision();
        return true;
    }

    /// <summary>Returns the UTF-16 code-unit length of the current UTF-8 buffer (0 B GC).</summary>
    public int GetUtf16Length() => Utf8ByteToUtf16Index(Utf8Span, _length);

    /// <summary>Sets selection anchor and caret to valid UTF-8 scalar boundaries (0 B GC).</summary>
    public void SetSelectionBytes(int startByte, int endByte)
    {
        ClearMarkedStateCore();
        ReadOnlySpan<byte> span = Utf8Span;
        int clampedStart = ClampToScalarBoundary(span, Math.Clamp(startByte, 0, _length));
        int clampedEnd = ClampToScalarBoundary(span, Math.Clamp(endByte, clampedStart, _length));
        _selectionAnchor = clampedStart;
        _caret = clampedEnd;
    }

    /// <summary>Converts a UTF-8 byte index in <paramref name="utf8"/> to its exact UTF-16 code-unit offset (0 B GC).</summary>
    public static int Utf8ByteToUtf16Index(ReadOnlySpan<byte> utf8, int byteIndex)
    {
        int target = Math.Clamp(byteIndex, 0, utf8.Length);
        int utf16 = 0;
        int pos = 0;
        while (pos < target)
        {
            OperationStatus status = Rune.DecodeFromUtf8(utf8[pos..], out Rune rune, out int consumed);
            if (status != OperationStatus.Done || consumed <= 0)
            {
                pos++;
                utf16++;
                continue;
            }

            if (pos + consumed > target)
            {
                break;
            }

            utf16 += rune.Utf16SequenceLength;
            pos += consumed;
        }

        return utf16;
    }

    /// <summary>Converts a UTF-16 code-unit offset to a valid UTF-8 scalar-boundary byte index (0 B GC).</summary>
    public static int Utf16IndexToUtf8Byte(ReadOnlySpan<byte> utf8, int utf16Index)
    {
        if (utf16Index <= 0 || utf8.IsEmpty)
        {
            return 0;
        }

        int utf16 = 0;
        int pos = 0;
        while (pos < utf8.Length && utf16 < utf16Index)
        {
            OperationStatus status = Rune.DecodeFromUtf8(utf8[pos..], out Rune rune, out int consumed);
            if (status != OperationStatus.Done || consumed <= 0)
            {
                pos++;
                utf16++;
                continue;
            }

            int nextUtf16 = utf16 + rune.Utf16SequenceLength;
            if (nextUtf16 > utf16Index)
            {
                // Requested offset landed mid-surrogate pair; snap cleanly to the start of the scalar.
                break;
            }

            utf16 = nextUtf16;
            pos += consumed;
        }

        return pos;
    }

    private void ClearMarkedStateCore()
    {
        _markedStartByte = 0;
        _markedLengthByte = 0;
        _markedSelectedOffsetByte = 0;
        _markedSelectedLengthByte = 0;
    }

    private bool Utf8WithoutMarkedEqualsString(string value)
    {
        ReadOnlySpan<byte> prefix = _bytes.AsSpan(0, _markedStartByte);
        int markedEnd = Math.Min(_length, _markedStartByte + _markedLengthByte);
        ReadOnlySpan<byte> suffix = _bytes.AsSpan(markedEnd, _length - markedEnd);

        Span<byte> encoded = stackalloc byte[4];
        int offset = 0;
        int totalLen = prefix.Length + suffix.Length;
        foreach (Rune rune in value.EnumerateRunes())
        {
            int len = rune.EncodeToUtf8(encoded);
            if (offset + len > totalLen)
            {
                return false;
            }

            for (int i = 0; i < len; i++)
            {
                byte expected = offset < prefix.Length ? prefix[offset] : suffix[offset - prefix.Length];
                if (encoded[i] != expected)
                {
                    return false;
                }

                offset++;
            }
        }

        return offset == totalLen;
    }

    private int PrepareReplacementForIme(int replaceStartByte, int replaceLengthByte)
    {
        if (replaceStartByte >= 0)
        {
            ClearMarkedStateCore();
            return ApplyExplicitReplacementRange(replaceStartByte, replaceLengthByte);
        }

        if (_markedLengthByte > 0)
        {
            int start = _markedStartByte;
            int end = Math.Min(_length, _markedStartByte + _markedLengthByte);
            int tail = _length - end;
            if (tail > 0)
            {
                _bytes.AsSpan(end, tail).CopyTo(_bytes.AsSpan(start, tail));
            }

            _length -= (end - start);
            _caret = start;
            _selectionAnchor = start;
            return start;
        }

        DeleteSelectionCore();
        return _caret;
    }

    private int ApplyExplicitReplacementRange(int replaceStartByte, int replaceLengthByte)
    {
        ReadOnlySpan<byte> cur = _bytes.AsSpan(0, _length);
        int start = ClampToScalarBoundary(cur, Math.Clamp(replaceStartByte, 0, _length));
        int end = ClampToScalarBoundary(cur, Math.Clamp(replaceStartByte + Math.Max(0, replaceLengthByte), start, _length));
        int removed = end - start;
        if (removed > 0)
        {
            int tail = _length - end;
            if (tail > 0)
            {
                _bytes.AsSpan(end, tail).CopyTo(_bytes.AsSpan(start, tail));
            }

            _length -= removed;
        }

        _caret = start;
        _selectionAnchor = start;
        return start;
    }

    private void InsertSanitizedAt(int insertAt, ReadOnlySpan<byte> utf8, int sanitizedLen)
    {
        EnsureCapacity(_length + sanitizedLen);
        int tailLen = _length - insertAt;
        if (tailLen > 0)
        {
            _bytes.AsSpan(insertAt, tailLen).CopyTo(_bytes.AsSpan(insertAt + sanitizedLen, tailLen));
        }

        int dst = insertAt;
        for (int i = 0; i < utf8.Length; i++)
        {
            byte b = utf8[i];
            if (b != (byte)'\r' && b != (byte)'\n')
            {
                _bytes[dst++] = b;
            }
        }

        _length += sanitizedLen;
    }

    private static int CountSingleLineUtf8Length(ReadOnlySpan<byte> utf8)
    {
        int len = 0;
        for (int i = 0; i < utf8.Length; i++)
        {
            byte b = utf8[i];
            if (b != (byte)'\r' && b != (byte)'\n')
            {
                len++;
            }
        }

        return len;
    }
}
