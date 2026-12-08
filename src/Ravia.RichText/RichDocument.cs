using System.Text;

namespace Ravia.RichText;

/// <summary>
/// Reactive, zero-reflection rich-text document model composed of <see cref="RichBlock"/> paragraphs
/// with bounded undo/redo history (<see cref="MaxUndoDepth"/>) and Safe HTML / Markdown codecs.
/// </summary>
public sealed class RichDocument : RaviaObservable
{
    /// <summary>Maximum number of undo snapshots retained in memory.</summary>
    public const int MaxUndoDepth = 100;

    private readonly List<RichBlock> _blocks = [];
    private readonly List<RichDocumentSnapshot> _undoStack = [];
    private readonly List<RichDocumentSnapshot> _redoStack = [];
    private RichDocumentSelection _selection = RichDocumentSelection.Collapsed(0, 0);
    private uint _version = 1;

    /// <summary>Creates a <see cref="RichDocument"/> containing a single empty paragraph.</summary>
    public RichDocument()
    {
        _blocks.Add(new RichBlock(RichBlockKind.Paragraph));
    }

    /// <summary>Creates a <see cref="RichDocument"/> populated from plain text split on newlines.</summary>
    public static RichDocument FromPlainText(string? text) => RichDocumentMarkdownCodec.FromPlainText(text);

    /// <summary>Creates a <see cref="RichDocument"/> parsed from Markdown.</summary>
    public static RichDocument FromMarkdown(string? markdown) => RichDocumentMarkdownCodec.FromMarkdown(markdown);

    /// <summary>Creates a <see cref="RichDocument"/> parsed and sanitized from untrusted HTML.</summary>
    public static RichDocument FromHtml(string? html) => RichDocumentHtmlCodec.FromHtml(html);

    /// <summary>Monotonic document revision incremented on every structural or formatting mutation.</summary>
    public uint Version => _version;

    /// <summary>Number of blocks in this document (always <c>&gt;= 1</c>).</summary>
    public int BlockCount => _blocks.Count;

    /// <summary>Read-only list of blocks in document order.</summary>
    public IReadOnlyList<RichBlock> Blocks => _blocks;

    /// <summary>Active document selection or caret position.</summary>
    public RichDocumentSelection Selection
    {
        get => _selection;
        set
        {
            RichDocumentSelection clamped = ClampSelection(value);
            if (_selection != clamped)
            {
                _selection = clamped;
                NotifyChanged();
            }
        }
    }

    /// <summary>Returns <c>true</c> when at least one undo snapshot is available.</summary>
    public bool CanUndo => _undoStack.Count > 0;

    /// <summary>Returns <c>true</c> when at least one redo snapshot is available.</summary>
    public bool CanRedo => _redoStack.Count > 0;

    /// <summary>Gets the block at <paramref name="index"/>.</summary>
    public RichBlock GetBlock(int index) => _blocks[index];

    /// <summary>Exports this document as newline-delimited plain text.</summary>
    public string ToPlainText() => RichDocumentMarkdownCodec.ToPlainText(this);

    /// <summary>Exports this document as Markdown.</summary>
    public string ToMarkdown() => RichDocumentMarkdownCodec.ToMarkdown(this);

    /// <summary>Exports this document as sanitized Safe HTML.</summary>
    public string ToHtml() => RichDocumentHtmlCodec.ToHtml(this);

    /// <summary>Returns <c>true</c> when <paramref name="mark"/> is active across the specified or current selection.</summary>
    public bool HasMark(RichInlineMarks mark, RichDocumentSelection? range = null)
    {
        RichDocumentSelection target = ClampSelection(range ?? _selection);
        RichDocumentPosition start = target.Start;
        RichDocumentPosition end = target.End;
        if (start.BlockIndex == end.BlockIndex)
        {
            return _blocks[start.BlockIndex].HasMarkInRange(start.ByteOffset, end.ByteOffset, mark);
        }

        for (int i = start.BlockIndex; i <= end.BlockIndex; i++)
        {
            RichBlock block = _blocks[i];
            int segStart = i == start.BlockIndex ? start.ByteOffset : 0;
            int segEnd = i == end.BlockIndex ? end.ByteOffset : block.LengthBytes;
            if (segStart < segEnd && !block.HasMarkInRange(segStart, segEnd, mark))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Toggles an inline formatting <paramref name="mark"/> across <paramref name="range"/> (or the current selection).</summary>
    public bool ToggleMark(RichInlineMarks mark, RichDocumentSelection? range = null)
    {
        if (mark == RichInlineMarks.None)
        {
            return false;
        }

        RichDocumentSelection target = ClampSelection(range ?? _selection);
        if (target.IsCollapsed)
        {
            return false;
        }

        bool enable = !HasMark(mark, target);
        PushUndoSnapshot();
        ApplyToSelection(target, (block, start, end) => block.SetMarkInRange(start, end, mark, enable));
        _selection = target;
        BumpVersionAndNotify();
        return true;
    }

    /// <summary>Sets the structural <see cref="RichBlockKind"/> for all blocks intersecting <paramref name="range"/> (or the active block).</summary>
    public bool SetBlockKind(RichBlockKind kind, RichDocumentSelection? range = null)
    {
        RichDocumentSelection target = ClampSelection(range ?? _selection);
        int first = target.Start.BlockIndex;
        int last = target.End.BlockIndex;

        bool changed = false;
        for (int i = first; i <= last; i++)
        {
            if (_blocks[i].Kind != kind)
            {
                changed = true;
                break;
            }
        }

        if (!changed)
        {
            return false;
        }

        PushUndoSnapshot();
        for (int i = first; i <= last; i++)
        {
            _blocks[i].Kind = kind;
        }

        BumpVersionAndNotify();
        return true;
    }

    /// <summary>Applies or clears a sanitized hyperlink URL across <paramref name="range"/> (or the current selection).</summary>
    public bool SetLink(string? url, RichDocumentSelection? range = null)
    {
        RichDocumentSelection target = ClampSelection(range ?? _selection);
        if (target.IsCollapsed)
        {
            return false;
        }

        string? sanitized = string.IsNullOrWhiteSpace(url) ? null : RichDocumentHtmlCodec.SanitizeUrl(url);
        if (!string.IsNullOrWhiteSpace(url) && sanitized is null)
        {
            return false;
        }

        PushUndoSnapshot();
        ApplyToSelection(target, (block, start, end) => block.SetLinkInRange(start, end, sanitized));
        _selection = target;
        BumpVersionAndNotify();
        return true;
    }

    /// <summary>Applies a foreground <see cref="ColorToken"/> across <paramref name="range"/> (or the current selection).</summary>
    public bool SetTextColor(ColorToken color, RichDocumentSelection? range = null)
    {
        RichDocumentSelection target = ClampSelection(range ?? _selection);
        if (target.IsCollapsed)
        {
            return false;
        }

        PushUndoSnapshot();
        ApplyToSelection(target, (block, start, end) => block.SetTextColorInRange(start, end, color));
        _selection = target;
        BumpVersionAndNotify();
        return true;
    }

    /// <summary>Inserts plain text at <paramref name="range"/> (or the current selection), replacing any selected range.</summary>
    public void InsertText(string text, RichDocumentSelection? range = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            return;
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        _ = InsertUtf8(utf8, explicitMarks: null, range);
    }

    /// <summary>
    /// Inserts UTF-8 text at <paramref name="range"/> (or the current selection), replacing any single- or
    /// multi-block selection, splitting blocks on newlines, and optionally applying <paramref name="explicitMarks"/>
    /// (Quill-style active typing marks).
    /// </summary>
    public bool InsertUtf8(
        ReadOnlySpan<byte> utf8,
        RichInlineMarks? explicitMarks = null,
        RichDocumentSelection? range = null)
    {
        if (utf8.IsEmpty)
        {
            return false;
        }

        RichDocumentSelection target = ClampSelection(range ?? _selection);
        PushUndoSnapshot();
        RichDocumentPosition caret = DeleteRangeCore(target);

        bool useExplicit = explicitMarks.HasValue;
        RichInlineMarks marks = explicitMarks ?? RichInlineMarks.None;

        int i = 0;
        while (i < utf8.Length)
        {
            int nl = i;
            while (nl < utf8.Length && utf8[nl] != (byte)'\n' && utf8[nl] != (byte)'\r')
            {
                nl++;
            }

            if (nl > i)
            {
                ReadOnlySpan<byte> segment = utf8.Slice(i, nl - i);
                RichBlock blk = _blocks[caret.BlockIndex];
                int newOffset = useExplicit
                    ? blk.InsertUtf8(caret.ByteOffset, segment, overrideStyle: true, marks: marks)
                    : blk.InsertUtf8(caret.ByteOffset, segment);
                caret = new RichDocumentPosition(caret.BlockIndex, newOffset);
            }

            if (nl >= utf8.Length)
            {
                break;
            }

            caret = SplitBlockCore(caret);
            if (utf8[nl] == (byte)'\r' && nl + 1 < utf8.Length && utf8[nl + 1] == (byte)'\n')
            {
                i = nl + 2;
            }
            else
            {
                i = nl + 1;
            }
        }

        _selection = new RichDocumentSelection(caret, caret);
        BumpVersionAndNotify();
        return true;
    }

    /// <summary>
    /// Clears all inline marks, custom colors, and links across <paramref name="range"/> (or the current selection),
    /// and resets non-paragraph block kinds back to <see cref="RichBlockKind.Paragraph"/> when collapsed or spanning blocks.
    /// </summary>
    public bool ClearFormatting(RichDocumentSelection? range = null)
    {
        RichDocumentSelection target = ClampSelection(range ?? _selection);
        PushUndoSnapshot();

        if (!target.IsCollapsed)
        {
            ApplyToSelection(target, static (block, start, end) => block.ClearFormattingInRange(start, end));
        }

        int first = target.Start.BlockIndex;
        int last = target.End.BlockIndex;
        for (int i = first; i <= last; i++)
        {
            RichBlock block = _blocks[i];
            bool resetKind = target.IsCollapsed ||
                first != last ||
                (target.Start.ByteOffset == 0 && target.End.ByteOffset >= block.LengthBytes);
            if (resetKind && block.Kind != RichBlockKind.Paragraph)
            {
                block.Kind = RichBlockKind.Paragraph;
            }
        }

        _selection = target;
        BumpVersionAndNotify();
        return true;
    }

    /// <summary>
    /// Handles Quill-style <c>Enter</c> at the current selection: deletes any active selection first,
    /// exits an empty list item or blockquote back to <see cref="RichBlockKind.Paragraph"/>, or splits the block.
    /// </summary>
    public bool SplitBlockAtSelection()
    {
        RichDocumentSelection target = ClampSelection(_selection);
        PushUndoSnapshot();
        RichDocumentPosition pos = target.IsCollapsed ? target.Focus : DeleteRangeCore(target);
        RichBlock current = _blocks[pos.BlockIndex];

        if (current.LengthBytes == 0 &&
            current.Kind is RichBlockKind.BulletListItem or RichBlockKind.NumberedListItem or RichBlockKind.BlockQuote)
        {
            current.Kind = RichBlockKind.Paragraph;
            _selection = RichDocumentSelection.Collapsed(pos.BlockIndex, 0);
            BumpVersionAndNotify();
            return true;
        }

        RichDocumentPosition next = SplitBlockCore(pos);
        _selection = new RichDocumentSelection(next, next);
        BumpVersionAndNotify();
        return true;
    }

    /// <summary>
    /// Checks whether a <see cref="RichBlockKind.Paragraph"/> starts with a Markdown block prefix
    /// (<c># </c>, <c>## </c>, <c>### </c>, <c>- </c>, <c>* </c>, <c>1. </c>, <c>&gt; </c>) and converts
    /// it in place (stripping the prefix) as a single undoable step.
    /// </summary>
    public bool TryApplyMarkdownBlockShortcut(int blockIndex)
    {
        if ((uint)blockIndex >= (uint)_blocks.Count)
        {
            return false;
        }

        RichBlock block = _blocks[blockIndex];
        if (block.Kind != RichBlockKind.Paragraph)
        {
            return false;
        }

        ReadOnlySpan<byte> utf8 = block.Utf8Span;
        RichBlockKind targetKind;
        int prefixLen;
        if (utf8.StartsWith("### "u8))
        {
            targetKind = RichBlockKind.Heading3;
            prefixLen = 4;
        }
        else if (utf8.StartsWith("## "u8))
        {
            targetKind = RichBlockKind.Heading2;
            prefixLen = 3;
        }
        else if (utf8.StartsWith("# "u8))
        {
            targetKind = RichBlockKind.Heading1;
            prefixLen = 2;
        }
        else if (utf8.StartsWith("- "u8) || utf8.StartsWith("* "u8))
        {
            targetKind = RichBlockKind.BulletListItem;
            prefixLen = 2;
        }
        else if (utf8.StartsWith("1. "u8))
        {
            targetKind = RichBlockKind.NumberedListItem;
            prefixLen = 3;
        }
        else if (utf8.StartsWith("> "u8))
        {
            targetKind = RichBlockKind.BlockQuote;
            prefixLen = 2;
        }
        else
        {
            return false;
        }

        PushUndoSnapshot();
        _ = block.DeleteRange(0, prefixLen);
        block.Kind = targetKind;
        int caret = Math.Max(0, _selection.Focus.BlockIndex == blockIndex ? _selection.Focus.ByteOffset - prefixLen : 0);
        caret = block.ClampToScalarBoundary(caret);
        _selection = RichDocumentSelection.Collapsed(blockIndex, caret);
        BumpVersionAndNotify();
        return true;
    }

    /// <summary>Returns the hyperlink URL active at the start of <paramref name="range"/> (or current selection), or <c>null</c>.</summary>
    public string? GetCommonLinkUrl(RichDocumentSelection? range = null)
    {
        RichDocumentSelection target = ClampSelection(range ?? _selection);
        RichBlock block = _blocks[target.Start.BlockIndex];
        if (block.LengthBytes == 0)
        {
            return null;
        }

        int probe = target.IsCollapsed
            ? target.Start.ByteOffset
            : Math.Min(block.LengthBytes, target.Start.ByteOffset + 1);
        return block.GetStyleAt(probe).LinkUrl;
    }

    /// <summary>Extracts selected single- or multi-block text (newline-delimited between blocks).</summary>
    public string GetSelectedPlainText(RichDocumentSelection? range = null)
    {
        RichDocumentSelection target = ClampSelection(range ?? _selection);
        if (target.IsCollapsed)
        {
            return string.Empty;
        }

        RichDocumentPosition start = target.Start;
        RichDocumentPosition end = target.End;
        var sb = new StringBuilder(64);
        for (int i = start.BlockIndex; i <= end.BlockIndex; i++)
        {
            if (i > start.BlockIndex)
            {
                sb.Append('\n');
            }

            RichBlock block = _blocks[i];
            int segStart = i == start.BlockIndex ? start.ByteOffset : 0;
            int segEnd = i == end.BlockIndex ? end.ByteOffset : block.LengthBytes;
            if (segEnd > segStart)
            {
                sb.Append(Encoding.UTF8.GetString(block.Utf8Span.Slice(segStart, segEnd - segStart)));
            }
        }

        return sb.ToString();
    }

    /// <summary>Returns the exact UTF-8 byte length of the selected single- or multi-block text (0 B GC).</summary>
    public int GetSelectedUtf8ByteCount(RichDocumentSelection? range = null)
    {
        RichDocumentSelection target = ClampSelection(range ?? _selection);
        if (target.IsCollapsed)
        {
            return 0;
        }

        RichDocumentPosition start = target.Start;
        RichDocumentPosition end = target.End;
        int total = 0;
        for (int i = start.BlockIndex; i <= end.BlockIndex; i++)
        {
            if (i > start.BlockIndex)
            {
                total++;
            }

            RichBlock block = _blocks[i];
            int segStart = i == start.BlockIndex ? start.ByteOffset : 0;
            int segEnd = i == end.BlockIndex ? end.ByteOffset : block.LengthBytes;
            total += Math.Max(0, segEnd - segStart);
        }

        return total;
    }

    /// <summary>
    /// Copies the complete selected single- or multi-block UTF-8 text into <paramref name="destination"/> (0 B GC).
    /// Returns <c>false</c> without truncating when the selection is collapsed or exceeds <paramref name="destination"/>.
    /// </summary>
    public bool TryCopySelectedUtf8(RichDocumentSelection? range, Span<byte> destination, out int bytesWritten)
    {
        bytesWritten = 0;
        RichDocumentSelection target = ClampSelection(range ?? _selection);
        int requiredBytes = GetSelectedUtf8ByteCount(target);
        if (requiredBytes <= 0 || requiredBytes > destination.Length)
        {
            return false;
        }

        RichDocumentPosition start = target.Start;
        RichDocumentPosition end = target.End;
        int cursor = 0;
        for (int i = start.BlockIndex; i <= end.BlockIndex; i++)
        {
            if (i > start.BlockIndex)
            {
                destination[cursor++] = (byte)'\n';
            }

            RichBlock block = _blocks[i];
            int segStart = i == start.BlockIndex ? start.ByteOffset : 0;
            int segEnd = i == end.BlockIndex ? end.ByteOffset : block.LengthBytes;
            int segLen = Math.Max(0, segEnd - segStart);
            if (segLen > 0)
            {
                block.Utf8Span.Slice(segStart, segLen).CopyTo(destination.Slice(cursor, segLen));
                cursor += segLen;
            }
        }

        bytesWritten = cursor;
        return cursor == requiredBytes;
    }

    /// <summary>Deletes the specified <paramref name="range"/> (or the current selection), merging blocks if multi-block.</summary>
    public bool DeleteRange(RichDocumentSelection? range = null)
    {
        RichDocumentSelection target = ClampSelection(range ?? _selection);
        if (target.IsCollapsed)
        {
            return false;
        }

        PushUndoSnapshot();
        RichDocumentPosition caret = DeleteRangeCore(target);
        _selection = new RichDocumentSelection(caret, caret);
        BumpVersionAndNotify();
        return true;
    }

    /// <summary>Splits the block at <paramref name="position"/> into two adjacent blocks.</summary>
    public RichDocumentPosition SplitBlock(RichDocumentPosition? position = null)
    {
        RichDocumentPosition pos = ClampPosition(position ?? _selection.Focus);
        PushUndoSnapshot();
        RichDocumentPosition next = SplitBlockCore(pos);
        _selection = new RichDocumentSelection(next, next);
        BumpVersionAndNotify();
        return next;
    }

    /// <summary>Merges block at <paramref name="blockIndex"/> onto the end of block <c>blockIndex - 1</c>.</summary>
    public bool MergeBlockWithPrevious(int blockIndex)
    {
        if (blockIndex <= 0 || blockIndex >= _blocks.Count)
        {
            return false;
        }

        PushUndoSnapshot();
        RichBlock prev = _blocks[blockIndex - 1];
        int joinOffset = prev.LengthBytes;
        prev.AppendBlock(_blocks[blockIndex]);
        _blocks.RemoveAt(blockIndex);
        _selection = RichDocumentSelection.Collapsed(blockIndex - 1, joinOffset);
        BumpVersionAndNotify();
        return true;
    }

    /// <summary>Applies a UTF-8 edit diff to a single block while preserving inline formatting outside the changed slice.</summary>
    public bool ReplaceBlockUtf8(int blockIndex, ReadOnlySpan<byte> newUtf8, int caretByte = -1, bool recordUndo = true)
    {
        if ((uint)blockIndex >= (uint)_blocks.Count)
        {
            return false;
        }

        RichBlock block = _blocks[blockIndex];
        if (block.Utf8Span.SequenceEqual(newUtf8))
        {
            return false;
        }

        if (recordUndo)
        {
            PushUndoSnapshot();
        }

        _ = block.ApplyUtf8Diff(newUtf8);
        int clampedCaret = caretByte >= 0 ? block.ClampToScalarBoundary(caretByte) : block.LengthBytes;
        _selection = RichDocumentSelection.Collapsed(blockIndex, clampedCaret);
        BumpVersionAndNotify();
        return true;
    }

    /// <summary>Reverts the most recent document edit when <see cref="CanUndo"/> is <c>true</c>.</summary>
    public bool Undo()
    {
        if (_undoStack.Count == 0)
        {
            return false;
        }

        _redoStack.Add(CaptureSnapshot());
        RichDocumentSnapshot previous = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        RestoreSnapshot(previous);
        BumpVersionAndNotify();
        return true;
    }

    /// <summary>Re-applies the most recently undone edit when <see cref="CanRedo"/> is <c>true</c>.</summary>
    public bool Redo()
    {
        if (_redoStack.Count == 0)
        {
            return false;
        }

        _undoStack.Add(CaptureSnapshot());
        RichDocumentSnapshot next = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        RestoreSnapshot(next);
        BumpVersionAndNotify();
        return true;
    }

    /// <summary>Captures an immutable snapshot of all blocks and selection.</summary>
    public RichDocumentSnapshot CaptureSnapshot()
    {
        var blocks = new RichDocumentSnapshot.BlockSnapshot[_blocks.Count];
        for (int i = 0; i < _blocks.Count; i++)
        {
            blocks[i] = _blocks[i].CaptureSnapshot();
        }

        return new RichDocumentSnapshot(blocks, _selection);
    }

    /// <summary>Replaces all blocks in this document (used by codecs during construction).</summary>
    internal void ReplaceAllBlocks(List<RichBlock> blocks)
    {
        _blocks.Clear();
        if (blocks.Count == 0)
        {
            _blocks.Add(new RichBlock(RichBlockKind.Paragraph));
        }
        else
        {
            _blocks.AddRange(blocks);
        }

        _undoStack.Clear();
        _redoStack.Clear();
        _selection = RichDocumentSelection.Collapsed(0, 0);
        _version++;
    }

    private void PushUndoSnapshot()
    {
        _redoStack.Clear();
        if (_undoStack.Count >= MaxUndoDepth)
        {
            _undoStack.RemoveAt(0);
        }

        _undoStack.Add(CaptureSnapshot());
    }

    private void RestoreSnapshot(RichDocumentSnapshot snapshot)
    {
        _blocks.Clear();
        for (int i = 0; i < snapshot.Blocks.Length; i++)
        {
            _blocks.Add(RichBlock.RestoreFromSnapshot(in snapshot.Blocks[i]));
        }

        if (_blocks.Count == 0)
        {
            _blocks.Add(new RichBlock(RichBlockKind.Paragraph));
        }

        _selection = ClampSelection(snapshot.Selection);
    }

    private RichDocumentPosition DeleteRangeCore(RichDocumentSelection target)
    {
        RichDocumentPosition start = target.Start;
        RichDocumentPosition end = target.End;
        if (start == end)
        {
            return start;
        }

        if (start.BlockIndex == end.BlockIndex)
        {
            int nextOffset = _blocks[start.BlockIndex].DeleteRange(start.ByteOffset, end.ByteOffset);
            return new RichDocumentPosition(start.BlockIndex, nextOffset);
        }

        RichBlock first = _blocks[start.BlockIndex];
        RichBlock last = _blocks[end.BlockIndex];
        int joinOffset = first.DeleteRange(start.ByteOffset, first.LengthBytes);
        _ = last.DeleteRange(0, end.ByteOffset);
        first.AppendBlock(last);
        _blocks.RemoveRange(start.BlockIndex + 1, end.BlockIndex - start.BlockIndex);
        return new RichDocumentPosition(start.BlockIndex, joinOffset);
    }

    private RichDocumentPosition SplitBlockCore(RichDocumentPosition pos)
    {
        RichBlock current = _blocks[pos.BlockIndex];
        RichBlockKind nextKind = current.Kind is RichBlockKind.BulletListItem or RichBlockKind.NumberedListItem
            ? current.Kind
            : RichBlockKind.Paragraph;
        RichBlock right = current.SplitAt(pos.ByteOffset, nextKind);
        _blocks.Insert(pos.BlockIndex + 1, right);
        return new RichDocumentPosition(pos.BlockIndex + 1, 0);
    }

    private void ApplyToSelection(RichDocumentSelection target, Action<RichBlock, int, int> action)
    {
        RichDocumentPosition start = target.Start;
        RichDocumentPosition end = target.End;
        if (start.BlockIndex == end.BlockIndex)
        {
            action(_blocks[start.BlockIndex], start.ByteOffset, end.ByteOffset);
            return;
        }

        for (int i = start.BlockIndex; i <= end.BlockIndex; i++)
        {
            RichBlock block = _blocks[i];
            int segStart = i == start.BlockIndex ? start.ByteOffset : 0;
            int segEnd = i == end.BlockIndex ? end.ByteOffset : block.LengthBytes;
            if (segStart < segEnd)
            {
                action(block, segStart, segEnd);
            }
        }
    }

    private RichDocumentPosition ClampPosition(RichDocumentPosition pos)
    {
        int blockIndex = Math.Clamp(pos.BlockIndex, 0, _blocks.Count - 1);
        int byteOffset = _blocks[blockIndex].ClampToScalarBoundary(pos.ByteOffset);
        return new RichDocumentPosition(blockIndex, byteOffset);
    }

    private RichDocumentSelection ClampSelection(RichDocumentSelection sel) =>
        new(ClampPosition(sel.Anchor), ClampPosition(sel.Focus));

    private void BumpVersionAndNotify()
    {
        unchecked
        {
            _version++;
            if (_version == 0)
            {
                _version = 1;
            }
        }

        NotifyChanged();
    }
}
