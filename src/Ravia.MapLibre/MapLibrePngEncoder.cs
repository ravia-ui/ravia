using System.Buffers.Binary;
using System.IO.Compression;

namespace Ravia.MapLibre;

/// <summary>
/// Self-contained, NativeAOT-safe RFC 2083 PNG encoder streaming filtered/unpremultiplied scanlines
/// one row at a time (<c>1 + width * 4</c> byte row buffer, <c>0 B</c> LOH) into <see cref="ZLibStream"/>.
/// </summary>
internal static class MapLibrePngEncoder
{
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly uint[] s_crcTable = BuildCrcTable();

    public static byte[] EncodeRgba8(ReadOnlySpan<byte> rgbaPixels, uint width, uint height, bool isPremultiplied)
    {
        using var ms = new MemoryStream(EstimateInitialCapacity(width, height));
        WriteRgba8(rgbaPixels, width, height, isPremultiplied, ms);
        return ms.ToArray();
    }

    public static void WriteRgba8(
        ReadOnlySpan<byte> rgbaPixels,
        uint width,
        uint height,
        bool isPremultiplied,
        Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (width == 0 || height == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "PNG dimensions must be positive.");
        }

        int rowBytes = checked((int)(width * 4u));
        long requiredBytes = (long)rowBytes * height;
        if (rgbaPixels.Length < requiredBytes)
        {
            throw new ArgumentException($"RGBA buffer length ({rgbaPixels.Length}) is smaller than {requiredBytes}.", nameof(rgbaPixels));
        }

        destination.Write(PngSignature);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.Slice(0, 4), width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.Slice(4, 4), height);
        ihdr[8] = 8; // 8-bit depth
        ihdr[9] = 6; // RGBA color type
        ihdr[10] = 0; // Deflate compression
        ihdr[11] = 0; // Adaptive filtering
        ihdr[12] = 0; // No interlace
        WriteChunk(destination, "IHDR"u8, ihdr);

        // Stream compressed IDAT chunks via fixed SOH buffers:
        // - scanline buffer: 1 + width * 4 (<= 65,537 B for up to 4096 * 4x = 16,384 px -> 0 B LOH)
        // - chunked IDAT buffer: fixed 32,768 B SOH buffer emitting RFC 2083 IDAT chunks as ZLibStream flushes -> 0 B LOH.
        using (var idatSink = new ChunkedIdatStream(destination))
        {
            using (var zlib = new ZLibStream(idatSink, CompressionLevel.Fastest, leaveOpen: true))
            {
                byte[] scanline = new byte[1 + rowBytes];
                scanline[0] = 0; // Filter type 0 (None)

                for (uint y = 0; y < height; y++)
                {
                    ReadOnlySpan<byte> srcRow = rgbaPixels.Slice(checked((int)(y * (uint)rowBytes)), rowBytes);
                    if (!isPremultiplied)
                    {
                        srcRow.CopyTo(scanline.AsSpan(1, rowBytes));
                    }
                    else
                    {
                        UnpremultiplyRow(srcRow, scanline.AsSpan(1, rowBytes));
                    }

                    zlib.Write(scanline, 0, scanline.Length);
                }
            }

            idatSink.FlushPendingIdat();
        }

        WriteChunk(destination, "IEND"u8, ReadOnlySpan<byte>.Empty);
    }

    private static void UnpremultiplyRow(ReadOnlySpan<byte> src, Span<byte> dst)
    {
        for (int i = 0; i < src.Length; i += 4)
        {
            byte a = src[i + 3];
            if (a == 255)
            {
                dst[i] = src[i];
                dst[i + 1] = src[i + 1];
                dst[i + 2] = src[i + 2];
                dst[i + 3] = 255;
            }
            else if (a == 0)
            {
                dst[i] = 0;
                dst[i + 1] = 0;
                dst[i + 2] = 0;
                dst[i + 3] = 0;
            }
            else
            {
                int half = a >> 1;
                int r = ((src[i] * 255) + half) / a;
                int g = ((src[i + 1] * 255) + half) / a;
                int b = ((src[i + 2] * 255) + half) / a;
                dst[i] = (byte)(r > 255 ? 255 : r);
                dst[i + 1] = (byte)(g > 255 ? 255 : g);
                dst[i + 2] = (byte)(b > 255 ? 255 : b);
                dst[i + 3] = a;
            }
        }
    }

    private static void WriteChunk(Stream destination, ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> data)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(header.Slice(0, 4), (uint)data.Length);
        chunkType.CopyTo(header.Slice(4, 4));
        destination.Write(header);

        if (data.Length > 0)
        {
            destination.Write(data);
        }

        uint crc = 0xFFFF_FFFFu;
        crc = UpdateCrc(crc, chunkType);
        crc = UpdateCrc(crc, data);
        crc ^= 0xFFFF_FFFFu;

        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        destination.Write(crcBytes);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        uint[] table = s_crcTable;
        for (int i = 0; i < bytes.Length; i++)
        {
            crc = table[(crc ^ bytes[i]) & 0xFFu] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1u) != 0 ? 0xEDB8_8320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }

    private static int EstimateInitialCapacity(uint width, uint height)
    {
        long raw = (long)width * height * 4L;
        return (int)Math.Clamp(raw / 4L, 1024L, 65536L);
    }

    private sealed class ChunkedIdatStream(Stream destination) : Stream
    {
        private const int ChunkCapacity = 32_768;
        private readonly byte[] _buffer = new byte[ChunkCapacity];
        private int _buffered;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count) =>
            Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> source)
        {
            int pos = 0;
            while (pos < source.Length)
            {
                int space = ChunkCapacity - _buffered;
                int toCopy = Math.Min(space, source.Length - pos);
                source.Slice(pos, toCopy).CopyTo(_buffer.AsSpan(_buffered, toCopy));
                _buffered += toCopy;
                pos += toCopy;
                if (_buffered == ChunkCapacity)
                {
                    FlushPendingIdat();
                }
            }
        }

        public void FlushPendingIdat()
        {
            if (_buffered > 0)
            {
                WriteChunk(destination, "IDAT"u8, _buffer.AsSpan(0, _buffered));
                _buffered = 0;
            }
        }

        public override void Flush() => FlushPendingIdat();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
