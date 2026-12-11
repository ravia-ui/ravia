using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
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
    public ReadOnlySpan<byte> MarkedUtf8Span
    {
        get
        {
            if (_markedLengthByte <= 0)
            {
                return ReadOnlySpan<byte>.Empty;
            }

            int start = Math.Clamp(_markedStartByte, 0, _length);
            int len = Math.Clamp(_markedLengthByte, 0, _length - start);
            return _bytes.AsSpan(start, len);
        }
    }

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
                FlushMismatchedExplicitImeBaseline(replaceStartByte, replaceLengthByte);
                CapturePreImeBaselineIfNeeded(replaceStartByte, replaceLengthByte);
                int replacedAt = ApplyExplicitReplacementRange(replaceStartByte, replaceLengthByte);
                ClearMarkedStateCore();
                CommitImeUndoDelta(replacedAt, ReadOnlySpan<byte>.Empty);
                _hasExternalValue = false;
                _lastExternalValue = null;
                IsDirtySinceFocus = true;
                BumpTextRevision();
                return true;
            }

            return CancelMarkedText();
        }

        if (CountNormalizedUtf8Length(utf8) == 0)
        {
            return CancelMarkedText();
        }

        FlushMismatchedExplicitImeBaseline(replaceStartByte, replaceLengthByte);
        CapturePreImeBaselineIfNeeded(replaceStartByte, replaceLengthByte);
        bool wasMarked = _markedLengthByte > 0;
        int insertAt = PrepareReplacementForIme(replaceStartByte, replaceLengthByte);
        int availableBytes = Math.Max(0, _maxLengthBytes - _length);
        int clampedRawLen = ClampRawToNormalizedMaxBytes(utf8, availableBytes, out int sanitizedLen);
        if (sanitizedLen == 0)
        {
            bool hadRemoved = _hasImeUndoBaseline && _preImeRemovedLen > 0;
            ClearMarkedStateCore();
            CommitImeUndoDelta(insertAt, ReadOnlySpan<byte>.Empty);
            if (hadRemoved)
            {
                _hasExternalValue = false;
                _lastExternalValue = null;
                IsDirtySinceFocus = true;
                BumpTextRevision();
            }
            else if (wasMarked)
            {
                BumpTextRevision();
            }

            return hadRemoved || wasMarked;
        }

        InsertSanitizedAt(insertAt, utf8[..clampedRawLen], sanitizedLen);

        _markedStartByte = insertAt;
        _markedLengthByte = sanitizedLen;

        ReadOnlySpan<byte> markedSpan = _bytes.AsSpan(_markedStartByte, _markedLengthByte);
        int selStart = Utf8TextSegmentation.ClampToGraphemeBoundary(markedSpan, Math.Clamp(selectedOffsetBytes, 0, _markedLengthByte));
        int selEnd = Utf8TextSegmentation.ClampToGraphemeBoundary(
            markedSpan,
            Math.Clamp(selectedOffsetBytes + Math.Max(0, selectedLengthBytes), selStart, _markedLengthByte));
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

        FlushMismatchedExplicitImeBaseline(replaceStartByte, replaceLengthByte);
        CapturePreImeBaselineIfNeeded(replaceStartByte, replaceLengthByte);
        int insertAt = PrepareReplacementForIme(replaceStartByte, replaceLengthByte);
        ClearMarkedStateCore();

        int availableBytes = Math.Max(0, _maxLengthBytes - _length);
        int clampedRawLen = ClampRawToNormalizedMaxBytes(utf8, availableBytes, out int sanitizedLen);
        if (sanitizedLen > 0)
        {
            InsertSanitizedAt(insertAt, utf8[..clampedRawLen], sanitizedLen);
        }

        _caret = insertAt + sanitizedLen;
        _selectionAnchor = _caret;
        CommitImeUndoDelta(insertAt, _bytes.AsSpan(insertAt, sanitizedLen));
        _hasExternalValue = false;
        _lastExternalValue = null;
        IsDirtySinceFocus = true;
        PreferredCaretX = -1f;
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

        int start = _markedStartByte;
        int end = Math.Min(_length, _markedStartByte + _markedLengthByte);
        int committedLen = Math.Max(0, end - start);
        ClearMarkedStateCore();
        _caret = end;
        _selectionAnchor = _caret;
        CommitImeUndoDelta(start, _bytes.AsSpan(start, committedLen));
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

        int start = Math.Clamp(_markedStartByte, 0, _length);
        int end = Math.Clamp(_markedStartByte + _markedLengthByte, start, _length);
        int tail = _length - end;
        if (tail > 0)
        {
            _bytes.AsSpan(end, tail).CopyTo(_bytes.AsSpan(start, tail));
        }

        _length -= (end - start);
        ClearMarkedStateCore();

        if (_hasImeUndoBaseline && _preImeRemovedLen == 0)
        {
            ReadOnlySpan<byte> cur = Utf8Span;
            _caret = Utf8TextSegmentation.ClampToGraphemeBoundary(cur, Math.Clamp(_preImeCaret, 0, _length));
            _selectionAnchor = Utf8TextSegmentation.ClampToGraphemeBoundary(cur, Math.Clamp(_preImeAnchor, 0, _length));
            DiscardPreImeBaseline();
        }
        else
        {
            _caret = start;
            _selectionAnchor = start;
            CommitImeUndoDelta(start, ReadOnlySpan<byte>.Empty);
            _hasExternalValue = false;
            _lastExternalValue = null;
            IsDirtySinceFocus = true;
        }

        BumpTextRevision();
        return true;
    }

    /// <summary>Returns the UTF-16 code-unit length of the current UTF-8 buffer (0 B GC).</summary>
    public int GetUtf16Length() => Utf8ByteToUtf16Index(Utf8Span, _length);

    /// <summary>Sets selection anchor and caret to valid UAX #29 extended grapheme cluster boundaries (0 B GC).</summary>
    public void SetSelectionBytes(int startByte, int endByte)
    {
        ClearMarkedStateCore();
        DiscardPreImeBaseline();
        BreakUndoCoalescing();
        ReadOnlySpan<byte> span = Utf8Span;
        int clampedStart = Utf8TextSegmentation.ClampToGraphemeBoundary(span, Math.Clamp(startByte, 0, _length));
        int clampedEnd = Utf8TextSegmentation.ClampToGraphemeBoundary(span, Math.Clamp(endByte, clampedStart, _length));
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
        for (int idx = 0; idx < value.Length;)
        {
            char ch = value[idx];
            if (!IsMultiline)
            {
                if (ch is '\r' or '\n')
                {
                    idx++;
                    continue;
                }
            }
            else if (ch == '\r')
            {
                if (idx + 1 < value.Length && value[idx + 1] == '\n')
                {
                    idx++;
                    continue;
                }

                if (offset >= totalLen)
                {
                    return false;
                }

                byte expLf = offset < prefix.Length ? prefix[offset] : suffix[offset - prefix.Length];
                if (expLf != (byte)'\n')
                {
                    return false;
                }

                offset++;
                idx++;
                continue;
            }

            int len;
            if (Rune.TryGetRuneAt(value, idx, out Rune rune))
            {
                idx += rune.Utf16SequenceLength;
                len = rune.EncodeToUtf8(encoded);
            }
            else
            {
                idx++;
                len = Rune.ReplacementChar.EncodeToUtf8(encoded);
            }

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
        int start = Utf8TextSegmentation.ClampToGraphemeBoundary(cur, Math.Clamp(replaceStartByte, 0, _length));
        int end = Utf8TextSegmentation.ClampToGraphemeBoundary(
            cur,
            Math.Clamp(replaceStartByte + Math.Max(0, replaceLengthByte), start, _length));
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

        _ = CopyNormalizedUtf8(utf8, _bytes.AsSpan(insertAt, sanitizedLen));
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

    private void FlushMismatchedExplicitImeBaseline(int replaceStartByte, int replaceLengthByte)
    {
        if (replaceStartByte < 0 || !_hasImeUndoBaseline)
        {
            return;
        }

        ReadOnlySpan<byte> cur = _bytes.AsSpan(0, _length);
        int clampedStart = Utf8TextSegmentation.ClampToGraphemeBoundary(cur, Math.Clamp(replaceStartByte, 0, _length));
        int clampedEnd = Utf8TextSegmentation.ClampToGraphemeBoundary(
            cur,
            Math.Clamp(replaceStartByte + Math.Max(0, replaceLengthByte), clampedStart, _length));

        if (_markedLengthByte > 0)
        {
            int markedEnd = Math.Min(_length, _markedStartByte + _markedLengthByte);
            if (clampedStart == _markedStartByte && clampedEnd == markedEnd)
            {
                return;
            }

            _ = UnmarkText();
        }
        else
        {
            DiscardPreImeBaseline();
        }
    }

    private void CapturePreImeBaselineIfNeeded(int replaceStartByte, int replaceLengthByte)
    {
        if (_hasImeUndoBaseline || _suppressUndoRecording)
        {
            return;
        }

        _preImeCaret = _caret;
        _preImeAnchor = _selectionAnchor;

        int removeStart;
        int removeEnd;
        if (replaceStartByte >= 0)
        {
            ReadOnlySpan<byte> cur = Utf8Span;
            removeStart = Utf8TextSegmentation.ClampToGraphemeBoundary(cur, Math.Clamp(replaceStartByte, 0, _length));
            removeEnd = Utf8TextSegmentation.ClampToGraphemeBoundary(
                cur,
                Math.Clamp(replaceStartByte + Math.Max(0, replaceLengthByte), removeStart, _length));
        }
        else if (_markedLengthByte > 0)
        {
            removeStart = _markedStartByte;
            removeEnd = Math.Min(_length, _markedStartByte + _markedLengthByte);
        }
        else if (HasSelection)
        {
            removeStart = SelectionStart;
            removeEnd = SelectionEnd;
        }
        else
        {
            removeStart = _caret;
            removeEnd = _caret;
        }

        _preImeOffset = removeStart;
        _preImeRemovedLen = removeEnd - removeStart;
        _preImeExceedsUndoBudget = false;
        if (_preImeRemovedLen > DefaultMaxUndoBytes)
        {
            _preImeExceedsUndoBudget = true;
        }
        else if (_preImeRemovedLen > 0)
        {
            WritePreImeRemoved(_bytes.AsSpan(removeStart, _preImeRemovedLen));
        }

        _hasImeUndoBaseline = true;
    }

    private void WritePreImeRemoved(ReadOnlySpan<byte> src)
    {
        if (src.Length <= SlabPageSizeBytes)
        {
            if (_preImeSmallScratch is null || _preImeSmallScratch.Length < src.Length)
            {
                int nextCap = Math.Min(SlabPageSizeBytes, Math.Max(64, (int)BitOperations.RoundUpToPowerOf2((uint)src.Length)));
                _preImeSmallScratch = new byte[nextCap];
            }

            src.CopyTo(_preImeSmallScratch);
            return;
        }

        _preImeLargePages ??= new byte[]?[SlabPageCount];
        int remaining = src.Length;
        int srcPos = 0;
        int pageIdx = 0;
        while (remaining > 0)
        {
            byte[] page = _preImeLargePages[pageIdx] ??= new byte[SlabPageSizeBytes];
            int chunk = Math.Min(SlabPageSizeBytes, remaining);
            src.Slice(srcPos, chunk).CopyTo(page);
            srcPos += chunk;
            remaining -= chunk;
            pageIdx++;
        }
    }

    private void CopyPreImeRemovedTo(Span<byte> dst)
    {
        int len = dst.Length;
        if (len <= 0)
        {
            return;
        }

        if (len <= SlabPageSizeBytes)
        {
            _preImeSmallScratch.AsSpan(0, len).CopyTo(dst);
            return;
        }

        int remaining = len;
        int dstPos = 0;
        int pageIdx = 0;
        while (remaining > 0)
        {
            int chunk = Math.Min(SlabPageSizeBytes, remaining);
            _preImeLargePages![pageIdx].AsSpan(0, chunk).CopyTo(dst.Slice(dstPos, chunk));
            dstPos += chunk;
            remaining -= chunk;
            pageIdx++;
        }
    }

    private void DiscardPreImeBaseline()
    {
        _hasImeUndoBaseline = false;
        _preImeExceedsUndoBudget = false;
        _preImeRemovedLen = 0;
    }

    private unsafe void CommitImeUndoDelta(int commitOffset, ReadOnlySpan<byte> committedBytes)
    {
        if (_suppressUndoRecording)
        {
            DiscardPreImeBaseline();
            return;
        }

        if (_hasImeUndoBaseline && _preImeExceedsUndoBudget)
        {
            ClearHistory();
            return;
        }

        int offset = _hasImeUndoBaseline ? _preImeOffset : commitOffset;
        int beforeCaret = _hasImeUndoBaseline ? _preImeCaret : commitOffset;
        int beforeAnchor = _hasImeUndoBaseline ? _preImeAnchor : commitOffset;
        int removedLen = _hasImeUndoBaseline ? _preImeRemovedLen : 0;

        if (removedLen <= 0)
        {
            CommitImeUndoDeltaCore(offset, ReadOnlySpan<byte>.Empty, committedBytes, beforeCaret, beforeAnchor);
            return;
        }

        if (removedLen <= SlabPageSizeBytes)
        {
            CommitImeUndoDeltaCore(offset, _preImeSmallScratch.AsSpan(0, removedLen), committedBytes, beforeCaret, beforeAnchor);
            return;
        }

        byte* tmp = null;
        try
        {
            tmp = (byte*)NativeMemory.Alloc((nuint)removedLen);
            var removedSpan = new Span<byte>(tmp, removedLen);
            CopyPreImeRemovedTo(removedSpan);
            CommitImeUndoDeltaCore(offset, removedSpan, committedBytes, beforeCaret, beforeAnchor);
        }
        finally
        {
            if (tmp != null)
            {
                NativeMemory.Free(tmp);
            }
        }
    }

    private void CommitImeUndoDeltaCore(
        int offset,
        ReadOnlySpan<byte> removed,
        ReadOnlySpan<byte> committedBytes,
        int beforeCaret,
        int beforeAnchor)
    {
        DiscardPreImeBaseline();
        BreakUndoCoalescing();

        if (removed.Length == 0 && committedBytes.Length == 0)
        {
            return;
        }

        if (removed.SequenceEqual(committedBytes) && beforeCaret == _caret && beforeAnchor == _selectionAnchor)
        {
            return;
        }

        _ = RecordUndoDelta(
            offset,
            removed,
            committedBytes,
            beforeCaret,
            beforeAnchor,
            _caret,
            _selectionAnchor,
            UndoEditKind.Other,
            allowCoalescing: false);
        BreakUndoCoalescing();
    }

    private void RestorePreImeBufferInPlace(out int beforeCaret, out int beforeAnchor)
    {
        beforeCaret = _hasImeUndoBaseline ? _preImeCaret : _caret;
        beforeAnchor = _hasImeUndoBaseline ? _preImeAnchor : _selectionAnchor;

        int markStart = _markedLengthByte > 0
            ? Math.Clamp(_markedStartByte, 0, _length)
            : (_hasImeUndoBaseline ? Math.Clamp(_preImeOffset, 0, _length) : _caret);
        int markEnd = _markedLengthByte > 0
            ? Math.Clamp(_markedStartByte + _markedLengthByte, markStart, _length)
            : markStart;
        int markLen = markEnd - markStart;
        int restoreLen = _hasImeUndoBaseline ? _preImeRemovedLen : 0;

        int tailLen = _length - markEnd;
        int newTotal = _length - markLen + restoreLen;
        EnsureCapacity(newTotal);
        if (tailLen > 0 && restoreLen != markLen)
        {
            _bytes.AsSpan(markEnd, tailLen).CopyTo(_bytes.AsSpan(markStart + restoreLen, tailLen));
        }

        if (restoreLen > 0)
        {
            CopyPreImeRemovedTo(_bytes.AsSpan(markStart, restoreLen));
        }

        _length = newTotal;
        ClearMarkedStateCore();
        DiscardPreImeBaseline();
    }
}
