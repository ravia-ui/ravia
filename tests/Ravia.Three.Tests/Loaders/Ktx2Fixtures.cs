using System.Buffers.Binary;

namespace Ravia.Three.Tests.Loaders;

/// <summary>
/// Deterministic KTX2 writer (plan m10c F3a-3 K19, mirror of <c>loaders/tests_ktx2.rs</c>): header, level index,
/// one-sample basic DFD, KVD, then levels smallest-first aligned to 16. Levels are constant-colour blocks: ASTC 4×4
/// void-extent, BC7 mode 6 and ETC2 RGBA8 (EAC alpha + individual-mode colour, +2 modifier), or raw RGBA8 texels.
/// </summary>
internal sealed class Ktx2Fixture
{
    internal const uint Rgba8 = 37, Rgba8Srgb = 43, Bc7 = 145, Bc7Srgb = 146, Etc2 = 151, Etc2Srgb = 152, Astc = 157, AstcSrgb = 158;

    internal uint VkFormat;
    internal uint TypeSize = 1;
    internal uint Width;
    internal uint Height;
    internal uint Depth { get; set; }
    internal uint Layers { get; set; }
    internal uint Faces = 1;
    internal uint LevelCount;
    internal uint Scheme { get; set; }
    internal byte Model;
    internal byte Transfer;
    internal byte[] Dims = new byte[4];
    internal byte Plane;
    internal List<byte[]> Levels = [];

    /// <summary>A valid file: <paramref name="levels"/> stored levels (0 = RGBA8 without levels) of one colour.</summary>
    internal static Ktx2Fixture Solid(uint vk, int width, int height, int levels, byte r, byte g, byte b, byte a = 255)
    {
        bool block = vk is not (Rgba8 or Rgba8Srgb);
        var file = new Ktx2Fixture
        {
            VkFormat = vk,
            Width = (uint)width,
            Height = (uint)height,
            LevelCount = (uint)levels,
            Model = vk switch { Bc7 or Bc7Srgb => 134, Etc2 or Etc2Srgb => 161, Astc or AstcSrgb => 162, _ => 1 },
            Transfer = vk is Rgba8Srgb or Bc7Srgb or Etc2Srgb or AstcSrgb ? (byte)2 : (byte)1,
            Dims = block ? [3, 3, 0, 0] : [0, 0, 0, 0],
            Plane = block ? (byte)16 : (byte)4,
        };
        for (int l = 0; l < System.Math.Max(1, levels); l++)
        {
            int w = System.Math.Max(1, width >> l), h = System.Math.Max(1, height >> l);
            file.Levels.Add(block ? Blocks(vk, w, h, r, g, b, a) : Texels(w, h, r, g, b, a));
        }

        return file;
    }

    /// <summary>Full chain level count of a <paramref name="width"/> × <paramref name="height"/> image.</summary>
    internal static int FullLevels(int width, int height) => 32 - int.LeadingZeroCount(System.Math.Max(width, height));

    internal byte[] Bytes()
    {
        int n = Levels.Count;
        int indexEnd = 80 + 24 * n;
        var dfd = new byte[44];
        BinaryPrimitives.WriteUInt32LittleEndian(dfd, 44);
        BinaryPrimitives.WriteUInt32LittleEndian(dfd.AsSpan(8), 2u | (40u << 16));
        dfd[12] = Model;
        dfd[13] = 1;
        dfd[14] = Transfer;
        Dims.CopyTo(dfd, 16);
        dfd[20] = Plane;
        byte[] key = "KTXorientation\0rd\0"u8.ToArray();
        var kvd = new byte[(4 + key.Length + 3) & ~3];
        BinaryPrimitives.WriteUInt32LittleEndian(kvd, (uint)key.Length);
        key.CopyTo(kvd, 4);
        int dfdAt = indexEnd, kvdAt = dfdAt + dfd.Length;
        int dataAt = Align(kvdAt + kvd.Length);
        var offsets = new int[n];
        for (int l = n - 1; l >= 0; l--)
        {
            offsets[l] = dataAt;
            dataAt = Align(dataAt + Levels[l].Length);
        }

        var output = new byte[dataAt];
        ReadOnlySpan<byte> identifier = [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];
        identifier.CopyTo(output);
        uint[] header = [VkFormat, TypeSize, Width, Height, Depth, Layers, Faces, LevelCount, Scheme, (uint)dfdAt, (uint)dfd.Length, (uint)kvdAt, (uint)kvd.Length];
        for (int i = 0; i < header.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(12 + 4 * i), header[i]);
        for (int l = 0; l < n; l++)
        {
            Span<byte> entry = output.AsSpan(80 + 24 * l);
            BinaryPrimitives.WriteUInt64LittleEndian(entry, (ulong)offsets[l]);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[8..], (ulong)Levels[l].Length);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[16..], (ulong)Levels[l].Length);
            Levels[l].CopyTo(output, offsets[l]);
        }

        dfd.CopyTo(output, dfdAt);
        kvd.CopyTo(output, kvdAt);
        return output;
    }

    /// <summary>The repacked chain op 10 returns: levels base first, back to back.</summary>
    internal byte[] Chain() => [.. Levels.SelectMany(static l => l)];

    private static int Align(int value) => (value + 15) & ~15;

    private static byte[] Texels(int w, int h, byte r, byte g, byte b, byte a)
    {
        var bytes = new byte[w * h * 4];
        for (int i = 0; i < bytes.Length; i += 4) (bytes[i], bytes[i + 1], bytes[i + 2], bytes[i + 3]) = (r, g, b, a);
        return bytes;
    }

    private static byte[] Blocks(uint vk, int w, int h, byte r, byte g, byte b, byte a)
    {
        byte[] block = vk switch
        {
            Bc7 or Bc7Srgb => Bc7Block(r, g, b, a),
            Etc2 or Etc2Srgb => Etc2Block(r, g, b, a),
            _ => AstcBlock(r, g, b, a),
        };
        int count = ((w + 3) / 4) * ((h + 3) / 4);
        var bytes = new byte[count * 16];
        for (int i = 0; i < count; i++) block.CopyTo(bytes, i * 16);
        return bytes;
    }

    /// <summary>ASTC LDR void-extent block: constant UNORM16 colour, no extent.</summary>
    internal static byte[] AstcBlock(byte r, byte g, byte b, byte a)
    {
        var block = new byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(block, 0xFFFF_FFFF_FFFF_FDFC);
        ushort[] c = [(ushort)(r * 257), (ushort)(g * 257), (ushort)(b * 257), (ushort)(a * 257)];
        for (int i = 0; i < 4; i++) BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(8 + 2 * i), c[i]);
        return block;
    }

    /// <summary>BC7 mode 6 block: equal 7-bit endpoints plus p-bit (exact 8-bit colour), all indices 0.</summary>
    internal static byte[] Bc7Block(byte r, byte g, byte b, byte a)
    {
        var bits = new BitWriter();
        bits.Write(1u << 6, 7);
        foreach (byte c in new[] { r, g, b, a })
        {
            bits.Write((uint)(c >> 1), 7);
            bits.Write((uint)(c >> 1), 7);
        }

        // One p-bit per endpoint: the low bit of every channel must agree, so pick the alpha's (255 → 1).
        bits.Write((uint)(a & 1), 1);
        bits.Write((uint)(a & 1), 1);
        return bits.Block;
    }

    /// <summary>ETC2 RGBA8 block: EAC alpha (multiplier 0 = exact) and an individual-mode colour (4-bit × 17 + 2).</summary>
    internal static byte[] Etc2Block(byte r, byte g, byte b, byte a)
    {
        var block = new byte[16];
        block[0] = a;
        block[1] = 0x00;
        block[8] = (byte)((r >> 4) << 4 | (r >> 4));
        block[9] = (byte)((g >> 4) << 4 | (g >> 4));
        block[10] = (byte)((b >> 4) << 4 | (b >> 4));
        block[11] = 0;
        return block;
    }

    private sealed class BitWriter
    {
        private int _at;
        internal byte[] Block { get; } = new byte[16];

        internal void Write(uint value, int count)
        {
            for (int i = 0; i < count; i++, _at++)
            {
                if (((value >> i) & 1) != 0) Block[_at >> 3] |= (byte)(1 << (_at & 7));
            }
        }
    }
}

/// <summary>
/// Basis Universal KTX2 files for the managed tests (plan m10c F3a-3 3b, mirror of <c>loaders/tests_basis.rs</c>): UASTC
/// solid-colour blocks (mode 8), raw or in Zstd frames of raw blocks, and the ETC1S <c>helmet-etc1s.ktx2</c>.
/// </summary>
internal static class BasisFixture
{
    /// <summary>An ETC1S/BasisLZ crop of the CC0 SciFiHelmet normal map, made with the pinned Basis Universal encoder (768 × 512, one level, sRGB).</summary>
    internal static byte[] Etc1s([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "..", "native", "ravia_three", "tests", "fixtures", "basisu", "helmet-etc1s.ktx2"));

    /// <summary>A 2D UASTC file of one colour: <paramref name="levels"/> stored levels, scheme 0 (raw) or 2 (Zstd).</summary>
    internal static byte[] Uastc(int width, int height, int levels, int scheme, byte r, byte g, byte b, bool srgb = true, uint layers = 0)
    {
        var data = new byte[levels][];
        var raw = new int[levels];
        for (int l = 0; l < levels; l++)
        {
            int blocks = ((System.Math.Max(1, width >> l) + 3) / 4) * ((System.Math.Max(1, height >> l) + 3) / 4);
            byte[] block = Solid(r, g, b);
            var level = new byte[blocks * 16];
            for (int i = 0; i < level.Length; i += 16) block.CopyTo(level, i);
            raw[l] = level.Length;
            data[l] = scheme == 2 ? ZstdRaw(level) : level;
        }

        var dfd = new byte[44];
        BinaryPrimitives.WriteUInt32LittleEndian(dfd, 44);
        BinaryPrimitives.WriteUInt32LittleEndian(dfd.AsSpan(8), 2u | (40u << 16));
        (dfd[12], dfd[13], dfd[14], dfd[16], dfd[17], dfd[20]) = (166, 1, srgb ? (byte)2 : (byte)1, 3, 3, 16);
        BinaryPrimitives.WriteUInt32LittleEndian(dfd.AsSpan(28), (127u << 16) | (3u << 24));
        BinaryPrimitives.WriteUInt32LittleEndian(dfd.AsSpan(36), uint.MaxValue);
        int dfdAt = 80 + (24 * levels);
        int at = (dfdAt + dfd.Length + 15) & ~15;
        var offsets = new int[levels];
        for (int l = levels - 1; l >= 0; l--)
        {
            offsets[l] = at;
            at = (at + data[l].Length + 15) & ~15;
        }

        var output = new byte[at];
        ReadOnlySpan<byte> identifier = [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];
        identifier.CopyTo(output);
        uint[] header = [0, 1, (uint)width, (uint)height, 0, layers, 1, (uint)levels, (uint)scheme, (uint)dfdAt, 44, 0, 0];
        for (int i = 0; i < header.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(12 + (4 * i)), header[i]);
        for (int l = 0; l < levels; l++)
        {
            Span<byte> entry = output.AsSpan(80 + (24 * l));
            BinaryPrimitives.WriteUInt64LittleEndian(entry, (ulong)offsets[l]);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[8..], (ulong)data[l].Length);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[16..], (ulong)raw[l]);
            data[l].CopyTo(output, offsets[l]);
        }

        dfd.CopyTo(output, dfdAt);
        return output;
    }

    private static byte[] Solid(byte r, byte g, byte b)
    {
        var block = new byte[16];
        int bit = 0;
        void Write(uint value, int count)
        {
            for (int i = 0; i < count; i++, bit++)
                if (((value >> i) & 1) != 0) block[bit >> 3] |= (byte)(1 << (bit & 7));
        }

        Write(0x17, 5);
        foreach (byte c in new[] { r, g, b, (byte)255 }) Write(c, 8);
        Write(1, 1);
        Write(0, 3);
        Write(2, 2);
        foreach (byte c in new[] { r, g, b }) Write((uint)((c * 31) + 127) / 255, 5);
        return block;
    }

    private static byte[] ZstdRaw(byte[] data)
    {
        var output = new List<byte> { 0x28, 0xB5, 0x2F, 0xFD, 0xA0, (byte)data.Length, (byte)(data.Length >> 8), (byte)(data.Length >> 16), (byte)(data.Length >> 24) };
        uint header = 1u | ((uint)data.Length << 3);
        output.AddRange([(byte)header, (byte)(header >> 8), (byte)(header >> 16)]);
        output.AddRange(data);
        return [.. output];
    }
}
