using System.Buffers;
using System.Text;
using Ravia.Bridge;

namespace Ravia.RichText;

public sealed partial class RichTextEditor
{
    private const string MobileSentinelString = "\u200B";
    private const string MobileMultiBlockProxyString = "\u200B\uFFFC";

    private static ReadOnlySpan<byte> MobileSentinelUtf8 => "\u200B"u8;
    private static ReadOnlySpan<byte> MobileMultiBlockTokenUtf8 => "\uFFFC"u8;

    /// <inheritdoc />
    bool IMobileTextInputTarget.TryGetMobileTextInputSession(uint stableKey, out MobileTextInputSessionSpec session)
    {
        if (ReadOnly || !_editorFocused || _isLinkEditorOpen || stableKey != EditorSurfaceKey)
        {
            session = default;
            return false;
        }

        RichDocument doc = EffectiveDocument;
        if (doc.BlockCount == 0)
        {
            session = default;
            return false;
        }

        RichDocumentSelection sel = doc.Selection;
        bool isMultiBlock = !sel.IsCollapsed && sel.Start.BlockIndex != sel.End.BlockIndex;
        int blockIndex = Math.Clamp(sel.Focus.BlockIndex, 0, doc.BlockCount - 1);
        RichBlock block = doc.GetBlock(blockIndex);
        ReadOnlySpan<byte> blockUtf8 = block.Utf8Span;
        ulong blockHash = ComputeFnv1a64(blockUtf8);

        if (_forceMobileProxyResync ||
            blockIndex != _syncedMobileBlockIndex ||
            isMultiBlock != _syncedMobileIsMultiBlock ||
            (!isMultiBlock && (block.LengthBytes != _syncedMobileBlockLengthBytes || blockHash != _syncedMobileBlockHash)))
        {
            _ = BumpMobileOverlayRevision();
            _syncedMobileBlockIndex = blockIndex;
            _syncedMobileIsMultiBlock = isMultiBlock;
            _syncedMobileBlockLengthBytes = block.LengthBytes;
            _syncedMobileBlockHash = blockHash;
            _forceMobileProxyResync = false;
        }

        int selStartUtf16;
        int selLenUtf16;
        if (isMultiBlock)
        {
            selStartUtf16 = 1;
            selLenUtf16 = 1;
        }
        else
        {
            int startUtf16 = 1 + Utf8ByteToUtf16Index(blockUtf8, sel.Start.ByteOffset);
            int endUtf16 = 1 + Utf8ByteToUtf16Index(blockUtf8, sel.End.ByteOffset);
            selStartUtf16 = startUtf16;
            selLenUtf16 = Math.Max(0, endUtf16 - startUtf16);
        }

        Style typo = ResolveBlockTypographyStyle(block.Kind);
        LayoutBox blockBox = ResolveBlockLayoutBox(blockIndex);
        float width = blockBox.Width > 1f ? blockBox.Width : 200f;
        float height = blockBox.Height > 1f
            ? blockBox.Height
            : (typo.LineHeight > 0f ? typo.LineHeight : MathF.Ceiling(typo.FontSize * 1.35f));

        session = new MobileTextInputSessionSpec(
            AnchorStableKey: GetBlockStableKey(blockIndex),
            LocalX: 0f,
            LocalY: 0f,
            Width: width,
            Height: height,
            FontSize: typo.FontSize,
            FontWeight: typo.FontWeight,
            IsMultiline: !SubmitOnEnter,
            IsReadOnly: false,
            IsImeProxy: true,
            SelectionStartUtf16: selStartUtf16,
            SelectionLengthUtf16: selLenUtf16,
            TextRevision: _mobileOverlayRevision);
        return true;
    }

    /// <inheritdoc />
    bool IMobileTextInputTarget.TryGetMobileTextInputBuffer(uint stableKey, out string text, out string? placeholder)
    {
        if (ReadOnly || !_editorFocused || _isLinkEditorOpen || stableKey != EditorSurfaceKey)
        {
            text = string.Empty;
            placeholder = null;
            return false;
        }

        RichDocument doc = EffectiveDocument;
        placeholder = null;
        if (doc.BlockCount == 0)
        {
            text = MobileSentinelString;
            return true;
        }

        RichDocumentSelection sel = doc.Selection;
        if (!sel.IsCollapsed && sel.Start.BlockIndex != sel.End.BlockIndex)
        {
            text = MobileMultiBlockProxyString;
            return true;
        }

        int blockIndex = Math.Clamp(sel.Focus.BlockIndex, 0, doc.BlockCount - 1);
        RichBlock block = doc.GetBlock(blockIndex);
        text = block.LengthBytes == 0
            ? MobileSentinelString
            : string.Concat(MobileSentinelString, block.GetPlainText());
        return true;
    }

    /// <inheritdoc />
    bool IMobileTextInputTarget.HandleMobileTextInputEdit(
        uint stableKey,
        ReadOnlySpan<byte> utf8,
        int selectionStartUtf16,
        int selectionLengthUtf16,
        out uint newRevision)
    {
        newRevision = _mobileOverlayRevision;
        if (ReadOnly || !_editorFocused || _isLinkEditorOpen || stableKey != EditorSurfaceKey)
        {
            return false;
        }

        RichDocument doc = EffectiveDocument;
        if (doc.BlockCount == 0)
        {
            return false;
        }

        RichDocumentSelection sel = doc.Selection;
        bool wasMultiBlock = _syncedMobileIsMultiBlock || (!sel.IsCollapsed && sel.Start.BlockIndex != sel.End.BlockIndex);
        if (wasMultiBlock)
        {
            return HandleMultiBlockProxyEdit(doc, utf8, out newRevision);
        }

        int blockIndex = Math.Clamp(
            _syncedMobileBlockIndex >= 0 ? _syncedMobileBlockIndex : sel.Focus.BlockIndex,
            0,
            doc.BlockCount - 1);
        RichBlock block = doc.GetBlock(blockIndex);

        int sentinelIdx = utf8.IndexOf(MobileSentinelUtf8);
        if (sentinelIdx < 0)
        {
            // Leading U+200B sentinel was removed either by Backspace at index 0 (payload equals existing block bytes)
            // or by Select-All replacement / deletion (payload differs from existing block bytes, including on empty blocks).
            if (!utf8.SequenceEqual(block.Utf8Span))
            {
                _ = ApplySingleBlockPayloadEdit(
                    doc,
                    blockIndex,
                    utf8,
                    Math.Max(0, selectionStartUtf16),
                    Math.Max(0, selectionLengthUtf16),
                    out _);
            }
            else
            {
                doc.Selection = RichDocumentSelection.Collapsed(blockIndex, 0);
                HandleBackspaceKey(doc, byWord: false);
            }

            newRevision = BumpMobileOverlayRevision();
            _forceMobileProxyResync = true;
            StateHasChanged();
            return true;
        }

        if (sentinelIdx > 0)
        {
            // Native cursor scrubbed to index 0 ahead of U+200B and inserted prefix bytes; splice without Backspace!
            ReadOnlySpan<byte> pre = utf8[..sentinelIdx];
            ReadOnlySpan<byte> post = utf8[(sentinelIdx + MobileSentinelUtf8.Length)..];
            int combinedLen = pre.Length + post.Length;
            int sentinelUtf16 = Utf8ByteToUtf16Index(utf8, sentinelIdx);
            int rawStart = Math.Max(0, selectionStartUtf16);
            int rawEnd = rawStart + Math.Max(0, selectionLengthUtf16);
            int adjSelStart = rawStart <= sentinelUtf16 ? rawStart : rawStart - 1;
            int adjSelEnd = rawEnd <= sentinelUtf16 ? rawEnd : rawEnd - 1;
            int adjSelLen = Math.Max(0, adjSelEnd - adjSelStart);
            if (combinedLen <= 512)
            {
                Span<byte> combined = stackalloc byte[combinedLen];
                pre.CopyTo(combined);
                post.CopyTo(combined[pre.Length..]);
                _ = ApplySingleBlockPayloadEdit(doc, blockIndex, combined, adjSelStart, adjSelLen, out _);
            }
            else
            {
                byte[] rented = ArrayPool<byte>.Shared.Rent(combinedLen);
                try
                {
                    Span<byte> combined = rented.AsSpan(0, combinedLen);
                    pre.CopyTo(combined);
                    post.CopyTo(combined[pre.Length..]);
                    _ = ApplySingleBlockPayloadEdit(doc, blockIndex, combined, adjSelStart, adjSelLen, out _);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(rented);
                }
            }

            newRevision = BumpMobileOverlayRevision();
            _forceMobileProxyResync = true;
            StateHasChanged();
            return true;
        }

        ReadOnlySpan<byte> payload = utf8[MobileSentinelUtf8.Length..];
        int payloadSelStart = Math.Max(0, selectionStartUtf16 - 1);
        int payloadSelLen = selectionStartUtf16 == 0
            ? Math.Max(0, selectionLengthUtf16 - 1)
            : Math.Max(0, selectionLengthUtf16);

        bool edited = ApplySingleBlockPayloadEdit(
            doc,
            blockIndex,
            payload,
            payloadSelStart,
            payloadSelLen,
            out bool structuralResync);
        if (!edited)
        {
            return false;
        }

        uint rev = BumpMobileOverlayRevision();
        if (structuralResync)
        {
            _forceMobileProxyResync = true;
        }
        else
        {
            _activeBlockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));
            RichBlock currentBlock = doc.GetBlock(_activeBlockIndex);
            _syncedMobileBlockIndex = _activeBlockIndex;
            _syncedMobileIsMultiBlock = false;
            _syncedMobileBlockLengthBytes = currentBlock.LengthBytes;
            _syncedMobileBlockHash = ComputeFnv1a64(currentBlock.Utf8Span);
            _forceMobileProxyResync = false;
        }

        newRevision = rev;
        return true;
    }

    /// <inheritdoc />
    bool IMobileTextInputTarget.HandleMobileTextInputSelectionChanged(
        uint stableKey,
        int selectionStartUtf16,
        int selectionLengthUtf16)
    {
        if (ReadOnly || !_editorFocused || _isLinkEditorOpen || stableKey != EditorSurfaceKey)
        {
            return false;
        }

        RichDocument doc = EffectiveDocument;
        if (doc.BlockCount == 0)
        {
            return false;
        }

        RichDocumentSelection currentSel = doc.Selection;
        if (!currentSel.IsCollapsed && currentSel.Start.BlockIndex != currentSel.End.BlockIndex)
        {
            return false;
        }

        int blockIndex = Math.Clamp(currentSel.Focus.BlockIndex, 0, doc.BlockCount - 1);
        RichBlock block = doc.GetBlock(blockIndex);

        int adjStartUtf16 = Math.Max(0, selectionStartUtf16 - 1);
        int adjEndUtf16 = Math.Max(adjStartUtf16, selectionStartUtf16 + Math.Max(0, selectionLengthUtf16) - 1);
        int startByte = Utf16IndexToUtf8Byte(block.Utf8Span, adjStartUtf16);
        int endByte = Utf16IndexToUtf8Byte(block.Utf8Span, adjEndUtf16);
        var nextSel = new RichDocumentSelection(
            new RichDocumentPosition(blockIndex, startByte),
            new RichDocumentPosition(blockIndex, endByte));

        if (selectionStartUtf16 < 1)
        {
            doc.Selection = nextSel;
            ClearPendingTypingMarks();
            StateHasChanged();
            return true;
        }

        if (doc.Selection != nextSel)
        {
            doc.Selection = nextSel;
            ClearPendingTypingMarks();
            EnsureCaretVisibleInScrollView(doc);
            StateHasChanged();
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    void IMobileTextInputTarget.OnMobileTextInputBlur(uint stableKey)
    {
        if (stableKey == EditorSurfaceKey)
        {
            _editorFocused = false;
            _isPointerDragging = false;
            _hasPrePointerDownSelection = false;
            StateHasChanged();
        }
    }

    /// <inheritdoc />
    bool IMobileTextInputTarget.HandleMobileTextInputSubmit(uint stableKey)
    {
        if (ReadOnly || !_editorFocused || _isLinkEditorOpen || stableKey != EditorSurfaceKey)
        {
            return false;
        }

        HandleEnterKey(EffectiveDocument, shift: false);
        _forceMobileProxyResync = true;
        return true;
    }

    private bool HandleMultiBlockProxyEdit(RichDocument doc, ReadOnlySpan<byte> utf8, out uint newRevision)
    {
        if (utf8.SequenceEqual("\u200B\uFFFC"u8))
        {
            newRevision = _mobileOverlayRevision;
            return false;
        }

        if (utf8.Length <= 512)
        {
            Span<byte> clean = stackalloc byte[utf8.Length];
            int cleanLen = CopyWithoutProxySentinels(utf8, clean);
            ApplyMultiBlockReplacement(doc, clean[..cleanLen]);
        }
        else
        {
            byte[] rented = ArrayPool<byte>.Shared.Rent(utf8.Length);
            try
            {
                int cleanLen = CopyWithoutProxySentinels(utf8, rented);
                ApplyMultiBlockReplacement(doc, rented.AsSpan(0, cleanLen));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        newRevision = BumpMobileOverlayRevision();
        _forceMobileProxyResync = true;
        StateHasChanged();
        return true;
    }

    private void ApplyMultiBlockReplacement(RichDocument doc, ReadOnlySpan<byte> replacementUtf8)
    {
        if (replacementUtf8.IsEmpty)
        {
            HandleBackspaceKey(doc, byWord: false);
            return;
        }

        if (SubmitOnEnter)
        {
            int nl = IndexOfNewline(replacementUtf8);
            if (nl >= 0)
            {
                ReadOnlySpan<byte> pre = replacementUtf8[..nl];
                if (!pre.IsEmpty)
                {
                    _ = HandleEditorTextInput(pre);
                }

                OnSubmit.Invoke();
                return;
            }
        }

        _ = HandleEditorTextInput(replacementUtf8);
    }

    private bool ApplySingleBlockPayloadEdit(
        RichDocument doc,
        int blockIndex,
        ReadOnlySpan<byte> newUtf8,
        int caretUtf16InBlock,
        int selLenUtf16InBlock,
        out bool structuralResync)
    {
        structuralResync = false;
        RichBlock block = doc.GetBlock(blockIndex);
        ReadOnlySpan<byte> oldUtf8 = block.Utf8Span;

        int minLen = Math.Min(oldUtf8.Length, newUtf8.Length);
        int prefix = 0;
        while (prefix < minLen && oldUtf8[prefix] == newUtf8[prefix])
        {
            prefix++;
        }

        prefix = RichBlock.ClampToScalarBoundary(oldUtf8, prefix);
        prefix = RichBlock.ClampToScalarBoundary(newUtf8, prefix);

        int oldSuffix = oldUtf8.Length;
        int newSuffix = newUtf8.Length;
        while (oldSuffix > prefix && newSuffix > prefix && oldUtf8[oldSuffix - 1] == newUtf8[newSuffix - 1])
        {
            oldSuffix--;
            newSuffix--;
        }

        while (oldSuffix < oldUtf8.Length && (oldUtf8[oldSuffix] & 0xC0) == 0x80)
        {
            oldSuffix++;
            newSuffix++;
        }

        ReadOnlySpan<byte> inserted = newUtf8.Slice(prefix, newSuffix - prefix);
        int deletedLen = oldSuffix - prefix;
        if (deletedLen == 0 && inserted.IsEmpty)
        {
            return false;
        }

        int nlIdx = IndexOfNewline(inserted);
        if (nlIdx >= 0)
        {
            structuralResync = true;
            _preferredCaretX = -1f;

            if (SubmitOnEnter)
            {
                ReadOnlySpan<byte> beforeNl = inserted[..nlIdx];
                var preRange = new RichDocumentSelection(
                    new RichDocumentPosition(blockIndex, prefix),
                    new RichDocumentPosition(blockIndex, oldSuffix));
                if (!beforeNl.IsEmpty)
                {
                    RichInlineMarks? marks = (_hasPendingTypingMarks && deletedLen == 0) ? _pendingTypingMarks : null;
                    _ = doc.InsertUtf8(beforeNl, marks, preRange);
                    OnDocumentChanged.Invoke();
                }
                else if (deletedLen > 0 && doc.DeleteRange(preRange))
                {
                    OnDocumentChanged.Invoke();
                }

                OnSubmit.Invoke();
                StateHasChanged();
                return true;
            }

            if (deletedLen == 0 && (inserted.SequenceEqual("\n"u8) || inserted.SequenceEqual("\r\n"u8) || inserted.SequenceEqual("\r"u8)))
            {
                // Pure Return press: SplitBlockAtSelection calls RichBlock.SplitAt, preserving all trailing formatting runs
                // AND exiting empty list items / blockquotes cleanly back to Paragraph.
                doc.Selection = RichDocumentSelection.Collapsed(blockIndex, prefix);
                _ = doc.SplitBlockAtSelection();
            }
            else
            {
                var replaceRange = new RichDocumentSelection(
                    new RichDocumentPosition(blockIndex, prefix),
                    new RichDocumentPosition(blockIndex, oldSuffix));
                RichInlineMarks? marks = (_hasPendingTypingMarks && deletedLen == 0) ? _pendingTypingMarks : null;
                _ = doc.InsertUtf8(inserted, marks, replaceRange);
            }

            _activeBlockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));
            ClearPendingTypingMarks();
            RequestScrollCaretIntoView(doc);
            OnDocumentChanged.Invoke();
            StateHasChanged();
            return true;
        }

        var editRange = new RichDocumentSelection(
            new RichDocumentPosition(blockIndex, prefix),
            new RichDocumentPosition(blockIndex, oldSuffix));
        if (!inserted.IsEmpty)
        {
            RichInlineMarks? marks = (_hasPendingTypingMarks && deletedLen == 0) ? _pendingTypingMarks : null;
            _ = doc.InsertUtf8(inserted, marks, editRange);
        }
        else
        {
            _ = doc.DeleteRange(editRange);
            ClearPendingTypingMarks();
        }

        RichBlock updatedBlock = doc.GetBlock(blockIndex);
        int selStartByte = Utf16IndexToUtf8Byte(updatedBlock.Utf8Span, caretUtf16InBlock);
        int selEndByte = selLenUtf16InBlock > 0
            ? Utf16IndexToUtf8Byte(updatedBlock.Utf8Span, caretUtf16InBlock + selLenUtf16InBlock)
            : selStartByte;
        doc.Selection = new RichDocumentSelection(
            new RichDocumentPosition(blockIndex, selStartByte),
            new RichDocumentPosition(blockIndex, selEndByte));

        _activeBlockIndex = blockIndex;
        _preferredCaretX = -1f;

        if (deletedLen == 0 && !inserted.IsEmpty && inserted[^1] == (byte)' ' && doc.TryApplyMarkdownBlockShortcut(blockIndex))
        {
            structuralResync = true;
        }

        RequestScrollCaretIntoView(doc);
        OnDocumentChanged.Invoke();
        StateHasChanged();
        return true;
    }

    private void ResetMobileImeSyncState()
    {
        _syncedMobileBlockIndex = -1;
        _syncedMobileIsMultiBlock = false;
        _syncedMobileBlockLengthBytes = -1;
        _syncedMobileBlockHash = 0;
        _forceMobileProxyResync = false;
    }

    private uint BumpMobileOverlayRevision()
    {
        unchecked
        {
            _mobileOverlayRevision++;
            if (_mobileOverlayRevision == 0)
            {
                _mobileOverlayRevision = 1;
            }
        }

        return _mobileOverlayRevision;
    }

    private static int CopyWithoutProxySentinels(ReadOnlySpan<byte> src, Span<byte> dst)
    {
        int i = 0;
        int written = 0;
        while (i < src.Length)
        {
            ReadOnlySpan<byte> rem = src[i..];
            if (rem.StartsWith(MobileSentinelUtf8))
            {
                i += MobileSentinelUtf8.Length;
                continue;
            }

            if (rem.StartsWith(MobileMultiBlockTokenUtf8))
            {
                i += MobileMultiBlockTokenUtf8.Length;
                continue;
            }

            dst[written++] = src[i++];
        }

        return written;
    }

    private static int IndexOfNewline(ReadOnlySpan<byte> utf8)
    {
        for (int i = 0; i < utf8.Length; i++)
        {
            byte b = utf8[i];
            if (b == (byte)'\n' || b == (byte)'\r')
            {
                return i;
            }
        }

        return -1;
    }

    private static ulong ComputeFnv1a64(ReadOnlySpan<byte> utf8)
    {
        ulong hash = 14695981039346656037UL;
        for (int i = 0; i < utf8.Length; i++)
        {
            hash ^= utf8[i];
            hash *= 1099511628211UL;
        }

        return hash;
    }

    private static int Utf8ByteToUtf16Index(ReadOnlySpan<byte> utf8, int targetByteOffset)
    {
        int clampedTarget = Math.Clamp(targetByteOffset, 0, utf8.Length);
        int bytePos = 0;
        int utf16Count = 0;
        while (bytePos < clampedTarget)
        {
            OperationStatus status = Rune.DecodeFromUtf8(utf8[bytePos..clampedTarget], out Rune rune, out int consumed);
            if (status != OperationStatus.Done || consumed <= 0)
            {
                bytePos++;
                utf16Count++;
                continue;
            }

            bytePos += consumed;
            utf16Count += rune.Utf16SequenceLength;
        }

        return utf16Count;
    }

    private static int Utf16IndexToUtf8Byte(ReadOnlySpan<byte> utf8, int targetUtf16Offset)
    {
        if (targetUtf16Offset <= 0 || utf8.IsEmpty)
        {
            return 0;
        }

        int bytePos = 0;
        int utf16Pos = 0;
        while (bytePos < utf8.Length && utf16Pos < targetUtf16Offset)
        {
            OperationStatus status = Rune.DecodeFromUtf8(utf8[bytePos..], out Rune rune, out int consumed);
            if (status != OperationStatus.Done || consumed <= 0)
            {
                bytePos++;
                utf16Pos++;
                continue;
            }

            if (utf16Pos + rune.Utf16SequenceLength > targetUtf16Offset)
            {
                break;
            }

            bytePos += consumed;
            utf16Pos += rune.Utf16SequenceLength;
        }

        return bytePos;
    }
}
