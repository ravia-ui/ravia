using System.Text;
using Xunit;

namespace Ravia.Runtime.Tests;

public sealed class TextInputTests
{
    [Fact]
    public void TextInputBuffer_Utf8ScalarEditing_WordNav_Sanitize_SyncExternal_AndPasswordMask()
    {
        var buf = new TextInputBuffer();

        // Insert multi-byte UTF-8 with CR/LF sanitized out; invalid UTF-8 rejected.
        Assert.False(buf.InsertUtf8([0xFF, 0xFE]));
        Assert.False(buf.InsertUtf8("\r\n"u8));
        Assert.True(buf.InsertUtf8("café\r\n 🚀"u8));
        Assert.Equal("café 🚀", buf.GetString());
        Assert.True(buf.IsDirtySinceFocus);

        // Password mask: 6 scalars ('c','a','f','é',' ','🚀') -> 6 × '·' (2 bytes each = 12 bytes).
        Assert.Equal(6, buf.CountScalarsUpTo(buf.LengthBytes));
        Assert.Equal(12, buf.GetPasswordMaskByteLength());
        Span<byte> mask = stackalloc byte[16];
        int maskBytes = buf.WritePasswordMaskUtf8(mask);
        Assert.Equal("······", Encoding.UTF8.GetString(mask[..maskBytes]));
        Assert.Equal(0, buf.ScalarIndexToByteOffset(0));
        Assert.Equal(Encoding.UTF8.GetByteCount("café "), buf.ScalarIndexToByteOffset(5));

        // Scalar navigation left across 4-byte emoji, space, and 2-byte 'é'.
        Assert.True(buf.MoveLeft(extendSelection: false));
        Assert.Equal(Encoding.UTF8.GetByteCount("café "), buf.CaretByteIndex);
        Assert.True(buf.MoveLeft(extendSelection: true, word: true));
        Assert.Equal("café ", Encoding.UTF8.GetString(buf.SelectedUtf8Span));

        // Delete selection and insert replacement.
        Assert.True(buf.InsertUtf8("Hi "u8));
        Assert.Equal("Hi 🚀", buf.GetString());

        // Word-forward, DeleteBackward, DeleteForward, Home, End, SelectAll.
        Assert.True(buf.MoveHome(extendSelection: false));
        Assert.True(buf.MoveRight(extendSelection: false, word: true));
        Assert.Equal(3, buf.CaretByteIndex);
        Assert.True(buf.DeleteForward()); // removes 🚀
        Assert.Equal("Hi ", buf.GetString());
        Assert.True(buf.DeleteBackward(word: true)); // removes "Hi "
        Assert.Equal(string.Empty, buf.GetString());
        Assert.False(buf.DeleteBackward());
        Assert.False(buf.DeleteForward());

        // Controlled SyncExternalValue echo-back vs override + SetUtf8 + Clear.
        buf.SyncExternalValue("one\ntwo");
        Assert.Equal("onetwo", buf.GetString());
        buf.SyncExternalValue("onetwo"); // identical value -> no-op
        Assert.Equal("onetwo", buf.GetString());
        buf.SetUtf8("alpha beta"u8);
        Assert.True(buf.SelectAll());
        Assert.Equal("alpha beta", Encoding.UTF8.GetString(buf.SelectedUtf8Span));
        Assert.True(buf.DeleteSelection());
        Assert.Equal(string.Empty, buf.GetString());
        buf.Clear();
        Assert.Equal(0, buf.LengthBytes);
    }

}
