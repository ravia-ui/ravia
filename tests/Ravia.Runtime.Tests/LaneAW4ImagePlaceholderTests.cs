using System.Diagnostics;
using Xunit;
using static Ravia.Tests.LaneAW4ImagePlaceholderTestsSupport;

namespace Ravia.Runtime.Tests;

public sealed class LaneAW4ImagePlaceholderTests
{
    private const string EvanWallaceCanonicalThumbHash = "1QcSHQRnh493V4dIh4eXh1h4kJUI";
    private const string PortraitThumbHash = "3XUFTApwR4eHeIeHd4iGjzcIeA==";
    private const string AlphaThumbHash25B = "5vOABQA3+mx2d4eEqMCHBHh3CFiIh3CJWA==";
    private const string Panoramic21x9ThumbHash = "XGcCwqKPdXmIeHd3f4j4iIg=";
    private const string CanonicalBlurHash = "LEHV6nWB2yk8pyo0adR*.7kCMdnj";

    // Must-Fail Test #1
    [Fact]
    public void ThumbHashAndBlurHash_DecodeCanonicalVectors_Panoramic_LinearToSrgb_AndZeroGc()
    {
        Span<byte> rgba = stackalloc byte[ThumbHashDecoder.MaxRgbaBytes];

        // 1. Canonical Evan Wallace ThumbHash (unpadded 21 B)
        Assert.True(ThumbHashDecoder.TryDecodeBase64(EvanWallaceCanonicalThumbHash, rgba, out int ewW, out int ewH));
        Assert.InRange(ewW, 1, ThumbHashDecoder.MaxWidth);
        Assert.InRange(ewH, 1, ThumbHashDecoder.MaxHeight);
        Assert.True(ThumbHashDecoder.TryGetAspectRatioBase64(EvanWallaceCanonicalThumbHash, out float ewRatio));
        Assert.True(ewRatio > 0f && float.IsFinite(ewRatio));

        // 2. Landscape (32x16 -> 7:4) and Portrait (16x32 -> 4:7)
        Assert.True(ThumbHashDecoder.TryDecodeBase64(LandscapeThumbHash, rgba, out int landW, out int landH));
        Assert.True(landW > landH, $"Expected landscape w>h, got {landW}x{landH}");
        Assert.True(ThumbHashDecoder.TryGetAspectRatioBase64(LandscapeThumbHash, out float landRatio));
        Assert.InRange(landRatio, 1.5f, 2.0f);

        Assert.True(ThumbHashDecoder.TryDecodeBase64(PortraitThumbHash, rgba, out int portW, out int portH));
        Assert.True(portH > portW, $"Expected portrait h>w, got {portW}x{portH}");
        Assert.True(ThumbHashDecoder.TryGetAspectRatioBase64(PortraitThumbHash, out float portRatio));
        Assert.InRange(portRatio, 0.5f, 0.7f);

        // 3. Exact 25-byte alpha ThumbHash (5x5 with alpha): transparent corners, opaque blue center.
        Assert.True(ThumbHashDecoder.TryDecodeBase64(AlphaThumbHash25B, rgba, out int alphaW, out int alphaH));
        Assert.Equal(32, alphaW);
        Assert.Equal(32, alphaH);
        int cornerAlpha = rgba[3];
        int centerOffset = ((alphaH / 2) * alphaW + (alphaW / 2)) * 4;
        int centerAlpha = rgba[centerOffset + 3];
        int centerR = rgba[centerOffset];
        int centerB = rgba[centerOffset + 2];
        Assert.True(cornerAlpha < 120, $"Expected transparent corner alpha < 120, got {cornerAlpha}");
        Assert.True(centerAlpha > 200, $"Expected opaque center alpha > 200, got {centerAlpha}");
        Assert.True(centerB > centerR + 80, $"Expected blue-dominant center, got R={centerR} B={centerB}");

        // 4. 21:9 panoramic ThumbHash (rawLx=7, rawLy=2 < 3): aspect from unclamped rawLx/rawLy == 3.5,
        //    L-AC decoded with clamped Math.Max(3, rawLy) == 3 preserving red-left / blue-right gradient!
        Assert.True(ThumbHashDecoder.TryGetAspectRatioBase64(Panoramic21x9ThumbHash, out float panoRatio));
        Assert.InRange(panoRatio, 3.49f, 3.51f);
        Assert.True(ThumbHashDecoder.TryDecodeBase64(Panoramic21x9ThumbHash, rgba, out int panoW, out int panoH));
        Assert.Equal(32, panoW);
        Assert.Equal(9, panoH);
        int leftIdx = ((panoH / 2) * panoW + 2) * 4;
        int rightIdx = ((panoH / 2) * panoW + (panoW - 3)) * 4;
        Assert.True(rgba[leftIdx] > rgba[leftIdx + 2] + 80, $"Expected red-dominant left half, got RGB=({rgba[leftIdx]},{rgba[leftIdx + 1]},{rgba[leftIdx + 2]})");
        Assert.True(rgba[rightIdx + 2] > rgba[rightIdx] + 80, $"Expected blue-dominant right half, got RGB=({rgba[rightIdx]},{rgba[rightIdx + 1]},{rgba[rightIdx + 2]})");

        // 5. Canonical Wolt BlurHash + perceptual sRGB LUT check
        Assert.True(BlurHashDecoder.TryDecode(CanonicalBlurHash, BlurHashDecoder.DefaultWidth, BlurHashDecoder.DefaultHeight, rgba));
        int nonZeroRgb = 0;
        for (int i = 0; i < BlurHashDecoder.DefaultRgbaBytes; i += 4)
        {
            Assert.Equal(255, rgba[i + 3]);
            if (rgba[i] > 0 || rgba[i + 1] > 0 || rgba[i + 2] > 0)
            {
                nonZeroRgb++;
            }
        }

        Assert.True(nonZeroRgb > 500, "Expected non-trivial decoded BlurHash image.");

        // Verify 4096-entry LinearToSrgb LUT reproduces exact IEC 61966-2-1 perceptual sRGB on 1x1 DC.
        // DC = (188, 188, 188) sRGB -> SrgbToLinear -> LinearToSrgb round-trips within +/-1 LSB.
        string grayHash = BuildSingleColorBlurHash(188, 128, 64);
        Assert.True(BlurHashDecoder.TryDecode(grayHash, 4, 4, rgba));
        Assert.InRange(rgba[0], (byte)187, (byte)189);
        Assert.InRange(rgba[1], (byte)127, (byte)129);
        Assert.InRange(rgba[2], (byte)63, (byte)65);
        Assert.Equal(255, rgba[3]);

        // 6. Zero-GC & latency check over 100 iterations (warmed up above).
        var sw = Stopwatch.StartNew();
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            Assert.True(ThumbHashDecoder.TryDecodeBase64(AlphaThumbHash25B, rgba, out _, out _));
            Assert.True(ThumbHashDecoder.TryDecodeBase64(Panoramic21x9ThumbHash, rgba, out _, out _));
            Assert.True(BlurHashDecoder.TryDecode(CanonicalBlurHash, 32, 32, rgba));
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        sw.Stop();
        Assert.Equal(0L, gcDelta);
#if DEBUG
        // Debug + Coverlet IL instrumentation adds ~20x loop overhead; Release stays well under < 0.05 ms.
        const double maxMsPerDecode = 5.0;
#else
        const double maxMsPerDecode = 1.0;
#endif
        Assert.True(sw.Elapsed.TotalMilliseconds / 300.0 < maxMsPerDecode, $"Expected < {maxMsPerDecode:F1} ms per decode, got {sw.Elapsed.TotalMilliseconds / 300.0:F3} ms.");
    }

    // Must-Fail Test #2
    [Fact]
    public void PlaceholderDecoders_MalformedInputs_SyntaxOnlyNegativeCache_AndZeroGc()
    {
        Span<byte> rgba = stackalloc byte[ThumbHashDecoder.MaxRgbaBytes];
        Span<byte> tiny = stackalloc byte[8];

        // Malformed ThumbHash base64 & raw inputs (zero exceptions).
        Assert.False(ThumbHashDecoder.TryDecodeBase64("", rgba, out _, out _));
        Assert.False(ThumbHashDecoder.TryDecodeBase64("   ", rgba, out _, out _));
        Assert.False(ThumbHashDecoder.TryDecodeBase64(" " + LandscapeThumbHash, rgba, out _, out _));
        Assert.False(ThumbHashDecoder.TryDecodeBase64(LandscapeThumbHash + " ", rgba, out _, out _));
        Assert.False(ThumbHashDecoder.TryDecodeBase64("AAAAA", rgba, out _, out _)); // len % 4 == 1
        Assert.False(ThumbHashDecoder.TryDecodeBase64("!!!!", rgba, out _, out _));
        Assert.False(ThumbHashDecoder.TryDecodeBase64("====", rgba, out _, out _));
        Assert.False(ThumbHashDecoder.TryDecodeBase64("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", rgba, out _, out _)); // 27 B > 25 B
        Assert.False(ThumbHashDecoder.TryDecodeBase64(LandscapeThumbHash, tiny, out _, out _)); // undersized destination

        // Raw binary invalid header cases: < 5 B, > 25 B, rawMinor == 0, rawMinor > major (hasAlpha with rawMinor 6/7), truncated/trailing garbage.
        Assert.False(ThumbHashDecoder.TryDecode([1, 2, 3, 4], rgba, out _, out _));
        Assert.False(ThumbHashDecoder.TryDecode(new byte[26], rgba, out _, out _));
        Assert.False(ThumbHashDecoder.TryGetAspectRatio([1, 2, 3, 4], out _));
        Assert.False(ThumbHashDecoder.TryGetAspectRatio(new byte[26], out _));

        // rawMinor == 0
        byte[] minorZero = Convert.FromBase64String(LandscapeThumbHash);
        minorZero[3] = (byte)(minorZero[3] & ~7);
        Assert.False(ThumbHashDecoder.TryDecode(minorZero, rgba, out _, out _));
        Assert.False(ThumbHashDecoder.TryGetAspectRatio(minorZero, out _));

        // hasAlpha == true with rawMinor == 6 (> major == 5) and rawMinor == 7 (> major == 5)
        byte[] alphaMinor6 = Convert.FromBase64String(AlphaThumbHash25B);
        alphaMinor6[3] = (byte)((alphaMinor6[3] & ~7) | 6);
        Assert.False(ThumbHashDecoder.TryDecode(alphaMinor6, rgba, out _, out _));
        Assert.False(ThumbHashDecoder.TryGetAspectRatio(alphaMinor6, out _));
        alphaMinor6[3] = (byte)((alphaMinor6[3] & ~7) | 7);
        Assert.False(ThumbHashDecoder.TryDecode(alphaMinor6, rgba, out _, out _));

        // Trailing garbage byte / truncated AC byte
        byte[] validLand = Convert.FromBase64String(LandscapeThumbHash);
        byte[] withGarbage = [.. validLand, 0x00];
        Assert.False(ThumbHashDecoder.TryDecode(withGarbage, rgba, out _, out _));
        Assert.False(ThumbHashDecoder.TryDecode(validLand.AsSpan(0, validLand.Length - 1), rgba, out _, out _));

        // Malformed BlurHash inputs
        Assert.False(BlurHashDecoder.TryDecode("", 32, 32, rgba));
        Assert.False(BlurHashDecoder.TryDecode("12345", 32, 32, rgba));
        Assert.False(BlurHashDecoder.TryDecode("LEHV6nWB2yk8pyo0adR*.7kCMdn", 32, 32, rgba)); // wrong length
        Assert.False(BlurHashDecoder.TryDecode("LEHV6nWB2yk8pyo0adR*.7kCMdnjX", 32, 32, rgba)); // wrong length
        Assert.False(BlurHashDecoder.TryDecode("~00000", 32, 32, rgba)); // sizeFlag == 82 (> 80)
        Assert.False(BlurHashDecoder.TryDecode("LEHV6nWB2yk8pyo0adR*.7kCMd\u00FFj", 32, 32, rgba)); // non-ASCII
        Assert.False(BlurHashDecoder.TryDecode("LEHV6nWB2yk8pyo0adR*.7kCMd j", 32, 32, rgba)); // invalid ASCII space
        Assert.False(BlurHashDecoder.TryDecode(CanonicalBlurHash, 0, 32, rgba));
        Assert.False(BlurHashDecoder.TryDecode(CanonicalBlurHash, 32, 65, rgba));
        Assert.False(BlurHashDecoder.TryDecode(CanonicalBlurHash, 32, 32, tiny));
        Assert.False(BlurHashDecoder.TryDecode(CanonicalBlurHash, 32, 32, rgba, punch: 0f));
        Assert.False(BlurHashDecoder.TryDecode(CanonicalBlurHash, 32, 32, rgba, punch: float.NaN));

        // Zero-GC check on malformed paths
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++)
        {
            Assert.False(ThumbHashDecoder.TryDecodeBase64("not-valid-thumbhash!", rgba, out _, out _));
            Assert.False(BlurHashDecoder.TryDecode("bad-blurhash", 32, 32, rgba));
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);

        // Syntax-only negative cache in ImageCacheManager:
        var mockBackend = new MockPlaceholderDecoderBackend { AllowStage = true };
        using var manager = new ImageCacheManager(mockBackend);

        // 1. Invalid syntax is cached once (PlaceholderEntryCount == 1); fallback to valid BlurHash works.
        ImageHandle fallbackHandle = manager.ResolveOrDecodePlaceholder("bad!thumb", CanonicalBlurHash, currentFrame: 1u, out float aspect);
        Assert.True(fallbackHandle.IsValid);
        Assert.Equal(0f, aspect);
        Assert.Equal(2, manager.PlaceholderEntryCount); // 1 negative ThumbHash + 1 valid BlurHash
        Assert.Equal(1, mockBackend.StageCount);

        // Repeated bad-syntax lookup hits negative cache with 0 B GC.
        long negGcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            ImageHandle h = manager.ResolveOrDecodePlaceholder("bad!thumb", null, currentFrame: 1u, out _);
            Assert.False(h.IsValid);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - negGcBefore);

        // 2. Transient staging failure (AllowStage = false) on a VALID hash must NOT poison negative cache!
        mockBackend.AllowStage = false;
        ImageHandle rejected = manager.ResolveOrDecodePlaceholder(LandscapeThumbHash, null, currentFrame: 2u, out float validAspect);
        Assert.False(rejected.IsValid);
        Assert.InRange(validAspect, 1.5f, 2.0f);
        Assert.Equal(2, manager.PlaceholderEntryCount); // Not inserted as Failed!

        // Once backend staging recovers, the same valid hash stages immediately.
        mockBackend.AllowStage = true;
        ImageHandle recovered = manager.ResolveOrDecodePlaceholder(LandscapeThumbHash, null, currentFrame: 3u, out float recoveredAspect);
        Assert.True(recovered.IsValid);
        Assert.InRange(recoveredAspect, 1.5f, 2.0f);
        Assert.Equal(3, manager.PlaceholderEntryCount);
    }

    private static string BuildSingleColorBlurHash(byte r, byte g, byte b)
    {
        const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz#$%*+,-.:;=?@[]^_{|}~";
        int dc = (r << 16) | (g << 8) | b;
        char[] chars = new char[6];
        chars[0] = '0'; // 1x1
        chars[1] = '0'; // maxValue
        for (int i = 3; i >= 0; i--)
        {
            chars[2 + i] = alphabet[dc % 83];
            dc /= 83;
        }

        return new string(chars);
    }
}
