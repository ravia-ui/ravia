using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Ravia.Testing;

namespace Ravia.Cli.Commands;

/// <summary>Descriptor for a standard PNG-backed Apple <c>.icns</c> chunk and matching <c>.iconset</c> filename.</summary>
internal readonly record struct IcnsChunkSpec(string ChunkType, int PixelSize, string IconsetFileName);

/// <summary>
/// Pure-C# cross-platform Apple <c>.icns</c> binary container packer/verifier and opaque 24-bit
/// <c>RGB8</c> PNG encoder (<c>IHDR</c> <c>colorType = 2</c>) for iOS App Store <c>AppIcon-1024.png</c> compliance.
/// </summary>
internal static class IcnsWriter
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] IcnsMagic = [(byte)'i', (byte)'c', (byte)'n', (byte)'s'];
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    /// <summary>
    /// Canonical 10-chunk macOS Retina + non-Retina <c>.icns</c> PNG table (<c>16×16</c> through <c>1024×1024</c>).
    /// </summary>
    public static IReadOnlyList<IcnsChunkSpec> StandardChunks { get; } =
    [
        new("icp4", 16, "icon_16x16.png"),
        new("icp5", 32, "icon_32x32.png"),
        new("ic11", 32, "icon_16x16@2x.png"),
        new("ic12", 64, "icon_32x32@2x.png"),
        new("ic07", 128, "icon_128x128.png"),
        new("ic13", 256, "icon_128x128@2x.png"),
        new("ic08", 256, "icon_256x256.png"),
        new("ic14", 512, "icon_256x256@2x.png"),
        new("ic09", 512, "icon_512x512.png"),
        new("ic10", 1024, "icon_512x512@2x.png"),
    ];

    /// <summary>Unique pixel dimensions required by <see cref="StandardChunks"/>.</summary>
    public static ReadOnlySpan<int> UniquePixelSizes => [16, 32, 64, 128, 256, 512, 1024];

    /// <summary>Packs PNG payloads into a big-endian Apple <c>.icns</c> binary container without <c>iconutil</c>.</summary>
    public static byte[] WriteIcns(IReadOnlyList<(string ChunkType, byte[] PngPayload)> chunks)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        if (chunks.Count == 0)
        {
            throw new ArgumentException("At least one ICNS chunk is required.", nameof(chunks));
        }

        long totalBytes = 8L;
        for (int i = 0; i < chunks.Count; i++)
        {
            (string type, byte[] payload) = chunks[i];
            if (type is null || type.Length != 4 || !IsAsciiFourCc(type))
            {
                throw new ArgumentException($"ICNS chunk type '{type}' must be a 4-character ASCII code.", nameof(chunks));
            }

            if (payload is null || payload.Length < 33 || !payload.AsSpan(0, 8).SequenceEqual(PngSignature))
            {
                throw new ArgumentException($"ICNS chunk '{type}' payload must be a valid PNG byte buffer.", nameof(chunks));
            }

            totalBytes += 8L + payload.Length;
        }

        if (totalBytes > int.MaxValue)
        {
            throw new InvalidOperationException("ICNS container exceeds maximum supported size.");
        }

        byte[] output = new byte[(int)totalBytes];
        IcnsMagic.CopyTo(output.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(4, 4), (uint)totalBytes);

        int offset = 8;
        for (int i = 0; i < chunks.Count; i++)
        {
            (string type, byte[] payload) = chunks[i];
            Encoding.ASCII.GetBytes(type, output.AsSpan(offset, 4));
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(offset + 4, 4), (uint)(8 + payload.Length));
            payload.CopyTo(output.AsSpan(offset + 8, payload.Length));
            offset += 8 + payload.Length;
        }

        return output;
    }

    /// <summary>
    /// Inspects and decodes every chunk inside an <c>.icns</c> container, verifying big-endian framing,
    /// PNG <c>IHDR</c> metadata, CRC32 integrity, and full <see cref="PngCodec.Decode"/> pixel decompression.
    /// </summary>
    public static bool TryInspectIcns(
        ReadOnlySpan<byte> icnsBytes,
        out Dictionary<string, (int Width, int Height, byte ColorType)> chunks,
        out string? error)
    {
        chunks = new Dictionary<string, (int Width, int Height, byte ColorType)>(StringComparer.Ordinal);
        error = null;

        if (icnsBytes.Length < 16)
        {
            error = "ICNS file is shorter than 16 bytes.";
            return false;
        }

        if (!icnsBytes[..4].SequenceEqual(IcnsMagic))
        {
            error = "Invalid ICNS magic header (expected 'icns').";
            return false;
        }

        uint declaredTotal = BinaryPrimitives.ReadUInt32BigEndian(icnsBytes.Slice(4, 4));
        if (declaredTotal != (uint)icnsBytes.Length)
        {
            error = $"ICNS declared file length ({declaredTotal}) does not match actual byte length ({icnsBytes.Length}).";
            return false;
        }

        int pos = 8;
        while (pos < icnsBytes.Length)
        {
            if (pos + 8 > icnsBytes.Length)
            {
                error = $"Truncated ICNS chunk header at offset {pos}.";
                return false;
            }

            ReadOnlySpan<byte> typeBytes = icnsBytes.Slice(pos, 4);
            for (int k = 0; k < 4; k++)
            {
                if (typeBytes[k] < 0x20 || typeBytes[k] > 0x7E)
                {
                    error = $"Non-ASCII ICNS chunk identifier at offset {pos}.";
                    return false;
                }
            }

            string chunkType = Encoding.ASCII.GetString(typeBytes);
            uint chunkTotal = BinaryPrimitives.ReadUInt32BigEndian(icnsBytes.Slice(pos + 4, 4));
            if (chunkTotal < 8 || (long)pos + chunkTotal > icnsBytes.Length)
            {
                error = $"Invalid ICNS chunk length {chunkTotal} for '{chunkType}' at offset {pos}.";
                return false;
            }

            if (chunks.ContainsKey(chunkType))
            {
                error = $"Duplicate ICNS chunk '{chunkType}'.";
                return false;
            }

            ReadOnlySpan<byte> payload = icnsBytes.Slice(pos + 8, (int)chunkTotal - 8);
            if (!TryInspectPngHeader(payload, out int w, out int h, out _, out byte colorType, out _, out string? pngErr))
            {
                error = $"ICNS chunk '{chunkType}' invalid PNG header: {pngErr}";
                return false;
            }

            try
            {
                RgbaImage decoded = PngCodec.Decode(payload);
                if (decoded.Width != w || decoded.Height != h)
                {
                    error = $"ICNS chunk '{chunkType}' decoded dimensions {decoded.Width}x{decoded.Height} mismatch IHDR {w}x{h}.";
                    return false;
                }
            }
            catch (Exception ex)
            {
                error = $"ICNS chunk '{chunkType}' failed PNG decode: {ex.Message}";
                return false;
            }

            chunks[chunkType] = (w, h, colorType);
            pos += (int)chunkTotal;
        }

        if (chunks.Count == 0)
        {
            error = "ICNS container holds zero chunks.";
            return false;
        }

        return true;
    }

    /// <summary>Verifies that <paramref name="icnsBytes"/> contains all 10 <see cref="StandardChunks"/> at exact expected dimensions.</summary>
    public static bool ValidateStandardMacOsIcns(ReadOnlySpan<byte> icnsBytes, out string? error)
    {
        if (!TryInspectIcns(icnsBytes, out Dictionary<string, (int Width, int Height, byte ColorType)> chunks, out error))
        {
            return false;
        }

        for (int i = 0; i < StandardChunks.Count; i++)
        {
            IcnsChunkSpec spec = StandardChunks[i];
            if (!chunks.TryGetValue(spec.ChunkType, out (int Width, int Height, byte ColorType) info))
            {
                error = $"Missing required macOS ICNS chunk '{spec.ChunkType}' ({spec.PixelSize}x{spec.PixelSize}).";
                return false;
            }

            if (info.Width != spec.PixelSize || info.Height != spec.PixelSize)
            {
                error = $"ICNS chunk '{spec.ChunkType}' has dimensions {info.Width}x{info.Height}, expected {spec.PixelSize}x{spec.PixelSize}.";
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Fast CPU inspection of PNG signature, <c>IHDR</c> metadata, and whether a <c>tRNS</c> chunk is present.
    /// </summary>
    public static bool TryInspectPngHeader(
        ReadOnlySpan<byte> pngBytes,
        out int width,
        out int height,
        out byte bitDepth,
        out byte colorType,
        out bool hasTrns,
        out string? error)
    {
        width = 0;
        height = 0;
        bitDepth = 0;
        colorType = 0;
        hasTrns = false;
        error = null;

        if (pngBytes.Length < 33 || !pngBytes[..8].SequenceEqual(PngSignature))
        {
            error = "Invalid PNG signature.";
            return false;
        }

        int pos = 8;
        bool sawIhdr = false;
        bool sawIend = false;
        while (pos < pngBytes.Length)
        {
            if (pos + 12 > pngBytes.Length)
            {
                error = "Truncated PNG chunk header.";
                return false;
            }

            uint length = BinaryPrimitives.ReadUInt32BigEndian(pngBytes.Slice(pos, 4));
            ReadOnlySpan<byte> type = pngBytes.Slice(pos + 4, 4);
            long dataEnd = (long)pos + 8L + length;
            if (dataEnd + 4L > pngBytes.Length)
            {
                error = "Truncated PNG chunk payload.";
                return false;
            }

            ReadOnlySpan<byte> data = pngBytes.Slice(pos + 8, (int)length);
            uint expectedCrc = BinaryPrimitives.ReadUInt32BigEndian(pngBytes.Slice((int)dataEnd, 4));
            uint actualCrc = ComputeCrc32(type, data);
            if (actualCrc != expectedCrc)
            {
                error = "PNG chunk CRC32 mismatch.";
                return false;
            }

            pos = (int)dataEnd + 4;
            if (type.SequenceEqual("IHDR"u8))
            {
                if (sawIhdr || data.Length != 13)
                {
                    error = "Invalid PNG IHDR chunk.";
                    return false;
                }

                width = BinaryPrimitives.ReadInt32BigEndian(data[0..4]);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..8]);
                bitDepth = data[8];
                colorType = data[9];
                sawIhdr = true;
            }
            else if (type.SequenceEqual("tRNS"u8))
            {
                hasTrns = true;
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                sawIend = true;
                break;
            }
        }

        if (!sawIhdr || !sawIend)
        {
            error = "Incomplete PNG stream (missing IHDR or IEND).";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Composites <paramref name="image"/> onto opaque (<paramref name="bgR"/>, <paramref name="bgG"/>,
    /// <paramref name="bgB"/>) and encodes a 24-bit Truecolor <c>RGB8</c> PNG (<c>IHDR</c> <c>colorType = 2</c>,
    /// zero alpha channel, zero <c>tRNS</c>) required by Apple App Store <c>AppIcon-1024.png</c> validation.
    /// </summary>
    public static byte[] EncodeOpaqueRgb24Png(RgbaImage image, byte bgR, byte bgG, byte bgB)
    {
        ArgumentNullException.ThrowIfNull(image);

        using var dst = new MemoryStream(Math.Max(512, (image.Width * image.Height * 3) / 4));
        dst.Write(PngSignature, 0, PngSignature.Length);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], image.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], image.Height);
        ihdr[8] = 8;  // 8 bits per channel
        ihdr[9] = 2;  // colorType 2 = 24-bit Truecolor RGB (no alpha channel)
        ihdr[10] = 0; // deflate
        ihdr[11] = 0; // adaptive filtering
        ihdr[12] = 0; // non-interlaced
        WritePngChunk(dst, "IHDR"u8, ihdr);

        int width = image.Width;
        int height = image.Height;
        int rgbStride = width * 3;
        byte[] rgbRow = new byte[rgbStride];
        byte[] filteredRow = new byte[1 + rgbStride];
        byte[] src = image.Pixels;

        byte[] idatPayload;
        using (var compressed = new MemoryStream(Math.Max(256, (width * height) / 2)))
        {
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            {
                for (int y = 0; y < height; y++)
                {
                    int srcRow = y * width * 4;
                    for (int x = 0; x < width; x++)
                    {
                        int s = srcRow + (x * 4);
                        int d = x * 3;
                        byte a = src[s + 3];
                        if (a == 255)
                        {
                            rgbRow[d] = src[s];
                            rgbRow[d + 1] = src[s + 1];
                            rgbRow[d + 2] = src[s + 2];
                        }
                        else if (a == 0)
                        {
                            rgbRow[d] = bgR;
                            rgbRow[d + 1] = bgG;
                            rgbRow[d + 2] = bgB;
                        }
                        else
                        {
                            int invA = 255 - a;
                            rgbRow[d] = (byte)(((src[s] * a) + (bgR * invA) + 127) / 255);
                            rgbRow[d + 1] = (byte)(((src[s + 1] * a) + (bgG * invA) + 127) / 255);
                            rgbRow[d + 2] = (byte)(((src[s + 2] * a) + (bgB * invA) + 127) / 255);
                        }
                    }

                    filteredRow[0] = 1; // Sub filter (bpp = 3)
                    for (int i = 0; i < 3 && i < rgbStride; i++)
                    {
                        filteredRow[1 + i] = rgbRow[i];
                    }

                    for (int i = 3; i < rgbStride; i++)
                    {
                        filteredRow[1 + i] = unchecked((byte)(rgbRow[i] - rgbRow[i - 3]));
                    }

                    zlib.Write(filteredRow, 0, filteredRow.Length);
                }
            }

            idatPayload = compressed.ToArray();
        }

        WritePngChunk(dst, "IDAT"u8, idatPayload);
        WritePngChunk(dst, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return dst.ToArray();
    }

    private static bool IsAsciiFourCc(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] < 0x20 || value[i] > 0x7E)
            {
                return false;
            }
        }

        return true;
    }

    private static void WritePngChunk(Stream dst, ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> data)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(header[0..4], data.Length);
        chunkType.CopyTo(header[4..8]);
        dst.Write(header);
        if (!data.IsEmpty)
        {
            dst.Write(data);
        }

        uint crc = ComputeCrc32(chunkType, data);
        Span<byte> crcBuf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBuf, crc);
        dst.Write(crcBuf);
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
