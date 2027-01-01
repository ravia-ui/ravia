using System.Diagnostics;
using Xunit;

namespace Ravia.Runtime.Tests;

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
}
