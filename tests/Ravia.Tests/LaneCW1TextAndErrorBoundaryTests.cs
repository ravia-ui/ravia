using System.Diagnostics;
using System.Text;
using Ravia.Bridge;
using Ravia.Cli;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW1TextAndErrorBoundaryTests
{
    [Fact]
    public void UndoRedo_TypingBurst_WordBreak_CrlfEchoBack_AndBoundedEviction()
    {
        long fakeTicks = 1_000_000L;
        long smallStep = Stopwatch.Frequency / 20; // 50 ms (< 750 ms burst window)
        var buf = new TextInputBuffer
        {
            IsMultiline = true,
            TimestampProvider = () => fakeTicks,
        };

        // 1. Rapid single-char typing burst: "hello " coalesces as step 1, "world" breaks on space->word as step 2.
        foreach (char ch in "hello world")
        {
            Span<byte> one = [(byte)ch];
            fakeTicks += smallStep;
            Assert.True(buf.InsertUtf8(one));
        }

        Assert.Equal("hello world", buf.GetString());
        Assert.True(buf.CanUndo);
        Assert.False(buf.CanRedo);

        // Undo step 2 ("world") -> "hello "; Redo restores "hello world".
        Assert.True(buf.Undo());
        Assert.Equal("hello ", buf.GetString());
        Assert.True(buf.CanRedo);

        // Simulate parent @bind-Value echoing CRLF ("hello \r\n" or current value with CRLF) after Undo: must NOT wipe Redo!
        Assert.True(buf.Redo());
        Assert.Equal("hello world", buf.GetString());

        // Echo current text with \r\n on multiline buffer WHILE CanRedo == true: SyncExternalValue must recognize equivalence and preserve CanRedo!
        fakeTicks += Stopwatch.Frequency * 2;
        Assert.True(buf.InsertUtf8("\nnext"u8));
        Assert.True(buf.Undo());
        Assert.Equal("hello world", buf.GetString());
        Assert.True(buf.CanRedo);
        Assert.False(buf.SyncExternalValue("hello world"));
        Assert.True(buf.CanRedo);
        Assert.True(buf.Redo());
        Assert.Equal("hello world\nnext", buf.GetString());
        fakeTicks += Stopwatch.Frequency * 2;
        Assert.True(buf.InsertUtf8("!"u8));
        Assert.True(buf.Undo());
        Assert.True(buf.CanRedo);
        Assert.False(buf.SyncExternalValue("hello world\r\nnext")); // CRLF echo while CanRedo == true!
        Assert.True(buf.CanRedo);
        Assert.True(buf.Undo()); // undo "\nnext" back to "hello world"
        Assert.True(buf.Redo()); // redo "\nnext"
        Assert.True(buf.Undo()); // back to "hello world"
        Assert.False(buf.SyncExternalValue("hello world"));
        Assert.True(buf.CanRedo);

        fakeTicks += Stopwatch.Frequency * 2;
        Assert.True(buf.InsertUtf8("\nCześć"u8));
        Assert.Equal("hello world\nCześć", buf.GetString());
        Assert.True(buf.Undo());
        Assert.Equal("hello world", buf.GetString());
        Assert.True(buf.CanRedo);
        Assert.True(buf.Redo());
        Assert.Equal("hello world\nCześć", buf.GetString());
        Assert.False(buf.SyncExternalValue("hello world\r\nCześć"));
        Assert.True(buf.CanUndo);

        // 2. Coalesced backward-delete burst over multi-byte UTF-8 ("Cześć") must restore forward byte order on Undo!
        fakeTicks += Stopwatch.Frequency * 2;
        for (int i = 0; i < 5; i++)
        {
            fakeTicks += smallStep;
            Assert.True(buf.DeleteBackward(word: false));
        }

        Assert.Equal("hello world\n", buf.GetString());
        Assert.True(buf.Undo());
        Assert.Equal("hello world\nCześć", buf.GetString());

        // 3. Coalesced DeleteForward burst also restores exact forward UTF-8 order.
        Assert.True(buf.SetCaret("hello world\n".Length, extendSelection: false));
        fakeTicks += Stopwatch.Frequency * 2;
        for (int i = 0; i < 5; i++)
        {
            fakeTicks += smallStep;
            Assert.True(buf.DeleteForward(word: false));
        }

        Assert.Equal("hello world\n", buf.GetString());
        Assert.True(buf.Undo());
        Assert.Equal("hello world\nCześć", buf.GetString());

        // 4. Push 80 discrete edits past the 64-step cap: FIFO eviction keeps newest 64 steps intact.
        buf.Clear();
        Assert.False(buf.CanUndo);
        for (int i = 0; i < 80; i++)
        {
            fakeTicks += Stopwatch.Frequency * 2;
            Assert.True(buf.InsertUtf8("x"u8));
        }

        Assert.Equal(80, buf.LengthBytes);
        int undoneCount = 0;
        while (buf.Undo())
        {
            undoneCount++;
        }

        Assert.Equal(TextInputBuffer.DefaultMaxUndoSteps, undoneCount);
        Assert.Equal(80 - TextInputBuffer.DefaultMaxUndoSteps, buf.LengthBytes);

        // 5. Mobile ApplyNativeOverlayUtf8 records minimal grapheme-aligned diffs and enforces MaxLengthBytes.
        var mobileBuf = new TextInputBuffer { MaxLengthBytes = 12 };
        Assert.True(mobileBuf.ApplyNativeOverlayUtf8("ab👨‍👩‍👧‍👦"u8, 13, 0)); // 'a'(1) + 'b'(1) = 2 B; 25-B ZWJ clamped out cleanly!
        Assert.Equal("ab", mobileBuf.GetString());
        Assert.True(mobileBuf.ApplyNativeOverlayUtf8("abc"u8, 3, 0));
        Assert.True(mobileBuf.Undo());
        Assert.Equal("ab", mobileBuf.GetString());

        // 6. Oversized insertion (> 256 KiB) still Undoes cleanly without Redo; oversized deletion (> 256 KiB) clears history safely.
        var bigBuf = new TextInputBuffer { MaxLengthBytes = 512 * 1024 };
        byte[] payload300K = new byte[300 * 1024];
        Array.Fill(payload300K, (byte)'A');
        Assert.True(bigBuf.InsertPasteUtf8(payload300K));
        Assert.True(bigBuf.CanUndo);
        Assert.True(bigBuf.Undo());
        Assert.Equal(0, bigBuf.LengthBytes);
        Assert.False(bigBuf.CanRedo);

        Assert.True(bigBuf.InsertPasteUtf8(payload300K));
        Assert.True(bigBuf.SelectAll());
        Assert.True(bigBuf.DeleteSelection());
        Assert.Equal(0, bigBuf.LengthBytes);
        Assert.False(bigBuf.CanUndo);
    }

    [Fact]
    public async Task UndoRedo_ImePreedit_ActiveImeUndo_CancelsCleanly_AndCommitsSingleStep()
    {
        var buf = new TextInputBuffer();
        Assert.True(buf.InsertUtf8("a"u8));
        buf.BreakUndoCoalescing();

        // 4 intermediate preedit updates followed by CancelMarkedText() must add 0 Undo steps.
        Assert.True(buf.SetMarkedTextUtf8("n"u8, 1, 0));
        Assert.True(buf.SetMarkedTextUtf8("ni"u8, 2, 0));
        Assert.True(buf.SetMarkedTextUtf8("nih"u8, 3, 0));
        Assert.True(buf.SetMarkedTextUtf8("nihao"u8, 5, 0));
        Assert.True(buf.CancelMarkedText());
        Assert.Equal("a", buf.GetString());

        // Composing and committing "你好" records 1 atomic Undo step back to "a".
        Assert.True(buf.SetMarkedTextUtf8("n"u8, 1, 0));
        Assert.True(buf.SetMarkedTextUtf8("nihao"u8, 5, 0));
        Assert.True(buf.CommitMarkedTextUtf8("你好"u8));
        Assert.Equal("a你好", buf.GetString());

        Assert.True(buf.Undo());
        Assert.Equal("a", buf.GetString());
        Assert.True(buf.Redo());
        Assert.Equal("a你好", buf.GetString());

        // Selection-replacing IME preedit + commit restores replaced selection on Undo.
        buf.SetUtf8("abcd"u8);
        buf.SetSelectionBytes(1, 3); // select "bc"
        Assert.True(buf.SetMarkedTextUtf8("z"u8, 1, 0));
        Assert.True(buf.CommitMarkedTextUtf8("XY"u8));
        Assert.Equal("aXYd", buf.GetString());
        Assert.True(buf.Undo());
        Assert.Equal("abcd", buf.GetString());
        Assert.Equal((1, 3), (buf.SelectionStart, buf.SelectionEnd));

        // Selection-replacing IME preedit followed by CancelMarkedText() marks IsDirtySinceFocus and invalidates external echo cache.
        Assert.False(buf.SyncExternalValue("abcd"));
        buf.IsDirtySinceFocus = false;
        buf.SetSelectionBytes(1, 3);
        Assert.True(buf.SetMarkedTextUtf8("z"u8, 1, 0));
        Assert.True(buf.CancelMarkedText());
        Assert.Equal("ad", buf.GetString());
        Assert.True(buf.IsDirtySinceFocus);
        Assert.False(buf.SyncExternalValue("abcd"));
        Assert.Equal("abcd", buf.GetString());

        // Explicit replaceStartByte differing from active marked range flushes prior preedit cleanly without desynchronizing Undo offsets.
        buf.SetUtf8("abcdefgh"u8);
        Assert.True(buf.SetCaret(5, extendSelection: false)); // "abcde|fgh"
        Assert.True(buf.SetMarkedTextUtf8("x"u8, 1, 0)); // "abcdexfgh" (marked [5..6))
        Assert.True(buf.CommitMarkedTextUtf8("Y"u8, replaceStartByte: 1, replaceLengthByte: 2)); // replaces "bc" -> "aYdexfgh"
        Assert.Equal("aYdexfgh", buf.GetString());
        Assert.True(buf.Undo());
        Assert.Equal("abcdexfgh", buf.GetString());
        Assert.True(buf.Undo());
        Assert.Equal("abcdefgh", buf.GetString());
        Assert.Equal(5, buf.CaretByteIndex);

        // Mobile ApplyNativeOverlayUtf8 while HasMarkedText && _preImeRemovedLen > 0 and newBytes == current marked bytes records "bc" -> "XY" Undo!
        buf.SetUtf8("abcd"u8);
        buf.SetSelectionBytes(1, 3);
        Assert.True(buf.SetMarkedTextUtf8("XY"u8, 2, 0)); // buffer is already "aXYd" with HasMarkedText == true
        Assert.True(buf.ApplyNativeOverlayUtf8("aXYd"u8, selectionStartUtf16: 3, selectionLengthUtf16: 0));
        Assert.False(buf.HasMarkedText);
        Assert.True(buf.Undo());
        Assert.Equal("abcd", buf.GetString());

        // Zero-LOH 16 KiB-paged pre-IME baseline (>85 KB selection restores on Undo; >256 KiB selection clears history safely).
        var largeImeBuf = new TextInputBuffer { MaxLengthBytes = 512 * 1024 };
        byte[] block100K = new byte[100 * 1024];
        Array.Fill(block100K, (byte)'M');
        largeImeBuf.SetUtf8(block100K);
        Assert.True(largeImeBuf.SelectAll());
        Assert.True(largeImeBuf.SetMarkedTextUtf8("p"u8, 1, 0));
        Assert.True(largeImeBuf.CommitMarkedTextUtf8("OK"u8));
        Assert.Equal("OK", largeImeBuf.GetString());
        Assert.True(largeImeBuf.Undo());
        Assert.Equal(100 * 1024, largeImeBuf.LengthBytes);

        byte[] block300K = new byte[300 * 1024];
        Array.Fill(block300K, (byte)'W');
        largeImeBuf.SetUtf8(block300K);
        Assert.True(largeImeBuf.SelectAll());
        Assert.True(largeImeBuf.SetMarkedTextUtf8("p"u8, 1, 0));
        Assert.True(largeImeBuf.CommitMarkedTextUtf8("OK"u8));
        Assert.Equal("OK", largeImeBuf.GetString());
        Assert.False(largeImeBuf.CanUndo);

        // Direct DeleteBackward while HasMarkedText is active commits preedit first without corrupting MarkedUtf8Span or _length.
        buf.SetUtf8("xy"u8);
        Assert.True(buf.SetMarkedTextUtf8("zw"u8, 2, 0));
        Assert.True(buf.HasMarkedText);
        Assert.True(buf.DeleteBackward());
        Assert.False(buf.HasMarkedText);
        Assert.True(buf.MarkedUtf8Span.IsEmpty);
        Assert.Equal("xyz", buf.GetString());

        // Mid-IME Cmd+Z through RaviaTestHost commits active preedit cleanly and undoes back to baseline without crash.
        var form = new SingleInputHarness();
        using RaviaTestHost<SingleInputHarness> host = RaviaTestHost.Create(form);
        await host.TapAsync(UiTarget.ByKey("editor"));
        await host.EnterTextAsync(UiTarget.ByKey("editor"), "base");

        TextInputStateTable.TextInputSlot slot = host.ComponentHost.TextInputStates.TryGetSlot(form.Id.Value, SingleInputHarness.InputKey)!;
        Assert.True(slot.Buffer.SetMarkedTextUtf8("preedit"u8, 7, 0));
        Assert.True(slot.Buffer.HasMarkedText);

        await host.SendKeyAsync(KeyCode.Z, host.Scene.InteractionController.PlatformPrimaryModifier);
        Assert.False(slot.Buffer.HasMarkedText);
        Assert.Equal("base", slot.Buffer.GetString());

        // Ctrl+Y Redo also works on Windows/Linux modifier binding.
        await host.SendKeyAsync(KeyCode.Y, KeyModifiers.Control);
        Assert.Equal("basepreedit", slot.Buffer.GetString());
    }

    [Fact]
    public async Task LargeClipboardPaste_128KB_AndOversizedMauiFallback_WithoutTruncationOrThrow()
    {
        // Construct a 128 KiB UTF-8 document with a 4-byte emoji 🚀 straddling byte 2047.
        var sb = new StringBuilder(140_000);
        sb.Append('A', 2046);
        sb.Append("🚀"); // bytes 2046..2049 straddle the legacy 2048-byte stackalloc boundary!
        while (Encoding.UTF8.GetByteCount(sb.ToString()) < 128 * 1024)
        {
            sb.Append("Line-👨‍👩‍👧‍👦-🇵🇱-Cześć-0123456789\n");
        }

        string fullDoc = sb.ToString();
        byte[] fullUtf8 = Encoding.UTF8.GetBytes(fullDoc);
        Assert.True(fullUtf8.Length >= 128 * 1024);

        // 1. Standard InMemoryClipboard (truncates-and-returns-true on small buffers -> exercises NativeMemory growth loop).
        var inMemClip = new InMemoryClipboard();
        inMemClip.SetText(fullDoc);
        var harness1 = new MultilineInputHarness();
        using (RaviaTestHost<MultilineInputHarness> host = RaviaTestHost.Create(
            harness1,
            new RaviaTestHostOptions { Bridge = new RaviaBridgeServices(clipboard: inMemClip) }))
        {
            await host.TapAsync(UiTarget.ByKey("area"));
            KeyModifiers primary = host.Scene.InteractionController.PlatformPrimaryModifier;
            await host.SendKeyAsync(KeyCode.V, primary);
            Assert.Equal(fullDoc, harness1.Value);

            await host.SendKeyAsync(KeyCode.Z, primary);
            Assert.Equal(string.Empty, harness1.Value);

            await host.SendKeyAsync(KeyCode.Z, primary | KeyModifiers.Shift);
            Assert.Equal(fullDoc, harness1.Value);
        }

        // 2. MauiEssentials-style IClipboard (returns false when destination.Length < payload -> exercises GetText() + Utf8.FromUtf16).
        var mauiClip = new MauiStyleStrictClipboard(fullDoc);
        var harness2 = new MultilineInputHarness();
        using (RaviaTestHost<MultilineInputHarness> host = RaviaTestHost.Create(
            harness2,
            new RaviaTestHostOptions { Bridge = new RaviaBridgeServices(clipboard: mauiClip) }))
        {
            await host.TapAsync(UiTarget.ByKey("area"));
            KeyModifiers primary = host.Scene.InteractionController.PlatformPrimaryModifier;
            await host.SendKeyAsync(KeyCode.V, primary);
            Assert.Equal(fullDoc, harness2.Value);
        }

        // 3. Oversized MauiEssentials GetText() (> MaxLengthBytes, with ZWJ cluster at cap + CRLF normalization + active selection).
        string oversized = "12345\r\n👨‍👩‍👧‍👦EXTRA_TAIL_" + new string('Z', 5000);
        var oversizedClip = new MauiStyleStrictClipboard(oversized);
        var cappedHarness = new MultilineInputHarness();
        using (RaviaTestHost<MultilineInputHarness> host = RaviaTestHost.Create(
            cappedHarness,
            new RaviaTestHostOptions { Bridge = new RaviaBridgeServices(clipboard: oversizedClip) }))
        {
            TextInputStateTable.TextInputSlot slot = host.ComponentHost.TextInputStates.TryGetSlot(cappedHarness.Id.Value, MultilineInputHarness.AreaKey)!;
            slot.Buffer.MaxLengthBytes = 20; // "12345\n" is 6 bytes; 25-byte 👨‍👩‍👧‍👦 won't fit in remaining 14 bytes -> must clamp cleanly to "12345\n"!
            _ = slot.Buffer.InsertUtf8("REPLACED_SELECTION"u8); // 18 bytes, selected below so selection-aware availableBytes == 20!
            _ = slot.Buffer.SelectAll();

            await host.TapAsync(UiTarget.ByKey("area"));
            _ = slot.Buffer.SelectAll();
            await host.SendKeyAsync(KeyCode.V, host.Scene.InteractionController.PlatformPrimaryModifier);
            Assert.Equal("12345\n", slot.Buffer.GetString());
        }
    }

    [Fact]
    public async Task GraphemeClusters_ZwjFamily_Flags_PrependGb9b_AndPasswordMask()
    {
        // 7 extended grapheme clusters: 'a'(1B), '👨‍👩‍👧‍👦'(25B), '🇵🇱'(8B), '🇺🇸'(8B), '\u06005'(3B, GB9b Prepend x ASCII!), 'e\u0301'(3B), 'z'(1B) = 49 B.
        const string Sample = "a👨‍👩‍👧‍👦🇵🇱🇺🇸\u06005e\u0301z";
        byte[] sampleUtf8 = Encoding.UTF8.GetBytes(Sample);
        Assert.Equal(49, sampleUtf8.Length);
        Assert.Equal(7, Utf8TextSegmentation.CountGraphemes(sampleUtf8));

        int[] expectedBoundaries = [0, 1, 26, 34, 42, 45, 48, 49];
        var buf = new TextInputBuffer();
        Assert.True(buf.InsertUtf8(sampleUtf8));
        Assert.Equal(49, buf.CaretByteIndex);

        // Password mask emits 7 '·' (U+00B7, 2 bytes each = 14 bytes), NOT 14+ scalar bullets!
        Assert.Equal(14, buf.GetPasswordMaskByteLength());
        Span<byte> maskBuf = stackalloc byte[32];
        int maskWritten = buf.WritePasswordMaskUtf8(maskBuf);
        Assert.Equal("·······", Encoding.UTF8.GetString(maskBuf[..maskWritten]));

        // Mid-cluster SetCaret(7) snaps cleanly to start of 👨‍👩‍👧‍👦 (byte 1).
        Assert.True(buf.SetCaret(7, extendSelection: false));
        Assert.Equal(1, buf.CaretByteIndex);

        // Step forward across all 7 clusters and verify exact boundaries.
        Assert.True(buf.MoveHome(extendSelection: false));
        for (int i = 1; i < expectedBoundaries.Length; i++)
        {
            Assert.True(buf.MoveRight(extendSelection: false));
            Assert.Equal(expectedBoundaries[i], buf.CaretByteIndex);
        }

        // Step backward across all 7 clusters (verifies Regional Indicator parity 🇵🇱|🇺🇸 AND GB9b \u06005!).
        for (int i = expectedBoundaries.Length - 2; i >= 0; i--)
        {
            Assert.True(buf.MoveLeft(extendSelection: false));
            Assert.Equal(expectedBoundaries[i], buf.CaretByteIndex);
        }

        // Shift+Right selects entire 25-byte 👨‍👩‍👧‍👦 in 1 step; DeleteForward & Backspace delete whole clusters.
        Assert.True(buf.SetCaret(1, extendSelection: false));
        Assert.True(buf.MoveRight(extendSelection: true));
        Assert.Equal((1, 26), (buf.SelectionStart, buf.SelectionEnd));

        Assert.True(buf.SetCaret(1, extendSelection: false));
        Assert.True(buf.DeleteForward()); // deletes 👨‍👩‍👧‍👦
        Assert.Equal("a🇵🇱🇺🇸\u06005e\u0301z", buf.GetString());
        Assert.True(buf.MoveRight(extendSelection: false)); // past 🇵🇱
        Assert.True(buf.DeleteBackward()); // deletes 🇵🇱 as 1 cluster
        Assert.Equal("a🇺🇸\u06005e\u0301z", buf.GetString());

        // Pathological >300 combining marks (exercises NativeMemory mega-cluster fallback) + invalid UTF-8 non-drift.
        var mega = new StringBuilder(320);
        mega.Append('e');
        for (int i = 0; i < 300; i++)
        {
            mega.Append('\u0301');
        }

        mega.Append('X');
        byte[] megaUtf8 = Encoding.UTF8.GetBytes(mega.ToString());
        Assert.Equal(2, Utf8TextSegmentation.CountGraphemes(megaUtf8));
        Assert.Equal(megaUtf8.Length - 1, Utf8TextSegmentation.FindNextGraphemeBoundary(megaUtf8, 0));

        byte[] malformed = [(byte)'a', 0xFF, 0xFE, (byte)'b'];
        Assert.Equal(4, Utf8TextSegmentation.CountGraphemes(malformed));
        Assert.Equal(4, Utf8TextSegmentation.GraphemeIndexToByteOffset(malformed, 4));

        // Verify password <TextInput IsPassword="true"> rendering & caret hit-testing in RaviaTestHost.
        var pwdForm = new SingleInputHarness { IsPassword = true, InitialValue = Sample };
        using RaviaTestHost<SingleInputHarness> host = RaviaTestHost.Create(pwdForm);
        await host.TapAsync(UiTarget.ByKey("editor"));
        TextInputStateTable.TextInputSlot pwdSlot = host.ComponentHost.TextInputStates.TryGetSlot(pwdForm.Id.Value, SingleInputHarness.InputKey)!;
        Assert.Equal(7, pwdSlot.Buffer.CountGraphemesUpTo(pwdSlot.Buffer.LengthBytes));
    }

    [Fact]
    public async Task UnicodeWordNavigation_AltAndCtrlArrows_Cjk_Punctuation_Nbsp_AndLineDelete()
    {
        const string Text = "Cześć, świat!\u00A0don't foo_bar v1.2 1,024 你好 👨‍👩‍👧‍👦";
        byte[] utf8 = Encoding.UTF8.GetBytes(Text);

        // Double-click SelectWordAt right on the apostrophe of "don't" and '.' of "v1.2" selects the full word.
        var buf = new TextInputBuffer();
        Assert.True(buf.InsertUtf8(utf8));
        int apostropheByte = Encoding.UTF8.GetByteCount("Cześć, świat!\u00A0don");
        Assert.True(buf.SelectWordAt(apostropheByte));
        Assert.Equal("don't", Encoding.UTF8.GetString(buf.SelectedUtf8Span));

        int dotByte = Encoding.UTF8.GetByteCount("Cześć, świat!\u00A0don't foo_bar v1");
        Assert.True(buf.SelectWordAt(dotByte));
        Assert.Equal("v1.2", Encoding.UTF8.GetString(buf.SelectedUtf8Span));

        int han1Byte = Encoding.UTF8.GetByteCount("Cześć, świat!\u00A0don't foo_bar v1.2 1,024 ");
        Assert.True(buf.SelectWordAt(han1Byte));
        Assert.Equal("你", Encoding.UTF8.GetString(buf.SelectedUtf8Span));

        // GB9 combining mark attached to ASCII space (' \u0301') must never be split by FindWordSyncBoundaryBackward!
        Assert.Equal(0, Utf8TextSegmentation.FindPrevWordBoundary("a \u0301"u8, 4));
        Utf8TextSegmentation.FindWordBoundsAt("a \u0301."u8, 4, out int dotStart, out int dotEnd);
        Assert.Equal((4, 5), (dotStart, dotEnd));

        // Both Alt+Right/Left and Ctrl+Right/Left navigate Unicode words; Ctrl+Backspace deletes 1 word; Meta+Backspace deletes to line start.
        var areaHarness = new MultilineInputHarness { Value = "First line\nSecond word_two 你好" };
        using (RaviaTestHost<MultilineInputHarness> host = RaviaTestHost.Create(areaHarness))
        {
            await host.TapAsync(UiTarget.ByKey("area"));
            TextInputStateTable.TextInputSlot slot = host.ComponentHost.TextInputStates.TryGetSlot(areaHarness.Id.Value, MultilineInputHarness.AreaKey)!;
            _ = slot.Buffer.MoveHome(extendSelection: false);

            await host.SendKeyAsync(KeyCode.Right, KeyModifiers.Control);
            Assert.Equal(Encoding.UTF8.GetByteCount("First "), slot.Buffer.CaretByteIndex);

            await host.SendKeyAsync(KeyCode.Right, KeyModifiers.Alt);
            Assert.Equal(Encoding.UTF8.GetByteCount("First line"), slot.Buffer.CaretByteIndex);

            // Move to end of line 2 ("First line\nSecond word_two 你好"):
            _ = slot.Buffer.MoveEnd(extendSelection: false);
            // Ctrl+Backspace deletes only "好" (1 CJK ideograph per word!):
            await host.SendKeyAsync(KeyCode.Backspace, KeyModifiers.Control);
            Assert.Equal("First line\nSecond word_two 你", slot.Buffer.GetString());

            // Meta+Backspace deletes only back to the start of line 2 (preserving "First line\n"!).
            await host.SendKeyAsync(KeyCode.Backspace, KeyModifiers.Meta);
            Assert.Equal("First line\n", slot.Buffer.GetString());
        }

        // Read-only <TextInput> passes Cmd/Ctrl+Z through to an enclosing <ShortcutScope allowInTextInput: true>.
        var roHarness = new ReadOnlyShortcutPassthroughHarness();
        using (RaviaTestHost<ReadOnlyShortcutPassthroughHarness> host = RaviaTestHost.Create(roHarness))
        {
            await host.TapAsync(UiTarget.ByKey("ro-input"));
            await host.SendKeyAsync(KeyCode.Z, host.Scene.InteractionController.PlatformPrimaryModifier);
            Assert.Equal(1, roHarness.DocumentUndoCount);
        }
    }

    [Fact]
    public async Task ErrorBoundary_IsolatesThrow_UnmountsGrandParentChild_RollsBackAnimationsAndA11y_AndRecovers()
    {
        var root = new GrandParentErrorBoundaryHarness
        {
            ThrowMode = ThrowStage.None,
        };
        using RaviaTestHost<GrandParentErrorBoundaryHarness> host = RaviaTestHost.Create(root);

        // Frame 1 (healthy): Header, GoodChild ("leaked-child"), and inline node ("leaked-inline") are live.
        Assert.NotNull(await host.FindByKeyAsync("header-banner"));
        Assert.NotNull(await host.FindByKeyAsync("leaked-child"));
        Assert.NotNull(await host.FindByKeyAsync("leaked-inline"));
        Assert.True(host.ComponentHost.HasActiveControlAnimations);
        Assert.Equal(0, root.GoodChildUnmounts);
        Assert.Equal(1, root.CommittedPostPruneCallbacks);

        // Trigger throw inside Render() while ONLY Middle/ErrorBoundary re-renders (GrandParent is NOT dirtied!).
        root.ThrowMode = ThrowStage.InRender;
        root.TriggerChildOnlyDirty();
        _ = host.StepFrame();

        // Sibling header survives; direct-RenderChild GoodChild unmounted immediately in-frame; post-prune callback & animate-spin rolled back!
        Assert.NotNull(await host.FindByKeyAsync("header-banner"));
        Assert.NotNull(await host.FindByKeyAsync("error-fallback-card"));
        Assert.Null(await host.FindByKeyAsync("leaked-child"));
        Assert.Null(await host.FindByKeyAsync("leaked-inline"));
        Assert.Equal(1, root.GoodChildUnmounts);
        Assert.True(root.LastGoodChildDisposed);
        Assert.Equal(1, root.CommittedPostPruneCallbacks);
        Assert.False(host.ComponentHost.HasActiveControlAnimations);
        Assert.Equal(1, root.ErrorCallbackCount);

        // Also test Recovery + OnInitialized throw + OnParametersSet throw.
        root.ThrowMode = ThrowStage.InOnInitialized;
        root.Boundary!.Recover();
        _ = host.StepFrame();
        Assert.NotNull(await host.FindByKeyAsync("error-fallback-card"));
        Assert.Null(await host.FindByKeyAsync("leaked-child"));
        Assert.False(host.ComponentHost.HasActiveControlAnimations);
        Assert.Equal(2, root.ErrorCallbackCount);

        root.ThrowMode = ThrowStage.None;
        root.Boundary.Recover();
        _ = host.StepFrame();
        Assert.NotNull(await host.FindByKeyAsync("leaked-child"));
        Assert.Null(await host.FindByKeyAsync("error-fallback-card"));

        root.ThrowMode = ThrowStage.InOnParametersSet;
        root.BumpChildParam();
        _ = host.StepFrame();
        Assert.NotNull(await host.FindByKeyAsync("error-fallback-card"));
        Assert.Null(await host.FindByKeyAsync("leaked-child"));
        Assert.Equal(3, root.ErrorCallbackCount);
    }

    [Fact]
    public async Task ErrorBoundary_Nested_DefaultTouchRetry_SyncRecoverGuard_AndM6d1ShowcaseLint()
    {
        // 1. Nested ErrorBoundaries under InputModality.Touch: inner default fallback passes VisualLinter (44x44 pt) and recovers via Retry click.
        var nested = new NestedErrorBoundaryHarness { InnerShouldThrow = true };
        using (RaviaTestHost<NestedErrorBoundaryHarness> host = RaviaTestHost.Create(
            nested,
            new RaviaTestHostOptions
            {
                LogicalWidth = 390f,
                LogicalHeight = 844f,
                DpiScale = 2f,
                InputModality = InputModality.Touch,
            }))
        {
            Assert.Equal(0, nested.OuterErrorCount);
            Assert.Equal(1, nested.InnerErrorCount);
            host.AssertNoVisualIssues();

            await host.SetThemeAsync(RaviaThemeMode.Light);
            host.AssertNoVisualIssues();
            Assert.Equal(1, nested.InnerErrorCount); // OnError must NOT re-fire on theme/steady-state frames!

            // Clear fault and click the default "Retry" button.
            nested.InnerShouldThrow = false;
            UiElementRef? retryBtn = await host.FindByRoleAsync(AccessibilityRole.Button, "Retry");
            Assert.NotNull(retryBtn);
            await host.TapAsync(retryBtn!);
            Assert.NotNull(await host.FindByKeyAsync("inner-healthy-text"));
            host.AssertNoVisualIssues();
        }

        // 2. Synchronous OnError -> Recover() infinite-loop guard trips MaximumErrorCount and rethrows deterministically,
        //    while a 1-shot synchronous OnError -> Recover() succeeds in-frame and leaves HasDirtyComponents == false!
        var infiniteRecover = new SyncRecoverLoopHarness { MaximumErrorCount = 3 };
        var ex = Assert.Throws<InvalidOperationException>(() =>
        {
            using RaviaTestHost<SyncRecoverLoopHarness> _ = RaviaTestHost.Create(infiniteRecover);
        });
        Assert.Contains("Sync loop fault", ex.Message, StringComparison.Ordinal);
        Assert.Equal(3, infiniteRecover.OnErrorCalls);

        var oneShotRecover = new SyncRecoverLoopHarness { MaximumErrorCount = 3, MaxFailuresBeforeSuccess = 1 };
        using (RaviaTestHost<SyncRecoverLoopHarness> oneShotHost = RaviaTestHost.Create(oneShotRecover))
        {
            Assert.Equal(1, oneShotRecover.OnErrorCalls);
            Assert.False(oneShotHost.ComponentHost.HasDirtyComponents);
        }

        // 3. Programmatic HandleException via cascaded ErrorBoundary (including >256-byte ZWJ-straddling exception message clamping).
        var cascaded = new CascadedHandleExceptionHarness();
        using (RaviaTestHost<CascadedHandleExceptionHarness> host = RaviaTestHost.Create(cascaded))
        {
            Assert.NotNull(cascaded.CapturedBoundary);
            string longZwjMsg = new string('E', 245) + "e" + new string('\u0301', 40) + "TAIL"; // >32-char combining cluster straddling 256-byte cap!
            cascaded.CapturedBoundary!.HandleException(new InvalidOperationException(longZwjMsg));
            _ = host.StepFrame();
            Assert.True(cascaded.CapturedBoundary.HasError);
            UiElementRef? clampedMsgNode = await host.FindByTextAsync(new string('E', 245));
            Assert.NotNull(clampedMsgNode);
            cascaded.CapturedBoundary.Recover();
            _ = host.StepFrame();
            Assert.False(cascaded.CapturedBoundary.HasError);
        }

        // 3b. Standalone FrameBuilder (ComponentHost == null) repairs FrameArena checkpoint cleanly when ChildContent throws.
        VerifyStandaloneArenaRollback();

        // 4. End-to-end M6d1TextAndError preview in Ravia.Samples.M4b (phone/tablet/desktop x light/dark, --fail-on-lint) when built.
        string? m4bDll = TryLocateBuiltM4bAssembly();
        if (m4bDll is not null)
        {
            string tempOut = Path.Combine(Path.GetTempPath(), "ravia-m6d1-preview-" + Guid.NewGuid().ToString("N"));
            try
            {
                var stdout = new StringWriter();
                var stderr = new StringWriter();
                int exitCode = await RaviaCliApp.RunAsync(
                    ["preview", "--assembly", m4bDll, "--filter", "M6d1TextAndError", "--out", tempOut, "--fail-on-lint"],
                    stdout,
                    stderr);
                Assert.True(exitCode == 0, $"M6d1TextAndError preview failed lint (exit {exitCode}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
                Assert.Contains("Rendered 6 preview artifact(s)", stdout.ToString(), StringComparison.Ordinal);
            }
            finally
            {
                if (Directory.Exists(tempOut))
                {
                    Directory.Delete(tempOut, recursive: true);
                }
            }
        }
    }

    [Fact]
    public void ZeroGcGate_SteadyState_UndoRedo_GraphemeNav_LargePaste_AndErrorBoundary()
    {
        // 1. UAX #29 grapheme & Unicode word segmentation (0 B GC).
        byte[] sampleUtf8 = "Cześć, świat!\u00A0don't 👨‍👩‍👧‍👦 🇵🇱🇺🇸 \u06005 你好世界"u8.ToArray();
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                int count = Utf8TextSegmentation.CountGraphemes(sampleUtf8);
                int mid = Utf8TextSegmentation.GraphemeIndexToByteOffset(sampleUtf8, count / 2);
                int nextW = Utf8TextSegmentation.FindNextWordBoundary(sampleUtf8, 0);
                int prevW = Utf8TextSegmentation.FindPrevWordBoundary(sampleUtf8, sampleUtf8.Length);
                Utf8TextSegmentation.FindWordBoundsAt(sampleUtf8, mid, out _, out _);
                _ = (nextW, prevW);
            },
            warmupIterations: 4,
            measuredIterations: 32,
            label: "Utf8TextSegmentation");

        // 2. TextInputBuffer typing + Undo + Redo once ring pages are warm (0 B GC).
        var buf = new TextInputBuffer { IsMultiline = true };
        _ = buf.InsertUtf8("seed "u8);
        buf.BreakUndoCoalescing();
        _ = buf.InsertUtf8("👨‍👩‍👧‍👦"u8);
        _ = buf.Undo();
        _ = buf.Redo();

        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                buf.BreakUndoCoalescing();
                _ = buf.InsertUtf8("a"u8);
                _ = buf.MoveLeft(extendSelection: false);
                _ = buf.MoveRight(extendSelection: false);
                _ = buf.Undo();
                _ = buf.Redo();
                _ = buf.Undo();
            },
            warmupIterations: 4,
            measuredIterations: 32,
            label: "TextInputBuffer.UndoRedo");

        // 3. 64 KiB clipboard paste + Undo + Redo through InteractionController (0 B GC, 0 B LOH).
        byte[] paste64K = new byte[64 * 1024];
        Array.Fill(paste64K, (byte)'P');
        var clip = new InMemoryClipboard();
        clip.WriteUtf8(paste64K);

        var pasteHarness = new MultilineInputHarness { BindValue = false };
        using (RaviaTestHost<MultilineInputHarness> host = RaviaTestHost.Create(
            pasteHarness,
            new RaviaTestHostOptions { Bridge = new RaviaBridgeServices(clipboard: clip) }))
        {
            TextInputStateTable.TextInputSlot slot = host.ComponentHost.TextInputStates.TryGetSlot(pasteHarness.Id.Value, MultilineInputHarness.AreaKey)!;
            // Warm up buffer & undo pages once at 64 KiB capacity, and focus the <TextArea>.
            var downEv = new PointerInputEvent(PointerEventKind.Down, 24f, 24f, PointerButton.Primary);
            var upEv = new PointerInputEvent(PointerEventKind.Up, 24f, 24f, PointerButton.Primary);
            _ = host.Controller.HandlePointerEvent(in downEv);
            _ = host.Controller.HandlePointerEvent(in upEv);
            _ = host.StepFrame();

            KeyModifiers primary = host.Scene.InteractionController.PlatformPrimaryModifier;
            _ = host.Controller.HandleKeyDown(KeyCode.V, primary);
            _ = host.StepFrame();
            _ = host.Controller.HandleKeyDown(KeyCode.Z, primary);
            _ = host.StepFrame();
            Assert.Equal(0, slot.Buffer.LengthBytes);

            ZeroGcAssert.AssertZeroAllocations(
                () =>
                {
                    _ = host.Controller.HandleKeyDown(KeyCode.V, primary);
                    _ = host.StepFrame();
                    _ = host.Controller.HandleKeyDown(KeyCode.Z, primary);
                    _ = host.StepFrame();
                },
                warmupIterations: 3,
                measuredIterations: 12,
                label: "LargePaste64KB+Undo");
        }

        // 4. Steady-state <ErrorBoundary> healthy and faulted frames (0 B GC).
        var nestedHealthy = new NestedErrorBoundaryHarness { InnerShouldThrow = false };
        using (RaviaTestHost<NestedErrorBoundaryHarness> healthyHost = RaviaTestHost.Create(nestedHealthy))
        {
            ZeroGcAssert.AssertZeroAllocations(
                () =>
                {
                    nestedHealthy.ForceTick();
                    _ = healthyHost.StepFrame();
                },
                warmupIterations: 4,
                measuredIterations: 20,
                label: "ErrorBoundary.HealthySteadyState");
        }

        var nestedFaulted = new NestedErrorBoundaryHarness { InnerShouldThrow = true };
        using (RaviaTestHost<NestedErrorBoundaryHarness> faultedHost = RaviaTestHost.Create(nestedFaulted))
        {
            ZeroGcAssert.AssertZeroAllocations(
                () =>
                {
                    nestedFaulted.ForceTick();
                    _ = faultedHost.StepFrame();
                },
                warmupIterations: 4,
                measuredIterations: 20,
                label: "ErrorBoundary.FaultedSteadyState");
        }
    }

    private static void VerifyStandaloneArenaRollback()
    {
        using var standaloneArena = new FrameArena();
        var standaloneEb = new ErrorBoundary();
        var standaloneId = new ComponentId(1, 1);
        standaloneEb.ChildContent = new RenderFragment(standaloneEb, standaloneId, static (object _, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
        {
            Style leaked = Style.Default with { Width = Dimension.Px(20f), Height = Dimension.Px(20f) };
            VisualEffect fx = VisualEffect.Identity with { Opacity = 0.5f };
            fb.AttachVisualEffect(ref leaked, in fx);
            _ = fb.OpenBox(in leaked, ownerId.Value, 77u);
            throw new InvalidOperationException("Standalone arena fault");
        });

        FrameBuilder builder = standaloneArena.BeginFrame(400f, 300f, 1f);
        Style rootBox = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) };
        _ = builder.OpenBox(in rootBox, 99u, 1u);
        builder.RenderOwned(standaloneEb, standaloneId);
        builder.CloseBox();

        Assert.True(standaloneEb.HasError);
        Assert.IsType<InvalidOperationException>(standaloneEb.CurrentException);
        Assert.Equal("Standalone arena fault", standaloneEb.CurrentException!.Message);
        Assert.Equal(1u, standaloneArena.ActiveNodes[0].ChildCount);
        Assert.Equal(1u, standaloneArena.ActiveNodes[1].ChildCount);
    }

    private static string? TryLocateBuiltM4bAssembly()
    {
        string baseDir = AppContext.BaseDirectory;
        bool isRelease = baseDir.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
        string primaryConfig = isRelease ? "Release" : "Debug";
        string fallbackConfig = isRelease ? "Debug" : "Release";

        DirectoryInfo? dir = new(baseDir);
        while (dir is not null)
        {
            string primary = Path.Combine(dir.FullName, "samples", "Ravia.Samples.M4b", "bin", primaryConfig, "net11.0", "Ravia.Samples.M4b.dll");
            if (File.Exists(primary))
            {
                return primary;
            }

            string fallback = Path.Combine(dir.FullName, "samples", "Ravia.Samples.M4b", "bin", fallbackConfig, "net11.0", "Ravia.Samples.M4b.dll");
            if (File.Exists(fallback))
            {
                return fallback;
            }

            dir = dir.Parent;
        }

        return null;
    }

    private sealed class MauiStyleStrictClipboard : IClipboard
    {
        private string? _text;

        public MauiStyleStrictClipboard(string? initialText) => _text = initialText;

        public string? GetText() => _text;

        public void SetText(string text) => _text = text;

        public void WriteUtf8(ReadOnlySpan<byte> utf8) => _text = Encoding.UTF8.GetString(utf8);

        public bool TryReadUtf8(Span<byte> destination, out int bytesWritten)
        {
            if (string.IsNullOrEmpty(_text))
            {
                bytesWritten = 0;
                return false;
            }

            int needed = Encoding.UTF8.GetByteCount(_text);
            if (needed > destination.Length)
            {
                // Mirrors MobileBridgeMapping.TryWriteClipboardUtf8 on iOS/Android.
                bytesWritten = 0;
                return false;
            }

            bytesWritten = Encoding.UTF8.GetBytes(_text, destination);
            return true;
        }
    }

    private sealed class SingleInputHarness : RaviaComponent
    {
        public const uint InputKey = 0x5100_0001u;
        public string InitialValue { get; set; } = string.Empty;
        public bool IsPassword { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            Style input = Style.Default with
            {
                Width = Dimension.Percent(100f),
                MinHeight = Dimension.Px(44f),
                Padding = Edges.All(10f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            uint idx = b.TextInput(
                in input,
                string.IsNullOrEmpty(InitialValue) ? null : InitialValue,
                hasControlledValue: !string.IsNullOrEmpty(InitialValue),
                placeholderUtf8: "Type..."u8,
                isPassword: IsPassword,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: InputKey,
                interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput,
                eventSlotId: ElementNode.NoEventSlot);
            b.SetTestId(idx, selfId.Value, InputKey, "editor");
            b.CloseBox();
        }
    }

    private sealed class MultilineInputHarness : RaviaComponent
    {
        public const uint AreaKey = 0x5200_0001u;
        public string Value { get; set; } = string.Empty;
        public bool BindValue { get; set; } = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(12f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            Style area = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(140f),
                Padding = Edges.All(10f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            bool controlled = BindValue && !string.IsNullOrEmpty(Value);
            uint idx = b.TextArea(
                in area,
                value: controlled ? Value : null,
                hasControlledValue: controlled,
                placeholderUtf8: "Notes..."u8,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: AreaKey,
                interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput,
                eventSlotId: 1);
            b.SetTestId(idx, selfId.Value, AreaKey, "area");
            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (BindValue && slotId == 1 && e.Kind == UiEventKind.Input && OwningHost is ComponentHost host)
            {
                Value = host.TextInputStates.GetTextString(Id.Value, AreaKey);
            }
        }
    }

    private sealed class ReadOnlyShortcutPassthroughHarness : RaviaComponent
    {
        public int DocumentUndoCount { get; private set; }
        private ShortcutMap? _shortcuts;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _shortcuts ??= new ShortcutMap().Bind(
                ShortcutChord.Primary(KeyCode.Z, allowInTextInput: true),
                () => DocumentUndoCount++);

            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
            };
            _ = b.BeginShortcutScope(in root, _shortcuts, active: true, componentId: selfId.Value, stableKey: 1u);

            Style roStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                MinHeight = Dimension.Px(44f),
                Padding = Edges.All(10f),
            };
            uint roNode = b.TextInput(
                in roStyle,
                value: "Read-only field",
                hasControlledValue: true,
                placeholderUtf8: ReadOnlySpan<byte>.Empty,
                isPassword: false,
                isReadOnly: true,
                componentId: selfId.Value,
                stableKey: 2u,
                interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput,
                eventSlotId: ElementNode.NoEventSlot);
            b.SetTestId(roNode, selfId.Value, 2u, "ro-input");

            b.EndShortcutScope();
        }
    }

    private enum ThrowStage
    {
        None = 0,
        InRender = 1,
        InOnInitialized = 2,
        InOnParametersSet = 3,
    }

    private sealed class GrandParentErrorBoundaryHarness : RaviaComponent
    {
        public ThrowStage ThrowMode { get; set; }
        public int GoodChildUnmounts { get; private set; }
        public bool LastGoodChildDisposed { get; private set; }
        public int CommittedPostPruneCallbacks { get; private set; }
        public int ErrorCallbackCount { get; private set; }
        public ErrorBoundary? Boundary => _middle?.Boundary;

        private MiddlePassthroughWrapper? _middle;
        private TrackedGoodChild? _cachedGoodChild;
        private ComponentId _cachedGoodChildId;
        private ThrowingDescendant? _throwingChild;
        private int _paramVersion = 1;

        public void TriggerChildOnlyDirty() => _throwingChild?.DirtySelf();

        public void BumpChildParam()
        {
            _paramVersion++;
            _middle?.DirtySelf();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 10f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            Style header = Style.Default with { FontSize = 16f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            uint hIdx = b.Text(in header, "Healthy Header"u8, selfId.Value, 2u);
            b.SetTestId(hIdx, selfId.Value, 2u, "header-banner");

            if (!b.TryGetChild(selfId, 1u, 10u, out MiddlePassthroughWrapper? middle, out ComponentId middleId))
            {
                middle = new MiddlePassthroughWrapper();
                middleId = b.MountChild(selfId, 1u, 10u, middle);
            }

            _middle = middle;
            middle.Version = _paramVersion;
            middle.OnError = new RaviaCallback<Exception>(this, static (owner, _) => ((GrandParentErrorBoundaryHarness)owner).ErrorCallbackCount++);
            middle.Body = new RenderFragment(this, selfId, static (object owner, scoped ref FrameBuilder fb, ComponentId lexicalOwnerId, uint _) =>
            {
                var self = (GrandParentErrorBoundaryHarness)owner;

                // 1. Mounted child under GrandParent's lexicalOwnerId rendered via direct cached RenderChild (without TryGetChild on Frame 2!).
                if (self._cachedGoodChild is null ||
                    fb.ComponentHost is not ComponentHost ch ||
                    !ch.TryGetComponent(self._cachedGoodChildId, out RaviaComponent? _))
                {
                    if (!fb.TryGetChild(lexicalOwnerId, 2u, 20u, out TrackedGoodChild? good, out ComponentId goodId))
                    {
                        good = new TrackedGoodChild(self);
                        goodId = fb.MountChild(lexicalOwnerId, 2u, 20u, good);
                    }

                    self._cachedGoodChild = good;
                    self._cachedGoodChildId = goodId;
                }

                fb.RenderChild(self._cachedGoodChild!, self._cachedGoodChildId, paramsChanged: false);
                fb.ComponentHost?.EnqueuePostPruneCallback(
                    new RaviaCallback(self, static o => ((GrandParentErrorBoundaryHarness)o).CommittedPostPruneCallbacks++));

                // 2. Inline lexical-parent preset loop animation (animate-spin), metadata, and keyed event BEFORE throw!
                Style spinStyle = Style.Default with
                {
                    Width = Dimension.Px(24f),
                    Height = Dimension.Px(24f),
                };
                VisualEffect fx = VisualEffect.Identity;
                bool hasFx = false;
                fb.ComponentHost?.Animations.ApplyPresetAnimation(lexicalOwnerId, 99u, ref spinStyle, ref fx, ref hasFx, PresetAnimation.Spin);
                if (hasFx)
                {
                    fb.AttachVisualEffect(ref spinStyle, in fx);
                }

                uint spinIdx = fb.Box(in spinStyle, lexicalOwnerId.Value, 99u, InteractionFlags.Clickable, 5);
                fb.SetTestId(spinIdx, lexicalOwnerId.Value, 99u, "leaked-inline");
                fb.SetAccessibilityRole(spinIdx, lexicalOwnerId.Value, 99u, AccessibilityRole.Status);
                fb.BindKeyedEvent(lexicalOwnerId, 99u, 5, UiEventKind.Click, 42, static (_, _, in _) => { });

                // 3. Throwing sibling child.
                if (!fb.TryGetChild(lexicalOwnerId, 3u, 30u, out ThrowingDescendant? bad, out ComponentId badId))
                {
                    bad = new ThrowingDescendant { Stage = self.ThrowMode };
                    badId = fb.MountChild(lexicalOwnerId, 3u, 30u, bad);
                }

                self._throwingChild = bad;
                bool changed = bad.Stage != self.ThrowMode || bad.Version != self._paramVersion;
                bad.Stage = self.ThrowMode;
                bad.Version = self._paramVersion;
                fb.RenderChild(bad, badId, paramsChanged: changed);
            });

            b.RenderChild(middle, middleId, paramsChanged: true);
            b.CloseBox();
        }

        private sealed class MiddlePassthroughWrapper : RaviaComponent
        {
            public RenderFragment Body { get; set; }
            public RaviaCallback<Exception> OnError { get; set; }
            public int Version { get; set; }
            public ErrorBoundary? Boundary { get; private set; }

            public void DirtySelf() => StateHasChanged();

            public override void Render(scoped ref FrameBuilder b)
            {
                ComponentId selfId = b.OwnerId;
                if (!b.TryGetChild(selfId, 1u, 1u, out ErrorBoundary? eb, out ComponentId ebId))
                {
                    eb = new ErrorBoundary();
                    ebId = b.MountChild(selfId, 1u, 1u, eb);
                }

                Boundary = eb;
                eb.ChildContent = Body;
                eb.OnError = OnError;
                eb.ErrorContent = new RenderFragment<Exception>(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId ownerId, uint _, in Exception ex) =>
                {
                    Style card = Style.Default with
                    {
                        Padding = Edges.All(12f),
                        Background = ColorToken.FromTheme(ThemeColorId.Surface),
                        BorderWidth = 1f,
                        BorderColor = ColorToken.FromTheme(ThemeColorId.Danger),
                    };
                    uint idx = fb.OpenBox(in card, ownerId.Value, 500u);
                    fb.SetTestId(idx, ownerId.Value, 500u, "error-fallback-card");
                    Style txt = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
                    _ = fb.Text(in txt, $"Isolated: {ex.Message}");
                    fb.CloseBox();
                });

                b.RenderChild(eb, ebId, paramsChanged: true);
            }
        }

        private sealed class TrackedGoodChild : RaviaComponent, IDisposable
        {
            private readonly GrandParentErrorBoundaryHarness _owner;

            public TrackedGoodChild(GrandParentErrorBoundaryHarness owner) => _owner = owner;

            public override void Render(scoped ref FrameBuilder b)
            {
                ComponentId selfId = b.OwnerId;
                Style box = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(48f) };
                uint idx = b.OpenScrollView(in box, ScrollDirection.Vertical, showScrollbar: false, selfId.Value, 1u);
                b.SetTestId(idx, selfId.Value, 1u, "leaked-child");
                _ = b.Text(Style.Default with { FontSize = 13f }, "Good Child Content"u8, selfId.Value, 2u);
                b.CloseScrollView();
            }

            public override void OnUnmount() => _owner.GoodChildUnmounts++;

            public void Dispose() => _owner.LastGoodChildDisposed = true;
        }

        private sealed class ThrowingDescendant : RaviaComponent
        {
            public ThrowStage Stage { get; set; }
            public int Version { get; set; }

            public void DirtySelf() => StateHasChanged();

            protected override void OnInitialized()
            {
                if (Stage == ThrowStage.InOnInitialized)
                {
                    throw new InvalidOperationException("Boom in OnInitialized");
                }
            }

            protected override void OnParametersSet()
            {
                if (Stage == ThrowStage.InOnParametersSet)
                {
                    throw new InvalidOperationException("Boom in OnParametersSet");
                }
            }

            public override void Render(scoped ref FrameBuilder b)
            {
                ComponentId selfId = b.OwnerId;
                Style partial = Style.Default with { Padding = Edges.All(4f) };
                _ = b.OpenBox(in partial, selfId.Value, 1u);
                if (Stage == ThrowStage.InRender)
                {
                    throw new InvalidOperationException("Boom in Render");
                }

                b.CloseBox();
            }
        }
    }

    private sealed class NestedErrorBoundaryHarness : RaviaComponent
    {
        public bool InnerShouldThrow { get; set; }
        public int OuterErrorCount { get; private set; }
        public int InnerErrorCount { get; private set; }
        private int _tick;

        public void ForceTick()
        {
            _tick++;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            if (!b.TryGetChild(selfId, 1u, 1u, out ErrorBoundary? outer, out ComponentId outerId))
            {
                outer = new ErrorBoundary();
                outerId = b.MountChild(selfId, 1u, 1u, outer);
            }

            outer.OnError = new RaviaCallback<Exception>(this, static (owner, _) => ((NestedErrorBoundaryHarness)owner).OuterErrorCount++);
            outer.ChildContent = new RenderFragment(this, selfId, static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                var self = (NestedErrorBoundaryHarness)owner;
                if (!fb.TryGetChild(ownerId, 2u, 2u, out ErrorBoundary? inner, out ComponentId innerId))
                {
                    inner = new ErrorBoundary();
                    innerId = fb.MountChild(ownerId, 2u, 2u, inner);
                }

                inner.OnError = new RaviaCallback<Exception>(self, static (o, _) => ((NestedErrorBoundaryHarness)o).InnerErrorCount++);
                inner.ChildContent = new RenderFragment(self, ownerId, static (object o, scoped ref FrameBuilder ib, ComponentId innerOwner, uint _) =>
                {
                    var s = (NestedErrorBoundaryHarness)o;
                    if (s.InnerShouldThrow)
                    {
                        throw new InvalidOperationException("Inner widget fault");
                    }

                    Style ok = Style.Default with
                    {
                        FontSize = 14f,
                        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                    };
                    uint idx = ib.Text(in ok, $"Inner healthy #{s._tick}", innerOwner.Value, 10u);
                    ib.SetTestId(idx, innerOwner.Value, 10u, "inner-healthy-text");
                });

                fb.RenderChild(inner, innerId, paramsChanged: true);
            });

            b.RenderChild(outer, outerId, paramsChanged: true);
            b.CloseBox();
        }
    }

    private sealed class SyncRecoverLoopHarness : RaviaComponent
    {
        public int MaximumErrorCount { get; set; } = 3;
        public int MaxFailuresBeforeSuccess { get; set; } = int.MaxValue;
        public int OnErrorCalls { get; private set; }
        private int _attempts;
        private ErrorBoundary? _eb;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out ErrorBoundary? eb, out ComponentId ebId))
            {
                eb = new ErrorBoundary();
                ebId = b.MountChild(selfId, 1u, 1u, eb);
            }

            _eb = eb;
            eb.MaximumErrorCount = MaximumErrorCount;
            eb.OnError = new RaviaCallback<Exception>(this, static (owner, _) =>
            {
                var self = (SyncRecoverLoopHarness)owner;
                self.OnErrorCalls++;
                self._eb?.Recover();
            });
            eb.ChildContent = new RenderFragment(this, selfId, static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                var self = (SyncRecoverLoopHarness)owner;
                self._attempts++;
                if (self._attempts <= self.MaxFailuresBeforeSuccess)
                {
                    throw new InvalidOperationException("Sync loop fault");
                }

                _ = fb.Text(Style.Default with { FontSize = 13f }, "Recovered synchronously"u8, ownerId.Value, 9u);
            });

            b.RenderChild(eb, ebId, paramsChanged: true);
        }
    }

    private sealed class CascadedHandleExceptionHarness : RaviaComponent
    {
        public ErrorBoundary? CapturedBoundary { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out ErrorBoundary? eb, out ComponentId ebId))
            {
                eb = new ErrorBoundary();
                ebId = b.MountChild(selfId, 1u, 1u, eb);
            }

            eb.ChildContent = new RenderFragment(this, selfId, static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                if (fb.TryReadCascadingValue(name: null, out ErrorBoundary? cascaded))
                {
                    ((CascadedHandleExceptionHarness)owner).CapturedBoundary = cascaded;
                }

                _ = fb.Text(Style.Default with { FontSize = 14f }, "Cascaded child"u8, ownerId.Value, 5u);
            });

            b.RenderChild(eb, ebId, paramsChanged: true);
        }
    }

    [Fact]
    public void ErrorBoundary_RollsBackScroll_TextInputWithMarkedIme_AndSelectionAreaTablesCleanly()
    {
        var harness = new SideTableRollbackHarness { ShouldFault = false };
        using var host = RaviaTestHost.Create(harness);

        int imeResetCalls = 0;
        host.ComponentHost.TextInputStates.SetExternalImeResetHandler(() => imeResetCalls++);

        // Frame 1 healthy: outer + inner + trailing controls all mounted. Verify inner input can hold marked IME preedit.
        UiTreeNode? innerInput = FindNodeByTestId(host.GetTree(), "rb-inner-input");
        Assert.NotNull(innerInput);
        TextInputStateTable.TextInputSlot? innerSlot = host.ComponentHost.TextInputStates.TryGetSlot(innerInput.ComponentId, innerInput.StableKey);
        Assert.NotNull(innerSlot);
        _ = innerSlot.Buffer.SetMarkedTextUtf8("かん"u8, 2, 0);
        Assert.True(innerSlot.Buffer.HasMarkedText);

        // Select text in trailing SelectionArea (areaIndex 2: after outer=0 and inner=1) so _activeAreaIndex > faulted inner area index!
        UiTreeNode? trailText = FindNodeByTestId(host.GetTree(), "rb-trail-sel-text");
        Assert.NotNull(trailText);
        Assert.True(host.ComponentHost.SelectionAreas.SelectAll(areaIndex: 2));

        // Frame 2 fault: inner subtree emits ScrollView, TextInput (already holding marked IME!), SelectionArea + OptOut, then throws!
        harness.ShouldFault = true;
        host.ComponentHost.MarkComponentDirty(host.RootId);
        _ = host.Pump();

        Assert.Equal(1, imeResetCalls);
        Assert.Null(host.ComponentHost.TextInputStates.TryGetSlot(innerInput.ComponentId, innerInput.StableKey));
        Assert.NotNull(FindNodeByTestId(host.GetTree(), "rb-outer-input"));
        Assert.NotNull(FindNodeByTestId(host.GetTree(), "rb-trail-sel-text"));
        Assert.Equal("Trailing selectable copy", host.GetSelectedText());

        // Also exercise TextInputStateTable.Editing programmatic APIs (TryPasteUtf8, TryMoveCaret, TryUndo, TryRedo, TryGetCaretInfo, read-only & unknown-key guards).
        TextInputStateTable table = host.ComponentHost.TextInputStates;
        UiTreeNode outerInput = FindNodeByTestId(host.GetTree(), "rb-outer-input")!;
        var ownerId = new ComponentId(outerInput.ComponentId);
        uint outerKey = outerInput.StableKey;

        Assert.False(table.TryGetCaretInfo(99999u, 99999u, out _, out _, out _, out _));
        Assert.False(table.TryUndo(new ComponentId(99999u), 99999u, host.ComponentHost));
        Assert.False(table.TryRedo(new ComponentId(99999u), 99999u, host.ComponentHost));
        Assert.False(table.TryPasteUtf8(new ComponentId(99999u), 99999u, "x"u8, host.ComponentHost));
        Assert.False(table.TryMoveCaret(ownerId, outerKey, direction: 0, word: false, extendSelection: false, host.ComponentHost));
        Assert.False(table.TryMoveCaret(new ComponentId(99999u), 99999u, direction: -1, word: false, extendSelection: false, host.ComponentHost));

        // Read-only input rejects programmatic mutations
        UiTreeNode roInput = FindNodeByTestId(host.GetTree(), "rb-ro-input")!;
        Assert.False(table.CanUndo(roInput.ComponentId, roInput.StableKey));
        Assert.False(table.CanRedo(roInput.ComponentId, roInput.StableKey));
        Assert.False(table.TryPasteUtf8(new ComponentId(roInput.ComponentId), roInput.StableKey, "nope"u8, host.ComponentHost));
        Assert.False(table.TryUndo(new ComponentId(roInput.ComponentId), roInput.StableKey, host.ComponentHost));
        Assert.False(table.TryRedo(new ComponentId(roInput.ComponentId), roInput.StableKey, host.ComponentHost));

        // Editable outer input with EventSlotId: paste ZWJ emoji, move caret left/right (including active marked IME unmark), Undo, Redo, CaretInfo
        TextInputStateTable.TextInputSlot outerSlot = table.TryGetSlot(outerInput.ComponentId, outerKey)!;
        _ = outerSlot.Buffer.SetMarkedTextUtf8("あ"u8, 1, 0);
        Assert.True(table.CanUndo(outerInput.ComponentId, outerKey));
        Assert.True(table.TryPasteUtf8(ownerId, outerKey, " 🇵🇱👨‍👩‍👧‍👦"u8, host.ComponentHost));
        Assert.True(harness.OuterInputEvents >= 1);
        Assert.True(table.TryGetCaretInfo(outerInput.ComponentId, outerKey, out int lenB, out int caretB, out int graphCnt, out int caretGraph));
        Assert.True(lenB > 5 && caretB == lenB && graphCnt >= 3 && caretGraph == graphCnt);

        _ = outerSlot.Buffer.SetMarkedTextUtf8("い"u8, 1, 0);
        Assert.True(table.TryMoveCaret(ownerId, outerKey, direction: -1, word: false, extendSelection: false, host.ComponentHost));
        Assert.True(table.TryMoveCaret(ownerId, outerKey, direction: 1, word: false, extendSelection: false, host.ComponentHost));

        _ = outerSlot.Buffer.SetMarkedTextUtf8("う"u8, 1, 0);
        Assert.True(table.TryUndo(ownerId, outerKey, host.ComponentHost));
        Assert.True(table.CanRedo(outerInput.ComponentId, outerKey));
        Assert.True(table.TryRedo(ownerId, outerKey, host.ComponentHost));

        _ = outerSlot.Buffer.SetMarkedTextUtf8("え"u8, 1, 0);
        Assert.False(table.TryRedo(ownerId, outerKey, host.ComponentHost));
    }

    private static UiTreeNode? FindNodeByTestId(UiTreeSnapshot tree, string testId)
    {
        for (int r = 0; r < tree.Roots.Count; r++)
        {
            UiTreeNode? hit = Search(tree.Roots[r], testId);
            if (hit is not null)
            {
                return hit;
            }
        }

        return null;

        static UiTreeNode? Search(UiTreeNode? node, string id)
        {
            if (node is null)
            {
                return null;
            }

            if (string.Equals(node.TestId, id, StringComparison.Ordinal))
            {
                return node;
            }

            for (int i = 0; i < node.Children.Count; i++)
            {
                UiTreeNode? hit = Search(node.Children[i], id);
                if (hit is not null)
                {
                    return hit;
                }
            }

            return null;
        }
    }

    private sealed class SideTableRollbackHarness : RaviaComponent
    {
        public bool ShouldFault { get; set; }
        public int OuterInputEvents { get; private set; }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Input)
            {
                OuterInputEvents++;
            }
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                GapRow = 6f,
            };
            Style box = Style.Default with { Width = Dimension.Px(220f), Height = Dimension.Px(44f) };
            Style txt = Style.Default with { FontSize = 13f };

            _ = b.OpenCol(in root, selfId.Value, 1u);

            // Outer healthy controls BEFORE ErrorBoundary
            _ = b.OpenScrollView(in box, ScrollDirection.Vertical, showScrollbar: true, componentId: selfId.Value, stableKey: 10u);
            _ = b.Text(in txt, "Outer scroll"u8, selfId.Value, 11u);
            b.CloseScrollView();

            uint outerIn = b.TextInput(in box, "outer", hasControlledValue: false, "Outer..."u8, componentId: selfId.Value, stableKey: 12u, eventSlotId: 1);
            b.SetTestId(outerIn, selfId.Value, 12u, "rb-outer-input");

            uint roIn = b.TextInput(in box, "ro", hasControlledValue: true, "ReadOnly"u8, isReadOnly: true, componentId: selfId.Value, stableKey: 19u);
            b.SetTestId(roIn, selfId.Value, 19u, "rb-ro-input");

            _ = b.BeginSelectionArea(in box, selfId.Value, 13u);
            _ = b.Text(in txt, "Outer selectable"u8, selfId.Value, 14u);
            _ = b.BeginSelectionOptOut(in box, selfId.Value, 15u);
            _ = b.Text(in txt, "Outer opt-out"u8, selfId.Value, 16u);
            b.EndSelectionOptOut();
            b.EndSelectionArea();

            // ErrorBoundary whose ChildContent touches ScrollStateTable, TextInputStateTable, and SelectionAreaStateTable before throwing
            if (!b.TryGetChild(selfId, 2u, 2u, out ErrorBoundary? eb, out ComponentId ebId))
            {
                eb = new ErrorBoundary();
                ebId = b.MountChild(selfId, 2u, 2u, eb);
            }

            eb.ChildContent = new RenderFragment(this, selfId, static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                var self = (SideTableRollbackHarness)owner;
                Style ibox = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(44f) };
                Style itxt = Style.Default with { FontSize = 13f };

                _ = fb.OpenScrollView(in ibox, ScrollDirection.Vertical, showScrollbar: true, componentId: ownerId.Value, stableKey: 50u);
                _ = fb.Text(in itxt, "Faulting scroll"u8, ownerId.Value, 51u);
                fb.CloseScrollView();

                uint nIn = fb.TextInput(in ibox, "inner", hasControlledValue: false, "Inner..."u8, componentId: ownerId.Value, stableKey: 52u);
                fb.SetTestId(nIn, ownerId.Value, 52u, "rb-inner-input");

                _ = fb.BeginSelectionArea(in ibox, ownerId.Value, 53u);
                _ = fb.Text(in itxt, "Faulting selection"u8, ownerId.Value, 54u);
                _ = fb.BeginSelectionOptOut(in ibox, ownerId.Value, 55u);
                _ = fb.Text(in itxt, "Faulting opt-out"u8, ownerId.Value, 56u);
                fb.EndSelectionOptOut();
                fb.EndSelectionArea();

                if (self.ShouldFault)
                {
                    throw new InvalidOperationException("Mid-render side-table rollback fault");
                }
            });
            b.RenderChild(eb, ebId, paramsChanged: true);

            // Trailing healthy SelectionArea + OptOut AFTER ErrorBoundary (exercises compaction of surviving higher indices)
            _ = b.BeginSelectionArea(in box, selfId.Value, 90u);
            uint nTrail = b.Text(in txt, "Trailing selectable copy"u8, selfId.Value, 91u);
            b.SetTestId(nTrail, selfId.Value, 91u, "rb-trail-sel-text");
            _ = b.BeginSelectionOptOut(in box, selfId.Value, 92u);
            _ = b.Text(in txt, "Trailing opt-out"u8, selfId.Value, 93u);
            b.EndSelectionOptOut();
            b.EndSelectionArea();

            b.CloseCol();
        }
    }
}
