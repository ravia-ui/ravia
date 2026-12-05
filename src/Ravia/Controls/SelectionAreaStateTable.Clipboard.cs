using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Ravia;

public sealed partial class SelectionAreaStateTable
{
    /// <summary>
    /// Extracts the currently selected multi-node text as UTF-8 into a reusable growable scratch
    /// buffer (<c>0</c> silent truncation, <c>0 B</c> per-frame GC in steady state).
    /// </summary>
    public bool TryExtractSelectedUtf8(FrameArena arena, out ReadOnlySpan<byte> utf8)
    {
        ArgumentNullException.ThrowIfNull(arena);
        utf8 = ReadOnlySpan<byte>.Empty;
        int areaIdx = ResolveAreaWithSelection();
        if (areaIdx < 0)
        {
            return false;
        }

        ref readonly AreaScope area = ref _areas[areaIdx];
        if (!TryGetNormalizedRange(in area, out int startIdx, out int startByte, out int endIdx, out int endByte))
        {
            return false;
        }

        ReadOnlySpan<byte> slab = arena.ActiveUtf8Bytes;
        int totalBytes = 0;
        int segments = 0;
        for (int eIdx = startIdx; eIdx <= endIdx; eIdx++)
        {
            ref readonly SelectableTextEntry entry = ref _entries[eIdx];
            if (entry.AreaIndex != areaIdx || entry.TextUtf8Length == 0)
            {
                continue;
            }

            if ((ulong)entry.TextUtf8Offset + entry.TextUtf8Length > (ulong)slab.Length)
            {
                continue;
            }

            int maxLen = (int)entry.TextUtf8Length;
            ReadOnlySpan<byte> text = slab.Slice((int)entry.TextUtf8Offset, maxLen);
            int s = ClampToUtf8Boundary(text, Math.Clamp(eIdx == startIdx ? startByte : 0, 0, maxLen));
            int e = ClampToUtf8Boundary(text, Math.Clamp(eIdx == endIdx ? endByte : maxLen, 0, maxLen));
            if (e > s)
            {
                if (segments > 0)
                {
                    totalBytes += 1; // '\n' between distinct text nodes
                }

                totalBytes += e - s;
                segments++;
            }
        }

        if (totalBytes == 0)
        {
            return false;
        }

        if (_clipboardScratch.Length < totalBytes)
        {
            int nextSize = _clipboardScratch.Length;
            while (nextSize < totalBytes)
            {
                nextSize *= 2;
            }

            _clipboardScratch = new byte[nextSize];
        }

        int cursor = 0;
        segments = 0;
        for (int eIdx = startIdx; eIdx <= endIdx; eIdx++)
        {
            ref readonly SelectableTextEntry entry = ref _entries[eIdx];
            if (entry.AreaIndex != areaIdx || entry.TextUtf8Length == 0)
            {
                continue;
            }

            if ((ulong)entry.TextUtf8Offset + entry.TextUtf8Length > (ulong)slab.Length)
            {
                continue;
            }

            int maxLen = (int)entry.TextUtf8Length;
            ReadOnlySpan<byte> text = slab.Slice((int)entry.TextUtf8Offset, maxLen);
            int s = ClampToUtf8Boundary(text, Math.Clamp(eIdx == startIdx ? startByte : 0, 0, maxLen));
            int e = ClampToUtf8Boundary(text, Math.Clamp(eIdx == endIdx ? endByte : maxLen, 0, maxLen));
            if (e > s)
            {
                if (segments > 0)
                {
                    _clipboardScratch[cursor++] = (byte)'\n';
                }

                text.Slice(s, e - s).CopyTo(_clipboardScratch.AsSpan(cursor));
                cursor += e - s;
                segments++;
            }
        }

        utf8 = _clipboardScratch.AsSpan(0, cursor);
        return cursor > 0;
    }

    /// <summary>Returns the currently selected text as a managed <see cref="string"/> (or <see cref="string.Empty"/> when empty).</summary>
    public string GetSelectedText(FrameArena arena) =>
        TryExtractSelectedUtf8(arena, out ReadOnlySpan<byte> utf8) ? Encoding.UTF8.GetString(utf8) : string.Empty;

    /// <summary>Finds Unicode-aware UTF-8 byte boundaries of the word containing <paramref name="byteOffset"/> (0 B GC).</summary>
    public static void FindWordRange(ReadOnlySpan<byte> utf8, int byteOffset, out int startByte, out int endByte)
    {
        if (utf8.IsEmpty)
        {
            startByte = 0;
            endByte = 0;
            return;
        }

        int pos = ClampToUtf8Boundary(utf8, Math.Clamp(byteOffset, 0, utf8.Length));
        if (pos == utf8.Length && pos > 0)
        {
            pos = PrevCharBoundary(utf8, pos);
        }

        WordClass targetClass = ClassifyWordAt(utf8, pos, out int targetEnd);
        startByte = pos;
        while (startByte > 0)
        {
            int prev = PrevCharBoundary(utf8, startByte);
            if (ClassifyWordAt(utf8, prev, out _) != targetClass)
            {
                break;
            }

            startByte = prev;
        }

        endByte = targetEnd;
        while (endByte < utf8.Length)
        {
            if (ClassifyWordAt(utf8, endByte, out int nextEnd) != targetClass)
            {
                break;
            }

            endByte = nextEnd;
        }
    }

    private enum WordClass : byte
    {
        Whitespace = 0,
        Word = 1,
        Cjk = 2,
        Emoji = 3,
        Punctuation = 4,
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static WordClass ClassifyWordAt(ReadOnlySpan<byte> utf8, int index, out int nextIndex)
    {
        if (Rune.DecodeFromUtf8(utf8.Slice(index), out Rune rune, out int consumed) != System.Buffers.OperationStatus.Done || consumed <= 0)
        {
            nextIndex = NextCharBoundary(utf8, index);
            return WordClass.Punctuation;
        }

        nextIndex = index + consumed;
        int cp = rune.Value;
        if (Rune.IsWhiteSpace(rune))
        {
            return WordClass.Whitespace;
        }

        if (IsEmojiCodePoint(cp))
        {
            return WordClass.Emoji;
        }

        if (IsCjkCodePoint(cp))
        {
            return WordClass.Cjk;
        }

        if (cp == '_' || Rune.IsLetterOrDigit(rune))
        {
            return WordClass.Word;
        }

        UnicodeCategory cat = Rune.GetUnicodeCategory(rune);
        return cat switch
        {
            UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark
                or UnicodeCategory.ConnectorPunctuation => WordClass.Word,
            UnicodeCategory.OtherSymbol => WordClass.Emoji,
            _ => WordClass.Punctuation,
        };
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsCjkCodePoint(int cp) =>
        (cp >= 0x3040 && cp <= 0x30FF) || // Hiragana & Katakana
        (cp >= 0x3400 && cp <= 0x4DBF) || // CJK Extension A
        (cp >= 0x4E00 && cp <= 0x9FFF) || // CJK Unified Ideographs
        (cp >= 0xAC00 && cp <= 0xD7AF) || // Hangul Syllables
        (cp >= 0xF900 && cp <= 0xFAFF) || // CJK Compatibility Ideographs
        (cp >= 0x20000 && cp <= 0x2EBEF); // CJK Extensions B..F

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsEmojiCodePoint(int cp) =>
        cp >= 0x1F000 ||
        cp == 0x200D ||
        cp == 0xFE0F ||
        (cp >= 0x2600 && cp <= 0x27BF);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ClampToUtf8Boundary(ReadOnlySpan<byte> utf8, int index)
    {
        int idx = Math.Clamp(index, 0, utf8.Length);
        while (idx > 0 && idx < utf8.Length && (utf8[idx] & 0xC0) == 0x80)
        {
            idx--;
        }

        return idx;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int PrevCharBoundary(ReadOnlySpan<byte> utf8, int index)
    {
        int idx = Math.Clamp(index, 0, utf8.Length);
        if (idx <= 0)
        {
            return 0;
        }

        idx--;
        while (idx > 0 && (utf8[idx] & 0xC0) == 0x80)
        {
            idx--;
        }

        return idx;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int NextCharBoundary(ReadOnlySpan<byte> utf8, int index)
    {
        int idx = Math.Clamp(index, 0, utf8.Length);
        if (idx >= utf8.Length)
        {
            return utf8.Length;
        }

        idx++;
        while (idx < utf8.Length && (utf8[idx] & 0xC0) == 0x80)
        {
            idx++;
        }

        return idx;
    }
}
