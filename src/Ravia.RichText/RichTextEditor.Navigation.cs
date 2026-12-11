using System.Buffers;

namespace Ravia.RichText;

public sealed partial class RichTextEditor
{
    private void SelectEntireDocument(RichDocument doc)
    {
        int lastBlock = Math.Max(0, doc.BlockCount - 1);
        int lastLen = doc.GetBlock(lastBlock).LengthBytes;
        _activeBlockIndex = lastBlock;
        _preferredCaretX = -1f;
        ClearPendingTypingMarks();
        doc.Selection = new RichDocumentSelection(
            new RichDocumentPosition(0, 0),
            new RichDocumentPosition(lastBlock, lastLen));
        StateHasChanged();
    }

    private bool CopySelectionToClipboard(RichDocument doc)
    {
        if (doc.Selection.IsCollapsed || Clipboard is not { } clip)
        {
            return false;
        }

        int byteCount = doc.GetSelectedUtf8ByteCount(doc.Selection);
        if (byteCount <= 0)
        {
            return false;
        }

        if (byteCount <= 4096)
        {
            Span<byte> buf = stackalloc byte[4096];
            if (!doc.TryCopySelectedUtf8(doc.Selection, buf, out int written) || written != byteCount)
            {
                return false;
            }

            clip.WriteUtf8(buf[..written]);
            return true;
        }

        byte[] rented = ArrayPool<byte>.Shared.Rent(byteCount);
        try
        {
            if (!doc.TryCopySelectedUtf8(doc.Selection, rented.AsSpan(0, byteCount), out int written) || written != byteCount)
            {
                return false;
            }

            clip.WriteUtf8(rented.AsSpan(0, written));
            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private void CutSelectionToClipboard(RichDocument doc)
    {
        if (doc.Selection.IsCollapsed || !CopySelectionToClipboard(doc))
        {
            return;
        }

        if (doc.DeleteRange(doc.Selection))
        {
            _activeBlockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));
            _preferredCaretX = -1f;
            ClearPendingTypingMarks();
            RequestScrollCaretIntoView(doc);
            OnDocumentChanged.Invoke();
            StateHasChanged();
        }
    }

    private void PasteFromClipboard(RichDocument doc)
    {
        if (Clipboard is not { } clip)
        {
            return;
        }

        Span<byte> buf = stackalloc byte[4096];
        if (clip.TryReadUtf8(buf, out int written) && written > 0)
        {
            RichInlineMarks? marks = _hasPendingTypingMarks ? _pendingTypingMarks : null;
            if (doc.InsertUtf8(buf[..written], marks))
            {
                _activeBlockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));
                _preferredCaretX = -1f;
                RequestScrollCaretIntoView(doc);
                OnDocumentChanged.Invoke();
                StateHasChanged();
            }
        }
    }

    private void HandleEnterKey(RichDocument doc, bool shift)
    {
        _preferredCaretX = -1f;
        if (SubmitOnEnter && !shift)
        {
            OnSubmit.Invoke();
            return;
        }

        if (doc.SplitBlockAtSelection())
        {
            _activeBlockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));
            ClearPendingTypingMarks();
            RequestScrollCaretIntoView(doc);
            OnDocumentChanged.Invoke();
            StateHasChanged();
        }
    }

    private void HandleBackspaceKey(RichDocument doc, bool byWord)
    {
        _preferredCaretX = -1f;
        RichDocumentSelection sel = doc.Selection;
        if (!sel.IsCollapsed)
        {
            if (doc.DeleteRange(sel))
            {
                _activeBlockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));
                ClearPendingTypingMarks();
                RequestScrollCaretIntoView(doc);
                OnDocumentChanged.Invoke();
                StateHasChanged();
            }

            return;
        }

        int blockIdx = sel.Focus.BlockIndex;
        int bytePos = sel.Focus.ByteOffset;
        RichBlock block = doc.GetBlock(blockIdx);

        if (bytePos == 0)
        {
            if (block.Kind != RichBlockKind.Paragraph)
            {
                // Quill-exact: Backspace at start of a heading, list item, or blockquote unwraps to Paragraph first.
                if (doc.SetBlockKind(RichBlockKind.Paragraph, sel))
                {
                    RequestScrollCaretIntoView(doc);
                    OnDocumentChanged.Invoke();
                    StateHasChanged();
                }

                return;
            }

            if (blockIdx > 0 && doc.MergeBlockWithPrevious(blockIdx))
            {
                _activeBlockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));
                ClearPendingTypingMarks();
                RequestScrollCaretIntoView(doc);
                OnDocumentChanged.Invoke();
                StateHasChanged();
            }

            return;
        }

        int delStart = byWord
            ? FindPreviousWordBoundary(block.Utf8Span, bytePos)
            : StepBackwardScalar(block.Utf8Span, bytePos);
        var range = new RichDocumentSelection(
            new RichDocumentPosition(blockIdx, delStart),
            new RichDocumentPosition(blockIdx, bytePos));
        if (doc.DeleteRange(range))
        {
            ClearPendingTypingMarks();
            RequestScrollCaretIntoView(doc);
            OnDocumentChanged.Invoke();
            StateHasChanged();
        }
    }

    private void HandleDeleteKey(RichDocument doc, bool byWord)
    {
        _preferredCaretX = -1f;
        RichDocumentSelection sel = doc.Selection;
        if (!sel.IsCollapsed)
        {
            if (doc.DeleteRange(sel))
            {
                _activeBlockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));
                ClearPendingTypingMarks();
                RequestScrollCaretIntoView(doc);
                OnDocumentChanged.Invoke();
                StateHasChanged();
            }

            return;
        }

        int blockIdx = sel.Focus.BlockIndex;
        int bytePos = sel.Focus.ByteOffset;
        RichBlock block = doc.GetBlock(blockIdx);

        if (bytePos >= block.LengthBytes)
        {
            if (blockIdx + 1 < doc.BlockCount && doc.MergeBlockWithPrevious(blockIdx + 1))
            {
                ClearPendingTypingMarks();
                RequestScrollCaretIntoView(doc);
                OnDocumentChanged.Invoke();
                StateHasChanged();
            }

            return;
        }

        int delEnd = byWord
            ? FindNextWordBoundary(block.Utf8Span, bytePos)
            : StepForwardScalar(block.Utf8Span, bytePos);
        var range = new RichDocumentSelection(
            new RichDocumentPosition(blockIdx, bytePos),
            new RichDocumentPosition(blockIdx, delEnd));
        if (doc.DeleteRange(range))
        {
            ClearPendingTypingMarks();
            RequestScrollCaretIntoView(doc);
            OnDocumentChanged.Invoke();
            StateHasChanged();
        }
    }

    private void DeleteToBlockStart(RichDocument doc)
    {
        _preferredCaretX = -1f;
        RichDocumentSelection sel = doc.Selection;
        if (!sel.IsCollapsed)
        {
            if (doc.DeleteRange(sel))
            {
                _activeBlockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));
                ClearPendingTypingMarks();
                RequestScrollCaretIntoView(doc);
                OnDocumentChanged.Invoke();
                StateHasChanged();
            }

            return;
        }

        if (sel.Focus.ByteOffset <= 0)
        {
            return;
        }

        var range = new RichDocumentSelection(
            new RichDocumentPosition(sel.Focus.BlockIndex, 0),
            sel.Focus);
        if (doc.DeleteRange(range))
        {
            ClearPendingTypingMarks();
            RequestScrollCaretIntoView(doc);
            OnDocumentChanged.Invoke();
            StateHasChanged();
        }
    }

    private void MoveCaretHorizontal(RichDocument doc, bool forward, bool extendSelection, bool byWord)
    {
        _preferredCaretX = -1f;
        RichDocumentSelection sel = doc.Selection;
        if (!extendSelection && !sel.IsCollapsed)
        {
            RichDocumentPosition edge = forward ? sel.End : sel.Start;
            ApplyCaretMove(doc, edge, extendSelection: false);
            return;
        }

        RichDocumentPosition cur = sel.Focus;
        RichBlock block = doc.GetBlock(cur.BlockIndex);
        RichDocumentPosition next;

        if (forward)
        {
            if (cur.ByteOffset < block.LengthBytes)
            {
                int nextByte = byWord
                    ? FindNextWordBoundary(block.Utf8Span, cur.ByteOffset)
                    : StepForwardScalar(block.Utf8Span, cur.ByteOffset);
                next = new RichDocumentPosition(cur.BlockIndex, nextByte);
            }
            else if (cur.BlockIndex + 1 < doc.BlockCount)
            {
                next = new RichDocumentPosition(cur.BlockIndex + 1, 0);
            }
            else
            {
                next = cur;
            }
        }
        else
        {
            if (cur.ByteOffset > 0)
            {
                int prevByte = byWord
                    ? FindPreviousWordBoundary(block.Utf8Span, cur.ByteOffset)
                    : StepBackwardScalar(block.Utf8Span, cur.ByteOffset);
                next = new RichDocumentPosition(cur.BlockIndex, prevByte);
            }
            else if (cur.BlockIndex > 0)
            {
                int prevBlock = cur.BlockIndex - 1;
                next = new RichDocumentPosition(prevBlock, doc.GetBlock(prevBlock).LengthBytes);
            }
            else
            {
                next = cur;
            }
        }

        ApplyCaretMove(doc, next, extendSelection);
    }

    private void MoveCaretVertical(RichDocument doc, int deltaLines, bool extendSelection)
    {
        RichDocumentSelection sel = doc.Selection;
        RichDocumentPosition cur = !extendSelection && !sel.IsCollapsed
            ? (deltaLines < 0 ? sel.Start : sel.End)
            : sel.Focus;

        RichBlock block = doc.GetBlock(cur.BlockIndex);
        MeasureCaretInRichBlock(block, cur.BlockIndex, cur.ByteOffset, out float caretX, out float caretY, out float caretH);
        if (_preferredCaretX < 0f)
        {
            _preferredCaretX = caretX;
        }

        LayoutBox box = ResolveBlockLayoutBox(cur.BlockIndex);
        float targetY = caretY + (deltaLines < 0 ? -caretH * 0.5f : caretH * 1.5f);

        if (targetY >= 0f && box.Height > 0f && targetY < box.Height)
        {
            int nextByte = HitTestRichBlockLocal(block, cur.BlockIndex, _preferredCaretX, targetY);
            if (nextByte != cur.ByteOffset)
            {
                ApplyCaretMove(doc, new RichDocumentPosition(cur.BlockIndex, nextByte), extendSelection);
                return;
            }
        }

        // Cross into the previous or next block preserving _preferredCaretX.
        int nextBlockIdx = cur.BlockIndex + (deltaLines < 0 ? -1 : 1);
        if (nextBlockIdx < 0)
        {
            ApplyCaretMove(doc, new RichDocumentPosition(0, 0), extendSelection);
            return;
        }

        if (nextBlockIdx >= doc.BlockCount)
        {
            int lastIdx = doc.BlockCount - 1;
            ApplyCaretMove(doc, new RichDocumentPosition(lastIdx, doc.GetBlock(lastIdx).LengthBytes), extendSelection);
            return;
        }

        RichBlock nextBlock = doc.GetBlock(nextBlockIdx);
        LayoutBox nextBox = ResolveBlockLayoutBox(nextBlockIdx);
        float entryY = deltaLines < 0 ? MathF.Max(0f, nextBox.Height - 4f) : 4f;
        int targetByte = HitTestRichBlockLocal(nextBlock, nextBlockIdx, _preferredCaretX, entryY);
        ApplyCaretMove(doc, new RichDocumentPosition(nextBlockIdx, targetByte), extendSelection);
    }

    private void MoveCaretByBlocks(RichDocument doc, int blockDelta, bool extendSelection)
    {
        _preferredCaretX = -1f;
        int targetBlock = Math.Clamp(doc.Selection.Focus.BlockIndex + blockDelta, 0, Math.Max(0, doc.BlockCount - 1));
        int targetByte = blockDelta > 0 ? doc.GetBlock(targetBlock).LengthBytes : 0;
        ApplyCaretMove(doc, new RichDocumentPosition(targetBlock, targetByte), extendSelection);
    }

    private void MoveCaretToBlockStart(RichDocument doc, bool extendSelection)
    {
        _preferredCaretX = -1f;
        ApplyCaretMove(doc, new RichDocumentPosition(doc.Selection.Focus.BlockIndex, 0), extendSelection);
    }

    private void MoveCaretToBlockEnd(RichDocument doc, bool extendSelection)
    {
        _preferredCaretX = -1f;
        int blk = doc.Selection.Focus.BlockIndex;
        ApplyCaretMove(doc, new RichDocumentPosition(blk, doc.GetBlock(blk).LengthBytes), extendSelection);
    }

    private void MoveCaretToDocumentStart(RichDocument doc, bool extendSelection)
    {
        _preferredCaretX = -1f;
        ApplyCaretMove(doc, new RichDocumentPosition(0, 0), extendSelection);
    }

    private void MoveCaretToDocumentEnd(RichDocument doc, bool extendSelection)
    {
        _preferredCaretX = -1f;
        int last = Math.Max(0, doc.BlockCount - 1);
        ApplyCaretMove(doc, new RichDocumentPosition(last, doc.GetBlock(last).LengthBytes), extendSelection);
    }

    private void ApplyCaretMove(RichDocument doc, RichDocumentPosition target, bool extendSelection)
    {
        RichDocumentPosition anchor = extendSelection ? doc.Selection.Anchor : target;
        _activeBlockIndex = target.BlockIndex;
        ClearPendingTypingMarks();
        RichDocumentSelection next = new(anchor, target);
        if (doc.Selection != next)
        {
            doc.Selection = next;
            EnsureCaretVisibleInScrollView(doc);
            StateHasChanged();
        }
    }

    private void RequestScrollCaretIntoView(RichDocument doc)
    {
        if (!_usesInternalScroll)
        {
            return;
        }

        EnsureCaretVisibleInScrollView(doc);
        _pendingScrollCaretFrames = 2;
    }

    private void EnsureCaretVisibleInScrollView(RichDocument doc)
    {
        if (!_usesInternalScroll || doc.BlockCount == 0)
        {
            return;
        }

        if (!TryGetActiveLayoutBox(EditorScrollKey, ref _scrollNodeHint, out LayoutBox scrollBox) ||
            scrollBox.Height <= 1f)
        {
            return;
        }

        int blockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, doc.BlockCount - 1);
        LayoutBox blockBox = ResolveBlockLayoutBox(blockIndex);
        AdjustScrollOffsetForCaret(doc, blockIndex, in scrollBox, in blockBox);
    }

    private void EnsureCaretVisibleInScrollView(RichDocument doc, scoped ref readonly FrameBuilder b)
    {
        if (!_usesInternalScroll ||
            doc.BlockCount == 0 ||
            _scrollNodeHint == ElementNode.NoneIndex ||
            !b.TryGetPreviousLayoutBox(_scrollNodeHint, out LayoutBox scrollBox) ||
            scrollBox.Height <= 1f)
        {
            return;
        }

        int blockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, doc.BlockCount - 1);
        if ((uint)blockIndex >= (uint)_blockNodeIndices.Length)
        {
            return;
        }

        uint blockNodeIdx = _blockNodeIndices[blockIndex];
        if (blockNodeIdx == ElementNode.NoneIndex ||
            !b.TryGetPreviousLayoutBox(blockNodeIdx, out LayoutBox blockBox))
        {
            return;
        }

        if ((uint)blockIndex < (uint)_blockBoxes.Length)
        {
            _blockBoxes[blockIndex] = blockBox;
        }

        AdjustScrollOffsetForCaret(doc, blockIndex, in scrollBox, in blockBox);
    }

    private void AdjustScrollOffsetForCaret(
        RichDocument doc,
        int blockIndex,
        in LayoutBox scrollBox,
        in LayoutBox blockBox)
    {
        if (!TryGetScrollMetrics(EditorScrollKey, out _, out float scrollY, out _, out float viewportH, out _, out float contentH) ||
            viewportH <= 1f ||
            contentH <= viewportH + 0.5f ||
            (blockBox.Height <= 0f && blockBox.Width <= 0f))
        {
            return;
        }

        RichBlock block = doc.GetBlock(blockIndex);
        MeasureCaretInRichBlock(block, blockIndex, doc.Selection.Focus.ByteOffset, out _, out float caretY, out float caretH);

        const float Margin = 12f;
        float effectiveViewportH = MathF.Max(Margin * 2f, viewportH - _keyboardOccludedBottom);
        float caretTop = blockBox.Y + caretY - scrollBox.Y;
        float caretBottom = caretTop + caretH;
        bool isAtDocumentBottom = blockIndex == doc.BlockCount - 1 && caretY + caretH >= blockBox.Height - 6f;
        if (isAtDocumentBottom && _keyboardOccludedBottom <= 0.5f)
        {
            caretBottom = MathF.Max(caretBottom, blockBox.Y + blockBox.Height - scrollBox.Y);
        }

        float maxScroll = MathF.Max(0f, contentH - viewportH);
        float nextScrollY = scrollY;

        if (caretTop < Margin)
        {
            nextScrollY = Math.Clamp(scrollY + caretTop - Margin, 0f, maxScroll);
        }
        else if (caretBottom > effectiveViewportH - Margin)
        {
            nextScrollY = isAtDocumentBottom && _keyboardOccludedBottom <= 0.5f
                ? maxScroll
                : Math.Clamp(scrollY + (caretBottom - (effectiveViewportH - Margin)), 0f, maxScroll);
        }

        if (MathF.Abs(nextScrollY - scrollY) > 0.5f)
        {
            SetScrollOffset(EditorScrollKey, 0f, nextScrollY);
        }
    }

    private RichDocumentPosition HitTestDocumentPosition(RichDocument doc, float pointerX, float pointerY)
    {
        int count = doc.BlockCount;
        if (count == 0)
        {
            return new RichDocumentPosition(0, 0);
        }

        int bestBlock = 0;
        float bestDistY = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            LayoutBox box = ResolveBlockLayoutBox(i);
            if (box.Height <= 0f && box.Width <= 0f)
            {
                continue;
            }

            if (pointerY >= box.Y && pointerY <= box.Y + box.Height)
            {
                bestBlock = i;
                break;
            }

            float distY = pointerY < box.Y ? (box.Y - pointerY) : (pointerY - (box.Y + box.Height));
            if (distY < bestDistY)
            {
                bestDistY = distY;
                bestBlock = i;
            }
        }

        LayoutBox chosenBox = ResolveBlockLayoutBox(bestBlock);
        RichBlock chosenBlock = doc.GetBlock(bestBlock);
        if (chosenBox.Height > 0f)
        {
            if (bestBlock == 0 && pointerY < chosenBox.Y)
            {
                return new RichDocumentPosition(0, 0);
            }

            if (bestBlock == count - 1 && pointerY > chosenBox.Y + chosenBox.Height)
            {
                return new RichDocumentPosition(bestBlock, chosenBlock.LengthBytes);
            }
        }

        int byteOffset = HitTestRichBlock(chosenBlock, bestBlock, pointerX, pointerY);
        return new RichDocumentPosition(bestBlock, byteOffset);
    }

    private int HitTestRichBlock(RichBlock block, int blockIndex, float pointerX, float pointerY)
    {
        LayoutBox box = ResolveBlockLayoutBox(blockIndex);
        float localX = MathF.Max(0f, pointerX - box.X);
        float localY = MathF.Max(0f, pointerY - box.Y);
        return HitTestRichBlockLocal(block, blockIndex, localX, localY);
    }

    private LayoutBox ResolveBlockLayoutBox(int blockIndex)
    {
        if ((uint)blockIndex < (uint)_blockNodeIndices.Length &&
            TryGetActiveLayoutBox(GetBlockStableKey(blockIndex), ref _blockNodeIndices[blockIndex], out LayoutBox liveBox))
        {
            if ((uint)blockIndex < (uint)_blockBoxes.Length)
            {
                _blockBoxes[blockIndex] = liveBox;
            }

            return liveBox;
        }

        return (uint)blockIndex < (uint)_blockBoxes.Length ? _blockBoxes[blockIndex] : default;
    }

    private int HitTestRichBlockLocal(RichBlock block, int blockIndex, float localX, float localY)
    {
        if (block.LengthBytes == 0)
        {
            return 0;
        }

        if (TextMetrics is not { } metrics)
        {
            return block.ClampToScalarBoundary((int)MathF.Round(localX / 8f));
        }

        Style style = ResolveBlockTypographyStyle(block.Kind);
        NodeExt ext = BuildBlockNodeExt(block.Kind);
        ReadOnlySpan<RichTextSpan> spans = FillSpanScratch(block, style.FontSize);
        LayoutBox box = ResolveBlockLayoutBox(blockIndex);
        float maxWidth = box.Width > 1f ? box.Width : 10000f;

        TextHitTestExtResult hit = metrics.HitTestTextExt(
            block.Utf8Span,
            in ext,
            hasExt: !ext.IsDefault,
            spans: spans,
            logicalX: MathF.Max(0f, localX),
            logicalY: MathF.Max(0f, localY),
            maxWidthLogical: maxWidth,
            fontSize: style.FontSize,
            lineHeight: style.LineHeight,
            fontWeight: style.FontWeight,
            noWrap: false,
            dpiScale: 1f,
            osTextScale: 1f);
        return block.ClampToScalarBoundary(hit.ByteIndex);
    }

    private void MeasureCaretInRichBlock(
        RichBlock block,
        int blockIndex,
        int caretByte,
        out float caretX,
        out float caretY,
        out float caretHeight)
    {
        Style style = ResolveBlockTypographyStyle(block.Kind);
        float defaultH = style.LineHeight > 0f ? style.LineHeight : MathF.Ceiling(style.FontSize * 1.35f);
        caretX = 0f;
        caretY = 0f;
        caretHeight = defaultH;

        int clamped = block.ClampToScalarBoundary(caretByte);
        if (clamped <= 0 || block.LengthBytes == 0)
        {
            return;
        }

        if (TextMetrics is not { } metrics)
        {
            caretX = clamped * (style.FontSize * 0.55f);
            return;
        }

        NodeExt ext = BuildBlockNodeExt(block.Kind);
        ReadOnlySpan<RichTextSpan> spans = FillSpanScratch(block, style.FontSize);
        LayoutBox box = ResolveBlockLayoutBox(blockIndex);
        float maxWidth = box.Width > 1f ? box.Width : 10000f;

        Span<SelectionRect> rects = stackalloc SelectionRect[64];
        int count = metrics.MeasureSelectionExt(
            block.Utf8Span,
            in ext,
            hasExt: !ext.IsDefault,
            spans: spans,
            startByte: 0,
            endByte: clamped,
            maxWidthLogical: maxWidth,
            fontSize: style.FontSize,
            lineHeight: style.LineHeight,
            fontWeight: style.FontWeight,
            noWrap: false,
            dpiScale: 1f,
            osTextScale: 1f,
            outRects: rects);
        if (count > 0)
        {
            SelectionRect last = rects[count - 1];
            if (block.Utf8Span[clamped - 1] == (byte)'\n')
            {
                caretX = 0f;
                caretY = last.Y + (last.Height > 0f ? last.Height : defaultH);
                caretHeight = defaultH;
            }
            else
            {
                caretX = MathF.Max(0f, last.X + last.Width);
                caretY = MathF.Max(0f, last.Y);
                caretHeight = last.Height > 0f ? last.Height : defaultH;
            }
        }
    }

    private ReadOnlySpan<RichTextSpan> FillSpanScratch(RichBlock block, float baseFontSize)
    {
        ReadOnlySpan<RichSpanRun> runs = block.Runs;
        if (runs.IsEmpty)
        {
            return ReadOnlySpan<RichTextSpan>.Empty;
        }

        if (_spanScratch.Length < runs.Length)
        {
            Array.Resize(ref _spanScratch, Math.Max(runs.Length, _spanScratch.Length * 2));
        }

        int written = 0;
        for (int i = 0; i < runs.Length; i++)
        {
            RichSpanRun run = runs[i];
            if (run.LengthBytes <= 0 || run.StartByte < 0 || run.EndByte > block.LengthBytes)
            {
                continue;
            }

            RichTextSpan s = BuildRichTextSpanStyle(in run, baseFontSize);
            s.ByteStart = (uint)run.StartByte;
            s.ByteLength = (uint)run.LengthBytes;
            _spanScratch[written++] = s;
        }

        return _spanScratch.AsSpan(0, written);
    }

    private static int StepBackwardScalar(ReadOnlySpan<byte> utf8, int byteOffset)
    {
        int i = Math.Clamp(byteOffset, 0, utf8.Length);
        if (i <= 0)
        {
            return 0;
        }

        i--;
        while (i > 0 && (utf8[i] & 0xC0) == 0x80)
        {
            i--;
        }

        return i;
    }

    private static int StepForwardScalar(ReadOnlySpan<byte> utf8, int byteOffset)
    {
        int i = Math.Clamp(byteOffset, 0, utf8.Length);
        if (i >= utf8.Length)
        {
            return utf8.Length;
        }

        i++;
        while (i < utf8.Length && (utf8[i] & 0xC0) == 0x80)
        {
            i++;
        }

        return i;
    }

    private static int FindPreviousWordBoundary(ReadOnlySpan<byte> utf8, int byteOffset)
    {
        int i = Math.Clamp(byteOffset, 0, utf8.Length);
        while (i > 0)
        {
            int prev = StepBackwardScalar(utf8, i);
            if (!IsAsciiSpace(utf8[prev]))
            {
                i = prev;
                break;
            }

            i = prev;
        }

        if (i == 0)
        {
            return 0;
        }

        SelectionAreaStateTable.FindWordRange(utf8, i, out int start, out _);
        return start;
    }

    private static int FindNextWordBoundary(ReadOnlySpan<byte> utf8, int byteOffset)
    {
        int i = Math.Clamp(byteOffset, 0, utf8.Length);
        if (i >= utf8.Length)
        {
            return utf8.Length;
        }

        SelectionAreaStateTable.FindWordRange(utf8, i, out _, out int end);
        while (end < utf8.Length && IsAsciiSpace(utf8[end]))
        {
            end = StepForwardScalar(utf8, end);
        }

        return end;
    }

    private static bool IsAsciiSpace(byte b) => b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';
}
