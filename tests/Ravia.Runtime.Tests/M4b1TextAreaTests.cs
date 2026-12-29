using Xunit;

namespace Ravia.Runtime.Tests;

public sealed class M4b1TextAreaTests
{
    [Fact]
    public void TextInputBuffer_MultilineNormalizationAndLineNavigation()
    {
        var buf = new TextInputBuffer { IsMultiline = true };
        buf.SetUtf8("Line 1\r\nLine 2\rLine 3"u8);
        Assert.Equal("Line 1\nLine 2\nLine 3", buf.GetString());

        Assert.True(buf.MoveLineStart(extendSelection: false));
        Assert.Equal("Line 1\nLine 2\n".Length, buf.CaretByteIndex);

        Assert.True(buf.MoveLineEnd(extendSelection: true));
        Assert.Equal("Line 3", System.Text.Encoding.UTF8.GetString(buf.SelectedUtf8Span));

        Assert.True(buf.InsertUtf8("Updated\r\nNext"u8));
        Assert.Equal("Line 1\nLine 2\nUpdated\nNext", buf.GetString());

        // IME preedit preserves newlines in multiline mode.
        Assert.True(buf.SetMarkedTextUtf8("a\nb"u8, 0, 3));
        Assert.True(buf.CommitMarkedTextUtf8("c\nd"u8));
        Assert.EndsWith("c\nd", buf.GetString(), StringComparison.Ordinal);

        // Native overlay UTF-8 sync preserves newlines.
        Assert.True(buf.ApplyNativeOverlayUtf8("One\r\nTwo"u8, 4, 3));
        Assert.Equal("One\nTwo", buf.GetString());
        Assert.Equal("Two", System.Text.Encoding.UTF8.GetString(buf.SelectedUtf8Span));
    }

}
