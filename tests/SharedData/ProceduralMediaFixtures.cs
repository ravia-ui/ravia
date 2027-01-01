using System.Buffers.Binary;
using System.IO.Compression;

namespace Ravia.Samples.M2a2;

/// <summary>
/// Deterministic procedural media fixtures (multi-frame GIF89a, APNG, KTX2/DDS BC7 &amp; ASTC,
/// and Bodymovin v5.x Lottie JSON) used by the interactive <c>M8b</c> showcase and tests.
/// </summary>
public static class ProceduralMediaFixtures
{
    /// <summary>
    /// Creates a valid 2-frame animated GIF89a (frame 0 = crimson, frame 1 = emerald,
    /// <paramref name="delayCs"/> × 10 ms per frame, infinite loop).
    /// </summary>
    public static byte[] CreateTwoFrameAnimatedGif(int width = 32, int height = 32, ushort delayCs = 10, ushort loopCount = 0)
    {
        using var ms = new MemoryStream(512);
        // Header: GIF89a
        ms.Write("GIF89a"u8);
        // Logical Screen Descriptor (2-entry Global Color Table: idx 0 = crimson, idx 1 = emerald)
        WriteU16LE(ms, (ushort)width);
        WriteU16LE(ms, (ushort)height);
        ms.WriteByte(0x80); // GCT flag = 1, color res = 0, sort = 0, GCT size = 2^(0+1) = 2
        ms.WriteByte(0x00); // background color index
        ms.WriteByte(0x00); // pixel aspect ratio

        // GCT: index 0 = (230, 50, 70), index 1 = (40, 210, 110)
        ms.Write([230, 50, 70, 40, 210, 110]);

        // NETSCAPE2.0 Application Extension for looping (0 = infinite)
        ms.Write([0x21, 0xFF, 0x0B]);
        ms.Write("NETSCAPE2.0"u8);
        ms.Write([0x03, 0x01]);
        WriteU16LE(ms, loopCount);
        ms.WriteByte(0x00);

        WriteSolidGifFrame(ms, (ushort)width, (ushort)height, colorIndex: 0, delayCs);
        WriteSolidGifFrame(ms, (ushort)width, (ushort)height, colorIndex: 1, delayCs);

        ms.WriteByte(0x3B); // GIF Trailer
        return ms.ToArray();
    }

    private static void WriteSolidGifFrame(MemoryStream ms, ushort w, ushort h, byte colorIndex, ushort delayCs)
    {
        // Graphic Control Extension
        ms.Write([0x21, 0xF9, 0x04, 0x04]); // disposal = Keep
        WriteU16LE(ms, delayCs);
        ms.Write([0x00, 0x00]); // no transparent index, block terminator

        // Image Descriptor
        ms.WriteByte(0x2C);
        WriteU16LE(ms, 0);
        WriteU16LE(ms, 0);
        WriteU16LE(ms, w);
        WriteU16LE(ms, h);
        ms.WriteByte(0x00); // no LCT, not interlaced

        // LZW stream with minCodeSize = 2 (clear=4, EOI=5, 3-bit codes; reset before code table grows past 7)
        const int minCodeSize = 2;
        ms.WriteByte(minCodeSize);
        int pixelCount = w * h;
        List<byte> lzwBytes = EncodeConstantGifLzw(pixelCount, colorIndex);
        int offset = 0;
        while (offset < lzwBytes.Count)
        {
            int chunk = Math.Min(255, lzwBytes.Count - offset);
            ms.WriteByte((byte)chunk);
            for (int i = 0; i < chunk; i++)
            {
                ms.WriteByte(lzwBytes[offset + i]);
            }

            offset += chunk;
        }

        ms.WriteByte(0x00); // sub-block terminator
    }

    private static List<byte> EncodeConstantGifLzw(int pixelCount, byte colorIndex)
    {
        // With minCodeSize=2, clear=4, eoi=5, first dict entry=6, max 3-bit code=7.
        // Emit Clear every 2 symbols so code width strictly stays 3 bits (zero table overflow!).
        var output = new List<byte>((pixelCount / 2) + 8);
        int bitBuf = 0;
        int bitCount = 0;

        void Emit3(int code)
        {
            bitBuf |= (code & 0x7) << bitCount;
            bitCount += 3;
            while (bitCount >= 8)
            {
                output.Add((byte)(bitBuf & 0xFF));
                bitBuf >>= 8;
                bitCount -= 8;
            }
        }

        Emit3(4); // Clear
        int sinceClear = 0;
        for (int i = 0; i < pixelCount; i++)
        {
            Emit3(colorIndex);
            sinceClear++;
            if (sinceClear == 2)
            {
                Emit3(4); // Clear before code width would grow to 4 bits
                sinceClear = 0;
            }
        }

        Emit3(5); // EOI
        if (bitCount > 0)
        {
            output.Add((byte)(bitBuf & 0xFF));
        }

        return output;
    }

    /// <summary>
    /// Creates a valid 2-frame APNG (frame 0 = royal blue, frame 1 = amber gold, 100 ms/frame).
    /// </summary>
    public static byte[] CreateTwoFrameApng(int width = 24, int height = 24, ushort delayMs = 100, uint loopCount = 0)
    {
        using var ms = new MemoryStream(1024);
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        // IHDR
        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4, 4), (uint)height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        WritePngChunk(ms, "IHDR"u8, ihdr);

        // acTL (2 frames, loopCount plays)
        byte[] actl = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(actl.AsSpan(0, 4), 2u);
        BinaryPrimitives.WriteUInt32BigEndian(actl.AsSpan(4, 4), loopCount);
        WritePngChunk(ms, "acTL"u8, actl);

        // fcTL #0
        WritePngChunk(ms, "fcTL"u8, BuildFctl(0, width, height, delayMs, 1000));
        // IDAT (frame 0: blue)
        WritePngChunk(ms, "IDAT"u8, ZlibCompressSolidRgba(width, height, 45, 110, 240, 255));

        // fcTL #1
        WritePngChunk(ms, "fcTL"u8, BuildFctl(1, width, height, delayMs, 1000));
        // fdAT (seq=2, frame 1: amber)
        byte[] z1 = ZlibCompressSolidRgba(width, height, 245, 175, 35, 255);
        byte[] fdat = new byte[4 + z1.Length];
        BinaryPrimitives.WriteUInt32BigEndian(fdat.AsSpan(0, 4), 2u);
        z1.CopyTo(fdat, 4);
        WritePngChunk(ms, "fdAT"u8, fdat);

        WritePngChunk(ms, "IEND"u8, []);
        return ms.ToArray();
    }

    private static byte[] BuildFctl(uint seq, int width, int height, ushort delayNum, ushort delayDen)
    {
        byte[] buf = new byte[26];
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0, 4), seq);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(4, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(8, 4), (uint)height);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(12, 4), 0u);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(16, 4), 0u);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(20, 2), delayNum);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(22, 2), delayDen);
        buf[24] = 0; // dispose None
        buf[25] = 0; // blend Source
        return buf;
    }

    private static byte[] ZlibCompressSolidRgba(int width, int height, byte r, byte g, byte b, byte a)
    {
        byte[] scanlines = new byte[height * (1 + (width * 4))];
        int stride = 1 + (width * 4);
        for (int y = 0; y < height; y++)
        {
            int row = y * stride;
            scanlines[row] = 0; // filter None
            for (int x = 0; x < width; x++)
            {
                int px = row + 1 + (x * 4);
                scanlines[px] = r;
                scanlines[px + 1] = g;
                scanlines[px + 2] = b;
                scanlines[px + 3] = a;
            }
        }

        using var outMs = new MemoryStream();
        using (var zlib = new ZLibStream(outMs, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(scanlines);
        }

        return outMs.ToArray();
    }

    private static void WritePngChunk(MemoryStream ms, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lenBytes, (uint)data.Length);
        ms.Write(lenBytes);
        ms.Write(type);
        ms.Write(data);
        uint crc = ComputeCrc32(type, data);
        BinaryPrimitives.WriteUInt32BigEndian(lenBytes, crc);
        ms.Write(lenBytes);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFF_FFFFu;
        crc = UpdateCrc(crc, type);
        crc = UpdateCrc(crc, data);
        return crc ^ 0xFFFF_FFFFu;
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> span)
    {
        for (int i = 0; i < span.Length; i++)
        {
            crc ^= span[i];
            for (int b = 0; b < 8; b++)
            {
                crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB8_8320u : (crc >> 1);
            }
        }

        return crc;
    }

    /// <summary>
    /// Creates a valid KTX2 container carrying solid-color ASTC 4×4 void-extent blocks
    /// (supporting non-block-multiple dimensions such as <c>10×10</c> or <c>18×14</c>).
    /// </summary>
    public static byte[] CreateKtx2Astc4x4(int width = 18, int height = 14, byte r = 70, byte g = 180, byte b = 245, byte a = 255)
    {
        int blocksX = (width + 3) / 4;
        int blocksY = (height + 3) / 4;
        byte[] payload = new byte[blocksX * blocksY * 16];
        // Valid 128-bit ASTC LDR void-extent solid-color block.
        ReadOnlySpan<byte> block =
        [
            0xFC, 0xFD, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,
            r, r, g, g, b, b, a, a,
        ];
        for (int i = 0; i < blocksX * blocksY; i++)
        {
            block.CopyTo(payload.AsSpan(i * 16, 16));
        }

        return BuildKtx2Container(vkFormat: 157u, (uint)width, (uint)height, payload);
    }

    /// <summary>
    /// Creates a valid KTX2 container carrying solid-color BC7 blocks (mode 6 uniform color).
    /// </summary>
    public static byte[] CreateKtx2Bc7(int width = 16, int height = 16, byte r = 240, byte g = 120, byte b = 55, byte a = 255)
    {
        int blocksX = (width + 3) / 4;
        int blocksY = (height + 3) / 4;
        byte[] payload = new byte[blocksX * blocksY * 16];
        byte[] block = BuildSolidBc7Block(r, g, b, a);
        for (int i = 0; i < blocksX * blocksY; i++)
        {
            block.CopyTo(payload, i * 16);
        }

        return BuildKtx2Container(vkFormat: 145u, (uint)width, (uint)height, payload);
    }

    /// <summary>Creates a valid DDS (<c>DX10</c>) container carrying solid-color <c>BC7</c> blocks.</summary>
    public static byte[] CreateDdsBc7(int width = 12, int height = 12, byte r = 80, byte g = 220, byte b = 140, byte a = 255)
    {
        int blocksX = (width + 3) / 4;
        int blocksY = (height + 3) / 4;
        int payloadLen = blocksX * blocksY * 16;
        byte[] dds = new byte[148 + payloadLen];
        "DDS "u8.CopyTo(dds);
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(4, 4), 124u); // header size
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(8, 4), 0x1007u); // flags
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(12, 4), (uint)height);
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(16, 4), (uint)width);
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(76, 4), 32u); // pixelformat size
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(80, 4), 4u); // DDPF_FOURCC
        "DX10"u8.CopyTo(dds.AsSpan(84, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(128, 4), 98u); // DXGI_FORMAT_BC7_UNORM
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(132, 4), 3u); // D3D10_RESOURCE_DIMENSION_TEXTURE2D
        BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(140, 4), 1u); // arraySize

        byte[] block = BuildSolidBc7Block(r, g, b, a);
        for (int i = 0; i < blocksX * blocksY; i++)
        {
            block.CopyTo(dds, 148 + (i * 16));
        }

        return dds;
    }

    private static byte[] BuildSolidBc7Block(byte r, byte g, byte b, byte a)
    {
        // BC7 Mode 6 (lowest 7 bits = 0b1000000 = 0x40): 1 subset, 7-bit RGBA endpoints + 1 p-bit each.
        // Pack identical endpoint0 == endpoint1 so all index bits (0) decode to exact (r, g, b, a).
        ulong lo = 0x40UL; // mode 6
        int bit = 7;
        void WriteBits(ref ulong low, ref ulong high, uint val, int count)
        {
            for (int i = 0; i < count; i++)
            {
                ulong bitVal = (val >> i) & 1UL;
                if (bit < 64) low |= bitVal << bit;
                else high |= bitVal << (bit - 64);
                bit++;
            }
        }

        ulong hi = 0;
        uint r7 = (uint)(r >> 1);
        uint g7 = (uint)(g >> 1);
        uint b7 = (uint)(b >> 1);
        uint a7 = (uint)(a >> 1);
        uint pBit = (uint)(r & 1);
        WriteBits(ref lo, ref hi, r7, 7);
        WriteBits(ref lo, ref hi, r7, 7);
        WriteBits(ref lo, ref hi, g7, 7);
        WriteBits(ref lo, ref hi, g7, 7);
        WriteBits(ref lo, ref hi, b7, 7);
        WriteBits(ref lo, ref hi, b7, 7);
        WriteBits(ref lo, ref hi, a7, 7);
        WriteBits(ref lo, ref hi, a7, 7);
        WriteBits(ref lo, ref hi, pBit, 1);
        WriteBits(ref lo, ref hi, pBit, 1);

        byte[] block = new byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(block.AsSpan(0, 8), lo);
        BinaryPrimitives.WriteUInt64LittleEndian(block.AsSpan(8, 8), hi);
        return block;
    }

    private static byte[] BuildKtx2Container(uint vkFormat, uint width, uint height, byte[] payload)
    {
        const int DataOffset = 80 + 24;
        byte[] buf = new byte[DataOffset + payload.Length];
        ReadOnlySpan<byte> magic = [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];
        magic.CopyTo(buf);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(12, 4), vkFormat);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(16, 4), 1u); // typeSize
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(20, 4), width);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(24, 4), height);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(36, 4), 1u); // faceCount
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(40, 4), 1u); // levelCount
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(44, 4), 0u); // supercompressionScheme = None
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(80, 8), (ulong)DataOffset);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(88, 8), (ulong)payload.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(96, 8), (ulong)payload.Length);
        payload.CopyTo(buf, DataOffset);
        return buf;
    }

    /// <summary>
    /// Returns a rich multi-layer Bodymovin v5.x JSON animation featuring parent transform inheritance,
    /// cubic-Bezier keyframe easing, gradient fill, and an animated TrimPath ring.
    /// </summary>
    public static string CreateSampleLottieJson() =>
        """
        {
          "v": "5.7.4",
          "nm": "RaviaPulseRing",
          "fr": 60,
          "ip": 0,
          "op": 60,
          "w": 200,
          "h": 200,
          "layers": [
            {
              "ind": 2,
              "parent": 1,
              "ty": 4,
              "ip": 0,
              "op": 60,
              "st": 0,
              "ks": {
                "o": { "a": 0, "k": 100 },
                "r": { "a": 1, "k": [
                  { "t": 0, "s": [0], "o": { "x": [0.42], "y": [0] }, "i": { "x": [0.58], "y": [1] } },
                  { "t": 60, "s": [360] }
                ]},
                "p": { "a": 0, "k": [0, 0] },
                "a": { "a": 0, "k": [0, 0] },
                "s": { "a": 0, "k": [100, 100] }
              },
              "shapes": [
                {
                  "ty": "gr",
                  "it": [
                    { "ty": "el", "p": { "a": 0, "k": [0, 0] }, "s": { "a": 0, "k": [132, 132] } },
                    { "ty": "tm",
                      "s": { "a": 0, "k": 0 },
                      "e": { "a": 1, "k": [
                        { "t": 0, "s": [15], "o": { "x": [0.25], "y": [0.1] }, "i": { "x": [0.25], "y": [1] } },
                        { "t": 30, "s": [95], "o": { "x": [0.42], "y": [0] }, "i": { "x": [0.58], "y": [1] } },
                        { "t": 60, "s": [15] }
                      ]},
                      "o": { "a": 0, "k": 0 }
                    },
                    { "ty": "st", "c": { "a": 0, "k": [0.22, 0.74, 0.97, 1] }, "o": { "a": 0, "k": 100 }, "w": { "a": 0, "k": 12 }, "lc": 2, "lj": 2 },
                    { "ty": "tr", "p": { "a": 0, "k": [0, 0] }, "a": { "a": 0, "k": [0, 0] }, "s": { "a": 0, "k": [100, 100] }, "r": { "a": 0, "k": 0 }, "o": { "a": 0, "k": 100 } }
                  ]
                }
              ]
            },
            {
              "ind": 3,
              "parent": 1,
              "ty": 4,
              "ip": 0,
              "op": 60,
              "st": 0,
              "ks": {
                "o": { "a": 0, "k": 100 },
                "r": { "a": 0, "k": 0 },
                "p": { "a": 1, "k": [
                  { "t": 0, "s": [-32, 0], "o": { "x": [0.42], "y": [0] }, "i": { "x": [0.58], "y": [1] } },
                  { "t": 30, "s": [32, 0], "o": { "x": [0.42], "y": [0] }, "i": { "x": [0.58], "y": [1] } },
                  { "t": 60, "s": [-32, 0] }
                ]},
                "a": { "a": 0, "k": [0, 0] },
                "s": { "a": 0, "k": [100, 100] }
              },
              "shapes": [
                {
                  "ty": "gr",
                  "it": [
                    { "ty": "rc", "p": { "a": 0, "k": [0, 0] }, "s": { "a": 0, "k": [56, 56] }, "r": { "a": 0, "k": 14 } },
                    { "ty": "gf", "t": 1, "s": { "a": 0, "k": [-28, -28] }, "e": { "a": 0, "k": [28, 28] }, "g": { "p": 2, "k": { "k": [0, 0.96, 0.36, 0.52, 1, 0.45, 0.32, 0.98] } }, "o": { "a": 0, "k": 100 } },
                    { "ty": "tr", "p": { "a": 0, "k": [0, 0] }, "a": { "a": 0, "k": [0, 0] }, "s": { "a": 0, "k": [100, 100] }, "r": { "a": 0, "k": 0 }, "o": { "a": 0, "k": 100 } }
                  ]
                }
              ]
            },
            {
              "ind": 1,
              "ty": 3,
              "ip": 0,
              "op": 60,
              "st": 0,
              "ks": {
                "o": { "a": 0, "k": 100 },
                "r": { "a": 0, "k": 0 },
                "p": { "a": 0, "k": [100, 100] },
                "a": { "a": 0, "k": [0, 0] },
                "s": { "a": 0, "k": [100, 100] }
              }
            }
          ]
        }
        """;

    private static void WriteU16LE(MemoryStream ms, ushort val)
    {
        ms.WriteByte((byte)(val & 0xFF));
        ms.WriteByte((byte)(val >> 8));
    }
}
