namespace Ravia.Testing;

/// <summary>
/// Pure-C# horizontal strip composer stitching deterministic multi-frame <see cref="RgbaImage"/> captures
/// into a single golden strip PNG compatible with <see cref="PngCodec"/> and <see cref="ImageDiffer"/>.
/// </summary>
public static class FrameStripComposer
{
    /// <summary>Maximum strip dimension accepted by <see cref="PngCodec"/> (<c>16,384</c> px).</summary>
    public const int MaxStripDimension = 16_384;

    /// <summary>Maximum total pixel count accepted by <see cref="PngCodec"/> (<c>67,108,864</c> px).</summary>
    public const long MaxStripPixelCount = 67_108_864L;

    /// <summary>Default separator fill color (<c>#334155FF</c> slate).</summary>
    public const uint DefaultGapRgba8 = 0x334155FFu;

    /// <summary>
    /// Composes one or more uniform-dimension <paramref name="frames"/> left-to-right into a single
    /// <see cref="RgbaImage"/> separated by <paramref name="tileGapPx"/> physical pixel dividers.
    /// </summary>
    /// <param name="frames">Non-empty ordered list of equally sized <see cref="RgbaImage"/> tiles.</param>
    /// <param name="tileGapPx">Width in physical pixels of the vertical separator between adjacent tiles (<c>&gt;= 0</c>).</param>
    /// <param name="gapRgba8">Packed <c>0xRRGGBBAA</c> color used to fill inter-tile separators.</param>
    /// <returns>The stitched horizontal <see cref="RgbaImage"/> strip.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="frames"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="frames"/> is empty, contains <c>null</c>, or has mismatched tile dimensions.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tileGapPx"/> is negative or the stitched strip exceeds <see cref="PngCodec"/> bounds.</exception>
    public static RgbaImage ComposeHorizontal(
        IReadOnlyList<RgbaImage> frames,
        int tileGapPx = 2,
        uint gapRgba8 = DefaultGapRgba8)
    {
        ArgumentNullException.ThrowIfNull(frames);
        if (frames.Count == 0)
        {
            throw new ArgumentException("At least one frame is required to compose a strip.", nameof(frames));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(tileGapPx);

        RgbaImage first = frames[0] ?? throw new ArgumentException("Frame 0 cannot be null.", nameof(frames));
        int tileW = first.Width;
        int tileH = first.Height;
        for (int i = 1; i < frames.Count; i++)
        {
            RgbaImage frame = frames[i] ?? throw new ArgumentException($"Frame {i} cannot be null.", nameof(frames));
            if (frame.Width != tileW || frame.Height != tileH)
            {
                throw new ArgumentException(
                    $"All strip frames must have identical dimensions; frame 0 is {tileW}x{tileH}, frame {i} is {frame.Width}x{frame.Height}.",
                    nameof(frames));
            }
        }

        long totalWidthLong = ((long)tileW * frames.Count) + ((long)tileGapPx * (frames.Count - 1));
        if (totalWidthLong <= 0L || totalWidthLong > MaxStripDimension || tileH > MaxStripDimension)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frames),
                $"Composed strip dimensions {totalWidthLong}x{tileH} exceed PNG limit ({MaxStripDimension}).");
        }

        long totalPixels = totalWidthLong * tileH;
        if (totalPixels > MaxStripPixelCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frames),
                $"Composed strip pixel count {totalPixels} exceeds PNG limit ({MaxStripPixelCount}).");
        }

        int totalW = (int)totalWidthLong;
        byte[] dst = new byte[checked(totalW * tileH * 4)];
        byte gapR = (byte)((gapRgba8 >> 24) & 0xFFu);
        byte gapG = (byte)((gapRgba8 >> 16) & 0xFFu);
        byte gapB = (byte)((gapRgba8 >> 8) & 0xFFu);
        byte gapA = (byte)(gapRgba8 & 0xFFu);

        int dstRowBytes = totalW * 4;
        int tileRowBytes = tileW * 4;

        for (int i = 0; i < frames.Count; i++)
        {
            int xOffPx = i * (tileW + tileGapPx);
            int xOffBytes = xOffPx * 4;
            byte[] src = frames[i].Pixels;

            for (int y = 0; y < tileH; y++)
            {
                Buffer.BlockCopy(src, y * tileRowBytes, dst, (y * dstRowBytes) + xOffBytes, tileRowBytes);
            }

            if (tileGapPx > 0 && i + 1 < frames.Count)
            {
                int gapStartPx = xOffPx + tileW;
                for (int y = 0; y < tileH; y++)
                {
                    int rowBase = (y * dstRowBytes) + (gapStartPx * 4);
                    for (int g = 0; g < tileGapPx; g++)
                    {
                        int p = rowBase + (g * 4);
                        dst[p] = gapR;
                        dst[p + 1] = gapG;
                        dst[p + 2] = gapB;
                        dst[p + 3] = gapA;
                    }
                }
            }
        }

        return new RgbaImage(totalW, tileH, dst);
    }
}
