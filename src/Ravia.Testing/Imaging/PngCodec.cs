using System.Buffers.Binary;
using System.IO.Compression;

namespace Ravia.Testing;

/// <summary>
/// Zero-dependency pure-C# PNG encoder and multi-bit-depth decoder (<see cref="ZLibStream"/> + IEEE CRC32)
/// supporting straight <c>Rgba8Unorm</c> encoding and 1/2/4/8/16-bit decoding across color types
/// 0 (Grayscale), 2 (RGB), 3 (Indexed <c>PLTE</c>+<c>tRNS</c>), 4 (Grayscale+Alpha), and 6 (RGBA) with all 5 scanline filters.
/// </summary>
public static class PngCodec
{
    private const int MaxDimension = 16_384;
    private const long MaxPixelCount = 67_108_864L; // 256 MiB RGBA8 cap

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    /// <summary>Encodes <paramref name="image"/> to an 8-bit RGBA PNG byte array.</summary>
    public static byte[] EncodeRgba8(RgbaImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        using var ms = new MemoryStream(Math.Max(256, image.Pixels.Length / 4));
        EncodeRgba8(image, ms);
        return ms.ToArray();
    }

    /// <summary>Encodes <paramref name="image"/> as an 8-bit RGBA PNG directly into <paramref name="destination"/>.</summary>
    public static void EncodeRgba8(RgbaImage image, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(destination);

        destination.Write(PngSignature, 0, PngSignature.Length);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], image.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], image.Height);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 6;  // color type: RGBA
        ihdr[10] = 0; // compression: deflate
        ihdr[11] = 0; // filter method: adaptive
        ihdr[12] = 0; // interlace: none
        WriteChunk(destination, "IHDR"u8, ihdr);

        byte[] idatPayload = CompressSubFilteredScanlines(image);
        WriteChunk(destination, "IDAT"u8, idatPayload);
        WriteChunk(destination, "IEND"u8, ReadOnlySpan<byte>.Empty);
    }

    /// <summary>
    /// Decodes a non-interlaced PNG image (bit depths 1/2/4/8/16, color types 0/2/3/4/6, all 5 filters)
    /// into a normalized straight <c>Rgba8Unorm</c> <see cref="RgbaImage"/>.
    /// </summary>
    /// <exception cref="InvalidDataException">Thrown when signature, chunk layout, CRC32, palette, or zlib stream is invalid.</exception>
    /// <exception cref="NotSupportedException">Thrown when an interlaced PNG is supplied.</exception>
    public static RgbaImage Decode(ReadOnlySpan<byte> pngBytes)
    {
        if (pngBytes.Length < 33 || !pngBytes[..8].SequenceEqual(PngSignature))
        {
            throw new InvalidDataException("Invalid PNG signature.");
        }

        int pos = 8;
        bool sawIhdr = false;
        bool sawIend = false;
        int width = 0;
        int height = 0;
        byte bitDepth = 0;
        byte colorType = 0;
        byte[]? palette = null;
        byte[]? transparency = null;
        using var idatStream = new MemoryStream();

        while (pos < pngBytes.Length)
        {
            if (pos + 12 > pngBytes.Length)
            {
                throw new InvalidDataException("Truncated PNG chunk header.");
            }

            uint length = BinaryPrimitives.ReadUInt32BigEndian(pngBytes.Slice(pos, 4));
            ReadOnlySpan<byte> type = pngBytes.Slice(pos + 4, 4);
            long dataEnd = (long)pos + 8L + length;
            if (dataEnd + 4L > pngBytes.Length)
            {
                throw new InvalidDataException("Truncated PNG chunk payload.");
            }

            ReadOnlySpan<byte> data = pngBytes.Slice(pos + 8, (int)length);
            uint expectedCrc = BinaryPrimitives.ReadUInt32BigEndian(pngBytes.Slice((int)dataEnd, 4));
            uint actualCrc = ComputeCrc32(type, data);
            if (actualCrc != expectedCrc)
            {
                throw new InvalidDataException(
                    $"PNG CRC mismatch in chunk '{(char)type[0]}{(char)type[1]}{(char)type[2]}{(char)type[3]}': expected 0x{expectedCrc:X8}, got 0x{actualCrc:X8}.");
            }

            pos = (int)dataEnd + 4;

            if (type.SequenceEqual("IHDR"u8))
            {
                if (sawIhdr || data.Length != 13)
                {
                    throw new InvalidDataException("Invalid or duplicate PNG IHDR chunk.");
                }

                width = BinaryPrimitives.ReadInt32BigEndian(data[0..4]);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..8]);
                bitDepth = data[8];
                colorType = data[9];
                byte compression = data[10];
                byte filter = data[11];
                byte interlace = data[12];

                if (width <= 0 || height <= 0 || width > MaxDimension || height > MaxDimension || (long)width * height > MaxPixelCount)
                {
                    throw new InvalidDataException($"PNG dimensions {width}x{height} exceed supported bounds.");
                }

                if (compression != 0 || filter != 0)
                {
                    throw new InvalidDataException($"Unsupported PNG compression ({compression}) or filter method ({filter}).");
                }

                if (interlace != 0)
                {
                    throw new NotSupportedException($"Interlaced PNGs (interlace={interlace}, {width}x{height}, colorType={colorType}, bitDepth={bitDepth}) are not supported.");
                }

                ValidateColorAndDepth(colorType, bitDepth);
                sawIhdr = true;
            }
            else if (type.SequenceEqual("PLTE"u8))
            {
                if (!sawIhdr || data.Length == 0 || data.Length % 3 != 0 || data.Length > 768)
                {
                    throw new InvalidDataException("Invalid PNG PLTE chunk.");
                }

                palette = data.ToArray();
            }
            else if (type.SequenceEqual("tRNS"u8))
            {
                if (!sawIhdr)
                {
                    throw new InvalidDataException("PNG tRNS chunk appeared before IHDR.");
                }

                transparency = data.ToArray();
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                if (!sawIhdr)
                {
                    throw new InvalidDataException("PNG IDAT chunk appeared before IHDR.");
                }

                idatStream.Write(data);
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                sawIend = true;
                break;
            }
        }

        if (!sawIhdr || !sawIend || idatStream.Length == 0)
        {
            throw new InvalidDataException("Incomplete PNG file (missing IHDR, IDAT, or IEND).");
        }

        if (colorType == 3 && palette is null)
        {
            throw new InvalidDataException("Indexed PNG (colorType=3) is missing required PLTE chunk.");
        }

        int channels = colorType switch
        {
            0 => 1,
            2 => 3,
            3 => 1,
            4 => 2,
            6 => 4,
            _ => throw new InvalidDataException($"Unsupported PNG color type {colorType}."),
        };

        int bitsPerPixel = channels * bitDepth;
        int stride = checked((int)(((long)width * bitsPerPixel + 7L) / 8L));
        int filterBpp = Math.Max(1, (bitsPerPixel + 7) / 8);
        int expectedRawBytes = checked(height * (1 + stride));

        byte[] raw = DecompressZlib(idatStream.GetBuffer(), (int)idatStream.Length, expectedRawBytes);
        byte[] unfiltered = UnfilterScanlines(raw, height, stride, filterBpp);
        byte[] rgba = ConvertToRgba8(unfiltered, width, height, stride, colorType, bitDepth, palette, transparency);
        return new RgbaImage(width, height, rgba);
    }

    private static byte[] CompressSubFilteredScanlines(RgbaImage image)
    {
        int stride = image.Width * 4;
        byte[] rowBuf = new byte[1 + stride];
        using var compressed = new MemoryStream(Math.Max(128, image.Pixels.Length / 4));
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (int y = 0; y < image.Height; y++)
            {
                int srcOff = y * stride;
                rowBuf[0] = 1; // Filter type 1: Sub (bpp = 4)
                for (int x = 0; x < 4 && x < stride; x++)
                {
                    rowBuf[1 + x] = image.Pixels[srcOff + x];
                }

                for (int x = 4; x < stride; x++)
                {
                    rowBuf[1 + x] = unchecked((byte)(image.Pixels[srcOff + x] - image.Pixels[srcOff + x - 4]));
                }

                zlib.Write(rowBuf, 0, rowBuf.Length);
            }
        }

        return compressed.ToArray();
    }

    private static byte[] DecompressZlib(byte[] compressedBuffer, int length, int expectedBytes)
    {
        byte[] output = new byte[expectedBytes];
        try
        {
            using var input = new MemoryStream(compressedBuffer, 0, length, writable: false);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            int totalRead = 0;
            while (totalRead < expectedBytes)
            {
                int read = zlib.Read(output, totalRead, expectedBytes - totalRead);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
            }

            if (totalRead != expectedBytes)
            {
                throw new InvalidDataException($"Decompressed PNG stream truncated: expected {expectedBytes} bytes, got {totalRead}.");
            }

            Span<byte> extra = stackalloc byte[1];
            if (zlib.Read(extra) > 0)
            {
                throw new InvalidDataException("Decompressed PNG stream contains unexpected trailing data beyond image payload.");
            }
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"Failed to decompress PNG zlib payload: {ex.Message}", ex);
        }

        return output;
    }

    private static byte[] UnfilterScanlines(byte[] raw, int height, int stride, int bpp)
    {
        byte[] result = new byte[height * stride];
        for (int y = 0; y < height; y++)
        {
            int rawOff = y * (1 + stride);
            byte filter = raw[rawOff];
            int dstOff = y * stride;
            int prevOff = (y - 1) * stride;

            switch (filter)
            {
                case 0: // None
                    Buffer.BlockCopy(raw, rawOff + 1, result, dstOff, stride);
                    break;

                case 1: // Sub
                    for (int i = 0; i < stride; i++)
                    {
                        byte left = i >= bpp ? result[dstOff + i - bpp] : (byte)0;
                        result[dstOff + i] = unchecked((byte)(raw[rawOff + 1 + i] + left));
                    }

                    break;

                case 2: // Up
                    for (int i = 0; i < stride; i++)
                    {
                        byte up = y > 0 ? result[prevOff + i] : (byte)0;
                        result[dstOff + i] = unchecked((byte)(raw[rawOff + 1 + i] + up));
                    }

                    break;

                case 3: // Average
                    for (int i = 0; i < stride; i++)
                    {
                        int left = i >= bpp ? result[dstOff + i - bpp] : 0;
                        int up = y > 0 ? result[prevOff + i] : 0;
                        result[dstOff + i] = unchecked((byte)(raw[rawOff + 1 + i] + ((left + up) >> 1)));
                    }

                    break;

                case 4: // Paeth
                    for (int i = 0; i < stride; i++)
                    {
                        int a = i >= bpp ? result[dstOff + i - bpp] : 0;
                        int b = y > 0 ? result[prevOff + i] : 0;
                        int c = (y > 0 && i >= bpp) ? result[prevOff + i - bpp] : 0;
                        result[dstOff + i] = unchecked((byte)(raw[rawOff + 1 + i] + PaethPredictor(a, b, c)));
                    }

                    break;

                default:
                    throw new InvalidDataException($"Unknown PNG scanline filter type {filter} on row {y}.");
            }
        }

        return result;
    }

    private static byte[] ConvertToRgba8(
        byte[] scanlines,
        int width,
        int height,
        int stride,
        byte colorType,
        byte bitDepth,
        byte[]? palette,
        byte[]? trns)
    {
        byte[] rgba = new byte[width * height * 4];
        bool hasGrayTrns = colorType == 0 && trns is { Length: >= 2 };
        ushort grayTrnsVal = hasGrayTrns ? BinaryPrimitives.ReadUInt16BigEndian(trns) : (ushort)0;
        bool hasRgbTrns = colorType == 2 && trns is { Length: >= 6 };
        ushort rgbTrnsR = hasRgbTrns ? BinaryPrimitives.ReadUInt16BigEndian(trns.AsSpan(0, 2)) : (ushort)0;
        ushort rgbTrnsG = hasRgbTrns ? BinaryPrimitives.ReadUInt16BigEndian(trns.AsSpan(2, 2)) : (ushort)0;
        ushort rgbTrnsB = hasRgbTrns ? BinaryPrimitives.ReadUInt16BigEndian(trns.AsSpan(4, 2)) : (ushort)0;

        for (int y = 0; y < height; y++)
        {
            int rowOff = y * stride;
            int outRowOff = y * width * 4;

            switch (colorType)
            {
                case 6: // RGBA (8 or 16 bit)
                    if (bitDepth == 8)
                    {
                        Buffer.BlockCopy(scanlines, rowOff, rgba, outRowOff, width * 4);
                    }
                    else
                    {
                        for (int x = 0; x < width; x++)
                        {
                            int s = rowOff + (x * 8);
                            int d = outRowOff + (x * 4);
                            rgba[d] = scanlines[s];
                            rgba[d + 1] = scanlines[s + 2];
                            rgba[d + 2] = scanlines[s + 4];
                            rgba[d + 3] = scanlines[s + 6];
                        }
                    }

                    break;

                case 2: // RGB (8 or 16 bit)
                    for (int x = 0; x < width; x++)
                    {
                        int d = outRowOff + (x * 4);
                        if (bitDepth == 8)
                        {
                            int s = rowOff + (x * 3);
                            byte r = scanlines[s];
                            byte g = scanlines[s + 1];
                            byte b = scanlines[s + 2];
                            rgba[d] = r;
                            rgba[d + 1] = g;
                            rgba[d + 2] = b;
                            rgba[d + 3] = hasRgbTrns && r == rgbTrnsR && g == rgbTrnsG && b == rgbTrnsB ? (byte)0 : (byte)255;
                        }
                        else
                        {
                            int s = rowOff + (x * 6);
                            ushort r16 = BinaryPrimitives.ReadUInt16BigEndian(scanlines.AsSpan(s, 2));
                            ushort g16 = BinaryPrimitives.ReadUInt16BigEndian(scanlines.AsSpan(s + 2, 2));
                            ushort b16 = BinaryPrimitives.ReadUInt16BigEndian(scanlines.AsSpan(s + 4, 2));
                            rgba[d] = (byte)(r16 >> 8);
                            rgba[d + 1] = (byte)(g16 >> 8);
                            rgba[d + 2] = (byte)(b16 >> 8);
                            rgba[d + 3] = hasRgbTrns && r16 == rgbTrnsR && g16 == rgbTrnsG && b16 == rgbTrnsB ? (byte)0 : (byte)255;
                        }
                    }

                    break;

                case 0: // Grayscale (1, 2, 4, 8, 16 bit)
                    for (int x = 0; x < width; x++)
                    {
                        int d = outRowOff + (x * 4);
                        ushort sample = ReadSubOrFullSample(scanlines, rowOff, x, bitDepth);
                        byte g8 = ScaleSampleToByte(sample, bitDepth);
                        rgba[d] = g8;
                        rgba[d + 1] = g8;
                        rgba[d + 2] = g8;
                        rgba[d + 3] = hasGrayTrns && sample == grayTrnsVal ? (byte)0 : (byte)255;
                    }

                    break;

                case 4: // Grayscale + Alpha (8 or 16 bit)
                    for (int x = 0; x < width; x++)
                    {
                        int d = outRowOff + (x * 4);
                        if (bitDepth == 8)
                        {
                            int s = rowOff + (x * 2);
                            byte g = scanlines[s];
                            rgba[d] = g;
                            rgba[d + 1] = g;
                            rgba[d + 2] = g;
                            rgba[d + 3] = scanlines[s + 1];
                        }
                        else
                        {
                            int s = rowOff + (x * 4);
                            byte g = scanlines[s];
                            rgba[d] = g;
                            rgba[d + 1] = g;
                            rgba[d + 2] = g;
                            rgba[d + 3] = scanlines[s + 2];
                        }
                    }

                    break;

                case 3: // Indexed palette (1, 2, 4, 8 bit)
                    int paletteCount = palette!.Length / 3;
                    for (int x = 0; x < width; x++)
                    {
                        int index = ReadSubOrFullSample(scanlines, rowOff, x, bitDepth);
                        if (index >= paletteCount)
                        {
                            throw new InvalidDataException($"PNG palette index {index} exceeds PLTE entry count {paletteCount}.");
                        }

                        int p = index * 3;
                        int d = outRowOff + (x * 4);
                        rgba[d] = palette[p];
                        rgba[d + 1] = palette[p + 1];
                        rgba[d + 2] = palette[p + 2];
                        rgba[d + 3] = trns is not null && index < trns.Length ? trns[index] : (byte)255;
                    }

                    break;
            }
        }

        return rgba;
    }

    private static ushort ReadSubOrFullSample(byte[] scanlines, int rowOff, int x, byte bitDepth)
    {
        if (bitDepth == 8)
        {
            return scanlines[rowOff + x];
        }

        if (bitDepth == 16)
        {
            return BinaryPrimitives.ReadUInt16BigEndian(scanlines.AsSpan(rowOff + (x * 2), 2));
        }

        int pixelsPerByte = 8 / bitDepth;
        int byteIdx = rowOff + (x / pixelsPerByte);
        int bitShift = 8 - bitDepth - ((x % pixelsPerByte) * bitDepth);
        int mask = (1 << bitDepth) - 1;
        return (ushort)((scanlines[byteIdx] >> bitShift) & mask);
    }

    private static byte ScaleSampleToByte(ushort sample, byte bitDepth) => bitDepth switch
    {
        1 => sample != 0 ? (byte)255 : (byte)0,
        2 => (byte)(sample * 85),
        4 => (byte)(sample * 17),
        8 => (byte)sample,
        16 => (byte)(sample >> 8),
        _ => (byte)sample,
    };

    private static void ValidateColorAndDepth(byte colorType, byte bitDepth)
    {
        bool valid = colorType switch
        {
            0 => bitDepth is 1 or 2 or 4 or 8 or 16,
            2 => bitDepth is 8 or 16,
            3 => bitDepth is 1 or 2 or 4 or 8,
            4 => bitDepth is 8 or 16,
            6 => bitDepth is 8 or 16,
            _ => false,
        };

        if (!valid)
        {
            throw new InvalidDataException($"Invalid PNG colorType={colorType} / bitDepth={bitDepth} combination.");
        }
    }

    private static int PaethPredictor(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
        {
            return a;
        }

        return pb <= pc ? b : c;
    }

    private static void WriteChunk(Stream destination, ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> data)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(header[0..4], data.Length);
        chunkType.CopyTo(header[4..8]);
        destination.Write(header);
        if (!data.IsEmpty)
        {
            destination.Write(data);
        }

        uint crc = ComputeCrc32(chunkType, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        destination.Write(crcBytes);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFF_FFFFu;
        for (int i = 0; i < type.Length; i++)
        {
            crc = Crc32Table[(crc ^ type[i]) & 0xFF] ^ (crc >> 8);
        }

        for (int i = 0; i < data.Length; i++)
        {
            crc = Crc32Table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        }

        return crc ^ 0xFFFF_FFFFu;
    }

    private static uint[] BuildCrc32Table()
    {
        uint[] table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1u) != 0 ? (0xEDB8_8320u ^ (c >> 1)) : (c >> 1);
            }

            table[n] = c;
        }

        return table;
    }
}
