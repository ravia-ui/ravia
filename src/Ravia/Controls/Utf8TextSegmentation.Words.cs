using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Ravia;

public static partial class Utf8TextSegmentation
{
    private enum WordClusterKind : byte
    {
        Whitespace = 0,
        Newline = 1,
        Word = 2,
        CjkIdeograph = 3,
        Emoji = 4,
        Punctuation = 5,
    }

    /// <summary>
    /// Finds the next Unicode word boundary after <paramref name="byteIndex"/>, advancing across the current
    /// word/punctuation/ideograph/emoji token and any trailing horizontal whitespace on the same line (0 B GC).
    /// </summary>
    public static int FindNextWordBoundary(ReadOnlySpan<byte> utf8, int byteIndex)
    {
        if (utf8.IsEmpty || byteIndex >= utf8.Length)
        {
            return utf8.Length;
        }

        int pos = ClampToGraphemeBoundary(utf8, Math.Max(0, byteIndex));
        if (pos >= utf8.Length)
        {
            return utf8.Length;
        }

        Utf8GraphemeEnumerator e = EnumerateGraphemes(utf8[pos..]);
        if (!e.MoveNext())
        {
            return utf8.Length;
        }

        int firstStart = pos + e.CurrentByteStart;
        int firstEnd = firstStart + e.CurrentByteLength;
        WordClusterKind firstKind = ClassifyClusterInContext(utf8, firstStart, firstEnd);
        int cursor = firstEnd;

        if (firstKind is WordClusterKind.Whitespace or WordClusterKind.Newline)
        {
            while (e.MoveNext())
            {
                int cStart = pos + e.CurrentByteStart;
                int cEnd = cStart + e.CurrentByteLength;
                if (ClassifyClusterInContext(utf8, cStart, cEnd) != WordClusterKind.Whitespace)
                {
                    break;
                }

                cursor = cEnd;
            }

            return cursor;
        }

        bool canGroupRun = firstKind is WordClusterKind.Word or WordClusterKind.Punctuation;
        bool skippingTrailingSpace = !canGroupRun;

        while (e.MoveNext())
        {
            int cStart = pos + e.CurrentByteStart;
            int cEnd = cStart + e.CurrentByteLength;
            WordClusterKind kind = ClassifyClusterInContext(utf8, cStart, cEnd);
            if (!skippingTrailingSpace)
            {
                if (kind == firstKind)
                {
                    cursor = cEnd;
                    continue;
                }

                skippingTrailingSpace = true;
            }

            if (kind == WordClusterKind.Whitespace)
            {
                cursor = cEnd;
                continue;
            }

            break;
        }

        return cursor;
    }

    /// <summary>
    /// Finds the previous Unicode word boundary before <paramref name="byteIndex"/>, skipping preceding
    /// whitespace and stopping at the start of the preceding word/punctuation/ideograph/emoji token (<c>O(N)</c>, 0 B GC).
    /// </summary>
    public static int FindPrevWordBoundary(ReadOnlySpan<byte> utf8, int byteIndex)
    {
        if (utf8.IsEmpty || byteIndex <= 0)
        {
            return 0;
        }

        int limit = Math.Min(byteIndex, utf8.Length);
        while (limit > 0)
        {
            // Fast-skip trailing ASCII spaces/tabs/newlines when neither preceded by GB9b Prepend nor followed
            // by a non-ASCII GB9 combining mark attached to ASCII space (0x20).
            while (limit > 0 &&
                IsAsciiSpaceOrNewline(utf8[limit - 1]) &&
                (limit == utf8.Length || utf8[limit] < 0x80 || utf8[limit - 1] < 0x20) &&
                (limit == 1 || utf8[limit - 2] < 0x80))
            {
                limit--;
            }

            if (limit == 0)
            {
                return 0;
            }

            int sync = FindWordSyncBoundaryBackward(utf8, limit);
            Utf8GraphemeEnumerator e = EnumerateGraphemes(utf8[sync..]);
            bool hasNonSpaceToken = false;
            int lastTokenStart = sync;
            WordClusterKind activeRunKind = WordClusterKind.Whitespace;

            while (e.MoveNext())
            {
                int cStart = sync + e.CurrentByteStart;
                if (cStart >= limit)
                {
                    break;
                }

                int cEnd = cStart + e.CurrentByteLength;
                WordClusterKind kind = ClassifyClusterInContext(utf8, cStart, cEnd);
                if (kind is WordClusterKind.Whitespace or WordClusterKind.Newline)
                {
                    activeRunKind = WordClusterKind.Whitespace;
                    continue;
                }

                hasNonSpaceToken = true;
                if (kind is WordClusterKind.CjkIdeograph or WordClusterKind.Emoji || kind != activeRunKind)
                {
                    lastTokenStart = cStart;
                    activeRunKind = kind;
                }
            }

            if (hasNonSpaceToken)
            {
                return lastTokenStart;
            }

            limit = sync;
        }

        return 0;
    }

    /// <summary>
    /// Computes the start and end UTF-8 byte offsets of the Unicode word, CJK ideograph, emoji, punctuation,
    /// or whitespace run containing <paramref name="byteIndex"/> (for double-click word selection, 0 B GC).
    /// </summary>
    public static void FindWordBoundsAt(ReadOnlySpan<byte> utf8, int byteIndex, out int startByte, out int endByte)
    {
        if (utf8.IsEmpty)
        {
            startByte = 0;
            endByte = 0;
            return;
        }

        int pos = ClampToGraphemeBoundary(utf8, Math.Clamp(byteIndex, 0, utf8.Length));
        if (pos >= utf8.Length)
        {
            pos = FindPrevGraphemeBoundary(utf8, utf8.Length);
        }

        int posEnd = FindNextGraphemeBoundary(utf8, pos);
        WordClusterKind targetKind = ClassifyClusterInContext(utf8, pos, posEnd);
        if (targetKind is WordClusterKind.CjkIdeograph or WordClusterKind.Emoji)
        {
            startByte = pos;
            endByte = posEnd;
            return;
        }

        // Walk forward across matching clusters.
        int end = posEnd;
        Utf8GraphemeEnumerator forward = EnumerateGraphemes(utf8[posEnd..]);
        while (forward.MoveNext())
        {
            int cStart = posEnd + forward.CurrentByteStart;
            int cEnd = cStart + forward.CurrentByteLength;
            if (ClassifyClusterInContext(utf8, cStart, cEnd) != targetKind)
            {
                break;
            }

            end = cEnd;
        }

        // Walk backward from the nearest word-sync barrier in a single O(N) forward pass up to pos.
        int start = pos;
        int cursor = pos;
        while (cursor > 0)
        {
            int sync = FindWordSyncBoundaryBackward(utf8, cursor);
            Utf8GraphemeEnumerator seg = EnumerateGraphemes(utf8[sync..]);
            int runStart = cursor;
            bool inMatchingTail = false;

            while (seg.MoveNext())
            {
                int cStart = sync + seg.CurrentByteStart;
                if (cStart >= cursor)
                {
                    break;
                }

                int cEnd = cStart + seg.CurrentByteLength;
                if (ClassifyClusterInContext(utf8, cStart, cEnd) == targetKind)
                {
                    if (!inMatchingTail)
                    {
                        runStart = cStart;
                        inMatchingTail = true;
                    }
                }
                else
                {
                    inMatchingTail = false;
                    runStart = cursor;
                }
            }

            if (!inMatchingTail)
            {
                break;
            }

            start = runStart;
            if (runStart > sync || sync == 0)
            {
                break;
            }

            cursor = sync;
        }

        startByte = start;
        endByte = end;
    }

    private static int FindWordSyncBoundaryBackward(ReadOnlySpan<byte> utf8, int fromIndex)
    {
        int i = Math.Clamp(fromIndex, 0, utf8.Length) - 1;
        while (i > 0)
        {
            byte prev = utf8[i - 1];
            if (prev <= 0x20 || prev == 0x7F)
            {
                if (prev == (byte)'\r' && utf8[i] == (byte)'\n')
                {
                    i--;
                    continue;
                }

                // Control (< 0x20 or 0x7F) always breaks before & after (GB4); space (0x20) breaks before utf8[i]
                // only when utf8[i] is ASCII (< 0x80, so no GB9 Extend/ZWJ/SpacingMark attaches to ' ') and ' '
                // itself is not preceded by a GB9b Prepend rune.
                if (prev < 0x20 || prev == 0x7F || (utf8[i] < 0x80 && (i - 1 == 0 || utf8[i - 2] < 0x80)))
                {
                    return i;
                }
            }

            i--;
        }

        return 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsAsciiSpaceOrNewline(byte b) =>
        b is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r';

    private static WordClusterKind ClassifyClusterInContext(ReadOnlySpan<byte> utf8, int clusterStart, int clusterEnd)
    {
        Rune first = DecodeFirstRuneOrReplacement(utf8.Slice(clusterStart, clusterEnd - clusterStart));
        if (IsNewlineRune(first))
        {
            return WordClusterKind.Newline;
        }

        if (Rune.IsWhiteSpace(first))
        {
            return WordClusterKind.Whitespace;
        }

        if (IsCjkIdeograph(first))
        {
            return WordClusterKind.CjkIdeograph;
        }

        if (IsEmojiCluster(utf8.Slice(clusterStart, clusterEnd - clusterStart), first))
        {
            return WordClusterKind.Emoji;
        }

        if (IsCoreWordRune(first))
        {
            return WordClusterKind.Word;
        }

        if (IsMidWordCandidate(first) &&
            clusterStart > 0 &&
            clusterEnd < utf8.Length &&
            TryGetFlankingBaseRunes(utf8, clusterStart, clusterEnd, out Rune prevBase, out Rune nextBase))
        {
            if (first.Value == ',')
            {
                if (Rune.IsNumber(prevBase) && Rune.IsNumber(nextBase))
                {
                    return WordClusterKind.Word;
                }
            }
            else if (first.Value == '.')
            {
                if (IsCoreLetterOrNumber(prevBase) && IsCoreLetterOrNumber(nextBase))
                {
                    return WordClusterKind.Word;
                }
            }
            else if (IsNonCjkLetter(prevBase) && IsNonCjkLetter(nextBase))
            {
                return WordClusterKind.Word;
            }
        }

        return WordClusterKind.Punctuation;
    }

    private static bool TryGetFlankingBaseRunes(
        ReadOnlySpan<byte> utf8,
        int clusterStart,
        int clusterEnd,
        out Rune prevBase,
        out Rune nextBase)
    {
        int prevClusterStart = FindPrevGraphemeBoundary(utf8, clusterStart);
        prevBase = DecodeFirstRuneOrReplacement(utf8.Slice(prevClusterStart, clusterStart - prevClusterStart));
        nextBase = DecodeFirstRuneOrReplacement(utf8[clusterEnd..]);
        return true;
    }

    private static Rune DecodeFirstRuneOrReplacement(ReadOnlySpan<byte> slice)
    {
        if (slice.IsEmpty)
        {
            return Rune.ReplacementChar;
        }

        byte b = slice[0];
        if (b < 0x80)
        {
            return new Rune(b);
        }

        OperationStatus status = Rune.DecodeFromUtf8(slice, out Rune rune, out int consumed);
        return status == OperationStatus.Done && consumed > 0 ? rune : Rune.ReplacementChar;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsNewlineRune(Rune r) =>
        r.Value is '\n' or '\r' or 0x0085 or 0x2028 or 0x2029;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsCjkIdeograph(Rune r)
    {
        int v = r.Value;
        return (v >= 0x3400 && v <= 0x4DBF) ||
            (v >= 0x4E00 && v <= 0x9FFF) ||
            (v >= 0xF900 && v <= 0xFAFF) ||
            (v >= 0x20000 && v <= 0x323AF);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsNonCjkLetter(Rune r) =>
        Rune.IsLetter(r) && !IsCjkIdeograph(r);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsCoreLetterOrNumber(Rune r) =>
        IsNonCjkLetter(r) || Rune.IsNumber(r);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsCoreWordRune(Rune r) =>
        IsCoreLetterOrNumber(r) || Rune.GetUnicodeCategory(r) == UnicodeCategory.ConnectorPunctuation;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsMidWordCandidate(Rune r) =>
        r.Value is '\'' or '\u2019' or '\u2018' or ':' or '.' or ',' or '\u00B7' or '\u05F4' or '\u0387';

    private static bool IsEmojiCluster(ReadOnlySpan<byte> cluster, Rune first)
    {
        int v = first.Value;
        if ((v >= 0x1F1E6 && v <= 0x1F1FF) ||
            (v >= 0x1F000 && v <= 0x1FAFF) ||
            (v >= 0x2600 && v <= 0x27BF) ||
            (v >= 0x2300 && v <= 0x23FF) ||
            v is 0x2B50 or 0x2B55)
        {
            return true;
        }

        // Check multi-scalar sequences for ZWJ (U+200D), Emoji VS16 (U+FE0F), or Combining Enclosing Keycap (U+20E3).
        int pos = first.Utf8SequenceLength;
        while (pos < cluster.Length)
        {
            OperationStatus status = Rune.DecodeFromUtf8(cluster[pos..], out Rune next, out int consumed);
            if (status != OperationStatus.Done || consumed <= 0)
            {
                pos++;
                continue;
            }

            if (next.Value is 0x200D or 0xFE0F or 0x20E3)
            {
                return true;
            }

            pos += consumed;
        }

        return false;
    }
}
