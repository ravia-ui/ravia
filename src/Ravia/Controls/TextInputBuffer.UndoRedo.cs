using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Ravia;

public sealed partial class TextInputBuffer
{
    /// <summary>Default maximum UTF-8 byte length accepted by user edits and clipboard pastes (<c>1 MiB</c>).</summary>
    public const int DefaultMaxLengthBytes = 1024 * 1024;

    /// <summary>Fixed circular Undo/Redo step capacity (<c>64</c> discrete steps).</summary>
    public const int DefaultMaxUndoSteps = 64;

    /// <summary>Bounded total byte budget across segmented <c>16 KiB</c> Undo/Redo pages (<c>256 KiB</c>, 0 LOH).</summary>
    public const int DefaultMaxUndoBytes = 256 * 1024;

    private const int UndoRingMask = DefaultMaxUndoSteps - 1;
    private const int SlabPageShift = 14;
    private const int SlabPageSizeBytes = 1 << SlabPageShift; // 16 KiB (< 85,000 B LOH threshold)
    private const int SlabPageOffsetMask = SlabPageSizeBytes - 1;
    private const int SlabPageCount = DefaultMaxUndoBytes / SlabPageSizeBytes; // 16 pages
    private const int SlabRingMask = DefaultMaxUndoBytes - 1;

    private static readonly Func<long> DefaultTimestampProvider = Stopwatch.GetTimestamp;

    private enum UndoEditKind : byte
    {
        Other = 0,
        TypingInsert = 1,
        DeleteBackward = 2,
        DeleteForward = 3,
    }

    private struct UndoEntry
    {
        public ulong SlabStart;
        public long TimestampTicks;
        public int Offset;
        public int RemovedLength;
        public int InsertedLength;
        public int BeforeCaret;
        public int BeforeAnchor;
        public int AfterCaret;
        public int AfterAnchor;
        public UndoEditKind Kind;
        public bool HasInsertedBytesInSlab;
        public bool LastInsertedWasWhitespace;
    }

    private int _maxLengthBytes = DefaultMaxLengthBytes;
    private UndoEntry[]? _undoRing;
    private byte[]?[]? _slabPages;
    private int _undoHead;
    private int _undoCount;
    private int _redoCount;
    private ulong _slabHead;
    private ulong _slabTail;
    private bool _coalesceAllowed;
    private bool _suppressUndoRecording;

    private bool _hasImeUndoBaseline;
    private bool _preImeExceedsUndoBudget;
    private int _preImeOffset;
    private int _preImeRemovedLen;
    private int _preImeCaret;
    private int _preImeAnchor;
    private byte[]? _preImeSmallScratch;
    private byte[]?[]? _preImeLargePages;

    /// <summary>
    /// Maximum UTF-8 byte length permitted by user insertions, clipboard pastes, IME commits, and
    /// mobile native overlay edits (clamped to <c>&gt;= 0</c>; defaults to <see cref="DefaultMaxLengthBytes"/>).
    /// </summary>
    public int MaxLengthBytes
    {
        get => _maxLengthBytes;
        set => _maxLengthBytes = Math.Max(0, value);
    }

    /// <summary>True when at least one edit step can be undone via <see cref="Undo"/>.</summary>
    public bool CanUndo => _undoCount > 0;

    /// <summary>True when at least one undone edit step can be re-applied via <see cref="Redo"/>.</summary>
    public bool CanRedo => _redoCount > 0;

    /// <summary>Injectable monotonic timestamp source for deterministic burst-coalescing tests (0 B delegate allocation by default).</summary>
    internal Func<long> TimestampProvider { get; set; } = DefaultTimestampProvider;

    /// <summary>Typing and deletion burst-coalescing window in <see cref="Stopwatch"/> ticks (<c>750 ms</c>).</summary>
    internal static long CoalesceWindowTicks => Math.Max(1L, (long)(0.750 * Stopwatch.Frequency));

    /// <summary>Clears all Undo and Redo history entries without reallocating pooled pages (0 B GC).</summary>
    public void ClearHistory()
    {
        _undoHead = 0;
        _undoCount = 0;
        _redoCount = 0;
        _slabHead = 0;
        _slabTail = 0;
        _coalesceAllowed = false;
        _hasImeUndoBaseline = false;
        _preImeExceedsUndoBudget = false;
        _preImeRemovedLen = 0;
    }

    /// <summary>Breaks typing/delete burst coalescing so the next edit starts a distinct Undo entry (0 B GC).</summary>
    public void BreakUndoCoalescing() => _coalesceAllowed = false;

    /// <summary>Counts UAX #29 extended grapheme clusters in <c>Utf8Span[0..byteIndex]</c> (<c>O(N)</c>, 0 B GC).</summary>
    public int CountGraphemesUpTo(int byteIndex)
    {
        int limit = Math.Clamp(byteIndex, 0, _length);
        return limit <= 0 ? 0 : Utf8TextSegmentation.CountGraphemes(_bytes.AsSpan(0, limit));
    }

    /// <summary>Maps a zero-based UAX #29 extended grapheme cluster index to its UTF-8 byte offset (<c>O(N)</c>, 0 B GC).</summary>
    public int GraphemeIndexToByteOffset(int graphemeIndex) =>
        Utf8TextSegmentation.GraphemeIndexToByteOffset(Utf8Span, graphemeIndex);

    /// <summary>
    /// Undoes the most recent edit (committing or cancelling any active IME preedit first if needed),
    /// restoring UTF-8 bytes, caret, and selection with 0 B steady-state GC.
    /// </summary>
    public bool Undo()
    {
        if (HasMarkedText)
        {
            _ = CancelMarkedText();
        }

        if (_undoCount <= 0 || _undoRing is null)
        {
            return false;
        }

        _coalesceAllowed = false;
        int entryIdx = (_undoHead + _undoCount - 1) & UndoRingMask;
        UndoEntry entry = _undoRing[entryIdx];

        if (entry.Offset < 0 || entry.Offset + entry.InsertedLength > _length)
        {
            ClearHistory();
            return false;
        }

        _suppressUndoRecording = true;
        try
        {
            RemoveRange(entry.Offset, entry.InsertedLength);
            if (entry.RemovedLength > 0)
            {
                EnsureCapacity(_length + entry.RemovedLength);
                int tail = _length - entry.Offset;
                if (tail > 0)
                {
                    _bytes.AsSpan(entry.Offset, tail).CopyTo(_bytes.AsSpan(entry.Offset + entry.RemovedLength, tail));
                }

                ReadFromSlab(entry.SlabStart, entry.RemovedLength, _bytes.AsSpan(entry.Offset, entry.RemovedLength));
                _length += entry.RemovedLength;
            }
        }
        finally
        {
            _suppressUndoRecording = false;
        }

        _undoCount--;
        if (entry.HasInsertedBytesInSlab)
        {
            _redoCount++;
        }
        else
        {
            // Oversized insertion (> 256 KiB) did not store redo payload in the 256 KiB slab; rewind slab tail cleanly.
            _redoCount = 0;
            _slabTail = entry.SlabStart;
            if (_undoCount == 0)
            {
                _slabHead = 0;
                _slabTail = 0;
            }
        }

        ReadOnlySpan<byte> span = Utf8Span;
        _caret = Utf8TextSegmentation.ClampToGraphemeBoundary(span, Math.Clamp(entry.BeforeCaret, 0, _length));
        _selectionAnchor = Utf8TextSegmentation.ClampToGraphemeBoundary(span, Math.Clamp(entry.BeforeAnchor, 0, _length));
        _hasExternalValue = false;
        _lastExternalValue = null;
        IsDirtySinceFocus = true;
        PreferredCaretX = -1f;
        BumpTextRevision();
        return true;
    }

    /// <summary>
    /// Re-applies the most recently undone edit, restoring UTF-8 bytes, caret, and selection with 0 B steady-state GC.
    /// </summary>
    public bool Redo()
    {
        if (HasMarkedText)
        {
            _ = CancelMarkedText();
        }

        if (_redoCount <= 0 || _undoRing is null)
        {
            return false;
        }

        _coalesceAllowed = false;
        int entryIdx = (_undoHead + _undoCount) & UndoRingMask;
        UndoEntry entry = _undoRing[entryIdx];

        if (!entry.HasInsertedBytesInSlab || entry.Offset < 0 || entry.Offset + entry.RemovedLength > _length)
        {
            _redoCount = 0;
            return false;
        }

        _suppressUndoRecording = true;
        try
        {
            RemoveRange(entry.Offset, entry.RemovedLength);
            if (entry.InsertedLength > 0)
            {
                EnsureCapacity(_length + entry.InsertedLength);
                int tail = _length - entry.Offset;
                if (tail > 0)
                {
                    _bytes.AsSpan(entry.Offset, tail).CopyTo(_bytes.AsSpan(entry.Offset + entry.InsertedLength, tail));
                }

                ulong insertedSlabAddr = entry.SlabStart + (ulong)entry.RemovedLength;
                ReadFromSlab(insertedSlabAddr, entry.InsertedLength, _bytes.AsSpan(entry.Offset, entry.InsertedLength));
                _length += entry.InsertedLength;
            }
        }
        finally
        {
            _suppressUndoRecording = false;
        }

        _undoCount++;
        _redoCount--;

        ReadOnlySpan<byte> span = Utf8Span;
        _caret = Utf8TextSegmentation.ClampToGraphemeBoundary(span, Math.Clamp(entry.AfterCaret, 0, _length));
        _selectionAnchor = Utf8TextSegmentation.ClampToGraphemeBoundary(span, Math.Clamp(entry.AfterAnchor, 0, _length));
        _hasExternalValue = false;
        _lastExternalValue = null;
        IsDirtySinceFocus = true;
        PreferredCaretX = -1f;
        BumpTextRevision();
        return true;
    }

    /// <summary>
    /// Inserts UTF-8 clipboard paste bytes as a discrete, non-coalesced Undo step, clamping to
    /// <see cref="MaxLengthBytes"/> on a UAX #29 extended grapheme cluster boundary (0 B steady-state GC).
    /// </summary>
    public bool InsertPasteUtf8(ReadOnlySpan<byte> utf8)
    {
        BreakUndoCoalescing();
        bool inserted = InsertUtf8Core(utf8, allowCoalescing: false);
        BreakUndoCoalescing();
        return inserted;
    }

    private int ClampRawToNormalizedMaxBytes(ReadOnlySpan<byte> rawUtf8, int maxNormalizedBytes, out int normalizedBytes)
    {
        if (rawUtf8.IsEmpty || maxNormalizedBytes <= 0)
        {
            normalizedBytes = 0;
            return 0;
        }

        int fullNorm = CountNormalizedUtf8Length(rawUtf8);
        if (fullNorm <= maxNormalizedBytes)
        {
            normalizedBytes = fullNorm;
            return rawUtf8.Length;
        }

        int accNorm = 0;
        int rawEnd = 0;
        Utf8TextSegmentation.Utf8GraphemeEnumerator e = Utf8TextSegmentation.EnumerateGraphemes(rawUtf8);
        while (e.MoveNext())
        {
            ReadOnlySpan<byte> cluster = rawUtf8.Slice(e.CurrentByteStart, e.CurrentByteLength);
            int cNorm = CountNormalizedUtf8Length(cluster);
            if (accNorm + cNorm > maxNormalizedBytes)
            {
                break;
            }

            accNorm += cNorm;
            rawEnd = e.CurrentByteStart + e.CurrentByteLength;
        }

        normalizedBytes = accNorm;
        return rawEnd;
    }

    private unsafe bool ApplyNativeOverlayUtf8WithDiffAndUndo(
        ReadOnlySpan<byte> rawUtf8,
        int clampedRawLen,
        int newLen,
        out bool recordedUndo)
    {
        recordedUndo = false;
        const int StackScratchLimit = 512;
        byte* unmanagedPtr = null;
        try
        {
            Span<byte> newBytes = newLen == 0
                ? Span<byte>.Empty
                : newLen <= StackScratchLimit
                    ? stackalloc byte[newLen]
                    : new Span<byte>(unmanagedPtr = (byte*)NativeMemory.Alloc((nuint)newLen), newLen);
            if (newLen > 0)
            {
                _ = CopyNormalizedUtf8(rawUtf8[..clampedRawLen], newBytes);
            }

            bool hadActiveIme = HasMarkedText || _hasImeUndoBaseline;
            int beforeCaret;
            int beforeAnchor;
            if (hadActiveIme)
            {
                if (_hasImeUndoBaseline && _preImeExceedsUndoBudget)
                {
                    ClearMarkedStateCore();
                    ClearHistory();
                    EnsureCapacity(newLen);
                    if (newLen > 0)
                    {
                        newBytes.CopyTo(_bytes.AsSpan(0, newLen));
                    }

                    _length = newLen;
                    BumpTextRevision();
                    return true;
                }

                bool wasVisuallyMarked = HasMarkedText;
                RestorePreImeBufferInPlace(out beforeCaret, out beforeAnchor);
                if (Utf8Span.SequenceEqual(newBytes))
                {
                    if (wasVisuallyMarked)
                    {
                        BumpTextRevision();
                        return true;
                    }

                    return false;
                }
            }
            else
            {
                if (Utf8Span.SequenceEqual(newBytes))
                {
                    return false;
                }

                beforeCaret = _caret;
                beforeAnchor = _selectionAnchor;
            }

            ReadOnlySpan<byte> oldBytes = Utf8Span;

            // Minimal grapheme-aligned prefix/suffix diff so mobile keystrokes record tiny deltas instead of full snapshots.
            int maxPrefix = Math.Min(oldBytes.Length, newBytes.Length);
            int prefix = 0;
            while (prefix < maxPrefix && oldBytes[prefix] == newBytes[prefix])
            {
                prefix++;
            }

            while (prefix > 0)
            {
                int oldClamped = Utf8TextSegmentation.ClampToGraphemeBoundary(oldBytes, prefix);
                int newClamped = Utf8TextSegmentation.ClampToGraphemeBoundary(newBytes, prefix);
                if (oldClamped == prefix && newClamped == prefix)
                {
                    break;
                }

                prefix = Math.Min(oldClamped, newClamped);
            }

            int oldRem = oldBytes.Length - prefix;
            int newRem = newBytes.Length - prefix;
            int maxSuffix = Math.Min(oldRem, newRem);
            int suffix = 0;
            while (suffix < maxSuffix && oldBytes[oldBytes.Length - 1 - suffix] == newBytes[newBytes.Length - 1 - suffix])
            {
                suffix++;
            }

            while (suffix > 0)
            {
                int oldEnd = oldBytes.Length - suffix;
                int newEnd = newBytes.Length - suffix;
                int clampedOldEnd = Utf8TextSegmentation.ClampToGraphemeBoundary(oldBytes, oldEnd);
                if (clampedOldEnd != oldEnd)
                {
                    int nextOldBoundary = Utf8TextSegmentation.FindNextGraphemeBoundary(oldBytes, clampedOldEnd);
                    suffix = Math.Max(0, oldBytes.Length - nextOldBoundary);
                    continue;
                }

                int clampedNewEnd = Utf8TextSegmentation.ClampToGraphemeBoundary(newBytes, newEnd);
                if (clampedNewEnd != newEnd)
                {
                    int nextNewBoundary = Utf8TextSegmentation.FindNextGraphemeBoundary(newBytes, clampedNewEnd);
                    suffix = Math.Max(0, newBytes.Length - nextNewBoundary);
                    continue;
                }

                break;
            }

            int oldDiffLen = oldBytes.Length - prefix - suffix;
            int newDiffLen = newBytes.Length - prefix - suffix;
            ReadOnlySpan<byte> removedSlice = oldBytes.Slice(prefix, oldDiffLen);
            ReadOnlySpan<byte> insertedSlice = newBytes.Slice(prefix, newDiffLen);

            UndoEditKind kind = UndoEditKind.Other;
            bool allowCoalesce = false;
            if (oldDiffLen == 0 && newDiffLen > 0 && !ContainsNewline(insertedSlice) &&
                Utf8TextSegmentation.CountGraphemes(insertedSlice) == 1)
            {
                kind = UndoEditKind.TypingInsert;
                allowCoalesce = true;
            }
            else if (newDiffLen == 0 && oldDiffLen > 0 && !ContainsNewline(removedSlice) &&
                Utf8TextSegmentation.CountGraphemes(removedSlice) == 1)
            {
                kind = UndoEditKind.DeleteBackward;
                allowCoalesce = true;
            }

            // Record undo delta BEFORE mutating _bytes so removedSlice (pointing into _bytes) stays intact!
            int estAfterCaret = prefix + newDiffLen;
            recordedUndo = RecordUndoDelta(
                prefix,
                removedSlice,
                insertedSlice,
                beforeCaret,
                beforeAnchor,
                estAfterCaret,
                estAfterCaret,
                kind,
                allowCoalesce);

            EnsureCapacity(newLen);
            newBytes.CopyTo(_bytes.AsSpan(0, newLen));
            _length = newLen;
            BumpTextRevision();
            return true;
        }
        finally
        {
            if (unmanagedPtr != null)
            {
                NativeMemory.Free(unmanagedPtr);
            }
        }
    }

    private void UpdateTopUndoAfterSelection(int afterCaret, int afterAnchor)
    {
        if (_undoCount <= 0 || _redoCount != 0 || _undoRing is null)
        {
            return;
        }

        int topIdx = (_undoHead + _undoCount - 1) & UndoRingMask;
        _undoRing[topIdx].AfterCaret = afterCaret;
        _undoRing[topIdx].AfterAnchor = afterAnchor;
    }

    private bool RecordUndoDelta(
        int offset,
        ReadOnlySpan<byte> removedBytes,
        ReadOnlySpan<byte> insertedBytes,
        int beforeCaret,
        int beforeAnchor,
        int afterCaret,
        int afterAnchor,
        UndoEditKind kind,
        bool allowCoalescing)
    {
        if (_suppressUndoRecording || (removedBytes.IsEmpty && insertedBytes.IsEmpty))
        {
            return false;
        }

        if (removedBytes.Length > DefaultMaxUndoBytes)
        {
            // Cannot store full removed payload within the 256 KiB cap; clear history rather than corrupting Undo.
            ClearHistory();
            return false;
        }

        EnsureUndoAllocated();
        UndoEntry[] ring = _undoRing!;
        long now = TimestampProvider();

        // Discard any invalidated Redo tail and rewind _slabTail to the end of the top Undo entry.
        if (_redoCount > 0)
        {
            _redoCount = 0;
            _coalesceAllowed = false;
            if (_undoCount == 0)
            {
                _slabHead = 0;
                _slabTail = 0;
            }
            else
            {
                ref readonly UndoEntry topUndo = ref ring[(_undoHead + _undoCount - 1) & UndoRingMask];
                _slabTail = topUndo.SlabStart + (ulong)topUndo.RemovedLength +
                    (topUndo.HasInsertedBytesInSlab ? (ulong)topUndo.InsertedLength : 0UL);
            }
        }

        bool insertedIsWhitespace = !insertedBytes.IsEmpty && IsUnicodeWhitespaceCluster(insertedBytes);

        if (allowCoalescing && _coalesceAllowed && _undoCount > 0)
        {
            int topIdx = (_undoHead + _undoCount - 1) & UndoRingMask;
            ref UndoEntry top = ref ring[topIdx];
            bool withinWindow = (ulong)(now - top.TimestampTicks) <= (ulong)CoalesceWindowTicks;

            if (withinWindow &&
                kind == UndoEditKind.TypingInsert &&
                top.Kind == UndoEditKind.TypingInsert &&
                top.HasInsertedBytesInSlab &&
                removedBytes.IsEmpty &&
                !ContainsNewline(insertedBytes) &&
                offset == top.Offset + top.InsertedLength &&
                beforeCaret == top.AfterCaret &&
                beforeAnchor == top.AfterAnchor &&
                !(top.LastInsertedWasWhitespace && !insertedIsWhitespace) &&
                top.RemovedLength + top.InsertedLength + insertedBytes.Length <= DefaultMaxUndoBytes)
            {
                if (EnsureSlabSpace(insertedBytes.Length, preserveTopEntry: true))
                {
                    ref UndoEntry refreshedTop = ref ring[(_undoHead + _undoCount - 1) & UndoRingMask];
                    WriteToSlab(_slabTail, insertedBytes);
                    _slabTail += (ulong)insertedBytes.Length;
                    refreshedTop.InsertedLength += insertedBytes.Length;
                    refreshedTop.AfterCaret = afterCaret;
                    refreshedTop.AfterAnchor = afterAnchor;
                    refreshedTop.TimestampTicks = now;
                    refreshedTop.LastInsertedWasWhitespace = insertedIsWhitespace;
                    return true;
                }
            }
            else if (withinWindow &&
                kind == UndoEditKind.DeleteBackward &&
                top.Kind == UndoEditKind.DeleteBackward &&
                top.InsertedLength == 0 &&
                insertedBytes.IsEmpty &&
                !ContainsNewline(removedBytes) &&
                offset + removedBytes.Length == top.Offset &&
                beforeCaret == top.AfterCaret &&
                beforeAnchor == top.AfterAnchor &&
                top.RemovedLength + removedBytes.Length <= DefaultMaxUndoBytes)
            {
                if (EnsureSlabSpace(removedBytes.Length, preserveTopEntry: true))
                {
                    ref UndoEntry refreshedTop = ref ring[(_undoHead + _undoCount - 1) & UndoRingMask];
                    ShiftSlabRangeForward(refreshedTop.SlabStart, refreshedTop.RemovedLength, removedBytes.Length);
                    WriteToSlab(refreshedTop.SlabStart, removedBytes);
                    _slabTail += (ulong)removedBytes.Length;
                    refreshedTop.Offset = offset;
                    refreshedTop.RemovedLength += removedBytes.Length;
                    refreshedTop.AfterCaret = afterCaret;
                    refreshedTop.AfterAnchor = afterAnchor;
                    refreshedTop.TimestampTicks = now;
                    return true;
                }
            }
            else if (withinWindow &&
                kind == UndoEditKind.DeleteForward &&
                top.Kind == UndoEditKind.DeleteForward &&
                top.InsertedLength == 0 &&
                insertedBytes.IsEmpty &&
                !ContainsNewline(removedBytes) &&
                offset == top.Offset &&
                beforeCaret == top.AfterCaret &&
                beforeAnchor == top.AfterAnchor &&
                top.RemovedLength + removedBytes.Length <= DefaultMaxUndoBytes)
            {
                if (EnsureSlabSpace(removedBytes.Length, preserveTopEntry: true))
                {
                    ref UndoEntry refreshedTop = ref ring[(_undoHead + _undoCount - 1) & UndoRingMask];
                    WriteToSlab(_slabTail, removedBytes);
                    _slabTail += (ulong)removedBytes.Length;
                    refreshedTop.RemovedLength += removedBytes.Length;
                    refreshedTop.AfterCaret = afterCaret;
                    refreshedTop.AfterAnchor = afterAnchor;
                    refreshedTop.TimestampTicks = now;
                    return true;
                }
            }
        }

        bool storeInsertedInSlab = (long)removedBytes.Length + insertedBytes.Length <= DefaultMaxUndoBytes;
        int totalSlabBytes = removedBytes.Length + (storeInsertedInSlab ? insertedBytes.Length : 0);

        if (_undoCount >= DefaultMaxUndoSteps)
        {
            EvictOldestUndoEntry();
        }

        _ = EnsureSlabSpace(totalSlabBytes, preserveTopEntry: false);

        ulong entryStart = _slabTail;
        if (removedBytes.Length > 0)
        {
            WriteToSlab(entryStart, removedBytes);
        }

        if (storeInsertedInSlab && insertedBytes.Length > 0)
        {
            WriteToSlab(entryStart + (ulong)removedBytes.Length, insertedBytes);
        }

        _slabTail = entryStart + (ulong)totalSlabBytes;
        int writeIdx = (_undoHead + _undoCount) & UndoRingMask;
        ring[writeIdx] = new UndoEntry
        {
            SlabStart = entryStart,
            TimestampTicks = now,
            Offset = offset,
            RemovedLength = removedBytes.Length,
            InsertedLength = insertedBytes.Length,
            BeforeCaret = beforeCaret,
            BeforeAnchor = beforeAnchor,
            AfterCaret = afterCaret,
            AfterAnchor = afterAnchor,
            Kind = kind,
            HasInsertedBytesInSlab = storeInsertedInSlab,
            LastInsertedWasWhitespace = insertedIsWhitespace,
        };
        _undoCount++;
        _coalesceAllowed = allowCoalescing && storeInsertedInSlab &&
            kind is UndoEditKind.TypingInsert or UndoEditKind.DeleteBackward or UndoEditKind.DeleteForward;
        return true;
    }

    private void EnsureUndoAllocated()
    {
        _undoRing ??= new UndoEntry[DefaultMaxUndoSteps];
        _slabPages ??= new byte[]?[SlabPageCount];
    }

    private bool EnsureSlabSpace(int additionalBytes, bool preserveTopEntry)
    {
        int minRemainingEntries = preserveTopEntry ? 1 : 0;
        while (_undoCount > minRemainingEntries &&
               (_slabTail - _slabHead) + (ulong)additionalBytes > DefaultMaxUndoBytes)
        {
            EvictOldestUndoEntry();
        }

        return (_slabTail - _slabHead) + (ulong)additionalBytes <= DefaultMaxUndoBytes;
    }

    private void EvictOldestUndoEntry()
    {
        if (_undoCount <= 0 || _undoRing is null)
        {
            return;
        }

        _undoHead = (_undoHead + 1) & UndoRingMask;
        _undoCount--;
        if (_undoCount == 0)
        {
            _slabHead = _slabTail;
        }
        else
        {
            _slabHead = _undoRing[_undoHead].SlabStart;
        }
    }

    private void WriteToSlab(ulong vAddr, ReadOnlySpan<byte> source)
    {
        byte[]?[] pages = _slabPages!;
        int remaining = source.Length;
        int srcOffset = 0;
        ulong cur = vAddr;

        while (remaining > 0)
        {
            int ringPos = (int)(cur & SlabRingMask);
            int pageIdx = ringPos >> SlabPageShift;
            int pageOffset = ringPos & SlabPageOffsetMask;
            byte[] page = pages[pageIdx] ??= new byte[SlabPageSizeBytes];
            int chunk = Math.Min(remaining, SlabPageSizeBytes - pageOffset);
            source.Slice(srcOffset, chunk).CopyTo(page.AsSpan(pageOffset, chunk));
            srcOffset += chunk;
            remaining -= chunk;
            cur += (ulong)chunk;
        }
    }

    private void ReadFromSlab(ulong vAddr, int length, Span<byte> destination)
    {
        byte[]?[] pages = _slabPages!;
        int remaining = length;
        int dstOffset = 0;
        ulong cur = vAddr;

        while (remaining > 0)
        {
            int ringPos = (int)(cur & SlabRingMask);
            int pageIdx = ringPos >> SlabPageShift;
            int pageOffset = ringPos & SlabPageOffsetMask;
            byte[] page = pages[pageIdx]!;
            int chunk = Math.Min(remaining, SlabPageSizeBytes - pageOffset);
            page.AsSpan(pageOffset, chunk).CopyTo(destination.Slice(dstOffset, chunk));
            dstOffset += chunk;
            remaining -= chunk;
            cur += (ulong)chunk;
        }
    }

    private void ShiftSlabRangeForward(ulong startAddr, int length, int shiftBy)
    {
        if (length <= 0 || shiftBy <= 0)
        {
            return;
        }

        Span<byte> chunkBuf = stackalloc byte[256];
        int remaining = length;
        while (remaining > 0)
        {
            int chunk = Math.Min(remaining, chunkBuf.Length);
            ulong srcAddr = startAddr + (ulong)(remaining - chunk);
            ReadFromSlab(srcAddr, chunk, chunkBuf[..chunk]);
            WriteToSlab(srcAddr + (ulong)shiftBy, chunkBuf[..chunk]);
            remaining -= chunk;
        }
    }

    private static bool ContainsNewline(ReadOnlySpan<byte> utf8)
    {
        for (int i = 0; i < utf8.Length; i++)
        {
            if (utf8[i] is (byte)'\n' or (byte)'\r')
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUnicodeWhitespaceCluster(ReadOnlySpan<byte> utf8)
    {
        if (utf8.IsEmpty)
        {
            return false;
        }

        byte b0 = utf8[0];
        if (b0 < 0x80)
        {
            return b0 is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r';
        }

        return System.Text.Rune.DecodeFromUtf8(utf8, out System.Text.Rune rune, out _) == System.Buffers.OperationStatus.Done &&
            System.Text.Rune.IsWhiteSpace(rune);
    }
}
