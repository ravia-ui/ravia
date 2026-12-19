using System.Diagnostics;
using System.Text;

namespace Ravia.RichText;

public sealed partial class RichTextEditor
{
    /// <inheritdoc />
    public override void DispatchEvent(int eventSlotId, in UiEvent e)
    {
        if (ReadOnly)
        {
            return;
        }

        switch (eventSlotId)
        {
            case EventSlotEditorSurface:
                HandleEditorSurfaceEvent(in e);
                return;
            case EventSlotBlock:
                HandleLegacyBlockEvent(in e);
                return;
            case EventSlotToolbarBold:
                if (e.Kind == UiEventKind.Click)
                {
                    _ = ApplyInlineMark(RichInlineMarks.Bold);
                }

                return;
            case EventSlotToolbarItalic:
                if (e.Kind == UiEventKind.Click)
                {
                    _ = ApplyInlineMark(RichInlineMarks.Italic);
                }

                return;
            case EventSlotToolbarUnderline:
                if (e.Kind == UiEventKind.Click)
                {
                    _ = ApplyInlineMark(RichInlineMarks.Underline);
                }

                return;
            case EventSlotToolbarStrike:
                if (e.Kind == UiEventKind.Click)
                {
                    _ = ApplyInlineMark(RichInlineMarks.Strikethrough);
                }

                return;
            case EventSlotToolbarCode:
                if (e.Kind == UiEventKind.Click)
                {
                    _ = ApplyInlineMark(RichInlineMarks.Code);
                }

                return;
            case EventSlotToolbarH1:
                if (e.Kind == UiEventKind.Click)
                {
                    ToggleBlockKind(RichBlockKind.Heading1);
                }

                return;
            case EventSlotToolbarH2:
                if (e.Kind == UiEventKind.Click)
                {
                    ToggleBlockKind(RichBlockKind.Heading2);
                }

                return;
            case EventSlotToolbarH3:
                if (e.Kind == UiEventKind.Click)
                {
                    ToggleBlockKind(RichBlockKind.Heading3);
                }

                return;
            case EventSlotToolbarBullet:
                if (e.Kind == UiEventKind.Click)
                {
                    ToggleBlockKind(RichBlockKind.BulletListItem);
                }

                return;
            case EventSlotToolbarNumbered:
                if (e.Kind == UiEventKind.Click)
                {
                    ToggleBlockKind(RichBlockKind.NumberedListItem);
                }

                return;
            case EventSlotToolbarQuote:
                if (e.Kind == UiEventKind.Click)
                {
                    ToggleBlockKind(RichBlockKind.BlockQuote);
                }

                return;
            case EventSlotToolbarLink:
                if (e.Kind == UiEventKind.Click)
                {
                    _ = ToggleLinkEditor();
                }

                return;
            case EventSlotToolbarClear:
                if (e.Kind == UiEventKind.Click)
                {
                    _ = ApplyClearFormatting();
                }

                return;
            case EventSlotToolbarUndo:
                if (e.Kind == UiEventKind.Click)
                {
                    _ = ApplyUndoShortcut();
                }

                return;
            case EventSlotToolbarRedo:
                if (e.Kind == UiEventKind.Click)
                {
                    _ = ApplyRedoShortcut();
                }

                return;
            case EventSlotLinkInput:
                HandleLinkInputEvent(in e);
                return;
            case EventSlotLinkApply:
                if (e.Kind == UiEventKind.Click)
                {
                    CommitLinkEditor(removeLink: false);
                }
                else if (e.Kind == UiEventKind.KeyDown && (KeyCode)e.KeyCode == KeyCode.Escape)
                {
                    CloseLinkEditor();
                }

                return;
            case EventSlotLinkRemove:
                if (e.Kind == UiEventKind.Click)
                {
                    CommitLinkEditor(removeLink: true);
                }
                else if (e.Kind == UiEventKind.KeyDown && (KeyCode)e.KeyCode == KeyCode.Escape)
                {
                    CloseLinkEditor();
                }

                return;
            case EventSlotLinkCancel:
                if (e.Kind == UiEventKind.Click ||
                    (e.Kind == UiEventKind.KeyDown && (KeyCode)e.KeyCode == KeyCode.Escape))
                {
                    CloseLinkEditor();
                }

                return;
        }
    }

    private void InitializeShortcuts()
    {
        if (_shortcutsInitialized)
        {
            return;
        }

        _shortcutsInitialized = true;
        _shortcuts.Bind(ShortcutChord.Primary(KeyCode.B, allowInTextInput: true), () => ApplyInlineMark(RichInlineMarks.Bold));
        _shortcuts.Bind(ShortcutChord.Primary(KeyCode.I, allowInTextInput: true), () => ApplyInlineMark(RichInlineMarks.Italic));
        _shortcuts.Bind(ShortcutChord.Primary(KeyCode.U, allowInTextInput: true), () => ApplyInlineMark(RichInlineMarks.Underline));
        _shortcuts.Bind(ShortcutChord.PrimaryShift(KeyCode.X, allowInTextInput: true), () => ApplyInlineMark(RichInlineMarks.Strikethrough));
        _shortcuts.Bind(ShortcutChord.Primary(KeyCode.E, allowInTextInput: true), () => ApplyInlineMark(RichInlineMarks.Code));
        _shortcuts.Bind(ShortcutChord.Primary(KeyCode.K, allowInTextInput: true), ToggleLinkEditor);
        _shortcuts.Bind(ShortcutChord.Primary(KeyCode.Backslash, allowInTextInput: true), ApplyClearFormatting);
        _shortcuts.Bind(ShortcutChord.Primary(KeyCode.Z, allowInTextInput: true), ApplyUndoShortcut);
        _shortcuts.Bind(ShortcutChord.PrimaryShift(KeyCode.Z, allowInTextInput: true), ApplyRedoShortcut);
        _shortcuts.Bind(ShortcutChord.Primary(KeyCode.Y, allowInTextInput: true), ApplyRedoShortcut);
    }

    private void HandleEditorSurfaceEvent(in UiEvent e)
    {
        RichDocument doc = EffectiveDocument;
        switch (e.Kind)
        {
            case UiEventKind.Focus:
                _editorFocused = true;
                StateHasChanged();
                break;

            case UiEventKind.Blur:
                _editorFocused = false;
                _isPointerDragging = false;
                // Keep doc.Selection intact across blur so users never lose their selection.
                StateHasChanged();
                break;

            case UiEventKind.PointerDown:
                HandleBodyPointerDown(doc, e.PointerX, e.PointerY, e.ModifierFlags);
                break;

            case UiEventKind.PointerMove:
                if (_isPointerDragging)
                {
                    HandleBodyPointerDrag(doc, e.PointerX, e.PointerY);
                }

                break;

            case UiEventKind.PointerUp:
                _isPointerDragging = false;
                _hasPrePointerDownSelection = false;
                break;

            case UiEventKind.PointerCancel:
                _isPointerDragging = false;
                _clickStreak = 0;
                if (_hasPrePointerDownSelection)
                {
                    _hasPrePointerDownSelection = false;
                    doc.Selection = _prePointerDownSelection;
                    _activeBlockIndex = Math.Clamp(
                        doc.Selection.Focus.BlockIndex,
                        0,
                        Math.Max(0, doc.BlockCount - 1));
                    StateHasChanged();
                }

                break;

            case UiEventKind.KeyDown:
                HandleEditorKeyDown(doc, (KeyCode)e.KeyCode, e.ModifierFlags);
                break;
        }
    }

    private void HandleLegacyBlockEvent(in UiEvent e)
    {
        if (e.StableKey < BlockKeyBase)
        {
            return;
        }

        RichDocument doc = EffectiveDocument;
        int blockIndex = (int)(e.StableKey - BlockKeyBase);
        if ((uint)blockIndex >= (uint)doc.BlockCount)
        {
            return;
        }

        switch (e.Kind)
        {
            case UiEventKind.Focus:
            case UiEventKind.Click:
                _editorFocused = true;
                _activeBlockIndex = blockIndex;
                int caret = HitTestRichBlock(doc.GetBlock(blockIndex), blockIndex, e.PointerX, e.PointerY);
                doc.Selection = RichDocumentSelection.Collapsed(blockIndex, caret);
                ClearPendingTypingMarks();
                StateHasChanged();
                break;

            case UiEventKind.Blur:
                _editorFocused = false;
                _isPointerDragging = false;
                StateHasChanged();
                break;
        }
    }

    private void HandleBodyPointerDown(RichDocument doc, float pointerX, float pointerY, KeyModifiers modifiers)
    {
        if (_isLinkEditorOpen)
        {
            _isLinkEditorOpen = false;
        }

        _prePointerDownSelection = doc.Selection;
        _hasPrePointerDownSelection = true;
        _editorFocused = true;
        _preferredCaretX = -1f;
        ClearPendingTypingMarks();

        RichDocumentPosition hitPos = HitTestDocumentPosition(doc, pointerX, pointerY);
        _activeBlockIndex = hitPos.BlockIndex;

        long now = Stopwatch.GetTimestamp();
        float dx = pointerX - _lastClickX;
        float dy = pointerY - _lastClickY;
        bool withinMultiClick = ElapsedSecondsSince(_lastClickTimestamp) <= MultiClickWindowSeconds &&
            (dx * dx + dy * dy) <= (MultiClickMaxDistancePx * MultiClickMaxDistancePx);
        _clickStreak = withinMultiClick ? ((_clickStreak % 3) + 1) : 1;
        _lastClickTimestamp = now;
        _lastClickX = pointerX;
        _lastClickY = pointerY;

        if (_clickStreak == 3)
        {
            // Triple-click selects the entire block/paragraph.
            RichBlock block = doc.GetBlock(hitPos.BlockIndex);
            _isPointerDragging = false;
            doc.Selection = new RichDocumentSelection(
                new RichDocumentPosition(hitPos.BlockIndex, 0),
                new RichDocumentPosition(hitPos.BlockIndex, block.LengthBytes));
            StateHasChanged();
            return;
        }

        if (_clickStreak == 2)
        {
            // Double-click selects the enclosing word.
            RichBlock block = doc.GetBlock(hitPos.BlockIndex);
            SelectionAreaStateTable.FindWordRange(block.Utf8Span, hitPos.ByteOffset, out int wStart, out int wEnd);
            _isPointerDragging = false;
            doc.Selection = new RichDocumentSelection(
                new RichDocumentPosition(hitPos.BlockIndex, wStart),
                new RichDocumentPosition(hitPos.BlockIndex, wEnd));
            StateHasChanged();
            return;
        }

        bool shift = (modifiers & KeyModifiers.Shift) != 0;
        _dragAnchor = shift ? doc.Selection.Anchor : hitPos;
        _isPointerDragging = true;
        doc.Selection = new RichDocumentSelection(_dragAnchor, hitPos);
        StateHasChanged();
    }

    private void HandleBodyPointerDrag(RichDocument doc, float pointerX, float pointerY)
    {
        RichDocumentPosition hitPos = HitTestDocumentPosition(doc, pointerX, pointerY);
        _activeBlockIndex = hitPos.BlockIndex;
        _preferredCaretX = -1f;
        RichDocumentSelection next = new(_dragAnchor, hitPos);
        if (doc.Selection != next)
        {
            doc.Selection = next;
            StateHasChanged();
        }
    }

    private bool HandleEditorTextInput(ReadOnlySpan<byte> utf8)
    {
        RichDocument doc = EffectiveDocument;
        _editorFocused = true;
        _preferredCaretX = -1f;

        RichInlineMarks? marks = _hasPendingTypingMarks ? _pendingTypingMarks : null;
        if (!doc.InsertUtf8(utf8, marks))
        {
            return false;
        }

        _activeBlockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));

        // Quill/Notion-style Markdown block shortcuts on trailing space (e.g. "# ", "- ", "1. ", "> ").
        if (utf8.Length == 1 && utf8[0] == (byte)' ')
        {
            _ = doc.TryApplyMarkdownBlockShortcut(_activeBlockIndex);
        }

        RequestScrollCaretIntoView(doc);
        OnDocumentChanged.Invoke();
        StateHasChanged();
        return true;
    }

    private void HandleEditorKeyDown(RichDocument doc, KeyCode key, KeyModifiers modifiers)
    {
        bool shift = (modifiers & KeyModifiers.Shift) != 0;
        bool alt = (modifiers & KeyModifiers.Alt) != 0;
        bool primary = (modifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0;

        if (primary)
        {
            switch (key)
            {
                case KeyCode.K when !shift && !alt:
                    _ = ToggleLinkEditor();
                    return;

                case KeyCode.B when !shift && !alt && !_isLinkEditorOpen:
                    _ = ApplyInlineMark(RichInlineMarks.Bold);
                    return;

                case KeyCode.I when !shift && !alt && !_isLinkEditorOpen:
                    _ = ApplyInlineMark(RichInlineMarks.Italic);
                    return;

                case KeyCode.U when !shift && !alt && !_isLinkEditorOpen:
                    _ = ApplyInlineMark(RichInlineMarks.Underline);
                    return;

                case KeyCode.X when shift && !alt && !_isLinkEditorOpen:
                    _ = ApplyInlineMark(RichInlineMarks.Strikethrough);
                    return;

                case KeyCode.E when !shift && !alt && !_isLinkEditorOpen:
                    _ = ApplyInlineMark(RichInlineMarks.Code);
                    return;

                case KeyCode.Backslash when !shift && !alt && !_isLinkEditorOpen:
                    _ = ApplyClearFormatting();
                    return;

                case KeyCode.Z when !alt && !_isLinkEditorOpen:
                    _ = shift ? ApplyRedoShortcut() : ApplyUndoShortcut();
                    return;

                case KeyCode.Y when !shift && !alt && !_isLinkEditorOpen:
                    _ = ApplyRedoShortcut();
                    return;

                case KeyCode.A when !shift && !alt:
                    SelectEntireDocument(doc);
                    return;

                case KeyCode.C when !shift && !alt:
                    CopySelectionToClipboard(doc);
                    return;

                case KeyCode.X when !shift && !alt:
                    CutSelectionToClipboard(doc);
                    return;

                case KeyCode.V when !shift && !alt:
                    PasteFromClipboard(doc);
                    return;

                case KeyCode.Left:
                    MoveCaretToBlockStart(doc, shift);
                    return;

                case KeyCode.Right:
                    MoveCaretToBlockEnd(doc, shift);
                    return;

                case KeyCode.Up:
                case KeyCode.Home:
                    MoveCaretToDocumentStart(doc, shift);
                    return;

                case KeyCode.Down:
                case KeyCode.End:
                    MoveCaretToDocumentEnd(doc, shift);
                    return;

                case KeyCode.Backspace:
                    DeleteToBlockStart(doc);
                    return;
            }

            return;
        }

        switch (key)
        {
            case KeyCode.Left:
                MoveCaretHorizontal(doc, forward: false, extendSelection: shift, byWord: alt);
                return;

            case KeyCode.Right:
                MoveCaretHorizontal(doc, forward: true, extendSelection: shift, byWord: alt);
                return;

            case KeyCode.Up:
                MoveCaretVertical(doc, deltaLines: -1, extendSelection: shift);
                return;

            case KeyCode.Down:
                MoveCaretVertical(doc, deltaLines: 1, extendSelection: shift);
                return;

            case KeyCode.Home:
                MoveCaretToBlockStart(doc, shift);
                return;

            case KeyCode.End:
                MoveCaretToBlockEnd(doc, shift);
                return;

            case KeyCode.PageUp:
                MoveCaretByBlocks(doc, -6, shift);
                return;

            case KeyCode.PageDown:
                MoveCaretByBlocks(doc, 6, shift);
                return;

            case KeyCode.Backspace:
                HandleBackspaceKey(doc, byWord: alt);
                return;

            case KeyCode.Delete:
                HandleDeleteKey(doc, byWord: alt);
                return;

            case KeyCode.Enter:
                HandleEnterKey(doc, shift);
                return;

            case KeyCode.Escape:
                if (!doc.Selection.IsCollapsed)
                {
                    doc.Selection = new RichDocumentSelection(doc.Selection.Focus, doc.Selection.Focus);
                    ClearPendingTypingMarks();
                    StateHasChanged();
                }

                return;
        }
    }

    private bool ApplyInlineMark(RichInlineMarks mark)
    {
        if (ReadOnly || mark == RichInlineMarks.None)
        {
            return false;
        }

        RichDocument doc = EffectiveDocument;
        RichDocumentSelection sel = doc.Selection;
        if (sel.IsCollapsed)
        {
            // Quill-exact: toggle active typing marks at collapsed caret without reformatting the entire line.
            RichInlineMarks current = ActiveTypingMarks;
            _pendingTypingMarks = (current & mark) != 0 ? (current & ~mark) : (current | mark);
            _hasPendingTypingMarks = true;
            StateHasChanged();
            return true;
        }

        if (!doc.ToggleMark(mark, sel))
        {
            return false;
        }

        ClearPendingTypingMarks();
        OnDocumentChanged.Invoke();
        StateHasChanged();
        return true;
    }

    private bool ApplyClearFormatting()
    {
        if (ReadOnly)
        {
            return false;
        }

        RichDocument doc = EffectiveDocument;
        _hasPendingTypingMarks = true;
        _pendingTypingMarks = RichInlineMarks.None;
        if (!doc.ClearFormatting(doc.Selection))
        {
            StateHasChanged();
            return false;
        }

        OnDocumentChanged.Invoke();
        StateHasChanged();
        return true;
    }

    private bool ToggleLinkEditor()
    {
        if (ReadOnly)
        {
            return false;
        }

        if (_isLinkEditorOpen)
        {
            CloseLinkEditor();
            return true;
        }

        RichDocument doc = EffectiveDocument;
        RichDocumentSelection target = doc.Selection;
        if (target.IsCollapsed)
        {
            // Expand to enclosing word when caret sits inside a word so Link works smoothly even without drag.
            RichBlock blk = doc.GetBlock(target.Focus.BlockIndex);
            if (blk.LengthBytes == 0)
            {
                return false;
            }

            SelectionAreaStateTable.FindWordRange(blk.Utf8Span, target.Focus.ByteOffset, out int wStart, out int wEnd);
            if (wEnd <= wStart)
            {
                return false;
            }

            target = new RichDocumentSelection(
                new RichDocumentPosition(target.Focus.BlockIndex, wStart),
                new RichDocumentPosition(target.Focus.BlockIndex, wEnd));
            doc.Selection = target;
        }

        _linkTargetSelection = target;
        _linkUrlDraft = doc.GetCommonLinkUrl(target) ?? "https://";
        _isLinkEditorOpen = true;
        _syncLinkInputOnNextRender = true;
        StateHasChanged();
        return true;
    }

    private void HandleLinkInputEvent(in UiEvent e)
    {
        if (e.Kind is UiEventKind.Input or UiEventKind.Change)
        {
            if (TryGetInputUtf8(LinkInputKey, out ReadOnlySpan<byte> utf8))
            {
                _linkUrlDraft = Encoding.UTF8.GetString(utf8);
            }
        }
        else if (e.Kind == UiEventKind.Submit)
        {
            CommitLinkEditor(removeLink: false);
        }
        else if (e.Kind == UiEventKind.KeyDown && (KeyCode)e.KeyCode == KeyCode.Escape)
        {
            CloseLinkEditor();
        }
    }

    private void CommitLinkEditor(bool removeLink)
    {
        RichDocument doc = EffectiveDocument;
        if (!removeLink && TryGetInputUtf8(LinkInputKey, out ReadOnlySpan<byte> utf8))
        {
            _linkUrlDraft = Encoding.UTF8.GetString(utf8);
        }

        string? url = removeLink ? null : _linkUrlDraft.Trim();
        _isLinkEditorOpen = false;
        if (doc.SetLink(url, _linkTargetSelection))
        {
            OnDocumentChanged.Invoke();
        }

        StateHasChanged();
    }

    private void CloseLinkEditor()
    {
        _isLinkEditorOpen = false;
        StateHasChanged();
    }

    private void ToggleBlockKind(RichBlockKind targetKind)
    {
        if (ReadOnly)
        {
            return;
        }

        RichDocument doc = EffectiveDocument;
        RichDocumentSelection sel = doc.Selection;
        int first = Math.Clamp(sel.Start.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));
        int last = Math.Clamp(sel.End.BlockIndex, first, Math.Max(0, doc.BlockCount - 1));

        bool allMatch = true;
        for (int i = first; i <= last; i++)
        {
            if (doc.GetBlock(i).Kind != targetKind)
            {
                allMatch = false;
                break;
            }
        }

        RichBlockKind next = allMatch ? RichBlockKind.Paragraph : targetKind;
        if (doc.SetBlockKind(next, sel))
        {
            OnDocumentChanged.Invoke();
            StateHasChanged();
        }
    }

    private bool ApplyUndoShortcut()
    {
        if (ReadOnly)
        {
            return false;
        }

        RichDocument doc = EffectiveDocument;
        if (!doc.Undo())
        {
            return false;
        }

        _activeBlockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));
        ClearPendingTypingMarks();
        _preferredCaretX = -1f;
        OnDocumentChanged.Invoke();
        StateHasChanged();
        return true;
    }

    private bool ApplyRedoShortcut()
    {
        if (ReadOnly)
        {
            return false;
        }

        RichDocument doc = EffectiveDocument;
        if (!doc.Redo())
        {
            return false;
        }

        _activeBlockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));
        ClearPendingTypingMarks();
        _preferredCaretX = -1f;
        OnDocumentChanged.Invoke();
        StateHasChanged();
        return true;
    }

    private void ClearPendingTypingMarks()
    {
        _hasPendingTypingMarks = false;
        _pendingTypingMarks = RichInlineMarks.None;
    }
}
