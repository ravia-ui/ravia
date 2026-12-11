using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Ravia;

/// <summary>
/// Zero-allocation UTF-8 text segmentation utilities implementing Unicode Standard Annex #29
/// extended grapheme cluster and Unicode word-boundary navigation over <see cref="ReadOnlySpan{T}"/>.
/// </summary>
public static partial class Utf8TextSegmentation
{
    private const int WindowCharCapacity = 128;

    [InlineArray(WindowCharCapacity)]
    private struct CharWindowBuffer
    {
        private char _element0;
    }

    [InlineArray(WindowCharCapacity + 1)]
    private struct OffsetWindowBuffer
    {
        private int _element0;
    }

    /// <summary>
    /// Stack-only streaming UAX #29 extended grapheme cluster enumerator over UTF-8 bytes (<c>O(N)</c>, 0 B GC).
    /// </summary>
    public ref struct Utf8GraphemeEnumerator
    {
        private readonly ReadOnlySpan<byte> _utf8;
        private int _pos;
        private int _currentStart;
        private int _currentLength;
        private int _winCharOffset;
        private int _winCharCount;
        private int _winEndByte;
        private CharWindowBuffer _winChars;
        private OffsetWindowBuffer _winByteOffsets;

        internal Utf8GraphemeEnumerator(ReadOnlySpan<byte> utf8)
        {
            _utf8 = utf8;
            _pos = 0;
            _currentStart = 0;
            _currentLength = 0;
            _winCharOffset = 0;
            _winCharCount = 0;
            _winEndByte = 0;
            _winChars = default;
            _winByteOffsets = default;
        }

        /// <summary>UTF-8 start byte index of the current extended grapheme cluster.</summary>
        public readonly int CurrentByteStart => _currentStart;

        /// <summary>UTF-8 byte length of the current extended grapheme cluster.</summary>
        public readonly int CurrentByteLength => _currentLength;

        /// <summary>Advances to the next UAX #29 extended grapheme cluster in the UTF-8 span (0 B GC).</summary>
        public bool MoveNext()
        {
            if (_pos >= _utf8.Length)
            {
                _currentStart = _utf8.Length;
                _currentLength = 0;
                return false;
            }

            if (_winCharOffset < _winCharCount)
            {
                ReadOnlySpan<char> windowChars = _winChars;
                ReadOnlySpan<int> windowOffsets = _winByteOffsets;
                int elemChars = StringInfo.GetNextTextElementLength(
                    windowChars.Slice(_winCharOffset, _winCharCount - _winCharOffset));
                if (_winCharOffset + elemChars < _winCharCount ||
                    _winEndByte >= _utf8.Length ||
                    IsGraphemeSyncBoundary(_utf8, _winEndByte))
                {
                    int startByte = windowOffsets[_winCharOffset];
                    int endByte = windowOffsets[_winCharOffset + elemChars];
                    _winCharOffset += elemChars;
                    _pos = endByte;
                    _currentStart = startByte;
                    _currentLength = endByte - startByte;
                    return true;
                }

                // Remainder reached the window edge without a guaranteed break; refill starting at _pos.
                _winCharOffset = 0;
                _winCharCount = 0;
            }

            byte b0 = _utf8[_pos];
            if (b0 < 0x80)
            {
                if (b0 == (byte)'\r')
                {
                    int crlfLen = (_pos + 1 < _utf8.Length && _utf8[_pos + 1] == (byte)'\n') ? 2 : 1;
                    _currentStart = _pos;
                    _currentLength = crlfLen;
                    _pos += crlfLen;
                    return true;
                }

                // GB4/GB5/GB999: ASCII control or printable ASCII followed by ASCII/EOF never joins forward.
                if (b0 < 0x20 || b0 == 0x7F || _pos + 1 >= _utf8.Length || _utf8[_pos + 1] < 0x80)
                {
                    _currentStart = _pos;
                    _currentLength = 1;
                    _pos += 1;
                    return true;
                }
            }

            FillWindowFrom(_pos);
            ReadOnlySpan<char> filledChars = _winChars;
            ReadOnlySpan<int> filledOffsets = _winByteOffsets;
            int firstChars = StringInfo.GetNextTextElementLength(filledChars[.._winCharCount]);
            if (firstChars < _winCharCount ||
                _winEndByte >= _utf8.Length ||
                IsGraphemeSyncBoundary(_utf8, _winEndByte))
            {
                int startByte = filledOffsets[0];
                int endByte = filledOffsets[firstChars];
                _winCharOffset = firstChars;
                _pos = endByte;
                _currentStart = startByte;
                _currentLength = endByte - startByte;
                return true;
            }

            // Pathological single grapheme cluster exceeding WindowCharCapacity UTF-16 code units (e.g., >128 combining marks).
            _winCharOffset = 0;
            _winCharCount = 0;
            int megaBytes = MeasureMegaClusterByteLength(_utf8[_pos..]);
            _currentStart = _pos;
            _currentLength = megaBytes;
            _pos += megaBytes;
            return true;
        }

        private void FillWindowFrom(int startByte)
        {
            Span<char> chars = _winChars;
            Span<int> offsets = _winByteOffsets;
            int charIdx = 0;
            int byteCursor = startByte;
            offsets[0] = byteCursor;

            while (byteCursor < _utf8.Length && charIdx < WindowCharCapacity)
            {
                byte b = _utf8[byteCursor];
                if (b < 0x80)
                {
                    chars[charIdx] = (char)b;
                    byteCursor++;
                    offsets[charIdx + 1] = byteCursor;
                    charIdx++;

                    // Stop refilling once we re-enter an ASCII-to-ASCII sync boundary so subsequent ASCII runs take the O(1) path.
                    if (byteCursor < _utf8.Length && IsGraphemeSyncBoundary(_utf8, byteCursor) && _utf8[byteCursor] < 0x80)
                    {
                        break;
                    }

                    continue;
                }

                OperationStatus status = Rune.DecodeFromUtf8(_utf8[byteCursor..], out Rune rune, out int consumed);
                if (status != OperationStatus.Done || consumed <= 0)
                {
                    int step = consumed > 0 ? consumed : 1;
                    chars[charIdx] = '\uFFFD';
                    byteCursor += step;
                    offsets[charIdx + 1] = byteCursor;
                    charIdx++;
                    continue;
                }

                int utf16Len = rune.Utf16SequenceLength;
                if (charIdx + utf16Len > WindowCharCapacity)
                {
                    break;
                }

                if (utf16Len == 1)
                {
                    chars[charIdx] = (char)rune.Value;
                    byteCursor += consumed;
                    offsets[charIdx + 1] = byteCursor;
                    charIdx++;
                }
                else
                {
                    _ = rune.EncodeToUtf16(chars.Slice(charIdx, 2));
                    offsets[charIdx + 1] = byteCursor;
                    byteCursor += consumed;
                    offsets[charIdx + 2] = byteCursor;
                    charIdx += 2;
                }
            }

            _winCharOffset = 0;
            _winCharCount = charIdx;
            _winEndByte = byteCursor;
        }
    }

    /// <summary>Creates a zero-allocation streaming <see cref="Utf8GraphemeEnumerator"/> over <paramref name="utf8"/>.</summary>
    public static Utf8GraphemeEnumerator EnumerateGraphemes(ReadOnlySpan<byte> utf8) => new(utf8);

    /// <summary>
    /// Clamps <paramref name="byteIndex"/> backward to the nearest valid UAX #29 extended grapheme cluster
    /// boundary in <c>[0, utf8.Length]</c> (0 B GC).
    /// </summary>
    public static int ClampToGraphemeBoundary(ReadOnlySpan<byte> utf8, int byteIndex)
    {
        if (utf8.IsEmpty || byteIndex <= 0)
        {
            return 0;
        }

        if (byteIndex >= utf8.Length)
        {
            return utf8.Length;
        }

        if (IsGraphemeSyncBoundary(utf8, byteIndex))
        {
            return byteIndex;
        }

        int sync = FindGraphemeSyncBoundaryBackward(utf8, byteIndex);
        Utf8GraphemeEnumerator e = EnumerateGraphemes(utf8[sync..]);
        while (e.MoveNext())
        {
            int cStart = sync + e.CurrentByteStart;
            int cEnd = cStart + e.CurrentByteLength;
            if (cEnd == byteIndex)
            {
                return byteIndex;
            }

            if (cEnd > byteIndex)
            {
                return cStart;
            }
        }

        return utf8.Length;
    }

    /// <summary>
    /// Returns the largest valid UAX #29 extended grapheme cluster boundary byte offset <c>&lt;= maxBytes</c>
    /// in <paramref name="utf8"/> (0 B GC).
    /// </summary>
    public static int ClampLengthToGraphemeBoundary(ReadOnlySpan<byte> utf8, int maxBytes)
    {
        if (utf8.IsEmpty || maxBytes <= 0)
        {
            return 0;
        }

        if (maxBytes >= utf8.Length)
        {
            return utf8.Length;
        }

        return ClampToGraphemeBoundary(utf8, maxBytes);
    }

    /// <summary>
    /// Returns the byte offset of the next UAX #29 extended grapheme cluster boundary strictly after
    /// <paramref name="byteIndex"/> (or <c>utf8.Length</c> when at the end, 0 B GC).
    /// </summary>
    public static int FindNextGraphemeBoundary(ReadOnlySpan<byte> utf8, int byteIndex)
    {
        if (utf8.IsEmpty || byteIndex >= utf8.Length)
        {
            return utf8.Length;
        }

        int clamped = Math.Max(0, byteIndex);
        if (IsGraphemeSyncBoundary(utf8, clamped))
        {
            Utf8GraphemeEnumerator fast = EnumerateGraphemes(utf8[clamped..]);
            return fast.MoveNext() ? clamped + fast.CurrentByteStart + fast.CurrentByteLength : utf8.Length;
        }

        int sync = FindGraphemeSyncBoundaryBackward(utf8, clamped);
        Utf8GraphemeEnumerator e = EnumerateGraphemes(utf8[sync..]);
        while (e.MoveNext())
        {
            int cEnd = sync + e.CurrentByteStart + e.CurrentByteLength;
            if (cEnd > clamped)
            {
                return cEnd;
            }
        }

        return utf8.Length;
    }

    /// <summary>
    /// Returns the byte offset of the previous UAX #29 extended grapheme cluster boundary strictly before
    /// <paramref name="byteIndex"/> (or <c>0</c> when at the start, 0 B GC).
    /// </summary>
    public static int FindPrevGraphemeBoundary(ReadOnlySpan<byte> utf8, int byteIndex)
    {
        if (utf8.IsEmpty || byteIndex <= 0)
        {
            return 0;
        }

        int target = Math.Min(byteIndex, utf8.Length);
        byte prev = utf8[target - 1];
        if (prev < 0x80)
        {
            if (prev == (byte)'\n' && target >= 2 && utf8[target - 2] == (byte)'\r')
            {
                return target - 2;
            }

            if (prev < 0x20 || prev == 0x7F)
            {
                return target - 1;
            }

            // Printable ASCII at target - 1 is guaranteed not to be preceded by GB9b Prepend when target == 1 or utf8[target - 2] < 0x80.
            if (target == 1 || utf8[target - 2] < 0x80)
            {
                return target - 1;
            }
        }

        int sync = FindGraphemeSyncBoundaryBackward(utf8, target - 1);
        Utf8GraphemeEnumerator e = EnumerateGraphemes(utf8[sync..]);
        int bestStart = sync;
        while (e.MoveNext())
        {
            int cStart = sync + e.CurrentByteStart;
            if (cStart >= target)
            {
                break;
            }

            bestStart = cStart;
        }

        return bestStart;
    }

    /// <summary>Counts the number of UAX #29 extended grapheme clusters in <paramref name="utf8"/> (<c>O(N)</c>, 0 B GC).</summary>
    public static int CountGraphemes(ReadOnlySpan<byte> utf8)
    {
        if (utf8.IsEmpty)
        {
            return 0;
        }

        int count = 0;
        Utf8GraphemeEnumerator e = EnumerateGraphemes(utf8);
        while (e.MoveNext())
        {
            count++;
        }

        return count;
    }

    /// <summary>Maps a zero-based UAX #29 extended grapheme cluster index to its UTF-8 byte offset (<c>O(N)</c>, 0 B GC).</summary>
    public static int GraphemeIndexToByteOffset(ReadOnlySpan<byte> utf8, int graphemeIndex)
    {
        if (utf8.IsEmpty || graphemeIndex <= 0)
        {
            return 0;
        }

        int seen = 0;
        Utf8GraphemeEnumerator e = EnumerateGraphemes(utf8);
        while (e.MoveNext())
        {
            if (seen == graphemeIndex)
            {
                return e.CurrentByteStart;
            }

            seen++;
        }

        return utf8.Length;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsGraphemeSyncBoundary(ReadOnlySpan<byte> utf8, int index)
    {
        if (index <= 0 || index >= utf8.Length)
        {
            return true;
        }

        byte cur = utf8[index];
        if ((cur & 0xC0) == 0x80)
        {
            return false;
        }

        byte prev = utf8[index - 1];
        if (prev == (byte)'\r' && cur == (byte)'\n')
        {
            return false;
        }

        // GB4 / GB5: Control, CR, and LF always break before and after (except CR x LF handled above).
        if (prev < 0x20 || prev == 0x7F || cur < 0x20 || cur == 0x7F)
        {
            return true;
        }

        // Two adjacent printable ASCII bytes always break (GB999; ASCII has no Prepend/Extend/ZWJ).
        return prev < 0x80 && cur < 0x80;
    }

    private static int FindGraphemeSyncBoundaryBackward(ReadOnlySpan<byte> utf8, int fromIndex)
    {
        int i = Math.Clamp(fromIndex, 0, utf8.Length);
        while (i > 0 && !IsGraphemeSyncBoundary(utf8, i))
        {
            i--;
        }

        return i;
    }

    private static unsafe int MeasureMegaClusterByteLength(ReadOnlySpan<byte> slice)
    {
        int capacity = WindowCharCapacity * 4;
        while (true)
        {
            char* charsPtr = null;
            int* offsetsPtr = null;
            try
            {
                charsPtr = (char*)NativeMemory.Alloc((nuint)capacity, (nuint)sizeof(char));
                offsetsPtr = (int*)NativeMemory.Alloc((nuint)(capacity + 1), (nuint)sizeof(int));
                Span<char> chars = new(charsPtr, capacity);
                Span<int> offsets = new(offsetsPtr, capacity + 1);
                int charIdx = 0;
                int byteCursor = 0;
                offsets[0] = 0;

                while (byteCursor < slice.Length && charIdx < capacity)
                {
                    OperationStatus status = Rune.DecodeFromUtf8(slice[byteCursor..], out Rune rune, out int consumed);
                    if (status != OperationStatus.Done || consumed <= 0)
                    {
                        int step = consumed > 0 ? consumed : 1;
                        chars[charIdx] = '\uFFFD';
                        byteCursor += step;
                        offsets[charIdx + 1] = byteCursor;
                        charIdx++;
                        continue;
                    }

                    int utf16Len = rune.Utf16SequenceLength;
                    if (charIdx + utf16Len > capacity)
                    {
                        break;
                    }

                    if (utf16Len == 1)
                    {
                        chars[charIdx] = (char)rune.Value;
                        byteCursor += consumed;
                        offsets[charIdx + 1] = byteCursor;
                        charIdx++;
                    }
                    else
                    {
                        _ = rune.EncodeToUtf16(chars.Slice(charIdx, 2));
                        offsets[charIdx + 1] = byteCursor;
                        byteCursor += consumed;
                        offsets[charIdx + 2] = byteCursor;
                        charIdx += 2;
                    }
                }

                int elemChars = StringInfo.GetNextTextElementLength(chars[..charIdx]);
                if (elemChars < charIdx || byteCursor >= slice.Length)
                {
                    return offsets[elemChars];
                }
            }
            finally
            {
                if (offsetsPtr != null)
                {
                    NativeMemory.Free(offsetsPtr);
                }

                if (charsPtr != null)
                {
                    NativeMemory.Free(charsPtr);
                }
            }

            if (capacity >= int.MaxValue / 4)
            {
                return slice.Length;
            }

            capacity *= 2;
        }
    }
}
