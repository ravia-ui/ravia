using Xunit;

namespace Ravia.Controls.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW3bSplitColorTests
{
    [Fact]
    public void RgbaColor_RoundTripAll_RgbHsvAndHex()
    {
        // RGB → HSV → RGB is byte-exact for every 24-bit color (bytes are the source of truth).
        long hsvBad = 0;
        long hexBad = 0;
        Parallel.For(0, 256, r =>
        {
            long localHsv = 0;
            long localHex = 0;
            Span<byte> buf = stackalloc byte[9];
            for (int g = 0; g < 256; g++)
            {
                for (int bl = 0; bl < 256; bl++)
                {
                    var c = new RgbaColor((byte)r, (byte)g, (byte)bl);
                    c.ToHsv(out float h, out float s, out float v);
                    if (RgbaColor.FromHsv(h, s, v) != c)
                    {
                        localHsv++;
                    }

                    // Hex: alpha ∈ {0, 128, 255} with alpha, plus the 6-digit form.
                    for (int ai = 0; ai < 3; ai++)
                    {
                        RgbaColor ca = c with { A = ai == 0 ? (byte)0 : ai == 1 ? (byte)128 : (byte)255 };
                        int len = ca.FormatHex(buf, includeAlpha: true);
                        if (len != 9 || !RgbaColor.TryParseHex(buf[..len], out RgbaColor parsed) || parsed != ca)
                        {
                            localHex++;
                        }
                    }

                    int len6 = c.FormatHex(buf, includeAlpha: false);
                    if (len6 != 7 || !RgbaColor.TryParseHex(buf[..len6], out RgbaColor p6) || p6 != c)
                    {
                        localHex++;
                    }
                }
            }

            Interlocked.Add(ref hsvBad, localHsv);
            Interlocked.Add(ref hexBad, localHex);
        });
        Assert.Equal(0, hsvBad);
        Assert.Equal(0, hexBad);

        Span<byte> one = stackalloc byte[9];
        for (int a = 0; a < 256; a++)
        {
            var c = new RgbaColor(0x12, 0x34, 0x56, (byte)a);
            int len = c.FormatHex(one, includeAlpha: true);
            Assert.True(RgbaColor.TryParseHex(one[..len], out RgbaColor parsed));
            Assert.Equal(c, parsed);
            Assert.Equal(c, RgbaColor.FromRgba8(c.ToRgba8()));
        }

        Assert.True(RgbaColor.TryParseHex(" #abc ".AsSpan(), out RgbaColor shortForm));
        Assert.Equal(new RgbaColor(0xAA, 0xBB, 0xCC), shortForm);
        Assert.True(RgbaColor.TryParseHex("abcd"u8, out RgbaColor shortAlpha));
        Assert.Equal(new RgbaColor(0xAA, 0xBB, 0xCC, 0xDD), shortAlpha);
        Assert.False(RgbaColor.TryParseHex("#12345"u8, out _));
        Assert.False(RgbaColor.TryParseHex("#GG0000"u8, out _));
        Assert.False(RgbaColor.TryParseHex("#ÄÄ0000".AsSpan(), out _));
        Assert.Equal(0, new RgbaColor(1, 2, 3).FormatHex(stackalloc byte[4], includeAlpha: false));
        Assert.Equal(new RgbaColor(255, 0, 0), RgbaColor.FromHsv(360f, 1f, 1f));
        Assert.Equal(new RgbaColor(0, 0, 0), RgbaColor.FromHsv(float.NaN, float.NaN, float.NaN));
        Assert.Equal(ColorToken.FromHexRgba(0x112233FFu), new RgbaColor(0x11, 0x22, 0x33).ToColorToken());
        Assert.InRange(ColorPicker.CheckerCellSize(2000f, 40f), 8, 512);
    }
}
