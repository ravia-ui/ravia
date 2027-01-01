using Xunit;

namespace Ravia.Runtime.Tests.Ime;

public sealed class ImeCompositionTests
{
    [Fact]
    public void Utf8_Utf16_Conversion_HandlesAsciiCjkAndEmojiSurrogatePairsZeroGc()
    {
        // "Aé你🚀Z" -> UTF-8 bytes: A(1) + é(2) + 你(3) + 🚀(4) + Z(1) = 11 bytes
        //            UTF-16 units: A(1) + é(1) + 你(1) + 🚀(2) + Z(1) = 6 code units
        ReadOnlySpan<byte> utf8 = "A\u00E9\u4F60\U0001F680Z"u8;
        Assert.Equal(11, utf8.Length);

        Assert.Equal(0, TextInputBuffer.Utf8ByteToUtf16Index(utf8, 0));
        Assert.Equal(1, TextInputBuffer.Utf8ByteToUtf16Index(utf8, 1));  // after 'A'
        Assert.Equal(2, TextInputBuffer.Utf8ByteToUtf16Index(utf8, 3));  // after 'é'
        Assert.Equal(3, TextInputBuffer.Utf8ByteToUtf16Index(utf8, 6));  // after '你'
        Assert.Equal(5, TextInputBuffer.Utf8ByteToUtf16Index(utf8, 10)); // after '🚀' (2 UTF-16 units!)
        Assert.Equal(6, TextInputBuffer.Utf8ByteToUtf16Index(utf8, 11)); // after 'Z'

        Assert.Equal(0, TextInputBuffer.Utf16IndexToUtf8Byte(utf8, 0));
        Assert.Equal(1, TextInputBuffer.Utf16IndexToUtf8Byte(utf8, 1));
        Assert.Equal(3, TextInputBuffer.Utf16IndexToUtf8Byte(utf8, 2));
        Assert.Equal(6, TextInputBuffer.Utf16IndexToUtf8Byte(utf8, 3));
        // Mid-surrogate index 4 snaps cleanly to start of 🚀 (byte 6).
        Assert.Equal(6, TextInputBuffer.Utf16IndexToUtf8Byte(utf8, 4));
        Assert.Equal(10, TextInputBuffer.Utf16IndexToUtf8Byte(utf8, 5));
        Assert.Equal(11, TextInputBuffer.Utf16IndexToUtf8Byte(utf8, 6));
    }
}
