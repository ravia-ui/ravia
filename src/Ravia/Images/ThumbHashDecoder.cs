namespace Ravia;

/// <summary>
/// Pure-C#, zero-GC decoder for Evan Wallace's compact <c>ThumbHash</c> image placeholder format.
/// Decodes base64 or raw binary hashes directly into caller-provided <c>stackalloc</c> straight-alpha
/// perceptual sRGB <c>RGBA8</c> buffers (<c>&lt;= 32×32</c>) with zero managed heap allocations and
/// zero exceptions on malformed inputs.
/// </summary>
public static class ThumbHashDecoder
{
    /// <summary>Maximum decoded image width in pixels (<c>32</c>).</summary>
    public const int MaxWidth = 32;

    /// <summary>Maximum decoded image height in pixels (<c>32</c>).</summary>
    public const int MaxHeight = 32;

    /// <summary>Maximum decoded <c>RGBA8</c> payload size in bytes (<c>32 × 32 × 4 = 4,096</c>).</summary>
    public const int MaxRgbaBytes = MaxWidth * MaxHeight * 4;

    /// <summary>
    /// Maximum valid binary <c>ThumbHash</c> length in bytes (<c>25</c>: <c>5×5</c> with alpha =
    /// <c>6 + 19 = 25 B</c>; <c>7×7</c> opaque = <c>5 + 19 = 24 B</c>).
    /// </summary>
    public const int MaxDecodedHashBytes = 25;

    private const int MaxBase64Length = 36;
    private const int MaxFreqCount = 7;
    private const int MaxLAcCount = 27;
    private const int MaxPqAcCount = 5;
    private const int MaxAAcCount = 14;

    // 128-entry ASCII lookup table for standard Base64 ('A'-'Z' => 0..25, 'a'-'z' => 26..51, '0'-'9' => 52..61, '+' => 62, '/' => 63).
    private static ReadOnlySpan<sbyte> Base64Lut =>
    [
        -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
        -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
        -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, 62, -1, -1, -1, 63,
        52, 53, 54, 55, 56, 57, 58, 59, 60, 61, -1, -1, -1, -1, -1, -1,
        -1,  0,  1,  2,  3,  4,  5,  6,  7,  8,  9, 10, 11, 12, 13, 14,
        15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, -1, -1, -1, -1, -1,
        -1, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40,
        41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, -1, -1, -1, -1, -1,
    ];

    /// <summary>
    /// Decodes a standard Base64 <c>ThumbHash</c> string (padded or unpadded, no whitespace) into
    /// <paramref name="rgbaDestination"/> as straight-alpha perceptual sRGB <c>RGBA8</c> pixels (0 B GC).
    /// </summary>
    /// <param name="base64">Standard Base64-encoded <c>ThumbHash</c> characters.</param>
    /// <param name="rgbaDestination">Destination buffer (at least <c>width × height × 4</c> bytes; <see cref="MaxRgbaBytes"/> always suffices).</param>
    /// <param name="width">Decoded placeholder width in <c>1..32</c> on success; <c>0</c> on failure.</param>
    /// <param name="height">Decoded placeholder height in <c>1..32</c> on success; <c>0</c> on failure.</param>
    /// <returns><c>true</c> when <paramref name="base64"/> is a valid <c>ThumbHash</c> and pixels were written; otherwise <c>false</c>.</returns>
    public static bool TryDecodeBase64(
        ReadOnlySpan<char> base64,
        Span<byte> rgbaDestination,
        out int width,
        out int height) =>
        TryDecodeBase64(base64, rgbaDestination, out width, out height, out _);

    internal static bool TryDecodeBase64(
        ReadOnlySpan<char> base64,
        Span<byte> rgbaDestination,
        out int width,
        out int height,
        out float aspectRatio)
    {
        Span<byte> hashBytes = stackalloc byte[MaxDecodedHashBytes];
        if (!TryDecodeStrictBase64(base64, hashBytes, out int byteLen))
        {
            width = 0;
            height = 0;
            aspectRatio = 0f;
            return false;
        }

        return TryDecodeCore(hashBytes[..byteLen], rgbaDestination, out width, out height, out aspectRatio);
    }

    /// <summary>
    /// Decodes a raw binary <c>ThumbHash</c> buffer into <paramref name="rgbaDestination"/> as
    /// straight-alpha perceptual sRGB <c>RGBA8</c> pixels (0 B GC).
    /// </summary>
    /// <param name="hash">Raw <c>ThumbHash</c> bytes (<c>5..25</c> bytes).</param>
    /// <param name="rgbaDestination">Destination buffer (at least <c>width × height × 4</c> bytes).</param>
    /// <param name="width">Decoded placeholder width in <c>1..32</c> on success; <c>0</c> on failure.</param>
    /// <param name="height">Decoded placeholder height in <c>1..32</c> on success; <c>0</c> on failure.</param>
    /// <returns><c>true</c> when <paramref name="hash"/> is structurally valid and pixels were written; otherwise <c>false</c>.</returns>
    public static bool TryDecode(
        ReadOnlySpan<byte> hash,
        Span<byte> rgbaDestination,
        out int width,
        out int height) =>
        TryDecodeCore(hash, rgbaDestination, out width, out height, out _);

    private static bool TryDecodeCore(
        ReadOnlySpan<byte> hash,
        Span<byte> rgbaDestination,
        out int width,
        out int height,
        out float aspectRatio)
    {
        width = 0;
        height = 0;
        aspectRatio = 0f;

        if (!TryParseHeader(
                hash,
                out uint header24,
                out uint header16,
                out bool hasAlpha,
                out int rawLx,
                out int rawLy))
        {
            return false;
        }

        float ratio = (float)rawLx / rawLy;
        int w = Math.Max(1, (int)MathF.Round(ratio > 1f ? 32f : 32f * ratio));
        int h = Math.Max(1, (int)MathF.Round(ratio > 1f ? 32f / ratio : 32f));
        if (rgbaDestination.Length < w * h * 4)
        {
            return false;
        }

        // Clamped L-channel AC counts match Evan Wallace's reference decoder for 21:9+ panoramas.
        int lx = Math.Max(3, rawLx);
        int ly = Math.Max(3, rawLy);
        int lAcCount = CountAcNibbles(lx, ly);
        int pqAcCount = CountAcNibbles(3, 3);
        int aAcCount = hasAlpha ? CountAcNibbles(5, 5) : 0;
        int totalAcNibbles = lAcCount + (2 * pqAcCount) + aAcCount;
        int acStart = hasAlpha ? 6 : 5;
        int expectedLength = acStart + ((totalAcNibbles + 1) >> 1);
        if (hash.Length != expectedLength)
        {
            return false;
        }

        float lDc = (header24 & 63u) / 63f;
        float pDc = ((header24 >> 6) & 63u) / 31.5f - 1f;
        float qDc = ((header24 >> 12) & 63u) / 31.5f - 1f;
        float lScale = ((header24 >> 18) & 31u) / 31f;
        float pScale = ((header16 >> 3) & 63u) / 63f;
        float qScale = ((header16 >> 9) & 63u) / 63f;
        float aDc = hasAlpha ? (hash[5] & 15) / 15f : 1f;
        float aScale = hasAlpha ? ((hash[5] >> 4) & 15) / 15f : 0f;

        Span<float> lAc = stackalloc float[MaxLAcCount];
        Span<float> pAc = stackalloc float[MaxPqAcCount];
        Span<float> qAc = stackalloc float[MaxPqAcCount];
        Span<float> aAc = stackalloc float[MaxAAcCount];

        int acIndex = 0;
        DecodeChannel(hash, acStart, ref acIndex, lAcCount, lScale, lAc);
        DecodeChannel(hash, acStart, ref acIndex, pqAcCount, pScale * 1.25f, pAc);
        DecodeChannel(hash, acStart, ref acIndex, pqAcCount, qScale * 1.25f, qAc);
        if (hasAlpha)
        {
            DecodeChannel(hash, acStart, ref acIndex, aAcCount, aScale, aAc);
        }

        int fxMax = Math.Max(lx, hasAlpha ? 5 : 3);
        int fyMax = Math.Max(ly, hasAlpha ? 5 : 3);
        Span<float> cosX = stackalloc float[MaxWidth * MaxFreqCount];
        Span<float> cosY = stackalloc float[MaxHeight * MaxFreqCount];

        float piOverW = MathF.PI / w;
        for (int x = 0; x < w; x++)
        {
            float baseAngle = piOverW * (x + 0.5f);
            int row = x * MaxFreqCount;
            for (int cx = 0; cx < fxMax; cx++)
            {
                cosX[row + cx] = MathF.Cos(baseAngle * cx);
            }
        }

        float piOverH = MathF.PI / h;
        for (int y = 0; y < h; y++)
        {
            float baseAngle = piOverH * (y + 0.5f);
            int row = y * MaxFreqCount;
            for (int cy = 0; cy < fyMax; cy++)
            {
                cosY[row + cy] = MathF.Cos(baseAngle * cy);
            }
        }

        int dst = 0;
        for (int y = 0; y < h; y++)
        {
            int fyRow = y * MaxFreqCount;
            for (int x = 0; x < w; x++)
            {
                int fxRow = x * MaxFreqCount;
                float l = lDc;
                float p = pDc;
                float q = qDc;
                float a = aDc;

                for (int cy = 0, j = 0; cy < ly; cy++)
                {
                    float fy2 = cosY[fyRow + cy] * 2f;
                    for (int cx = cy != 0 ? 0 : 1; cx * ly < lx * (ly - cy); cx++, j++)
                    {
                        l += lAc[j] * cosX[fxRow + cx] * fy2;
                    }
                }

                for (int cy = 0, j = 0; cy < 3; cy++)
                {
                    float fy2 = cosY[fyRow + cy] * 2f;
                    for (int cx = cy != 0 ? 0 : 1; cx * 3 < 3 * (3 - cy); cx++, j++)
                    {
                        float f = cosX[fxRow + cx] * fy2;
                        p += pAc[j] * f;
                        q += qAc[j] * f;
                    }
                }

                if (hasAlpha)
                {
                    for (int cy = 0, j = 0; cy < 5; cy++)
                    {
                        float fy2 = cosY[fyRow + cy] * 2f;
                        for (int cx = cy != 0 ? 0 : 1; cx * 5 < 5 * (5 - cy); cx++, j++)
                        {
                            a += aAc[j] * cosX[fxRow + cx] * fy2;
                        }
                    }
                }

                float b = l - (2f / 3f) * p;
                float r = (3f * l - b + q) * 0.5f;
                float g = r - q;

                rgbaDestination[dst] = ClampToByte(r);
                rgbaDestination[dst + 1] = ClampToByte(g);
                rgbaDestination[dst + 2] = ClampToByte(b);
                rgbaDestination[dst + 3] = ClampToByte(a);
                dst += 4;
            }
        }

        width = w;
        height = h;
        aspectRatio = ratio;
        return true;
    }

    /// <summary>
    /// Extracts the approximate <c>width / height</c> aspect ratio from a raw binary <c>ThumbHash</c>
    /// header in <c>O(1)</c> time using unclamped <c>rawLx / rawLy</c> (0 B GC).
    /// </summary>
    /// <param name="hash">Raw <c>ThumbHash</c> bytes.</param>
    /// <param name="aspectRatio">Approximate positive aspect ratio (<c>width / height</c>) on success; <c>0</c> on failure.</param>
    /// <returns><c>true</c> when the header is valid; otherwise <c>false</c>.</returns>
    public static bool TryGetAspectRatio(ReadOnlySpan<byte> hash, out float aspectRatio)
    {
        if (!TryParseHeader(hash, out _, out _, out _, out int rawLx, out int rawLy))
        {
            aspectRatio = 0f;
            return false;
        }

        aspectRatio = (float)rawLx / rawLy;
        return true;
    }

    /// <summary>
    /// Extracts the approximate <c>width / height</c> aspect ratio from a standard Base64 <c>ThumbHash</c>
    /// string in <c>O(1)</c> time using unclamped <c>rawLx / rawLy</c> (0 B GC).
    /// </summary>
    /// <param name="base64">Standard Base64-encoded <c>ThumbHash</c> characters.</param>
    /// <param name="aspectRatio">Approximate positive aspect ratio (<c>width / height</c>) on success; <c>0</c> on failure.</param>
    /// <returns><c>true</c> when the Base64 string and <c>ThumbHash</c> header are valid; otherwise <c>false</c>.</returns>
    public static bool TryGetAspectRatioBase64(ReadOnlySpan<char> base64, out float aspectRatio)
    {
        Span<byte> hashBytes = stackalloc byte[MaxDecodedHashBytes];
        if (!TryDecodeStrictBase64(base64, hashBytes, out int byteLen))
        {
            aspectRatio = 0f;
            return false;
        }

        return TryGetAspectRatio(hashBytes[..byteLen], out aspectRatio);
    }

    private static bool TryParseHeader(
        ReadOnlySpan<byte> hash,
        out uint header24,
        out uint header16,
        out bool hasAlpha,
        out int rawLx,
        out int rawLy)
    {
        header24 = 0;
        header16 = 0;
        hasAlpha = false;
        rawLx = 0;
        rawLy = 0;

        if (hash.Length < 5 || hash.Length > MaxDecodedHashBytes)
        {
            return false;
        }

        header24 = (uint)(hash[0] | (hash[1] << 8) | (hash[2] << 16));
        header16 = (uint)(hash[3] | (hash[4] << 8));
        hasAlpha = (header24 & (1u << 23)) != 0;
        if (hasAlpha && hash.Length < 6)
        {
            return false;
        }

        bool isLandscape = (header16 & (1u << 15)) != 0;
        int major = hasAlpha ? 5 : 7;
        int rawMinor = (int)(header16 & 7u);
        if (rawMinor == 0 || rawMinor > major)
        {
            return false;
        }

        rawLx = isLandscape ? major : rawMinor;
        rawLy = isLandscape ? rawMinor : major;
        return true;
    }

    private static int CountAcNibbles(int nx, int ny)
    {
        int count = 0;
        for (int cy = 0; cy < ny; cy++)
        {
            for (int cx = cy != 0 ? 0 : 1; cx * ny < nx * (ny - cy); cx++)
            {
                count++;
            }
        }

        return count;
    }

    private static void DecodeChannel(
        ReadOnlySpan<byte> hash,
        int acStart,
        ref int acIndex,
        int count,
        float scale,
        Span<float> destination)
    {
        for (int i = 0; i < count; i++)
        {
            int nibble = (hash[acStart + (acIndex >> 1)] >> ((acIndex & 1) << 2)) & 15;
            acIndex++;
            destination[i] = ((nibble / 7.5f) - 1f) * scale;
        }
    }

    private static byte ClampToByte(float value)
    {
        if (!(value > 0f))
        {
            return 0;
        }

        if (value >= 1f)
        {
            return 255;
        }

        return (byte)((value * 255f) + 0.5f);
    }

    private static bool TryDecodeStrictBase64(
        ReadOnlySpan<char> input,
        Span<byte> destination,
        out int bytesWritten)
    {
        bytesWritten = 0;
        int len = input.Length;
        if (len == 0 || len > MaxBase64Length)
        {
            return false;
        }

        int unpaddedLen = len;
        if (input[len - 1] == '=')
        {
            if ((len & 3) != 0)
            {
                return false;
            }

            unpaddedLen--;
            if (unpaddedLen > 0 && input[unpaddedLen - 1] == '=')
            {
                unpaddedLen--;
            }

            if (unpaddedLen == 0)
            {
                return false;
            }
        }

        int rem = unpaddedLen & 3;
        if (rem == 1)
        {
            return false;
        }

        int expectedBytes = ((unpaddedLen >> 2) * 3) + (rem == 0 ? 0 : rem - 1);
        if (expectedBytes == 0 || expectedBytes > destination.Length)
        {
            return false;
        }

        ReadOnlySpan<sbyte> lut = Base64Lut;
        int fullQuads = unpaddedLen & ~3;
        int dst = 0;
        for (int i = 0; i < fullQuads; i += 4)
        {
            int c0 = DecodeBase64Char(input[i], lut);
            int c1 = DecodeBase64Char(input[i + 1], lut);
            int c2 = DecodeBase64Char(input[i + 2], lut);
            int c3 = DecodeBase64Char(input[i + 3], lut);
            if ((c0 | c1 | c2 | c3) < 0)
            {
                return false;
            }

            destination[dst++] = (byte)((c0 << 2) | (c1 >> 4));
            destination[dst++] = (byte)((c1 << 4) | (c2 >> 2));
            destination[dst++] = (byte)((c2 << 6) | c3);
        }

        if (rem == 2)
        {
            int c0 = DecodeBase64Char(input[fullQuads], lut);
            int c1 = DecodeBase64Char(input[fullQuads + 1], lut);
            if ((c0 | c1) < 0)
            {
                return false;
            }

            destination[dst++] = (byte)((c0 << 2) | (c1 >> 4));
        }
        else if (rem == 3)
        {
            int c0 = DecodeBase64Char(input[fullQuads], lut);
            int c1 = DecodeBase64Char(input[fullQuads + 1], lut);
            int c2 = DecodeBase64Char(input[fullQuads + 2], lut);
            if ((c0 | c1 | c2) < 0)
            {
                return false;
            }

            destination[dst++] = (byte)((c0 << 2) | (c1 >> 4));
            destination[dst++] = (byte)((c1 << 4) | (c2 >> 2));
        }

        bytesWritten = dst;
        return true;
    }

    private static int DecodeBase64Char(char ch, ReadOnlySpan<sbyte> lut) =>
        ch < 128 ? lut[ch] : -1;
}
