using System.Text;
using Ravia.Host;
using Ravia.RichText;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class M6a2RichTextTests
{
    private sealed class RichEditorHostRoot(RichDocument document) : RaviaComponent
    {
        public RichTextToolbarMode ToolbarMode { get; set; } = RichTextToolbarMode.Standard;
        public bool SubmitOnEnter { get; set; }
        public StyleOverride EditorStyle { get; set; }
        public RichTextEditor? Editor { get; private set; }
        public int ChangedCount { get; private set; }
        public int SubmitCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            _ = b.OpenCol(in root, selfId.Value);
            if (!b.TryGetChild(selfId, 1u, 0u, out RichTextEditor? editor, out ComponentId editorId))
            {
                editor = new RichTextEditor
                {
                    Document = document,
                    Placeholder = "Write something...",
                    OnDocumentChanged = new RaviaCallback(this, static owner => ((RichEditorHostRoot)owner).ChangedCount++),
                    OnSubmit = new RaviaCallback(this, static owner => ((RichEditorHostRoot)owner).SubmitCount++),
                };
                editorId = b.MountChild(selfId, 1u, 0u, editor);
            }

            editor.ToolbarMode = ToolbarMode;
            editor.SubmitOnEnter = SubmitOnEnter;
            editor.Style = EditorStyle;
            Editor = editor;
            b.RenderChild(editor, editorId, paramsChanged: false, forceRender: true);
            b.CloseCol();
        }
    }

    [Fact]
    public void RichDocument_MutationsCoalescingSplitMergeAndUndoRedo_PreserveValidUtf8Boundaries()
    {
        RichDocument doc = RichDocument.FromPlainText("Hello 🌍 world");
        Assert.Equal(1, doc.BlockCount);

        // Toggle bold over "Hello" (bytes 0..5) and verify coalescing on re-toggle.
        var helloRange = new RichDocumentSelection(new RichDocumentPosition(0, 0), new RichDocumentPosition(0, 5));
        Assert.True(doc.ToggleMark(RichInlineMarks.Bold, helloRange));
        Assert.True(doc.HasMark(RichInlineMarks.Bold, helloRange));
        Assert.Equal(2, doc.GetBlock(0).RunCount);

        // Toggle off coalesces back to 1 run.
        Assert.True(doc.ToggleMark(RichInlineMarks.Bold, helloRange));
        Assert.False(doc.HasMark(RichInlineMarks.Bold, helloRange));
        Assert.Equal(1, doc.GetBlock(0).RunCount);

        // Undo restores Bold; Redo removes it again.
        Assert.True(doc.CanUndo);
        Assert.True(doc.Undo());
        Assert.True(doc.HasMark(RichInlineMarks.Bold, helloRange));
        Assert.True(doc.CanRedo);
        Assert.True(doc.Redo());
        Assert.False(doc.HasMark(RichInlineMarks.Bold, helloRange));

        // Mid-emoji byte offset clamps cleanly to UTF-8 scalar boundary on split.
        int emojiStart = Encoding.UTF8.GetByteCount("Hello ");
        _ = doc.SplitBlock(new RichDocumentPosition(0, emojiStart + 2));
        Assert.Equal(2, doc.BlockCount);
        Assert.Equal("Hello ", doc.GetBlock(0).GetPlainText());
        Assert.Equal("🌍 world", doc.GetBlock(1).GetPlainText());

        // Block kind conversion + merge.
        Assert.True(doc.SetBlockKind(RichBlockKind.Heading2, RichDocumentSelection.Collapsed(0, 0)));
        Assert.Equal(RichBlockKind.Heading2, doc.GetBlock(0).Kind);
        Assert.True(doc.MergeBlockWithPrevious(1));
        Assert.Equal(1, doc.BlockCount);
        Assert.Equal("Hello 🌍 world", doc.GetBlock(0).GetPlainText());

        // Link and text color mutations + ClearFormatting.
        Assert.True(doc.SetLink("https://ravia.dev", helloRange));
        Assert.False(doc.SetLink("javascript:alert(1)", helloRange));
        Assert.True(doc.SetTextColor(ColorToken.FromRgba(255, 0, 0, 255), helloRange));
        Assert.Equal("https://ravia.dev", doc.GetCommonLinkUrl(helloRange));
        Assert.True(doc.ClearFormatting(helloRange));
        Assert.Null(doc.GetCommonLinkUrl(helloRange));

        // InsertUtf8 with explicit typing marks + newline splits blocks; DeleteRange across blocks merges them.
        Assert.True(doc.InsertUtf8("A\nB"u8, RichInlineMarks.Bold | RichInlineMarks.Italic, RichDocumentSelection.Collapsed(0, 0)));
        Assert.Equal(2, doc.BlockCount);
        Assert.True(doc.HasMark(RichInlineMarks.Bold, new RichDocumentSelection(new(0, 0), new(0, 1))));
        Assert.Equal("A\nB", doc.GetSelectedPlainText(new RichDocumentSelection(new(0, 0), new(1, 1))));
        Assert.True(doc.DeleteRange(new RichDocumentSelection(new RichDocumentPosition(0, 0), new RichDocumentPosition(1, 1))));
        Assert.Equal(1, doc.BlockCount);
    }

    [Fact]
    public void RichDocumentHtmlCodec_SanitizesXssEnforcesMaxNestingDepthAndRoundTripsAllowedMarkup()
    {
        string dirty =
            "<h1>Title</h1>" +
            "<p><strong>Bold</strong> <em>Italic</em> <u>Under</u> <s>Strike</s> <code>code</code> " +
            "<a href=\"https://ravia.dev/?a=1&amp;b=2\" onclick=\"steal()\">SafeLink</a> " +
            "<a href=\"javascript:alert(1)\">BadJs</a> " +
            "<a href=\"data:text/html,<script>x</script>\">BadData</a></p>" +
            "<script>alert('xss')</script>" +
            "<style>body{display:none}</style>" +
            "<iframe src=\"https://evil.example\"></iframe>" +
            "<ul><li>One</li><li>Two</li></ul>" +
            "<ol><li>First</li></ol>" +
            "<blockquote>Quote &lt;tag&gt;</blockquote>";

        RichDocument doc = RichDocument.FromHtml(dirty);
        string sanitized = doc.ToHtml();

        Assert.DoesNotContain("<script", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<style", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<iframe", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("data:text/html", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alert('xss')", sanitized, StringComparison.Ordinal);

        Assert.Contains("<h1>Title</h1>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<strong>Bold</strong>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<em>Italic</em>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<u>Under</u>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<s>Strike</s>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<code>code</code>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<a href=\"https://ravia.dev/?a=1&amp;b=2\">SafeLink</a>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<ul><li>One</li><li>Two</li></ul>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<ol><li>First</li></ol>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<blockquote>Quote &lt;tag&gt;</blockquote>", sanitized, StringComparison.Ordinal);

        // Excessive nesting (> MaxNestingDepth = 32) parses iteratively without stack overflow or throwing.
        var deep = new StringBuilder();
        for (int i = 0; i < 200; i++)
        {
            deep.Append("<b>");
        }

        deep.Append("SafeDeepText");
        for (int i = 0; i < 200; i++)
        {
            deep.Append("</b>");
        }

        RichDocument deepDoc = RichDocument.FromHtml(deep.ToString());
        Assert.Equal("SafeDeepText", deepDoc.ToPlainText());
    }

    [Fact]
    public void RichDocumentMarkdownCodec_RoundTripsHeadingsListsBlockquoteAndInlineMarks()
    {
        string md = "# Heading\n## Sub\n- Bullet **bold** *italic* ~~strike~~ `code`\n1. Numbered [Link](https://ravia.dev)\n> Quoted";
        RichDocument doc = RichDocument.FromMarkdown(md);
        Assert.Equal(5, doc.BlockCount);
        Assert.Equal(RichBlockKind.Heading1, doc.GetBlock(0).Kind);
        Assert.Equal(RichBlockKind.Heading2, doc.GetBlock(1).Kind);
        Assert.Equal(RichBlockKind.BulletListItem, doc.GetBlock(2).Kind);
        Assert.Equal(RichBlockKind.NumberedListItem, doc.GetBlock(3).Kind);
        Assert.Equal(RichBlockKind.BlockQuote, doc.GetBlock(4).Kind);

        string exported = doc.ToMarkdown();
        Assert.Equal(md, exported);
    }

    [Fact]
    public void TextInputStateTable_TryGetSelectionAndSetSelection_ClampIndependentlyAndPreserveBackwardDirection()
    {
        var table = new TextInputStateTable();
        var ownerId = new ComponentId(slotIndex: 7, generation: 1);
        const uint key = 55u;

        // Mount a multiline slot containing multi-byte UTF-8 ("Hi 🌍!").
        byte[] utf8 = Encoding.UTF8.GetBytes("Hi 🌍!");
        _ = table.AcquireForRenderWithUtf8Sync(
            ownerId,
            key,
            utf8,
            applySyncUtf8: true,
            isPassword: false,
            isReadOnly: false,
            eventSlotId: 1,
            fontSize: 14f,
            lineHeight: 20f,
            fontWeight: 400,
            dpiScale: 1f,
            currentFrame: 1u,
            isMultiline: true);

        // Set backward selection from end (8) back to mid-emoji byte (5 -> clamps to 3).
        Assert.True(table.SetSelection(ownerId, key, anchorByte: utf8.Length, caretByte: 5, host: null));
        Assert.True(table.TryGetSelection(ownerId.Value, key, out int start, out int end, out int caret));
        Assert.Equal(3, start);
        Assert.Equal(utf8.Length, end);
        Assert.Equal(3, caret); // Backward selection preserved: caret == start < anchor!

        // Unknown slot returns false.
        Assert.False(table.TryGetSelection(ownerId.Value, 999u, out _, out _, out _));
        Assert.False(table.SetSelection(ownerId, 999u, 0, 0, host: null));
    }

    [Fact]
    public async Task RichTextEditor_DragSelectionPersistsOnMouseUp_PartialStyle_MultiBlockSelection_TypingMarksAndZeroGc()
    {
        RichDocument doc = RichDocument.FromPlainText("Alpha beta gamma\nSecond line text\nThird line here");
        var root = new RichEditorHostRoot(doc);

        using RaviaTestHost host = RaviaTestHost.Create(
            RaviaAppBuilder.Create().UseRichText().UseRoot(_ => root),
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 400f });
        RichTextEditor editor = Assert.IsType<RichTextEditor>(root.Editor);
        _ = host.Pump();

        Assert.False(editor.IsEditingActiveBlock);

        // Locate real laid-out block 0 and block 2 boxes to test real pointer drag selection across multiple lines!
        uint block0Hint = ElementNode.NoneIndex;
        uint block2Hint = ElementNode.NoneIndex;
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(editor.Id, RichTextEditor.GetBlockStableKey(0), ref block0Hint, out LayoutBox box0));
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(editor.Id, RichTextEditor.GetBlockStableKey(2), ref block2Hint, out LayoutBox box2));

        // 1. Drag-select within line 0 ("beta") and release mouse: selection MUST persist after PointerUp!
        float downX = box0.X + 48f;
        float downY = box0.Y + 8f;
        float upX = box0.X + 84f;
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, downX, downY, PointerButton.Primary));
        _ = host.Pump();
        Assert.True(editor.IsEditingActiveBlock);

        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, upX, downY, PointerButton.Primary));
        _ = host.Pump();
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, upX, downY, PointerButton.Primary));
        _ = host.Pump();

        Assert.False(doc.Selection.IsCollapsed);
        Assert.Equal(0, doc.Selection.Start.BlockIndex);
        Assert.Equal(0, doc.Selection.End.BlockIndex);
        Assert.True(doc.Selection.Start.ByteOffset > 0);
        Assert.True(doc.Selection.End.ByteOffset < doc.GetBlock(0).LengthBytes);
        Assert.True(host.Arena.SelectionHighlightCount >= 1);

        // 2. Click toolbar Bold button: MUST preserve focus, keep selection, and bold ONLY the selected slice (not entire line)!
        uint boldBtnHint = ElementNode.NoneIndex;
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(
            editor.Id,
            RichTextEditor.GetToolbarStableKey(RichTextEditor.EventSlotToolbarBold),
            ref boldBtnHint,
            out LayoutBox boldBox));
        RichDocumentSelection selectedSlice = doc.Selection;
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, boldBox.X + 4f, boldBox.Y + 4f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, boldBox.X + 4f, boldBox.Y + 4f, PointerButton.Primary));
        _ = host.Pump();

        Assert.True(editor.IsEditingActiveBlock); // Clicking toolbar did NOT blur editor!
        Assert.Equal(selectedSlice, doc.Selection); // Selection preserved!
        Assert.True(doc.HasMark(RichInlineMarks.Bold, selectedSlice));
        Assert.False(doc.HasMark(RichInlineMarks.Bold, new RichDocumentSelection(new(0, 0), new(0, selectedSlice.Start.ByteOffset))));

        // 3. Drag-select across multiple lines (from block 0 to block 2) and verify multi-block highlight + Italic + Copy/Paste!
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, box0.X + 16f, box0.Y + 8f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, box2.X + 40f, box2.Y + 8f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, box2.X + 40f, box2.Y + 8f, PointerButton.Primary));
        _ = host.Pump();

        Assert.Equal(0, doc.Selection.Start.BlockIndex);
        Assert.Equal(2, doc.Selection.End.BlockIndex);
        Assert.True(host.Arena.SelectionHighlightCount >= 3); // All 3 spanned blocks highlighted!

        KeyModifiers primary = ShortcutChord.DefaultPlatformPrimaryModifier;
        await host.SendKeyAsync(KeyCode.I, primary, isRepeat: false);
        Assert.True(doc.HasMark(RichInlineMarks.Italic, doc.Selection));

        // Cmd/Ctrl+C copies multi-block selection to clipboard.
        await host.SendKeyAsync(KeyCode.C, primary, isRepeat: false);
        string copied = host.Bridge.Clipboard.TryReadUtf8(new byte[512], out int copiedLen)
            ? Encoding.UTF8.GetString(GetClipboardBytes(host))
            : string.Empty;
        Assert.True(copiedLen > 0);
        Assert.Contains('\n', copied);

        // 4. Collapsed caret typing marks: toggling Bold/Underline with collapsed caret does NOT reformat entire line,
        //    and subsequent typed text inherits those exact marks!
        doc.Selection = RichDocumentSelection.Collapsed(0, 0);
        _ = host.Pump();
        await host.SendKeyAsync(KeyCode.B, primary, isRepeat: false);
        Assert.True((editor.ActiveTypingMarks & RichInlineMarks.Bold) != 0);
        Assert.True(host.Controller.HandleTextInput("NEW "u8));
        _ = host.Pump();
        Assert.StartsWith("NEW Alpha", doc.GetBlock(0).GetPlainText(), StringComparison.Ordinal);
        Assert.True(doc.HasMark(RichInlineMarks.Bold, new RichDocumentSelection(new(0, 0), new(0, 4))));

        // 5. Undo / Redo + SubmitOnEnter + Markdown live auto-shortcut ("# ") + Enter list exit + Backspace merge.
        await host.SendKeyAsync(KeyCode.Z, primary, isRepeat: false);
        Assert.StartsWith("Alpha", doc.GetBlock(0).GetPlainText(), StringComparison.Ordinal);
        await host.SendKeyAsync(KeyCode.Z, primary | KeyModifiers.Shift, isRepeat: false);
        Assert.StartsWith("NEW Alpha", doc.GetBlock(0).GetPlainText(), StringComparison.Ordinal);

        // Live Markdown "# " prefix converts empty paragraph to Heading1.
        doc.Selection = RichDocumentSelection.Collapsed(2, doc.GetBlock(2).LengthBytes);
        await host.SendKeyAsync(KeyCode.Enter, KeyModifiers.None, isRepeat: false);
        Assert.Equal(4, doc.BlockCount);
        Assert.True(host.Controller.HandleTextInput("#"u8));
        Assert.True(host.Controller.HandleTextInput(" "u8));
        Assert.Equal(RichBlockKind.Heading1, doc.GetBlock(3).Kind);
        Assert.Equal(string.Empty, doc.GetBlock(3).GetPlainText());

        // Backspace at start of Heading1 converts back to Paragraph, second Backspace merges with block 2.
        await host.SendKeyAsync(KeyCode.Backspace, KeyModifiers.None, isRepeat: false);
        Assert.Equal(RichBlockKind.Paragraph, doc.GetBlock(3).Kind);
        await host.SendKeyAsync(KeyCode.Backspace, KeyModifiers.None, isRepeat: false);
        Assert.Equal(3, doc.BlockCount);

        // SubmitOnEnter triggers OnSubmit.
        root.SubmitOnEnter = true;
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        await host.SendKeyAsync(KeyCode.Enter, KeyModifiers.None, isRepeat: false);
        Assert.Equal(1, root.SubmitCount);

        // Steady-state 0 B GC across 60 renders (with active multi-block selection highlights!).
        root.SubmitOnEnter = false;
        doc.Selection = new RichDocumentSelection(new(0, 0), new(2, 5));
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
                _ = host.Pump();
            },
            warmupIterations: 6,
            measuredIterations: 60,
            label: "M6a2RichTextEditorRenderLoop");
    }

    [Fact]
    public async Task RichTextEditor_AllToolbarButtonsKeyboardNavigationLinkEditorCutPasteAndReadOnly_CoveredCleanly()
    {
        RichDocument doc = RichDocument.FromHtml(
            "<h1>H1</h1><h2>H2</h2><h3>H3</h3>" +
            "<ul><li>Bullet <code>code</code></li></ul>" +
            "<ol><li>One <a href=\"https://ravia.dev\">link</a></li><li>Two <s>strike</s></li></ol>" +
            "<blockquote>Quoted <!-- ignored --> text<br/>line2</blockquote>" +
            "<div>Entities: &nbsp;&apos;&quot;&#65;&#x1F30D; <a href='mailto:hi@ravia.dev'>mail</a> <a href=http://ravia.dev>http</a></div>");

        // Verify HTML edge cases: comments, <br/>, <div>, entities, mailto/http, single/unquoted href, control char rejection.
        string html = doc.ToHtml();
        Assert.Contains("<h2>H2</h2>", html, StringComparison.Ordinal);
        Assert.Contains("<h3>H3</h3>", html, StringComparison.Ordinal);
        Assert.Contains("mailto:hi@ravia.dev", html, StringComparison.Ordinal);
        Assert.Contains("http://ravia.dev", html, StringComparison.Ordinal);
        Assert.DoesNotContain("ignored", html, StringComparison.Ordinal);
        Assert.Null(RichDocumentHtmlCodec.SanitizeUrl("https://ravia.dev/\nnewline"));
        Assert.Null(RichDocumentHtmlCodec.SanitizeUrl("   "));
        Assert.Equal("<p></p>", RichDocument.FromHtml(null).ToHtml());
        Assert.Equal(string.Empty, RichDocument.FromPlainText(null).ToPlainText());
        Assert.Equal(string.Empty, RichDocument.FromMarkdown(null).ToMarkdown());

        // Multi-block selection mark/color/link + undo depth cap + no-op edge cases.
        var multiSel = new RichDocumentSelection(new RichDocumentPosition(0, 0), new RichDocumentPosition(2, 2));
        Assert.True(doc.ToggleMark(RichInlineMarks.Bold, multiSel));
        Assert.True(doc.HasMark(RichInlineMarks.Bold, multiSel));
        Assert.True(doc.SetTextColor(ColorToken.FromRgba(10, 20, 30, 255), multiSel));
        Assert.True(doc.SetLink("https://ravia.dev/multi", multiSel));
        Assert.True(doc.SetBlockKind(RichBlockKind.Paragraph, multiSel));
        Assert.False(doc.SetBlockKind(RichBlockKind.Paragraph, multiSel)); // Already paragraph
        Assert.False(doc.ToggleMark(RichInlineMarks.None, multiSel));
        Assert.False(doc.MergeBlockWithPrevious(0));
        Assert.False(doc.ReplaceBlockUtf8(999, "x"u8));
        Assert.False(doc.ReplaceBlockUtf8(0, doc.GetBlock(0).Utf8Span)); // Unchanged

        RichDocument capDoc = RichDocument.FromPlainText("x");
        Assert.False(capDoc.Undo());
        Assert.False(capDoc.Redo());
        for (int i = 0; i < RichDocument.MaxUndoDepth + 10; i++)
        {
            capDoc.InsertText("a");
        }

        Assert.True(capDoc.CanUndo);
        Assert.True(capDoc.CaptureSnapshot().BlockCount == 1);

        // Render full multi-block document inside RichTextEditor and exercise keyboard nav, toolbar, Link editor, Cut/Paste, ReadOnly.
        var root = new RichEditorHostRoot(doc);
        using RaviaTestHost host = RaviaTestHost.Create(
            RaviaAppBuilder.Create().UseRichText().UseRoot(_ => root),
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 480f });
        RichTextEditor editor = Assert.IsType<RichTextEditor>(root.Editor);
        _ = host.Pump();

        // Focus editor surface via pointer down on block 0.
        uint block0Hint = ElementNode.NoneIndex;
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(editor.Id, RichTextEditor.GetBlockStableKey(0), ref block0Hint, out LayoutBox b0));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, b0.X + 2f, b0.Y + 4f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, b0.X + 2f, b0.Y + 4f, PointerButton.Primary));
        _ = host.Pump();
        Assert.True(editor.IsEditingActiveBlock);

        // Shift+Down / Shift+Right cross-block keyboard selection + Cmd+A select all.
        await host.SendKeyAsync(KeyCode.Right, KeyModifiers.Shift, isRepeat: false);
        await host.SendKeyAsync(KeyCode.Down, KeyModifiers.Shift, isRepeat: false);
        Assert.True(doc.Selection.End.BlockIndex >= 1);

        KeyModifiers primary = ShortcutChord.DefaultPlatformPrimaryModifier;
        await host.SendKeyAsync(KeyCode.A, primary, isRepeat: false);
        Assert.Equal(0, doc.Selection.Start.BlockIndex);
        Assert.Equal(doc.BlockCount - 1, doc.Selection.End.BlockIndex);

        // Select block 0 and exercise every toolbar button including H3, Link editor Apply/Unlink/Cancel, Clear (Tx), Undo/Redo.
        doc.Selection = new RichDocumentSelection(new(0, 0), new(0, doc.GetBlock(0).LengthBytes));
        ushort[] slots =
        [
            RichTextEditor.EventSlotToolbarBold,
            RichTextEditor.EventSlotToolbarItalic,
            RichTextEditor.EventSlotToolbarUnderline,
            RichTextEditor.EventSlotToolbarStrike,
            RichTextEditor.EventSlotToolbarCode,
            RichTextEditor.EventSlotToolbarH1,
            RichTextEditor.EventSlotToolbarH2,
            RichTextEditor.EventSlotToolbarH3,
            RichTextEditor.EventSlotToolbarBullet,
            RichTextEditor.EventSlotToolbarNumbered,
            RichTextEditor.EventSlotToolbarQuote,
            RichTextEditor.EventSlotToolbarClear,
            RichTextEditor.EventSlotToolbarUndo,
            RichTextEditor.EventSlotToolbarRedo,
        ];
        foreach (ushort slot in slots)
        {
            editor.DispatchEvent(slot, new UiEvent(UiEventKind.Click, stableKey: RichTextEditor.GetToolbarStableKey(slot)));
            _ = host.Pump();
        }

        // Open inline Link editor bar via Cmd/Ctrl+K, apply link, reopen and remove link.
        doc.Selection = new RichDocumentSelection(new(0, 0), new(0, doc.GetBlock(0).LengthBytes));
        await host.SendKeyAsync(KeyCode.K, primary, isRepeat: false);
        _ = host.Pump();
        Assert.True(editor.IsLinkEditorOpen);
        Assert.True(host.ComponentHost.TextInputStates.SetTextUtf8(editor.Id, RichTextEditor.LinkInputKey, "https://ravia.dev/edited"u8, host.ComponentHost));
        editor.DispatchEvent(RichTextEditor.EventSlotLinkApply, new UiEvent(UiEventKind.Click));
        _ = host.Pump();
        Assert.False(editor.IsLinkEditorOpen);
        Assert.Equal("https://ravia.dev/edited", doc.GetCommonLinkUrl(new RichDocumentSelection(new(0, 0), new(0, doc.GetBlock(0).LengthBytes))));

        editor.DispatchEvent(RichTextEditor.EventSlotToolbarLink, new UiEvent(UiEventKind.Click));
        _ = host.Pump();
        Assert.True(editor.IsLinkEditorOpen);
        editor.DispatchEvent(RichTextEditor.EventSlotLinkRemove, new UiEvent(UiEventKind.Click));
        _ = host.Pump();
        Assert.Null(doc.GetCommonLinkUrl(new RichDocumentSelection(new(0, 0), new(0, doc.GetBlock(0).LengthBytes))));

        // Cut & Paste round-trip via Cmd/Ctrl+X and Cmd/Ctrl+V.
        doc.Selection = new RichDocumentSelection(new(0, 0), new(0, doc.GetBlock(0).LengthBytes));
        await host.SendKeyAsync(KeyCode.X, primary, isRepeat: false);
        Assert.Equal(string.Empty, doc.GetBlock(0).GetPlainText());
        await host.SendKeyAsync(KeyCode.V, primary, isRepeat: false);
        Assert.NotEmpty(doc.GetBlock(0).GetPlainText());

        // Toolbar modes Minimal and None + ReadOnly suppression.
        root.ToolbarMode = RichTextToolbarMode.Minimal;
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        root.ToolbarMode = RichTextToolbarMode.None;
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();

        editor.ReadOnly = true;
        editor.DispatchEvent(RichTextEditor.EventSlotToolbarBold, new UiEvent(UiEventKind.Click));
        host.ComponentHost.MarkComponentDirty(editor.Id);
        _ = host.Pump();
        Assert.False(editor.IsEditingActiveBlock);

        // Empty document with placeholder renders cleanly when Document is omitted (owned fallback).
        using RaviaTestHost emptyHost = RaviaTestHost.Create(
            RaviaAppBuilder.Create().UseRichText().UseRoot(_ => new RichTextEditor { Placeholder = "Empty..." }),
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 200f });
        _ = emptyHost.Pump();

        // RichDocumentHtmlCodec.Parse (Plan §2.2) + external document shrink clamping.
        RichDocument parsed = RichDocumentHtmlCodec.Parse("<p>Visit <strong>Kyoto</strong> in <em>April</em></p><p>Second block</p>");
        Assert.Equal(2, parsed.BlockCount);
        Assert.Contains("<strong>Kyoto</strong>", parsed.ToHtml(), StringComparison.Ordinal);
        Assert.True(parsed.MergeBlockWithPrevious(1));
        Assert.Equal(1, parsed.BlockCount);
    }

    [Fact]
    public async Task RichTextEditor_DoubleTripleClickShiftClickAllKeyboardNavigationMarkdownShortcutsAndIme_WorkEndToEnd()
    {
        RichDocument doc = RichDocument.FromPlainText("First alpha beta\nSecond gamma delta\nThird epsilon zeta");
        var root = new RichEditorHostRoot(doc);

        using RaviaTestHost host = RaviaTestHost.Create(
            RaviaAppBuilder.Create().UseRichText().UseRoot(_ => root),
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 400f });
        RichTextEditor editor = Assert.IsType<RichTextEditor>(root.Editor);
        _ = host.Pump();

        uint b0Hint = ElementNode.NoneIndex;
        uint b2Hint = ElementNode.NoneIndex;
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(editor.Id, RichTextEditor.GetBlockStableKey(0), ref b0Hint, out LayoutBox b0));
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(editor.Id, RichTextEditor.GetBlockStableKey(2), ref b2Hint, out LayoutBox b2));

        // 1. Single click -> Double-click selects word -> Triple-click selects entire block.
        float clickX = b0.X + 52f;
        float clickY = b0.Y + 8f;
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, clickX, clickY, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, clickX, clickY, PointerButton.Primary));
        Assert.True(doc.Selection.IsCollapsed);

        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, clickX, clickY, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, clickX, clickY, PointerButton.Primary));
        Assert.False(doc.Selection.IsCollapsed);
        int wordLen = doc.Selection.End.ByteOffset - doc.Selection.Start.ByteOffset;
        Assert.True(wordLen > 0 && wordLen < doc.GetBlock(0).LengthBytes);

        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, clickX, clickY, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, clickX, clickY, PointerButton.Primary));
        Assert.Equal(0, doc.Selection.Start.ByteOffset);
        Assert.Equal(doc.GetBlock(0).LengthBytes, doc.Selection.End.ByteOffset);

        // 2. Shift+Click on block 2 extends selection across all 3 blocks.
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, b2.X + 20f, b2.Y + 8f, PointerButton.Primary, KeyModifiers.Shift));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, b2.X + 20f, b2.Y + 8f, PointerButton.Primary, KeyModifiers.Shift));
        Assert.Equal(0, doc.Selection.Start.BlockIndex);
        Assert.Equal(2, doc.Selection.End.BlockIndex);

        // 3. Escape collapses selection; Home/End/PageUp/PageDown/Arrows/Alt+Arrows/Cmd+Arrows/Delete/Backspace work cleanly.
        await host.SendKeyAsync(KeyCode.Escape, KeyModifiers.None, isRepeat: false);
        Assert.True(doc.Selection.IsCollapsed);

        KeyModifiers primary = ShortcutChord.DefaultPlatformPrimaryModifier;
        await host.SendKeyAsync(KeyCode.Home, KeyModifiers.None, isRepeat: false);
        Assert.Equal(0, doc.Selection.Focus.ByteOffset);
        await host.SendKeyAsync(KeyCode.End, KeyModifiers.None, isRepeat: false);
        Assert.Equal(doc.GetBlock(doc.Selection.Focus.BlockIndex).LengthBytes, doc.Selection.Focus.ByteOffset);
        await host.SendKeyAsync(KeyCode.Up, primary, isRepeat: false);
        Assert.Equal(new RichDocumentPosition(0, 0), doc.Selection.Focus);
        await host.SendKeyAsync(KeyCode.Down, primary, isRepeat: false);
        Assert.Equal(new RichDocumentPosition(2, doc.GetBlock(2).LengthBytes), doc.Selection.Focus);
        await host.SendKeyAsync(KeyCode.PageUp, KeyModifiers.None, isRepeat: false);
        Assert.Equal(0, doc.Selection.Focus.BlockIndex);
        await host.SendKeyAsync(KeyCode.PageDown, KeyModifiers.None, isRepeat: false);
        Assert.Equal(2, doc.Selection.Focus.BlockIndex);

        // Word navigation (Alt+Left / Alt+Right), Cmd+Left / Cmd+Right, Up / Down, Delete forward + cross-block merge.
        await host.SendKeyAsync(KeyCode.Left, primary, isRepeat: false);
        Assert.Equal(0, doc.Selection.Focus.ByteOffset);
        await host.SendKeyAsync(KeyCode.Right, KeyModifiers.Alt, isRepeat: false);
        Assert.True(doc.Selection.Focus.ByteOffset > 0);
        await host.SendKeyAsync(KeyCode.Left, KeyModifiers.Alt, isRepeat: false);
        Assert.Equal(0, doc.Selection.Focus.ByteOffset);
        await host.SendKeyAsync(KeyCode.Left, KeyModifiers.None, isRepeat: false); // crosses into block 1 end!
        Assert.Equal(1, doc.Selection.Focus.BlockIndex);
        await host.SendKeyAsync(KeyCode.Delete, KeyModifiers.None, isRepeat: false); // merges block 2 into block 1!
        Assert.Equal(2, doc.BlockCount);
        await host.SendKeyAsync(KeyCode.Up, KeyModifiers.None, isRepeat: false);
        Assert.Equal(0, doc.Selection.Focus.BlockIndex);
        await host.SendKeyAsync(KeyCode.Right, primary, isRepeat: false);
        await host.SendKeyAsync(KeyCode.Backspace, KeyModifiers.Alt, isRepeat: false); // delete last word
        await host.SendKeyAsync(KeyCode.Backspace, primary, isRepeat: false); // delete to block start
        Assert.Equal(string.Empty, doc.GetBlock(0).GetPlainText());

        // 4. All Markdown block auto-shortcuts (## , ### , - , * , 1. , > ) + Enter exits empty list/quote.
        (string prefix, RichBlockKind expected)[] mdShortcuts =
        [
            ("## ", RichBlockKind.Heading2),
            ("### ", RichBlockKind.Heading3),
            ("- ", RichBlockKind.BulletListItem),
            ("* ", RichBlockKind.BulletListItem),
            ("1. ", RichBlockKind.NumberedListItem),
            ("> ", RichBlockKind.BlockQuote),
        ];
        foreach ((string prefix, RichBlockKind expected) in mdShortcuts)
        {
            doc.Selection = RichDocumentSelection.Collapsed(0, 0);
            _ = doc.SetBlockKind(RichBlockKind.Paragraph, doc.Selection);
            Assert.True(host.Controller.HandleTextInput(Encoding.UTF8.GetBytes(prefix[..^1])));
            Assert.True(host.Controller.HandleTextInput(" "u8));
            Assert.Equal(expected, doc.GetBlock(0).Kind);
            Assert.Equal(string.Empty, doc.GetBlock(0).GetPlainText());
            if (expected is RichBlockKind.BulletListItem or RichBlockKind.NumberedListItem or RichBlockKind.BlockQuote)
            {
                await host.SendKeyAsync(KeyCode.Enter, KeyModifiers.None, isRepeat: false);
                Assert.Equal(RichBlockKind.Paragraph, doc.GetBlock(0).Kind);
            }
        }

        // 5. Verify IME state, preedit non-duplication, and commit routing on focused RichTextEditor.
        ImeFocusState imeState = host.Controller.GetImeFocusState();
        Assert.True(imeState.IsFocused);
        Assert.False(imeState.IsPassword);
        Assert.False(imeState.IsReadOnly);
        Assert.False(imeState.HasMarkedText);

        // Preedit (HandleImeSetMarkedText) must NOT be inserted as committed text on custom editors!
        string beforePreedit = doc.GetBlock(0).GetPlainText();
        Assert.False(host.Controller.HandleImeSetMarkedText("n"u8, 1, 0, -1, 0));
        Assert.False(host.Controller.HandleImeSetMarkedText("ni"u8, 2, 0, -1, 0));
        Assert.Equal(beforePreedit, doc.GetBlock(0).GetPlainText());

        // Final commit (HandleImeCommitText) inserts committed text exactly once.
        Assert.True(host.Controller.HandleImeCommitText("Łódź"u8, -1, 0));
        Assert.Equal(beforePreedit + "Łódź", doc.GetBlock(0).GetPlainText());

        // 6. Exercise remaining Quill edge cases: Delete/Backspace with active selection, Alt+Delete,
        //    non-Shift Arrow collapse, pointer above/below document bounds, LinkInput Submit/Cancel/Escape,
        //    Cmd+Shift+X / Cmd+E / Cmd+\ / Cmd+Y, ReplaceBlockUtf8 diff, and Blur preservation.
        doc.ReplaceBlockUtf8(0, "Alpha beta gamma delta epsilon"u8);
        Assert.Equal("Alpha beta gamma delta epsilon", doc.GetBlock(0).GetPlainText());
        doc.Selection = new RichDocumentSelection(new(0, 6), new(0, 10)); // "beta"
        await host.SendKeyAsync(KeyCode.Right, KeyModifiers.None, isRepeat: false); // collapses to End (10)
        Assert.True(doc.Selection.IsCollapsed);
        Assert.Equal(10, doc.Selection.Focus.ByteOffset);

        doc.Selection = new RichDocumentSelection(new(0, 6), new(0, 10));
        await host.SendKeyAsync(KeyCode.Left, KeyModifiers.None, isRepeat: false); // collapses to Start (6)
        Assert.Equal(6, doc.Selection.Focus.ByteOffset);

        await host.SendKeyAsync(KeyCode.Delete, KeyModifiers.Alt, isRepeat: false); // word delete forward
        await host.SendKeyAsync(KeyCode.Delete, KeyModifiers.None, isRepeat: false); // char delete forward

        doc.Selection = new RichDocumentSelection(new(0, 0), new(0, 4));
        await host.SendKeyAsync(KeyCode.Backspace, KeyModifiers.None, isRepeat: false); // delete range via Backspace
        doc.Selection = new RichDocumentSelection(new(0, 0), new(0, 3));
        await host.SendKeyAsync(KeyCode.Delete, KeyModifiers.None, isRepeat: false); // delete range via Delete
        doc.Selection = new RichDocumentSelection(new(0, 0), new(0, 2));
        await host.SendKeyAsync(KeyCode.Backspace, primary, isRepeat: false); // delete range via Cmd+Backspace

        // Shortcuts: Cmd+Shift+X (Strike), Cmd+E (Code), Cmd+\ (ClearFormatting), Cmd+Z / Cmd+Y.
        doc.Selection = new RichDocumentSelection(new(0, 0), new(0, Math.Min(4, doc.GetBlock(0).LengthBytes)));
        await host.SendKeyAsync(KeyCode.X, primary | KeyModifiers.Shift, isRepeat: false);
        await host.SendKeyAsync(KeyCode.E, primary, isRepeat: false);
        await host.SendKeyAsync(KeyCode.Backslash, primary, isRepeat: false);
        await host.SendKeyAsync(KeyCode.Z, primary, isRepeat: false);
        await host.SendKeyAsync(KeyCode.Y, primary, isRepeat: false);

        // Up past block 0 clamps to (0,0); Down past last block clamps to end.
        doc.Selection = RichDocumentSelection.Collapsed(0, 2);
        await host.SendKeyAsync(KeyCode.Up, KeyModifiers.None, isRepeat: false);
        Assert.Equal(new RichDocumentPosition(0, 0), doc.Selection.Focus);
        int lastBlk = doc.BlockCount - 1;
        doc.Selection = RichDocumentSelection.Collapsed(lastBlk, 0);
        await host.SendKeyAsync(KeyCode.Down, KeyModifiers.None, isRepeat: false);
        Assert.Equal(new RichDocumentPosition(lastBlk, doc.GetBlock(lastBlk).LengthBytes), doc.Selection.Focus);

        // Pointer in top padding above block 0 clamps to (0,0); pointer in bottom padding below last block clamps to end.
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, b0.X + 4f, b0.Y - 4f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, b0.X + 4f, b0.Y - 4f, PointerButton.Primary));
        Assert.Equal(new RichDocumentPosition(0, 0), doc.Selection.Focus);

        uint lastHint = ElementNode.NoneIndex;
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(editor.Id, RichTextEditor.GetBlockStableKey(lastBlk), ref lastHint, out LayoutBox lastBox));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, lastBox.X + 4f, lastBox.Y + lastBox.Height + 4f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, lastBox.X + 4f, lastBox.Y + lastBox.Height + 4f, PointerButton.Primary));
        Assert.Equal(lastBlk, doc.Selection.Focus.BlockIndex);

        // Link editor collapsed-word auto-expand + Input + Submit + Cancel + Escape + body-click dismiss.
        doc.ReplaceBlockUtf8(0, "HelloWorld again"u8);
        doc.Selection = RichDocumentSelection.Collapsed(0, 3);
        editor.DispatchEvent(RichTextEditor.EventSlotToolbarLink, new UiEvent(UiEventKind.Click));
        _ = host.Pump();
        Assert.True(editor.IsLinkEditorOpen);
        Assert.True(host.ComponentHost.TextInputStates.SetTextUtf8(editor.Id, RichTextEditor.LinkInputKey, "https://ravia.dev/sub"u8, host.ComponentHost));
        editor.DispatchEvent(RichTextEditor.EventSlotLinkInput, new UiEvent(UiEventKind.Input, stableKey: RichTextEditor.LinkInputKey));
        editor.DispatchEvent(RichTextEditor.EventSlotLinkInput, new UiEvent(UiEventKind.Submit, stableKey: RichTextEditor.LinkInputKey));
        Assert.False(editor.IsLinkEditorOpen);

        editor.DispatchEvent(RichTextEditor.EventSlotToolbarLink, new UiEvent(UiEventKind.Click));
        editor.DispatchEvent(RichTextEditor.EventSlotLinkInput, new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Escape, stableKey: RichTextEditor.LinkInputKey));
        Assert.False(editor.IsLinkEditorOpen);

        editor.DispatchEvent(RichTextEditor.EventSlotToolbarLink, new UiEvent(UiEventKind.Click));
        editor.DispatchEvent(RichTextEditor.EventSlotLinkCancel, new UiEvent(UiEventKind.Click));
        Assert.False(editor.IsLinkEditorOpen);

        editor.DispatchEvent(RichTextEditor.EventSlotToolbarLink, new UiEvent(UiEventKind.Click));
        _ = host.Pump();
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(editor.Id, RichTextEditor.GetBlockStableKey(0), ref b0Hint, out LayoutBox shiftedB0));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, shiftedB0.X + 4f, shiftedB0.Y + 4f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, shiftedB0.X + 4f, shiftedB0.Y + 4f, PointerButton.Primary));
        Assert.False(editor.IsLinkEditorOpen);

        // Legacy block focus/blur + editor surface blur preserve selection.
        editor.DispatchEvent(RichTextEditor.EventSlotBlock, new UiEvent(UiEventKind.Focus, stableKey: RichTextEditor.GetBlockStableKey(0)));
        editor.DispatchEvent(RichTextEditor.EventSlotBlock, new UiEvent(UiEventKind.Blur, stableKey: RichTextEditor.GetBlockStableKey(0)));
        editor.DispatchEvent(RichTextEditor.EventSlotEditorSurface, new UiEvent(UiEventKind.Focus, stableKey: RichTextEditor.EditorSurfaceKey));
        doc.Selection = new RichDocumentSelection(new(0, 0), new(0, 5));
        editor.DispatchEvent(RichTextEditor.EventSlotEditorSurface, new UiEvent(UiEventKind.Blur, stableKey: RichTextEditor.EditorSurfaceKey));
        Assert.Equal(new RichDocumentSelection(new(0, 0), new(0, 5)), doc.Selection);
        Assert.False(editor.IsEditingActiveBlock);
    }

    [Fact]
    public async Task RichTextEditor_FixedHeightKeepsToolbarStickyScrollsInternallyAndTracksCaret_ZeroGc()
    {
        var sb = new StringBuilder();
        for (int i = 1; i <= 18; i++)
        {
            if (i > 1)
            {
                sb.Append('\n');
            }

            sb.Append("Paragraph line ").Append(i).Append(" with enough content to overflow the fixed editor height.");
        }

        RichDocument doc = RichDocument.FromPlainText(sb.ToString());
        var root = new RichEditorHostRoot(doc);

        using RaviaTestHost host = RaviaTestHost.Create(
            RaviaAppBuilder.Create().UseRichText().UseRoot(_ => root),
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 480f });
        RichTextEditor editor = Assert.IsType<RichTextEditor>(root.Editor);
        _ = host.Pump();

        // 1. Default unconstrained height has no internal scroll view.
        Assert.False(editor.HasInternalScroll);

        // 2. Apply fixed height (e.g. Tailwind h-44 = 176px): enables internal <ScrollView> and pins height.
        root.EditorStyle = StyleOverride.Empty.WithHeight(Dimension.Px(176f));
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();

        Assert.True(editor.HasInternalScroll);
        uint surfaceHint = ElementNode.NoneIndex;
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(editor.Id, RichTextEditor.EditorSurfaceKey, ref surfaceHint, out LayoutBox surfaceBox));
        Assert.InRange(surfaceBox.Height, 175f, 177f);

        uint boldHint = ElementNode.NoneIndex;
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(
            editor.Id,
            RichTextEditor.GetToolbarStableKey(RichTextEditor.EventSlotToolbarBold),
            ref boldHint,
            out LayoutBox initialToolbarBtn));

        Assert.True(host.ComponentHost.ScrollStates.TryGetMetrics(
            editor.Id,
            RichTextEditor.EditorScrollKey,
            out _,
            out float initialScrollY,
            out _,
            out float viewportH,
            out _,
            out float contentH));
        Assert.Equal(0f, initialScrollY);
        Assert.True(viewportH > 60f && viewportH < 176f);
        Assert.True(contentH > viewportH + 100f);

        // 3. Focus editor, jump to document end (Cmd/Ctrl+Down) and press Enter + type:
        //    internal ScrollView auto-scrolls down while toolbar button Y stays sticky!
        uint block0Hint = ElementNode.NoneIndex;
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(editor.Id, RichTextEditor.GetBlockStableKey(0), ref block0Hint, out LayoutBox b0));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, b0.X + 4f, b0.Y + 4f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, b0.X + 4f, b0.Y + 4f, PointerButton.Primary));
        _ = host.Pump();

        KeyModifiers primary = ShortcutChord.DefaultPlatformPrimaryModifier;
        await host.SendKeyAsync(KeyCode.Down, primary, isRepeat: false);
        _ = host.Pump();

        // Capture scroll offset at bottom BEFORE pressing Enter.
        Assert.True(host.ComponentHost.ScrollStates.TryGetMetrics(
            editor.Id,
            RichTextEditor.EditorScrollKey,
            out _,
            out float beforeEnterScrollY,
            out _,
            out float beforeEnterVpH,
            out _,
            out float beforeEnterContentH));
        Assert.True(beforeEnterScrollY > 50f);

        // Press ONLY Enter (without typing a single character): scrollbar MUST move to the new bottom!
        await host.SendKeyAsync(KeyCode.Enter, KeyModifiers.None, isRepeat: false);
        for (int p = 0; p < 4 && host.ComponentHost.HasDirtyComponents; p++)
        {
            _ = host.Pump();
        }

        Assert.True(host.ComponentHost.ScrollStates.TryGetMetrics(
            editor.Id,
            RichTextEditor.EditorScrollKey,
            out _,
            out float afterEnterOnlyScrollY,
            out _,
            out float afterEnterVpH,
            out _,
            out float afterEnterContentH));
        Assert.True(afterEnterContentH > beforeEnterContentH);
        Assert.True(afterEnterOnlyScrollY > beforeEnterScrollY + 10f);
        Assert.InRange(afterEnterOnlyScrollY, afterEnterContentH - afterEnterVpH - 1.5f, afterEnterContentH - afterEnterVpH + 0.5f);

        // Press Enter 3 more times without typing: scroll keeps following every Enter to the bottom!
        float prevScrollY = afterEnterOnlyScrollY;
        for (int e = 0; e < 3; e++)
        {
            await host.SendKeyAsync(KeyCode.Enter, KeyModifiers.None, isRepeat: false);
            for (int p = 0; p < 4 && host.ComponentHost.HasDirtyComponents; p++)
            {
                _ = host.Pump();
            }

            Assert.True(host.ComponentHost.ScrollStates.TryGetMetrics(
                editor.Id,
                RichTextEditor.EditorScrollKey,
                out _,
                out float stepScrollY,
                out _,
                out float stepVpH,
                out _,
                out float stepContentH));
            Assert.True(stepScrollY > prevScrollY + 10f);
            Assert.InRange(stepScrollY, stepContentH - stepVpH - 1.5f, stepContentH - stepVpH + 0.5f);
            prevScrollY = stepScrollY;
        }

        // Now type on the newly created bottom line and verify content + scroll remain tracked.
        Assert.True(host.Controller.HandleTextInput("Appended bottom line"u8));
        for (int p = 0; p < 4 && host.ComponentHost.HasDirtyComponents; p++)
        {
            _ = host.Pump();
        }

        Assert.True(host.ComponentHost.ScrollStates.TryGetMetrics(
            editor.Id,
            RichTextEditor.EditorScrollKey,
            out _,
            out float scrolledY,
            out _,
            out _,
            out _,
            out float updatedContentH));
        Assert.True(scrolledY >= prevScrollY - 0.5f);
        Assert.True(updatedContentH >= beforeEnterContentH);
        Assert.True(beforeEnterVpH > 60f);

        // Toolbar stayed sticky at the exact same Y coordinate!
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(
            editor.Id,
            RichTextEditor.GetToolbarStableKey(RichTextEditor.EventSlotToolbarBold),
            ref boldHint,
            out LayoutBox afterScrollToolbarBtn));
        Assert.InRange(afterScrollToolbarBtn.Y, initialToolbarBtn.Y - 0.5f, initialToolbarBtn.Y + 0.5f);

        // 4. Jump back to document start (Cmd/Ctrl+Up): internal ScrollView scrolls back to top.
        await host.SendKeyAsync(KeyCode.Up, primary, isRepeat: false);
        _ = host.Pump();
        Assert.True(host.ComponentHost.ScrollStates.TryGetMetrics(
            editor.Id,
            RichTextEditor.EditorScrollKey,
            out _,
            out float topScrollY,
            out _,
            out _,
            out _,
            out _));
        Assert.InRange(topScrollY, 0f, 1f);

        // 5. h-full (100% height), max-h-*, and flex-1 also activate internal scrolling.
        root.EditorStyle = StyleOverride.Empty.WithHeight(Dimension.Percent(100f));
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        Assert.True(editor.HasInternalScroll);

        root.EditorStyle = StyleOverride.Empty.WithMaxHeight(Dimension.Px(200f));
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        Assert.True(editor.HasInternalScroll);

        root.EditorStyle = StyleOverride.Empty.WithFlexGrow(1f);
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        Assert.True(editor.HasInternalScroll);

        // 6. Starting from an empty fixed-height editor, pressing ONLY Enter repeatedly crosses viewportH and scrolls to bottom.
        var emptyDoc = new RichDocument();
        var emptyRoot = new RichEditorHostRoot(emptyDoc)
        {
            EditorStyle = StyleOverride.Empty.WithHeight(Dimension.Px(160f)),
        };
        using RaviaTestHost emptyScrollHost = RaviaTestHost.Create(
            RaviaAppBuilder.Create().UseRichText().UseRoot(_ => emptyRoot),
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 400f });
        RichTextEditor emptyEditor = Assert.IsType<RichTextEditor>(emptyRoot.Editor);
        _ = emptyScrollHost.Pump();

        uint emptyB0Hint = ElementNode.NoneIndex;
        Assert.True(emptyScrollHost.ComponentHost.TryGetActiveLayoutBox(emptyEditor.Id, RichTextEditor.GetBlockStableKey(0), ref emptyB0Hint, out LayoutBox eb0));
        _ = emptyScrollHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, eb0.X + 4f, eb0.Y + 4f, PointerButton.Primary));
        _ = emptyScrollHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, eb0.X + 4f, eb0.Y + 4f, PointerButton.Primary));
        _ = emptyScrollHost.Pump();

        for (int e = 0; e < 12; e++)
        {
            await emptyScrollHost.SendKeyAsync(KeyCode.Enter, KeyModifiers.None, isRepeat: false);
            for (int p = 0; p < 4 && emptyScrollHost.ComponentHost.HasDirtyComponents; p++)
            {
                _ = emptyScrollHost.Pump();
            }
        }

        Assert.True(emptyScrollHost.ComponentHost.ScrollStates.TryGetMetrics(
            emptyEditor.Id,
            RichTextEditor.EditorScrollKey,
            out _,
            out float emptyEnterScrollY,
            out _,
            out float emptyVpH,
            out _,
            out float emptyContentH));
        Assert.True(emptyContentH > emptyVpH + 50f);
        Assert.InRange(emptyEnterScrollY, emptyContentH - emptyVpH - 1.5f, emptyContentH - emptyVpH + 0.5f);

        // 7. Steady-state 0 B GC while constrained with internal ScrollView active.
        root.EditorStyle = StyleOverride.Empty.WithHeight(Dimension.Px(176f));
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
                _ = host.Pump();
            },
            warmupIterations: 6,
            measuredIterations: 60,
            label: "M6a2RichTextEditorFixedHeightRenderLoop");
    }

    [Fact]
    public async Task RichTextEditor_LargeSelectionOver4096Bytes_CopiesAndCutsCompletelyWithoutDataLoss()
    {
        // Build a > 6 KB multi-block document (exceeding the 4096-byte stackalloc fast path).
        string longParagraph = new string('A', 2500) + "MIDDLE" + new string('B', 2500);
        string secondParagraph = new string('C', 1500) + "TAIL";
        RichDocument doc = RichDocument.FromPlainText(longParagraph + "\n" + secondParagraph);
        string expectedFull = longParagraph + "\n" + secondParagraph;
        int expectedBytes = Encoding.UTF8.GetByteCount(expectedFull);
        Assert.True(expectedBytes > 4096);

        var fullSel = new RichDocumentSelection(
            new RichDocumentPosition(0, 0),
            new RichDocumentPosition(1, doc.GetBlock(1).LengthBytes));

        // TryCopySelectedUtf8 MUST return false (no silent truncation) when destination is smaller than selection.
        Assert.Equal(expectedBytes, doc.GetSelectedUtf8ByteCount(fullSel));
        Assert.False(doc.TryCopySelectedUtf8(fullSel, new byte[4096], out int smallWritten));
        Assert.Equal(0, smallWritten);

        // Full-sized buffer copies 100% of bytes accurately.
        byte[] exactBuf = new byte[expectedBytes];
        Assert.True(doc.TryCopySelectedUtf8(fullSel, exactBuf, out int fullWritten));
        Assert.Equal(expectedBytes, fullWritten);
        Assert.Equal(expectedFull, Encoding.UTF8.GetString(exactBuf));

        // Cmd/Ctrl+X in RichTextEditor copies the full > 4096-byte selection to clipboard before deleting!
        var root = new RichEditorHostRoot(doc);
        using RaviaTestHost host = RaviaTestHost.Create(
            RaviaAppBuilder.Create().UseRichText().UseRoot(_ => root),
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 400f });
        RichTextEditor editor = Assert.IsType<RichTextEditor>(root.Editor);
        _ = host.Pump();

        uint b0Hint = ElementNode.NoneIndex;
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(editor.Id, RichTextEditor.GetBlockStableKey(0), ref b0Hint, out LayoutBox b0));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, b0.X + 4f, b0.Y + 4f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, b0.X + 4f, b0.Y + 4f, PointerButton.Primary));
        _ = host.Pump();

        KeyModifiers primary = ShortcutChord.DefaultPlatformPrimaryModifier;
        await host.SendKeyAsync(KeyCode.A, primary, isRepeat: false);
        await host.SendKeyAsync(KeyCode.X, primary, isRepeat: false);

        // Entire document was cut AND 100% of the > 6 KB text landed on the clipboard (no truncation loss!).
        Assert.Equal(string.Empty, doc.ToPlainText());
        byte[] clipBuf = new byte[expectedBytes + 64];
        Assert.True(host.Bridge.Clipboard.TryReadUtf8(clipBuf, out int clipWritten));
        Assert.Equal(expectedBytes, clipWritten);
        Assert.Equal(expectedFull, Encoding.UTF8.GetString(clipBuf, 0, clipWritten));
    }

    private static byte[] GetClipboardBytes(RaviaTestHost host)
    {
        byte[] buf = new byte[512];
        int len = host.Bridge.Clipboard.TryReadUtf8(buf, out int written) ? written : 0;
        return buf[..len];
    }
}
