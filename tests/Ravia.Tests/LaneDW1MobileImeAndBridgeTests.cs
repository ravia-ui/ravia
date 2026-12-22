using System.Text;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS.Bridge;
using Ravia.RichText;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW1MobileImeAndBridgeTests
{
    [Fact]
    public void TextArea_MobileOverlayCoordinator_EmitsMultilineSpec_SyncsSelectionOnlyUpdates_AndTransfersFocusCleanly()
    {
        var root = new MultilineAndSingleLineComponent();
        var scene = new ComponentScene<MultilineAndSingleLineComponent>(root, ThemePalettes.Dark);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new GpuLayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 600f, 2f));
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var coordinator = new NativeTextInputOverlayCoordinator(controller, overlayHost);

        // Simulate OS synchronous DidEndEditing / focus-loss firing on Hide() to guard against focus-transfer blur races.
        overlayHost.SetOnHideCallback(() => _ = coordinator.HandleNativeBlur());

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.False(overlayHost.IsOverlayAllocated);

        // 1. Tap multi-line <TextArea> (y=96) -> single pooled overlay activates with IsMultiline == true & IsImeProxy == false.
        Click(controller, 80f, 96f);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.IsVisible);
        Assert.Equal(1, overlayHost.AllocationCount);
        Assert.True(overlayHost.CurrentSpec.IsMultiline);
        Assert.False(overlayHost.CurrentIsImeProxy);
        Assert.Equal(1, overlayHost.MultilineShowCount);
        Assert.Equal("Write multi-line notes...", overlayHost.CurrentPlaceholder);

        // Verify GPU text/caret leaf inside focused <TextArea> is suppressed (zero double-text ghosting).
        TextInputStateTable.TextInputSlot? areaSlot = scene.Host.TextInputStates.TryGetSlot(scene.RootId.Value, 20u);
        Assert.NotNull(areaSlot);
        Assert.Equal(ElementNode.NoneIndex, areaSlot.TextNodeIndex);

        // 2. Native multiline edit with embedded newline updates value without echoing text back to the native control.
        int pushBeforeEdit = overlayHost.TextPushCount;
        Assert.True(coordinator.HandleNativeTextChanged("Line 1\nLine 🌍 2"u8, 16, 0));
        Assert.Equal("Line 1\nLine 🌍 2", root.NotesValue);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(pushBeforeEdit, overlayHost.TextPushCount);

        // 3. Programmatic selection-only change updates native UTF-16 selection while keeping updatedText == null.
        int selSyncBefore = overlayHost.SelectionOnlySyncCount;
        Assert.True(scene.Host.TextInputStates.SetSelection(scene.RootId, 20u, 0, 6, scene.Host));
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(pushBeforeEdit, overlayHost.TextPushCount);
        Assert.Equal(selSyncBefore + 1, overlayHost.SelectionOnlySyncCount);
        Assert.Equal(0, overlayHost.CurrentSelectionStartUtf16);
        Assert.Equal(6, overlayHost.CurrentSelectionLengthUtf16);

        // 4. Native selection-only callback (spacebar trackpad / Gboard cursor scrub) maps UTF-16 -> UTF-8 across astral emoji.
        // "Line 1\nLine 🌍 2": "Line 1\nLine " is 12 ASCII chars/bytes, "🌍" is 2 UTF-16 code units / 4 UTF-8 bytes -> UTF-16 index 14 == UTF-8 byte 16.
        Assert.True(coordinator.HandleNativeSelectionChanged(12, 2));
        Assert.True(scene.Host.TextInputStates.TryGetSelection(scene.RootId.Value, 20u, out int selStart, out int selEnd, out int selCaret));
        Assert.Equal(12, selStart);
        Assert.Equal(16, selEnd);
        Assert.Equal(16, selCaret);

        // 5. Transfer focus to single-line <TextInput> (y=24) -> reuses same pooled allocation, flips IsMultiline to false cleanly.
        Click(controller, 80f, 24f);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(1, overlayHost.AllocationCount);
        Assert.True(overlayHost.IsVisible);
        Assert.False(overlayHost.CurrentSpec.IsMultiline);
        Assert.Equal(10u, scene.Interaction.FocusedStableKey);
        Assert.Equal("Subject", overlayHost.CurrentText);
    }

    [Fact]
    public void MobileOverlayMapping_IosKeyboardAppearance_AndAndroidMultilineConfig_MatchThemeAndFieldTraits()
    {
        // iOS keyboard appearance tracks theme foreground luminance (bright foreground -> Dark keyboard; dark foreground -> Light keyboard).
        Assert.Equal(
            IosKeyboardAppearanceKind.Dark,
            MobileAutofillMapping.ResolveKeyboardAppearance(ThemePalettes.Dark.GetColor(ThemeColorId.TextPrimary)));
        Assert.Equal(
            IosKeyboardAppearanceKind.Light,
            MobileAutofillMapping.ResolveKeyboardAppearance(ThemePalettes.Light.GetColor(ThemeColorId.TextPrimary)));

        // Android multiline <TextArea>: non-single-line, TextFlagMultiLine + TextFlagCapSentences, Top|Start gravity, Enter inserts newline, NoExtractUi.
        AndroidOverlayInputConfig multiline = MobileAutofillMapping.ResolveAndroidOverlayConfig(
            AutofillContentType.None,
            isPassword: false,
            isMultiline: true,
            isImeProxy: false);
        Assert.False(multiline.IsSingleLine);
        Assert.True(multiline.UseMultilineFlag);
        Assert.True(multiline.CapSentences);
        Assert.True(multiline.TopStartGravity);
        Assert.True(multiline.AllowEnterNewline);
        Assert.True(multiline.SuppressExtractUi);
        Assert.False(multiline.SuppressAutofill);

        // Android single-line Email <TextInput>: single-line, CenterVertical|Start, Done action, autofill hint preserved.
        AndroidOverlayInputConfig email = MobileAutofillMapping.ResolveAndroidOverlayConfig(
            AutofillContentType.Email,
            isPassword: false,
            isMultiline: false,
            isImeProxy: false);
        Assert.True(email.IsSingleLine);
        Assert.False(email.UseMultilineFlag);
        Assert.False(email.TopStartGravity);
        Assert.False(email.AllowEnterNewline);
        Assert.Equal("emailAddress", email.AutofillHint);
        Assert.Equal(AndroidAutofillInputVariation.EmailAddress, email.InputVariation);

        // Password and Phone variations force single-line even if isMultiline is true.
        AndroidOverlayInputConfig password = MobileAutofillMapping.ResolveAndroidOverlayConfig(
            AutofillContentType.Password,
            isPassword: true,
            isMultiline: true);
        Assert.True(password.IsSingleLine);
        Assert.False(password.UseMultilineFlag);
        Assert.Equal(AndroidAutofillInputVariation.Password, password.InputVariation);

        AndroidOverlayInputConfig phone = MobileAutofillMapping.ResolveAndroidOverlayConfig(
            AutofillContentType.Phone,
            isPassword: false,
            isMultiline: true);
        Assert.True(phone.IsSingleLine);
        Assert.False(phone.UseMultilineFlag);

        // RichTextEditor IME proxy suppresses autofill strips while keeping multiline sentences (or single-line SubmitOnEnter).
        AndroidOverlayInputConfig richProxy = MobileAutofillMapping.ResolveAndroidOverlayConfig(
            AutofillContentType.Email,
            isPassword: false,
            isMultiline: true,
            isImeProxy: true);
        Assert.Null(richProxy.AutofillHint);
        Assert.True(richProxy.SuppressAutofill);
        Assert.True(richProxy.SuppressExtractUi);
        Assert.False(richProxy.IsSingleLine);
        Assert.True(richProxy.CapSentences);

        AndroidOverlayInputConfig chatProxy = MobileAutofillMapping.ResolveAndroidOverlayConfig(
            AutofillContentType.None,
            isPassword: false,
            isMultiline: false,
            isImeProxy: true);
        Assert.True(chatProxy.IsSingleLine);
        Assert.False(chatProxy.AllowEnterNewline);
        Assert.True(chatProxy.SuppressAutofill);
    }

    [Fact]
    public void RichTextEditor_MobileTapActivatesImeProxy_PreservesTrailingRunsOnNewlineSplit_AndMergesOnSentinelBackspace()
    {
        RichDocument doc = RichDocument.FromMarkdown("**HelloWorld** and [Docs](https://ravia.dev)");
        var root = new MobileRichEditorRoot(doc);
        var scene = new ComponentScene<MobileRichEditorRoot>(root, ThemePalettes.Dark);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new GpuLayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(420f, 640f, 2f, initialModality: InputModality.Touch));
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var coordinator = new NativeTextInputOverlayCoordinator(controller, overlayHost);
        var recognizer = new TouchScrollGestureRecognizer(controller, coordinator);

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.NotNull(root.Editor);
        Assert.False(overlayHost.IsVisible);

        // 1. Mobile tap on block 0 at mid-word X offset: suppressed during TouchDown, places caret & activates IME proxy on TouchUp!
        LayoutBox editorBody = FindNodeBox(arena, root.EditorId.Value, RichTextEditor.EditorBodyKey);
        float tapX = editorBody.X + 48f;
        float tapY = editorBody.Y + 18f;

        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, tapX, tapY, 1.00));
        Assert.False(overlayHost.IsVisible);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, tapX, tapY, 1.03));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        Assert.True(overlayHost.IsVisible);
        Assert.True(coordinator.IsImeProxy);
        Assert.True(overlayHost.CurrentIsImeProxy);
        Assert.True(overlayHost.CurrentSpec.IsMultiline);
        Assert.Equal("\u200BHelloWorld and Docs", overlayHost.CurrentText);
        Assert.Equal(0, doc.Selection.Focus.BlockIndex);
        Assert.True(doc.Selection.Focus.ByteOffset > 0);

        // Verify GPU <RichText> WYSIWYG nodes remain rendered (never suppressed in IME proxy mode).
        Assert.True(CountElementsOfKind(arena, ElementKind.RichText) >= 1);

        // 2. Move caret to byte 5 ("**Hello|World**") -> selection-only update syncs UTF-16 index 6 (1 sentinel + 5 chars).
        int pushesBeforeCaretMove = overlayHost.TextPushCount;
        doc.Selection = RichDocumentSelection.Collapsed(0, 5);
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(pushesBeforeCaretMove, overlayHost.TextPushCount);
        Assert.Equal(6, overlayHost.CurrentSelectionStartUtf16);
        Assert.Equal(0, overlayHost.CurrentSelectionLengthUtf16);

        // 3. Return (\n) inside "**Hello|World**" splits block via RichBlock.SplitAt, preserving Bold on "World" and Link on "Docs"!
        Assert.True(coordinator.HandleNativeTextChanged("\u200BHello\nWorld and Docs", 7, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(2, doc.BlockCount);
        Assert.Equal("Hello", doc.GetBlock(0).GetPlainText());
        Assert.Equal("World and Docs", doc.GetBlock(1).GetPlainText());
        Assert.True(doc.HasMark(RichInlineMarks.Bold, new RichDocumentSelection(new(0, 0), new(0, 5))));
        Assert.True(doc.HasMark(RichInlineMarks.Bold, new RichDocumentSelection(new(1, 0), new(1, 5))));
        Assert.Equal("https://ravia.dev", doc.GetCommonLinkUrl(new RichDocumentSelection(new(1, 10), new(1, 14))));
        Assert.Equal("\u200BWorld and Docs", overlayHost.CurrentText);
        Assert.Equal(1, overlayHost.CurrentSelectionStartUtf16);

        // 3b. Mobile touch tap switching between Block 0 and mid-word Block 1 updates doc.Selection & re-anchors IME proxy!
        LayoutBox block0Box = FindNodeBox(arena, root.EditorId.Value, RichTextEditor.GetBlockStableKey(0));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, block0Box.X + 12f, block0Box.Y + 6f, 2.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, block0Box.X + 12f, block0Box.Y + 6f, 2.02));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(0, doc.Selection.Focus.BlockIndex);
        Assert.Equal("\u200BHello", overlayHost.CurrentText);

        LayoutBox block1Box = FindNodeBox(arena, root.EditorId.Value, RichTextEditor.GetBlockStableKey(1));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 3, block1Box.X + 48f, block1Box.Y + 6f, 3.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 3, block1Box.X + 48f, block1Box.Y + 6f, 3.02));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(1, doc.Selection.Focus.BlockIndex);
        Assert.True(doc.Selection.Focus.ByteOffset > 0);
        Assert.Equal("\u200BWorld and Docs", overlayHost.CurrentText);

        // 4. Mid-word typing / autocorrect replacement inside block 1 preserves formatting spans without echoing back.
        int pushesBeforeTyping = overlayHost.TextPushCount;
        Assert.True(coordinator.HandleNativeTextChanged("\u200BWorlds and Docs", 7, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(pushesBeforeTyping, overlayHost.TextPushCount);
        Assert.Equal("Worlds and Docs", doc.GetBlock(1).GetPlainText());
        Assert.True(doc.HasMark(RichInlineMarks.Bold, new RichDocumentSelection(new(1, 0), new(1, 6))));
        Assert.Equal("https://ravia.dev", doc.GetCommonLinkUrl(new RichDocumentSelection(new(1, 11), new(1, 15))));

        // 5. Backspace at start of block 1 removes leading U+200B sentinel -> merges block 1 back into block 0!
        Assert.True(coordinator.HandleNativeTextChanged("Worlds and Docs", 0, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(1, doc.BlockCount);
        Assert.Equal("HelloWorlds and Docs", doc.GetBlock(0).GetPlainText());
        Assert.Equal("\u200BHelloWorlds and Docs", overlayHost.CurrentText);
        Assert.Equal(6, overlayHost.CurrentSelectionStartUtf16);

        // 6. Pre-sentinel insertion (native cursor scrubbed to index 0 ahead of U+200B and typed "X") splices cleanly without Backspace
        //    and places caret AFTER 'X' (byte 1 -> native UTF-16 index 2 after U+200B)!
        Assert.True(coordinator.HandleNativeTextChanged("X\u200BHelloWorlds and Docs", 1, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal("XHelloWorlds and Docs", doc.GetBlock(0).GetPlainText());
        Assert.Equal("\u200BXHelloWorlds and Docs", overlayHost.CurrentText);
        Assert.Equal(RichDocumentSelection.Collapsed(0, 1), doc.Selection);
        Assert.Equal(2, overlayHost.CurrentSelectionStartUtf16);

        // 7. Spacebar cursor scrubbing updates RichDocument.Selection and clamps pre-sentinel index 0 back to >= 1
        //    BOTH from offset > 1 AND when _lastSpec.SelectionStartUtf16 is already 1!
        Assert.True(coordinator.HandleNativeSelectionChanged(2, 5));
        Assert.Equal(new RichDocumentSelection(new(0, 1), new(0, 6)), doc.Selection);
        Assert.True(coordinator.HandleNativeSelectionChanged(0, 0));
        Assert.Equal(RichDocumentSelection.Collapsed(0, 0), doc.Selection);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(1, overlayHost.CurrentSelectionStartUtf16);

        int showCountAtOne = overlayHost.ShowOrUpdateCount;
        Assert.True(coordinator.HandleNativeSelectionChanged(0, 0));
        Assert.Equal(RichDocumentSelection.Collapsed(0, 0), doc.Selection);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(showCountAtOne + 1, overlayHost.ShowOrUpdateCount);
        Assert.Equal(1, overlayHost.CurrentSpec.SelectionStartUtf16);

        // 8. Select-All replacement overwriting U+200B replaces block payload rather than firing single-char Backspace.
        Assert.True(coordinator.HandleNativeTextChanged("Note ", 5, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal("Note ", doc.GetBlock(0).GetPlainText());
        Assert.Equal("\u200BNote ", overlayHost.CurrentText);

        // 9. Toolbar active typing marks apply to subsequent mobile IME typing, and "# " triggers Markdown Heading1 resync.
        root.Editor!.DispatchEvent(RichTextEditor.EventSlotToolbarItalic, new UiEvent(UiEventKind.Click, 0f, 0f));
        Assert.True(coordinator.HandleNativeTextChanged("\u200BNote italic", 11, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(doc.HasMark(RichInlineMarks.Italic, new RichDocumentSelection(new(0, 5), new(0, 11))));

        Assert.True(coordinator.HandleNativeTextChanged("\u200BNote italic\n", 12, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(2, doc.BlockCount);
        Assert.True(coordinator.HandleNativeTextChanged("\u200B# ", 3, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(RichBlockKind.Heading1, doc.GetBlock(1).Kind);
        Assert.Equal(string.Empty, doc.GetBlock(1).GetPlainText());
        Assert.Equal("\u200B", overlayHost.CurrentText);

        // 9b. Sentinel Backspace on Heading1 unwraps Heading1 -> Paragraph before merging; empty-block Select-All replacement inserts text.
        Assert.True(coordinator.HandleNativeTextChanged(string.Empty, 0, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(2, doc.BlockCount);
        Assert.Equal(RichBlockKind.Paragraph, doc.GetBlock(1).Kind);
        Assert.Equal("\u200B", overlayHost.CurrentText);

        Assert.True(coordinator.HandleNativeTextChanged("Seed", 4, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal("Seed", doc.GetBlock(1).GetPlainText());
        Assert.Equal("\u200BSeed", overlayHost.CurrentText);
        Assert.True(coordinator.HandleNativeTextChanged("\u200B", 1, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(string.Empty, doc.GetBlock(1).GetPlainText());

        // 10. SubmitOnEnter mode invokes OnSubmit on newline / native submit without splitting blocks.
        root.SubmitOnEnter = true;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.False(overlayHost.CurrentSpec.IsMultiline);
        Assert.True(coordinator.HandleNativeTextChanged("\u200BChat line\n", 10, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(2, doc.BlockCount);
        Assert.Equal("Chat line", doc.GetBlock(1).GetPlainText());
        Assert.Equal(1, root.SubmitCount);
        Assert.True(coordinator.HandleNativeSubmit());
        Assert.Equal(2, root.SubmitCount);
    }

    [Fact]
    public void RichTextEditor_MobileMultiBlockSelection_TouchSlopScrollCancelBlur_AndTwoPassDialogPopoverOcclusion()
    {
        // Part A & B: Multi-block selection proxy ("\u200B\uFFFC") + scroll-slop disambiguation on unfocused vs focused editor.
        RichDocument doc = RichDocument.FromMarkdown("Alpha\nBeta\nGamma");
        var root = new ScrollableDialogRichEditorRoot(doc);
        var scene = new ComponentScene<ScrollableDialogRichEditorRoot>(root, ThemePalettes.Light);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new GpuLayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 500f, 2f, initialModality: InputModality.Touch));
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var coordinator = new NativeTextInputOverlayCoordinator(controller, overlayHost);
        var recognizer = new TouchScrollGestureRecognizer(controller, coordinator);

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.NotNull(root.MainEditor);
        doc.Selection = RichDocumentSelection.Collapsed(2, 3);

        // 1. Touch Down on Block 0 of UNFOCUSED <RichTextEditor> inside outer <ScrollView>:
        //    PointerDown initially moves selection to Block 0, then dragging 36pt past 8pt touch slop fires PointerCancel,
        //    restoring selection back to (2, 3), blurring tentative focus, and NEVER opening the software keyboard!
        LayoutBox mainBody = FindNodeBox(arena, root.MainEditorId.Value, RichTextEditor.EditorBodyKey);
        float dragX = mainBody.X + 20f;
        float dragY = mainBody.Y + 14f;

        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 3, dragX, dragY, 1.00));
        Assert.Equal(0, doc.Selection.Focus.BlockIndex);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 3, dragX, dragY - 36f, 1.60));
        Assert.True(recognizer.IsDragging);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 3, dragX, dragY - 36f, 2.20));
        _ = controller.StepIfDirty();

        Assert.False(overlayHost.IsVisible);
        Assert.False(root.MainEditor!.IsEditingActiveBlock);
        Assert.Equal(0u, scene.Interaction.FocusedStableKey);
        Assert.Equal(RichDocumentSelection.Collapsed(2, 3), doc.Selection);

        // 1b. TouchEventKind.Cancel and recognizer.Reset() mid-touch over UNFOCUSED <RichTextEditor> must invoke
        //     HandlePointerCancel() BEFORE NotifyTouchPromotedToDragOrCancel() so _prePointerDownSelection restores!
        LayoutBox block0AfterScroll = FindNodeBox(arena, root.MainEditorId.Value, RichTextEditor.GetBlockStableKey(0));
        float cancelX = block0AfterScroll.X + 12f;
        float cancelY = block0AfterScroll.Y + 6f;

        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 31, cancelX, cancelY, 2.30));
        Assert.Equal(0, doc.Selection.Focus.BlockIndex);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Cancel, 31, cancelX, cancelY, 2.35));
        _ = controller.StepIfDirty();
        Assert.False(overlayHost.IsVisible);
        Assert.False(root.MainEditor.IsEditingActiveBlock);
        Assert.Equal(0u, scene.Interaction.FocusedStableKey);
        Assert.Equal(RichDocumentSelection.Collapsed(2, 3), doc.Selection);

        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 32, cancelX, cancelY, 2.50));
        Assert.Equal(0, doc.Selection.Focus.BlockIndex);
        recognizer.Reset();
        _ = controller.StepIfDirty();
        Assert.False(overlayHost.IsVisible);
        Assert.False(root.MainEditor.IsEditingActiveBlock);
        Assert.Equal(0u, scene.Interaction.FocusedStableKey);
        Assert.Equal(RichDocumentSelection.Collapsed(2, 3), doc.Selection);

        // 2. Clean tap focuses <RichTextEditor>; scrolling AFTER it is already focused keeps editing focus active,
        //    and rejected stale native blur for a non-focused key does NOT clear IsEditingActiveBlock.
        mainBody = FindNodeBox(arena, root.MainEditorId.Value, RichTextEditor.EditorBodyKey);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 4, mainBody.X + 20f, mainBody.Y + 14f, 3.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 4, mainBody.X + 20f, mainBody.Y + 14f, 3.02));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.IsVisible);
        Assert.True(root.MainEditor.IsEditingActiveBlock);

        // Focus has already moved or target key mismatches -> stale blur returns false and preserves _editorFocused.
        Assert.False(controller.HandleNativeOverlayBlur(root.MainEditorId.Value, RichTextEditor.LinkInputKey));
        Assert.True(root.MainEditor.IsEditingActiveBlock);

        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 5, mainBody.X + 20f, mainBody.Y + 14f, 4.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 5, mainBody.X + 20f, mainBody.Y - 24f, 4.60));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 5, mainBody.X + 20f, mainBody.Y - 24f, 5.20));
        _ = controller.StepIfDirty();
        Assert.True(root.MainEditor.IsEditingActiveBlock);

        // 3. Multi-block selection exposes "\u200B\uFFFC" (UTF-16 selection [1, 1]) and replaces/merges cleanly without leaking U+FFFC.
        doc.Selection = new RichDocumentSelection(new RichDocumentPosition(0, 2), new RichDocumentPosition(2, 3));
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal("\u200B\uFFFC", overlayHost.CurrentText);
        Assert.Equal(1, overlayHost.CurrentSelectionStartUtf16);
        Assert.Equal(1, overlayHost.CurrentSelectionLengthUtf16);

        Assert.True(coordinator.HandleNativeTextChanged("\u200BZ", 2, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(1, doc.BlockCount);
        Assert.Equal("AlZma", doc.GetBlock(0).GetPlainText());
        Assert.DoesNotContain('\uFFFC', doc.ToPlainText());
        Assert.Equal("\u200BAlZma", overlayHost.CurrentText);

        // Multi-block Backspace ("\u200B") also merges without leaking sentinel characters.
        _ = doc.InsertUtf8("\nSecond"u8, null, RichDocumentSelection.Collapsed(0, 5));
        doc.Selection = new RichDocumentSelection(new RichDocumentPosition(0, 2), new RichDocumentPosition(1, 3));
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal("\u200B\uFFFC", overlayHost.CurrentText);
        Assert.True(coordinator.HandleNativeTextChanged("\u200B", 1, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(1, doc.BlockCount);
        Assert.Equal("Alond", doc.GetBlock(0).GetPlainText());

        // Part C: Two-pass OverlayPortal occlusion — <RichTextEditor> inside modal Dialog stays active until covered by higher-z Popover.
        root.ShowModalDialog = true;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.NotNull(root.ModalEditor);

        // Base-tree editor is now occluded by the modal Dialog!
        Assert.False(overlayHost.IsVisible);

        // Tap <RichTextEditor> inside the modal Dialog -> two-pass OverlayPortal traversal resolves it as visible!
        LayoutBox modalBody = FindNodeBox(arena, root.ModalEditorId.Value, RichTextEditor.EditorBodyKey);
        Click(controller, modalBody.X + 24f, modalBody.Y + 16f);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.IsVisible);
        Assert.True(overlayHost.CurrentIsImeProxy);

        // Open higher-z Popover above the modal Dialog -> occludes modal editor cleanly.
        root.ShowHigherPopover = true;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.False(overlayHost.IsVisible);

        // Dismiss higher-z Popover -> modal editor IME proxy reappears!
        root.ShowHigherPopover = false;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.IsVisible);
    }

    [Fact]
    public void RichTextEditor_MobileKeyboardBottomInset_ScrollsCaretAboveVirtualKeyboardWithoutDoubleCountingPbKeyboard()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < 28; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            sb.Append("Paragraph line ").Append(i);
        }

        // Case A: Full-height editor WITHOUT ancestor pb-keyboard -> KeyboardBottom scrolls active block above occluded keyboard!
        RichDocument docA = RichDocument.FromMarkdown(sb.ToString());
        var rootA = new KeyboardInsetRichEditorRoot(docA, applyAncestorKeyboardPadding: false);
        var sceneA = new ComponentScene<KeyboardInsetRichEditorRoot>(rootA, ThemePalettes.Dark);
        using var arenaA = new FrameArena();
        using var gpuA = new RaviaGpuContext();
        var rendererA = new GpuLayoutRenderer(gpuA);
        var controllerA = new FrameLoopController(sceneA, arenaA, rendererA, ViewportMetrics.FromLogical(400f, 600f, 2f, initialModality: InputModality.Touch));
        using var overlayHostA = new InMemoryTextInputOverlayHost();
        using var coordinatorA = new NativeTextInputOverlayCoordinator(controllerA, overlayHostA);

        Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
        LayoutBox bodyA = FindNodeBox(arenaA, rootA.EditorId.Value, RichTextEditor.EditorBodyKey);
        Click(controllerA, bodyA.X + 20f, bodyA.Y + 20f);
        docA.Selection = RichDocumentSelection.Collapsed(15, 5);
        rootA.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
        _ = controllerA.StepIfDirty();

        Assert.True(sceneA.Host.ScrollStates.TryGetMetrics(
            rootA.EditorId,
            RichTextEditor.EditorScrollKey,
            out _,
            out float scrollBeforeKeyboard,
            out _,
            out _,
            out _,
            out _));

        // Raise 320pt virtual keyboard (visible bottom ceiling is 600 - 320 = 280pt) and settle across 2 frames.
        _ = controllerA.HandleSafeAreaChanged(new SafeAreaInsets(Top: 44f, Bottom: 34f, KeyboardBottom: 320f));
        _ = controllerA.StepIfDirty();
        _ = controllerA.StepIfDirty();

        Assert.True(sceneA.Host.ScrollStates.TryGetMetrics(
            rootA.EditorId,
            RichTextEditor.EditorScrollKey,
            out _,
            out float scrollAfterKeyboard,
            out _,
            out _,
            out _,
            out _));
        Assert.True(scrollAfterKeyboard > scrollBeforeKeyboard + 40f);
        Assert.True(overlayHostA.IsVisible);
        Assert.True(overlayHostA.CurrentSpec.Y + overlayHostA.CurrentSpec.Height <= 285f);

        // Case B: Editor inside an ancestor container that ALREADY applies KeyboardBottom padding (pb-keyboard) -> 0 double-counted spacer!
        RichDocument docB = RichDocument.FromMarkdown("Short line 1\nShort line 2");
        var rootB = new KeyboardInsetRichEditorRoot(docB, applyAncestorKeyboardPadding: true);
        var sceneB = new ComponentScene<KeyboardInsetRichEditorRoot>(rootB, ThemePalettes.Dark);
        using var arenaB = new FrameArena();
        var rendererB = new GpuLayoutRenderer(gpuA);
        var controllerB = new FrameLoopController(
            sceneB,
            arenaB,
            rendererB,
            ViewportMetrics.FromLogical(400f, 600f, 2f, new SafeAreaInsets(Top: 44f, Bottom: 34f, KeyboardBottom: 300f), InputModality.Touch));

        Assert.Equal(FrameStepKind.FullRender, controllerB.StepIfDirty().Kind);
        _ = controllerB.StepIfDirty();
        Assert.True(sceneB.Host.ScrollStates.TryGetMetrics(
            rootB.EditorId,
            RichTextEditor.EditorScrollKey,
            out _,
            out _,
            out _,
            out float viewportHB,
            out _,
            out float contentHB));
        // Without a 300px double-counted spacer, contentH equals viewportH (zero artificial scroll overflow).
        Assert.True(contentHB <= viewportHB + 2f);

        // Case C: Bottom-anchored (justify-end chat bar) auto-height MaxHeight (max-h-96 / 384px, Height == Auto, FlexGrow == 0)
        //         editor with KeyboardBottom = 300f on an 800px viewport:
        //         1) Short non-overflowing content (Y ~ 700 > visibleBottomLimit = 500) must NOT emit an internal spacer
        //            that inflates box height and shifts Y upward into period-2 oscillation; must settle to 0% idle CPU
        //            (HasDirtyComponents == false, StepIfDirty() == Idle) within <= 4 frames.
        RichDocument docCShort = RichDocument.FromMarkdown("Short chat reply\nSecond line");
        var rootCShort = new KeyboardInsetRichEditorRoot(
            docCShort,
            applyAncestorKeyboardPadding: false,
            useAutoMaxHeight: true,
            bottomAnchored: true,
            viewportHeight: 800f);
        var sceneCShort = new ComponentScene<KeyboardInsetRichEditorRoot>(rootCShort, ThemePalettes.Dark);
        using var arenaCShort = new FrameArena();
        var rendererCShort = new GpuLayoutRenderer(gpuA);
        var controllerCShort = new FrameLoopController(
            sceneCShort,
            arenaCShort,
            rendererCShort,
            ViewportMetrics.FromLogical(400f, 800f, 2f, initialModality: InputModality.Touch));

        Assert.Equal(FrameStepKind.FullRender, controllerCShort.StepIfDirty().Kind);
        LayoutBox bodyCShort = FindNodeBox(arenaCShort, rootCShort.EditorId.Value, RichTextEditor.EditorBodyKey);
        Assert.True(bodyCShort.Y > 650f);
        Click(controllerCShort, bodyCShort.X + 20f, bodyCShort.Y + 12f);
        _ = controllerCShort.StepIfDirty();

        _ = controllerCShort.HandleSafeAreaChanged(new SafeAreaInsets(KeyboardBottom: 300f));
        int shortFrames = 0;
        while (shortFrames < 4 && controllerCShort.StepIfDirty().Kind != FrameStepKind.Idle)
        {
            shortFrames++;
        }

        Assert.False(sceneCShort.Host.HasDirtyComponents);
        Assert.Equal(FrameStepKind.Idle, controllerCShort.StepIfDirty().Kind);
        Assert.True(sceneCShort.Host.ScrollStates.TryGetMetrics(
            rootCShort.EditorId,
            RichTextEditor.EditorScrollKey,
            out _,
            out _,
            out _,
            out float shortVpH,
            out _,
            out float shortContentH));
        Assert.True(shortContentH <= shortVpH + 2f);

        //         2) Overflowing content (>= 24 lines, clamped at MaxHeight = 384px) in the same bottom-anchored justify-end
        //            layout emits the occluded keyboard spacer, subtracts spacer + GapRow (6f) with 0 residual, and settles
        //            to HasDirtyComponents == false (0% idle CPU) within <= 4 frames.
        var maxHText = new StringBuilder();
        for (int i = 0; i < 24; i++)
        {
            if (i > 0)
            {
                maxHText.Append('\n');
            }

            maxHText.Append("Auto max-h line ").Append(i);
        }

        RichDocument docC = RichDocument.FromMarkdown(maxHText.ToString());
        var rootC = new KeyboardInsetRichEditorRoot(
            docC,
            applyAncestorKeyboardPadding: false,
            useAutoMaxHeight: true,
            bottomAnchored: true,
            viewportHeight: 800f);
        var sceneC = new ComponentScene<KeyboardInsetRichEditorRoot>(rootC, ThemePalettes.Dark);
        using var arenaC = new FrameArena();
        var rendererC = new GpuLayoutRenderer(gpuA);
        var controllerC = new FrameLoopController(
            sceneC,
            arenaC,
            rendererC,
            ViewportMetrics.FromLogical(400f, 800f, 2f, initialModality: InputModality.Touch));

        Assert.Equal(FrameStepKind.FullRender, controllerC.StepIfDirty().Kind);
        LayoutBox bodyC = FindNodeBox(arenaC, rootC.EditorId.Value, RichTextEditor.EditorBodyKey);
        Click(controllerC, bodyC.X + 20f, bodyC.Y + 16f);
        _ = controllerC.StepIfDirty();

        _ = controllerC.HandleSafeAreaChanged(new SafeAreaInsets(KeyboardBottom: 300f));
        int tallFrames = 0;
        while (tallFrames < 4 && controllerC.StepIfDirty().Kind != FrameStepKind.Idle)
        {
            tallFrames++;
        }

        Assert.False(sceneC.Host.HasDirtyComponents);
        Assert.Equal(FrameStepKind.Idle, controllerC.StepIfDirty().Kind);
        Assert.True(sceneC.Host.ScrollStates.TryGetMetrics(
            rootC.EditorId,
            RichTextEditor.EditorScrollKey,
            out _,
            out _,
            out _,
            out float settledVpC,
            out _,
            out float settledContentC));
        Assert.True(settledContentC > settledVpC + 250f);

        for (int f = 0; f < 3; f++)
        {
            rootC.ForceDirty();
            _ = controllerC.StepIfDirty();
            Assert.True(sceneC.Host.ScrollStates.TryGetMetrics(
                rootC.EditorId,
                RichTextEditor.EditorScrollKey,
                out _,
                out _,
                out _,
                out float nextVpC,
                out _,
                out float nextContentC));
            Assert.InRange(MathF.Abs(nextVpC - settledVpC), 0f, 0.5f);
            Assert.InRange(MathF.Abs(nextContentC - settledContentC), 0f, 0.5f);
        }

        //         3) Shrinking the overflowing document back below MaxHeight while KeyboardBottom stays open drops the stale
        //            spacer back to 0 and converges to HasDirtyComponents == false within <= 4 frames.
        int lastBlk = docC.BlockCount - 1;
        _ = docC.DeleteRange(new RichDocumentSelection(
            new RichDocumentPosition(0, 5),
            new RichDocumentPosition(lastBlk, docC.GetBlock(lastBlk).LengthBytes)));
        int shrinkFrames = 0;
        while (shrinkFrames < 4 && controllerC.StepIfDirty().Kind != FrameStepKind.Idle)
        {
            shrinkFrames++;
        }

        Assert.False(sceneC.Host.HasDirtyComponents);
        Assert.Equal(FrameStepKind.Idle, controllerC.StepIfDirty().Kind);
        Assert.True(sceneC.Host.ScrollStates.TryGetMetrics(
            rootC.EditorId,
            RichTextEditor.EditorScrollKey,
            out _,
            out _,
            out _,
            out float shrunkVpC,
            out _,
            out float shrunkContentC));
        Assert.True(shrunkContentC <= shrunkVpC + 2f);

        // Guard visibleBottomLimit <= 0f (KeyboardBottom >= ViewportHeight) emits 0 negative/runaway spacer.
        _ = controllerC.HandleSafeAreaChanged(new SafeAreaInsets(KeyboardBottom: 840f));
        _ = controllerC.StepIfDirty();
    }

    [Fact]
    public async Task AndroidNotifications_ChannelSelectionIdHashingAndApi33PermissionStateMachine_AreDeterministic()
    {
        // 1. Channel selection & deterministic non-negative FNV-1a numeric ID paired with exact string tag.
        Assert.Equal("ravia_default", MobileBridgeMapping.SelectAndroidNotificationChannelId(playSound: true));
        Assert.Equal("ravia_silent", MobileBridgeMapping.SelectAndroidNotificationChannelId(playSound: false));
        Assert.Equal("android.permission.POST_NOTIFICATIONS", MobileBridgeMapping.AndroidPostNotificationsPermission);

        int idA1 = MobileBridgeMapping.ComputeAndroidNotificationNumericId("build-done-42");
        int idA2 = MobileBridgeMapping.ComputeAndroidNotificationNumericId("build-done-42");
        int idB = MobileBridgeMapping.ComputeAndroidNotificationNumericId("build-done-43");
        Assert.True(idA1 >= 0);
        Assert.Equal(idA1, idA2);
        Assert.NotEqual(idA1, idB);
        Assert.Throws<ArgumentException>(() => MobileBridgeMapping.ComputeAndroidNotificationNumericId("   "));

        // 2. Pre-API-33 vs API 33+ POST_NOTIFICATIONS permission evaluation matrix.
        Assert.Equal(
            NotificationPermissionStatus.Granted,
            MobileBridgeMapping.EvaluateAndroidNotificationPermission(sdkInt: 31, notificationsEnabledInSettings: true, postNotificationsRuntimeGranted: false));
        Assert.Equal(
            NotificationPermissionStatus.Denied,
            MobileBridgeMapping.EvaluateAndroidNotificationPermission(sdkInt: 31, notificationsEnabledInSettings: false, postNotificationsRuntimeGranted: true));
        Assert.Equal(
            NotificationPermissionStatus.Granted,
            MobileBridgeMapping.EvaluateAndroidNotificationPermission(sdkInt: 33, notificationsEnabledInSettings: true, postNotificationsRuntimeGranted: true));
        Assert.Equal(
            NotificationPermissionStatus.Denied,
            MobileBridgeMapping.EvaluateAndroidNotificationPermission(sdkInt: 33, notificationsEnabledInSettings: false, postNotificationsRuntimeGranted: true));
        Assert.Equal(
            NotificationPermissionStatus.Denied,
            MobileBridgeMapping.EvaluateAndroidNotificationPermission(sdkInt: 33, notificationsEnabledInSettings: true, postNotificationsRuntimeGranted: false, hasActivityForPrompt: true));
        Assert.Equal(
            NotificationPermissionStatus.NotDetermined,
            MobileBridgeMapping.EvaluateAndroidNotificationPermission(sdkInt: 33, notificationsEnabledInSettings: true, postNotificationsRuntimeGranted: false, hasActivityForPrompt: false));

        // 3. Default IAndroidPlatformLifecycleSource fallback + AndroidActivityRequestCoordinator permission round-trip & cancellation.
        IAndroidPlatformLifecycleSource fallbackLifecycle = new MinimalAndroidLifecycleSource();
        AndroidRawPermissionResult fallbackResult = await fallbackLifecycle.RequestPermissionsAsync([MobileBridgeMapping.AndroidPostNotificationsPermission]);
        Assert.True(fallbackResult.IsCancelled);
        Assert.False(fallbackResult.AllGranted);

        using var reqCoordinator = new AndroidActivityRequestCoordinator();
        int observedRequestCode = -1;
        Task<AndroidRawPermissionResult> grantedTask = reqCoordinator.RequestPermissionsAsync(
            code => observedRequestCode = code,
            CancellationToken.None);
        Assert.InRange(observedRequestCode, AndroidActivityRequestCoordinator.MinRequestCode, AndroidActivityRequestCoordinator.MaxRequestCode);
        Assert.True(reqCoordinator.TryCompletePermissionResult(
            observedRequestCode,
            [MobileBridgeMapping.AndroidPostNotificationsPermission],
            [0]));
        AndroidRawPermissionResult granted = await grantedTask;
        Assert.False(granted.IsCancelled);
        Assert.True(granted.AllGranted);

        using var cts = new CancellationTokenSource();
        int cancelledCode = -1;
        Task<AndroidRawPermissionResult> cancelledTask = reqCoordinator.RequestPermissionsAsync(
            code => cancelledCode = code,
            cts.Token);
        cts.Cancel();
        AndroidRawPermissionResult cancelled = await cancelledTask;
        Assert.True(cancelled.IsCancelled);
        Assert.False(cancelled.AllGranted);
    }

    [Fact]
    public async Task MacOsHaptics_MapsAllFeedbackKinds_RespectsHostGuards_AndShowcaseLayoutPassesVisualLinter()
    {
        // 1. Verify all 7 HapticFeedbackKind -> AppKit NSHapticFeedbackPattern mappings.
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternAlignment, MacOsHaptics.MapPattern(HapticFeedbackKind.Selection));
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternAlignment, MacOsHaptics.MapPattern(HapticFeedbackKind.ImpactLight));
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternGeneric, MacOsHaptics.MapPattern(HapticFeedbackKind.ImpactMedium));
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternLevelChange, MacOsHaptics.MapPattern(HapticFeedbackKind.ImpactHeavy));
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternGeneric, MacOsHaptics.MapPattern(HapticFeedbackKind.Success));
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternLevelChange, MacOsHaptics.MapPattern(HapticFeedbackKind.Warning));
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternLevelChange, MacOsHaptics.MapPattern(HapticFeedbackKind.Error));

        // 2. Host handle & main-thread guards + performerOverride dispatch.
        int calls = 0;
        nint lastPattern = -1;
        nuint lastTime = 99;
        bool CapturePerformer(nint pattern, nuint perfTime)
        {
            calls++;
            lastPattern = pattern;
            lastTime = perfTime;
            return true;
        }

        var zeroHandleHaptics = new MacOsHaptics(new TestBridgeHostContext(appHandle: 0, isMainThread: true), CapturePerformer);
        Assert.False(zeroHandleHaptics.IsSupported);
        Assert.False(zeroHandleHaptics.Trigger(HapticFeedbackKind.Selection));
        Assert.Equal(0, calls);

        var bgThreadHaptics = new MacOsHaptics(new TestBridgeHostContext(appHandle: 1, isMainThread: false), CapturePerformer);
        Assert.True(bgThreadHaptics.IsSupported);
        Assert.False(bgThreadHaptics.Trigger(HapticFeedbackKind.Selection));
        Assert.Equal(0, calls);

        var activeHaptics = new MacOsHaptics(new TestBridgeHostContext(appHandle: 1, isMainThread: true), CapturePerformer);
        Assert.True(activeHaptics.IsSupported);
        Assert.True(activeHaptics.Trigger(HapticFeedbackKind.ImpactHeavy));
        Assert.Equal(1, calls);
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternLevelChange, lastPattern);
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPerformanceTimeDefault, lastTime);

        // 3. MacOsBridge.CreateDefault wires MacOsHaptics into IRaviaBridge.Haptics.
        IRaviaBridge zeroBridge = MacOsBridge.CreateDefault(new TestBridgeHostContext(appHandle: 0, isMainThread: true));
        try
        {
            Assert.False(zeroBridge.Haptics.IsSupported);
            Assert.False(zeroBridge.Haptics.Trigger(HapticFeedbackKind.Success));
        }
        finally
        {
            (zeroBridge as IDisposable)?.Dispose();
        }

        if (OperatingSystem.IsMacOS())
        {
            IRaviaBridge macBridge = MacOsBridge.CreateDefault(new TestBridgeHostContext(appHandle: 1, isMainThread: true));
            try
            {
                Assert.True(macBridge.Haptics.IsSupported);
            }
            finally
            {
                (macBridge as IDisposable)?.Dispose();
            }
        }

        // 4. VisualLinter + interactive verification of a mobile showcase combining Haptics, Notifications, <TextArea>, and lazy <RichTextEditor>.
        var fakeBridge = new InMemoryRaviaBridge();
        var showcase = new MobileD1ShowcaseVerificationView();
        using RaviaTestHost<MobileD1ShowcaseVerificationView> host = RaviaTestHost.Create(
            showcase,
            new RaviaTestHostOptions
            {
                LogicalWidth = 430f,
                LogicalHeight = 844f,
                DpiScale = 2f,
                InputModality = InputModality.Touch,
                Bridge = fakeBridge,
            });

        host.AssertNoVisualIssues();
        Assert.Null(showcase.LazyRichNotes);

        await showcase.TriggerHapticsAndNotificationAsync();
        _ = host.Pump();
        Assert.Equal(3, fakeBridge.Haptics.TriggerCount);
        Assert.Equal(HapticFeedbackKind.Success, fakeBridge.Haptics.LastTriggered);
        Assert.Single(fakeBridge.Notifications.Delivered);
        Assert.Equal("Ravia UI Showcase", fakeBridge.Notifications.Delivered[0].Title);

        showcase.ToggleRichNotes();
        _ = host.Pump();
        Assert.NotNull(showcase.LazyRichNotes);
        host.AssertNoVisualIssues();
        uint richScrollHint = ElementNode.NoneIndex;
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(
            showcase.RichEditorId,
            RichTextEditor.EditorScrollKey,
            ref richScrollHint,
            out LayoutBox showcaseScrollBox));
        Assert.True(showcaseScrollBox.Height >= 150f);
    }

    [Fact]
    public void ZeroGcGate_MobileMultilineTextArea_RichTextEditorSteadyStateImeSync_AndMacOsHaptics_AllocateZeroBytes()
    {
        // 1. Steady-state focused <RichTextEditor> render + OnAfterRender + NativeTextInputOverlayCoordinator.Sync() == 0 B GC.
        RichDocument richDoc = RichDocument.FromMarkdown("**Zero-GC** mobile *IME* steady-state sync");
        var richRoot = new MobileRichEditorRoot(richDoc);
        var richScene = new ComponentScene<MobileRichEditorRoot>(richRoot, ThemePalettes.Dark);
        using var richArena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new GpuLayoutRenderer(gpu);
        var richController = new FrameLoopController(richScene, richArena, renderer, ViewportMetrics.FromLogical(420f, 640f, 2f, initialModality: InputModality.Touch));
        using var richOverlayHost = new InMemoryTextInputOverlayHost();
        using var richCoordinator = new NativeTextInputOverlayCoordinator(richController, richOverlayHost);

        _ = richController.StepIfDirty();
        LayoutBox editorBodyBox = FindNodeBox(richArena, richRoot.EditorId.Value, RichTextEditor.EditorBodyKey);
        Click(richController, editorBodyBox.X + 20f, editorBodyBox.Y + 16f);
        for (int i = 0; i < 5; i++)
        {
            richRoot.ForceDirty();
            _ = richController.StepIfDirty();
            richCoordinator.Sync();
        }

        Assert.True(richOverlayHost.IsVisible);
        Assert.True(richCoordinator.IsImeProxy);

        long richBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            richRoot.ForceDirty();
            _ = richController.StepIfDirty();
            richCoordinator.Sync();
        }

        long richDelta = GC.GetAllocatedBytesForCurrentThread() - richBefore;
        Assert.Equal(0L, richDelta);

        // 2. Steady-state focused multi-line <TextArea> render + Sync() + UTF-8 HandleNativeTextChanged == 0 B GC.
        var areaRoot = new ZeroGcMultilineTextAreaComponent();
        var areaScene = new ComponentScene<ZeroGcMultilineTextAreaComponent>(areaRoot, ThemePalettes.Dark);
        using var areaArena = new FrameArena();
        var areaController = new FrameLoopController(areaScene, areaArena, renderer, ViewportMetrics.FromLogical(400f, 400f, 2f));
        using var areaOverlayHost = new InMemoryTextInputOverlayHost();
        using var areaCoordinator = new NativeTextInputOverlayCoordinator(areaController, areaOverlayHost);

        _ = areaController.StepIfDirty();
        Click(areaController, 80f, 40f);
        for (int i = 0; i < 5; i++)
        {
            _ = areaCoordinator.HandleNativeTextChanged((i & 1) == 0 ? "Alpha\nBeta"u8 : "Alpha\nGamma"u8, 10, 0);
            _ = areaController.StepIfDirty();
            areaCoordinator.Sync();
        }

        Assert.True(areaOverlayHost.IsVisible);
        Assert.True(areaOverlayHost.CurrentSpec.IsMultiline);

        long areaBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            _ = areaCoordinator.HandleNativeTextChanged((i & 1) == 0 ? "Alpha\nBeta"u8 : "Alpha\nGamma"u8, 10, 0);
            _ = areaController.StepIfDirty();
            areaCoordinator.Sync();
        }

        long areaDelta = GC.GetAllocatedBytesForCurrentThread() - areaBefore;
        Assert.Equal(0L, areaDelta);

        // 3. Zero-GC MacOsHaptics.Trigger hot path == 0 B GC.
        var haptics = new MacOsHaptics(
            new TestBridgeHostContext(appHandle: 1, isMainThread: true),
            static (pattern, perfTime) => pattern >= 0 && perfTime == 0);
        for (int i = 0; i < 5; i++)
        {
            _ = haptics.Trigger(HapticFeedbackKind.Selection);
        }

        long hapticsBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++)
        {
            _ = haptics.Trigger(HapticFeedbackKind.Selection);
            _ = haptics.Trigger(HapticFeedbackKind.ImpactLight);
            _ = haptics.Trigger(HapticFeedbackKind.Success);
        }

        long hapticsDelta = GC.GetAllocatedBytesForCurrentThread() - hapticsBefore;
        Assert.Equal(0L, hapticsDelta);
    }

    private static void Click(FrameLoopController controller, float x, float y)
    {
        var down = new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary);
        var up = new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary);
        _ = controller.HandlePointerEvent(in down);
        _ = controller.HandlePointerEvent(in up);
    }

    private static LayoutBox FindNodeBox(FrameArena arena, uint componentId, uint stableKey)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == componentId && nodes[i].StableKey == stableKey)
            {
                return boxes[i];
            }
        }

        throw new InvalidOperationException($"Node ({componentId}, 0x{stableKey:X}) not found in FrameArena.");
    }

    private static int CountElementsOfKind(FrameArena arena, ElementKind kind)
    {
        int count = 0;
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == kind)
            {
                count++;
            }
        }

        return count;
    }

    private sealed class MultilineAndSingleLineComponent : RaviaComponent
    {
        public string SubjectValue { get; private set; } = "Subject";
        public string NotesValue { get; private set; } = string.Empty;

        public void ForceDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(
                Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(600f), Padding = Edges.All(8f), GapRow = 12f },
                selfId.Value,
                1u);

            b.TextInput(
                Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(40f), Padding = Edges.All(8f), BorderWidth = 1f },
                value: SubjectValue,
                hasControlledValue: true,
                placeholderUtf8: "Single-line subject..."u8,
                componentId: selfId.Value,
                stableKey: 10u,
                eventSlotId: 1);

            _ = b.TextArea(
                Style.Default with { Width = Dimension.Px(320f), Padding = Edges.All(8f), BorderWidth = 1f },
                value: NotesValue,
                hasControlledValue: true,
                placeholderUtf8: "Write multi-line notes..."u8,
                rows: 4,
                componentId: selfId.Value,
                stableKey: 20u,
                eventSlotId: 2);

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Input)
            {
                SubjectValue = GetInputText(in e);
                StateHasChanged();
            }
            else if (slotId == 2 && e.Kind == UiEventKind.Input)
            {
                NotesValue = GetInputText(in e);
                StateHasChanged();
            }
        }
    }

    private sealed class ZeroGcMultilineTextAreaComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(400f), Padding = Edges.All(12f) }, selfId.Value, 1u);
            _ = b.TextArea(
                Style.Default with { Width = Dimension.Px(320f), Padding = Edges.All(8f), BorderWidth = 1f },
                placeholderUtf8: "Zero-GC multiline..."u8,
                rows: 4,
                componentId: selfId.Value,
                stableKey: 10u,
                eventSlotId: 1);
            b.CloseCol();
        }
    }

    private sealed class MobileRichEditorRoot(RichDocument document) : RaviaComponent
    {
        public bool SubmitOnEnter { get; set; }
        public RichTextEditor? Editor { get; private set; }
        public ComponentId EditorId { get; private set; }
        public int SubmitCount { get; private set; }

        public void ForceDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(12f),
            };
            _ = b.OpenCol(in rootStyle, selfId.Value, 1u);
            if (!b.TryGetChild(selfId, 2u, 0u, out RichTextEditor? editor, out ComponentId editorId))
            {
                editor = new RichTextEditor
                {
                    Document = document,
                    Placeholder = "Tap to compose...",
                    OnSubmit = new RaviaCallback(this, static owner => ((MobileRichEditorRoot)owner).SubmitCount++),
                };
                editorId = b.MountChild(selfId, 2u, 0u, editor);
            }

            editor.SubmitOnEnter = SubmitOnEnter;
            Editor = editor;
            EditorId = editorId;
            b.RenderChild(editor, editorId, paramsChanged: false, forceRender: true);
            b.CloseCol();
        }
    }

    private sealed class ScrollableDialogRichEditorRoot(RichDocument mainDocument) : RaviaComponent
    {
        private readonly RichDocument _modalDocument = RichDocument.FromPlainText("Modal rich note");

        public bool ShowModalDialog { get; set; }
        public bool ShowHigherPopover { get; set; }
        public RichTextEditor? MainEditor { get; private set; }
        public ComponentId MainEditorId { get; private set; }
        public RichTextEditor? ModalEditor { get; private set; }
        public ComponentId ModalEditorId { get; private set; }

        public void ForceDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(500f) }, selfId.Value, 1u);
            _ = b.OpenScrollView(
                Style.Default with
                {
                    Direction = FlexDirection.Column,
                    Width = Dimension.Px(400f),
                    Height = Dimension.Px(500f),
                    Padding = Edges.All(12f),
                    GapRow = 16f,
                },
                ScrollDirection.Vertical,
                showScrollbar: true,
                componentId: selfId.Value,
                stableKey: 10u);

            if (!b.TryGetChild(selfId, 20u, 0u, out RichTextEditor? mainEditor, out ComponentId mainEditorId))
            {
                mainEditor = new RichTextEditor
                {
                    Document = mainDocument,
                    Style = StyleOverride.Empty
                        .WithWidth(Dimension.Percent(100f))
                        .WithMinHeight(Dimension.Px(220f)),
                };
                mainEditorId = b.MountChild(selfId, 20u, 0u, mainEditor);
            }

            MainEditor = mainEditor;
            MainEditorId = mainEditorId;
            b.RenderChild(mainEditor, mainEditorId, paramsChanged: false, forceRender: true);

            // Tall spacer so the outer ScrollView has scrollable overflow range for touch-slop drag promotion.
            b.Box(Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(700f) }, selfId.Value, 30u);
            b.CloseScrollView();

            if (ShowModalDialog)
            {
                b.OpenOverlay(
                    Style.Default with
                    {
                        Position = PositionMode.Absolute,
                        Width = Dimension.Px(340f),
                        Height = Dimension.Px(260f),
                        Padding = Edges.All(12f),
                        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    },
                    placement: OverlayPlacement.ViewportCenter,
                    offsetPx: 0,
                    dismissOnOutsideClick: false,
                    trapFocus: false,
                    occludesPointer: true,
                    componentId: selfId.Value,
                    stableKey: 100u);

                if (!b.TryGetChild(selfId, 101u, 0u, out RichTextEditor? modalEditor, out ComponentId modalEditorId))
                {
                    modalEditor = new RichTextEditor
                    {
                        Document = _modalDocument,
                        Style = StyleOverride.Empty
                            .WithWidth(Dimension.Percent(100f))
                            .WithHeight(Dimension.Px(200f)),
                    };
                    modalEditorId = b.MountChild(selfId, 101u, 0u, modalEditor);
                }

                ModalEditor = modalEditor;
                ModalEditorId = modalEditorId;
                b.RenderChild(modalEditor, modalEditorId, paramsChanged: false, forceRender: true);

                if (ShowHigherPopover)
                {
                    b.OpenOverlay(
                        Style.Default with
                        {
                            Position = PositionMode.Absolute,
                            Width = Dimension.Px(360f),
                            Height = Dimension.Px(300f),
                            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                        },
                        placement: OverlayPlacement.ViewportCenter,
                        offsetPx: 0,
                        dismissOnOutsideClick: false,
                        trapFocus: false,
                        occludesPointer: true,
                        componentId: selfId.Value,
                        stableKey: 110u);
                    b.Text(Style.Default, "Occluding Popover"u8, selfId.Value, 111u);
                    b.CloseOverlay();
                }

                b.CloseOverlay();
            }

            b.CloseCol();
        }
    }

    private sealed class KeyboardInsetRichEditorRoot(
        RichDocument document,
        bool applyAncestorKeyboardPadding,
        bool useAutoMaxHeight = false,
        bool bottomAnchored = false,
        float viewportHeight = 600f) : RaviaComponent
    {
        public ComponentId EditorId { get; private set; }

        public void ForceDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            float bottomPad = applyAncestorKeyboardPadding ? b.SafeAreaInsets.EffectiveBottom : 0f;
            Style rootStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                JustifyContent = bottomAnchored ? JustifyContent.FlexEnd : JustifyContent.FlexStart,
                Width = Dimension.Px(400f),
                Height = Dimension.Px(viewportHeight),
                Padding = new Edges(0f, 0f, bottomPad, 0f),
            };
            _ = b.OpenCol(in rootStyle, selfId.Value, 1u);
            if (!b.TryGetChild(selfId, 2u, 0u, out RichTextEditor? editor, out ComponentId editorId))
            {
                StyleOverride editorStyle = useAutoMaxHeight
                    ? StyleOverride.Empty
                        .WithWidth(Dimension.Percent(100f))
                        .WithMaxHeight(Dimension.Px(384f))
                    : StyleOverride.Empty
                        .WithWidth(Dimension.Percent(100f))
                        .WithFlexGrow(1f)
                        .WithFlexShrink(1f)
                        .WithFlexBasis(Dimension.Px(0f));
                editor = new RichTextEditor
                {
                    Document = document,
                    Style = editorStyle,
                };
                editorId = b.MountChild(selfId, 2u, 0u, editor);
            }

            EditorId = editorId;
            b.RenderChild(editor, editorId, paramsChanged: false, forceRender: true);
            b.CloseCol();
        }
    }

    private sealed class MobileD1ShowcaseVerificationView : RaviaComponent
    {
        private bool _showRich;

        public RichDocument? LazyRichNotes { get; private set; }
        public ComponentId RichEditorId { get; private set; }

        public async Task TriggerHapticsAndNotificationAsync()
        {
            _ = Bridge.Haptics.Trigger(HapticFeedbackKind.Selection);
            _ = Bridge.Haptics.Trigger(HapticFeedbackKind.ImpactLight);
            _ = Bridge.Haptics.Trigger(HapticFeedbackKind.Success);
            _ = await Bridge.Notifications.RequestPermissionAsync();
            _ = await Bridge.Notifications.ShowAsync(new NotificationRequest(
                Id: "m2c-1",
                Title: "Ravia UI Showcase",
                Body: "Local notification from D1 test."));
            StateHasChanged();
        }

        public void ToggleRichNotes()
        {
            _showRich = !_showRich;
            LazyRichNotes ??= RichDocument.FromMarkdown("**Rich Notes** — mobile soft-keyboard IME ready.");
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(
                Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(100f),
                    Padding = Edges.All(16f),
                    GapRow = 12f,
                    Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
                },
                selfId.Value,
                1u);

            b.OpenRow(Style.Default with { FlexWrap = FlexWrap.Wrap, GapColumn = 8f, GapRow = 8f }, selfId.Value, 2u);
            EmitTouchButton(ref b, selfId.Value, 10u, 1, "Tick"u8, "Tick");
            EmitTouchButton(ref b, selfId.Value, 12u, 2, "Light"u8, "Light");
            EmitTouchButton(ref b, selfId.Value, 14u, 3, "Success"u8, "Success");
            EmitTouchButton(ref b, selfId.Value, 16u, 4, "Notify"u8, "Notify");
            EmitTouchButton(ref b, selfId.Value, 18u, 5, "Rich Notes"u8, "Rich Notes");
            b.CloseRow();

            uint areaNode = b.TextArea(
                Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Padding = Edges.All(8f),
                    BorderWidth = 1f,
                    Background = ColorToken.FromTheme(ThemeColorId.Surface),
                },
                placeholderUtf8: "Multi-line notes..."u8,
                rows: 3,
                componentId: selfId.Value,
                stableKey: 20u,
                eventSlotId: 6);
            b.SetAccessibilityLabel(areaNode, selfId.Value, 20u, "Multi-line notes");

            if (_showRich && LazyRichNotes is not null)
            {
                if (!b.TryGetChild(selfId, 30u, 0u, out RichTextEditor? editor, out ComponentId editorId))
                {
                    editor = new RichTextEditor
                    {
                        Document = LazyRichNotes,
                        ToolbarMode = RichTextToolbarMode.Minimal,
                        Style = StyleOverride.Empty
                            .WithWidth(Dimension.Percent(100f))
                            .WithHeight(Dimension.Px(224f)),
                    };
                    editorId = b.MountChild(selfId, 30u, 0u, editor);
                }

                RichEditorId = editorId;
                b.RenderChild(editor, editorId, paramsChanged: false, forceRender: true);
            }

            b.Box(
                Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    FlexGrow = 1f,
                    FlexShrink = 1f,
                    FlexBasis = Dimension.Px(0f),
                    Background = ColorToken.FromTheme(ThemeColorId.Surface),
                },
                selfId.Value,
                40u);

            b.CloseCol();
        }

        private static void EmitTouchButton(
            scoped ref FrameBuilder b,
            uint compId,
            uint key,
            ushort slotId,
            ReadOnlySpan<byte> labelUtf8,
            string ariaLabel)
        {
            uint btnIdx = b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with
                {
                    MinWidth = Dimension.Px(56f),
                    Height = Dimension.Px(44f),
                    Padding = Edges.Symmetric(vertical: 10f, horizontal: 12f),
                    BorderRadius = Corners.All(8f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                },
                compId,
                key,
                eventSlotId: slotId);
            b.SetAccessibilityLabel(btnIdx, compId, key, ariaLabel);
            b.Text(
                Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) },
                labelUtf8,
                compId,
                key + 1u);
            b.CloseButton();
        }
    }

    private sealed class MinimalAndroidLifecycleSource : IAndroidPlatformLifecycleSource
    {
        public object CurrentActivityObject => this;
        public object? SavedInstanceStateObject => null;
        public IDisposable RegisterResumeHandler(Action<object> onResume) => DummyDisposable.Instance;
        public IDisposable RegisterNewIntentObjectHandler(Action<object> onNewIntent) => DummyDisposable.Instance;
        public IDisposable RegisterPermissionResultObserver(Action<int, string[], int[]> onPermissionResult) => DummyDisposable.Instance;

        private sealed class DummyDisposable : IDisposable
        {
            public static readonly DummyDisposable Instance = new();
            public void Dispose() { }
        }
    }

    private sealed class TestBridgeHostContext(nint appHandle, bool isMainThread) : IBridgeHostContext
    {
        public bool IsMainThread => isMainThread;
        public nint ApplicationHandle => appHandle;
        public nint WindowHandle => appHandle;
        public nint ViewHandle => appHandle;
        public string ApplicationTitle => "LaneDW1Test";
        public CancellationToken ShutdownToken => CancellationToken.None;
        public void GetLogicalContentSize(out float width, out float height) { width = 430f; height = 844f; }
        public void PostMainThreadAction(Action action) => action();
        public bool TryPostMainThreadAction(Action action) { action(); return true; }
        public void RequestClose() { }
    }

    private sealed class GpuLayoutRenderer(RaviaGpuContext gpu) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public bool ComputeLayoutOnly(FrameArena arena) { gpu.ComputeLayout(arena); return true; }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            gpu.ComputeLayout(arena);
            return new RaviaRenderStats(1, arena.NodeCount, 1, 64);
        }

        public RaviaRenderStats RedrawCached() => new(1, 1, 1, 64);
    }

    [Fact]
    public void MobileImeRegistry_SlotReuse_TestHostForwarding_AndRichTextEditorImeGuards()
    {
        // 1. Verify RaviaTestHost (with TestFontOverrideScene active by default!) forwards all mobile IME overlay methods end-to-end.
        RichDocument doc = RichDocument.FromMarkdown("First paragraph\nSecond paragraph");
        var root = new MobileRichEditorRoot(doc);
        using RaviaTestHost<MobileRichEditorRoot> testHost = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions
            {
                LogicalWidth = 420f,
                LogicalHeight = 640f,
                DpiScale = 2f,
                InputModality = InputModality.Touch,
            });

        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var coordinator = new NativeTextInputOverlayCoordinator(testHost.Controller, overlayHost);
        var recognizer = new TouchScrollGestureRecognizer(testHost.Controller, coordinator);

        LayoutBox editorBody = FindNodeBox(testHost.Arena, root.EditorId.Value, RichTextEditor.EditorBodyKey);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, editorBody.X + 30f, editorBody.Y + 12f, 1.0));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, editorBody.X + 30f, editorBody.Y + 12f, 1.02));
        _ = testHost.Pump();

        Assert.True(overlayHost.IsVisible);
        Assert.True(coordinator.IsImeProxy);
        Assert.True(testHost.Controller.HandleNativeOverlaySelectionChanged(root.EditorId.Value, RichTextEditor.EditorSurfaceKey, 3, 2));
        _ = testHost.Pump();
        Assert.True(coordinator.HandleNativeTextChanged("\u200BFirst edited paragraph"u8, 13, 0));
        _ = testHost.Pump();
        Assert.Equal("First edited paragraph", doc.GetBlock(0).GetPlainText());

        // Exercise >512 B pre-sentinel ArrayPool splice and >512 B multi-block proxy ArrayPool replacement + SubmitOnEnter newline
        string big600 = new('A', 600);
        byte[] preSentinelBig = Encoding.UTF8.GetBytes(big600 + "\u200BFirst edited paragraph");
        Assert.True(coordinator.HandleNativeTextChanged(preSentinelBig, 600, 0));
        _ = testHost.Pump();

        doc.Selection = new RichDocumentSelection(new RichDocumentPosition(0, 0), new RichDocumentPosition(1, 6));
        root.ForceDirty();
        _ = testHost.Pump();
        IMobileTextInputTarget activeTarget = root.Editor!;
        Assert.False(activeTarget.HandleMobileTextInputEdit(RichTextEditor.EditorSurfaceKey, "\u200B\uFFFC"u8, 1, 1, out _));
        Assert.False(activeTarget.HandleMobileTextInputSelectionChanged(RichTextEditor.EditorSurfaceKey, 1, 1));
        byte[] multiBig = Encoding.UTF8.GetBytes("\u200B" + new string('B', 600));
        Assert.True(coordinator.HandleNativeTextChanged(multiBig, 601, 0));
        _ = testHost.Pump();

        Assert.True(coordinator.HandleNativeBlur());
        _ = testHost.Pump();
        Assert.False(overlayHost.IsVisible);

        // 2. Exercise IMobileTextInputRegistry guard paths, re-registration, free-slot reuse, and >4 growth on ComponentScene.
        IMobileTextInputRegistry registry = testHost.Scene;
        var dummyA = new RichTextEditor();
        var dummyB = new RichTextEditor();
        var dummyC = new RichTextEditor();
        var dummyD = new RichTextEditor();
        var dummyE = new RichTextEditor();

        registry.RegisterMobileTextInputTarget(0u, dummyA); // ignored (id == 0)
        registry.RegisterMobileTextInputTarget(9001u, null!); // ignored (null target)
        registry.RegisterMobileTextInputTarget(9001u, dummyA);
        registry.RegisterMobileTextInputTarget(9001u, dummyA); // in-place update
        registry.RegisterMobileTextInputTarget(9002u, dummyB);
        registry.RegisterMobileTextInputTarget(9003u, dummyC);
        registry.RegisterMobileTextInputTarget(9004u, dummyD);
        registry.RegisterMobileTextInputTarget(9005u, dummyE); // grows array past 4
        registry.UnregisterMobileTextInputTarget(9002u, dummyB); // leaves interior free slot
        registry.RegisterMobileTextInputTarget(9006u, dummyB); // reuses free slot
        Assert.False(testHost.Scene.IsCustomMobileTextInputTarget(0u, 1u));
        Assert.False(testHost.Scene.IsCustomMobileTextInputTarget(9001u, 0u));
        Assert.False(testHost.Scene.IsCustomMobileTextInputTarget(9001u, 1u)); // 9001 is not mounted in ComponentHost -> lazy prune!
        registry.UnregisterMobileTextInputTarget(9006u, dummyB);
        registry.UnregisterMobileTextInputTarget(9005u, dummyE);
        registry.UnregisterMobileTextInputTarget(9004u, dummyD);
        registry.UnregisterMobileTextInputTarget(9003u, dummyC);

        // 3. Exercise IMobileTextInputTarget edge guards directly on RichTextEditor (ReadOnly, bad stableKey, empty document).
        IMobileTextInputTarget target = root.Editor!;
        Assert.False(target.TryGetMobileTextInputSession(999999u, out _));
        Assert.False(target.TryGetMobileTextInputBuffer(999999u, out _, out _));
        Assert.False(target.HandleMobileTextInputEdit(999999u, "x"u8, 1, 0, out _));
        Assert.False(target.HandleMobileTextInputSelectionChanged(999999u, 1, 0));
        Assert.False(target.HandleMobileTextInputSubmit(999999u));
        target.OnMobileTextInputBlur(999999u);

        root.Editor!.ReadOnly = true;
        Assert.False(target.TryGetMobileTextInputSession(RichTextEditor.EditorSurfaceKey, out _));
        Assert.False(target.HandleMobileTextInputEdit(RichTextEditor.EditorSurfaceKey, "x"u8, 1, 0, out _));
        Assert.False(target.HandleMobileTextInputSubmit(RichTextEditor.EditorSurfaceKey));
    }
}
