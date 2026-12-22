using System.Buffers.Binary;

namespace Ravia.Samples.M10.Shared;

/// <summary>
/// Writes the route-32 KTX2 files in memory (plan m10c F3a-3 K18/K19: no encoder-made assets): one 64 × 64 full-chain
/// file per precompressed format and a UASTC + Zstd Basis file, each mip level a constant-colour block of a different
/// colour so minification shows the level chain. ETC1S has no in-memory writer (it needs the Basis encoder), so it is
/// covered by tests only (<c>helmet-etc1s.ktx2</c>, a test fixture that is not shipped in the sample).
/// </summary>
internal static class Ktx2SampleFiles
{
    internal const uint Astc = 157, Bc7 = 145, Etc2 = 151, Rgba8 = 37;
    private const int Size = 64;

    /// <summary>Opens <c>asset://ktx2/&lt;name&gt;.ktx2</c>; <see langword="null"/> for any other path.</summary>
    internal static Stream? Open(string package, string path) => path switch
    {
        "astc.ktx2" => new MemoryStream(File(Astc, 162)),
        "bc7.ktx2" => new MemoryStream(File(Bc7, 134)),
        "etc2.ktx2" => new MemoryStream(File(Etc2, 161)),
        "rgba8.ktx2" => new MemoryStream(File(Rgba8, 1)),
        "uastc.ktx2" => new MemoryStream(Uastc()),
        _ => null,
    };

    /// <summary>
    /// A 64 × 64 sRGB UASTC file with a full chain in Zstd frames of raw blocks (no compressor needed): every block of
    /// a level is a UASTC solid-colour block (mode 8) of the level's palette colour.
    /// </summary>
    private static byte[] Uastc()
    {
        int levels = 32 - int.LeadingZeroCount(Size);
        var data = new byte[levels][];
        var raw = new int[levels];
        for (int l = 0; l < levels; l++)
        {
            int blocks = (Math.Max(1, Size >> l) + 3) / 4;
            var (r, g, b) = Palette[l % Palette.Length];
            byte[] block = SolidUastc(r, g, b);
            var level = new byte[blocks * blocks * 16];
            for (int i = 0; i < level.Length; i += 16) block.CopyTo(level, i);
            raw[l] = level.Length;
            data[l] = ZstdRaw(level);
        }

        var dfd = new byte[44];
        BinaryPrimitives.WriteUInt32LittleEndian(dfd, 44);
        BinaryPrimitives.WriteUInt32LittleEndian(dfd.AsSpan(8), 2u | (40u << 16));
        (dfd[12], dfd[13], dfd[14], dfd[16], dfd[17], dfd[20]) = (166, 1, 2, 3, 3, 16);
        BinaryPrimitives.WriteUInt32LittleEndian(dfd.AsSpan(28), (127u << 16) | (3u << 24));
        BinaryPrimitives.WriteUInt32LittleEndian(dfd.AsSpan(36), uint.MaxValue);
        int dfdAt = 80 + (24 * levels);
        int at = Align(dfdAt + dfd.Length);
        var offsets = new int[levels];
        for (int l = levels - 1; l >= 0; l--)
        {
            offsets[l] = at;
            at = Align(at + data[l].Length);
        }

        var file = new byte[at];
        Identifier.CopyTo(file);
        uint[] header = [0, 1, Size, Size, 0, 0, 1, (uint)levels, 2, (uint)dfdAt, 44, 0, 0];
        for (int i = 0; i < header.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(12 + (4 * i)), header[i]);
        for (int l = 0; l < levels; l++)
        {
            Span<byte> entry = file.AsSpan(80 + (24 * l));
            BinaryPrimitives.WriteUInt64LittleEndian(entry, (ulong)offsets[l]);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[8..], (ulong)data[l].Length);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[16..], (ulong)raw[l]);
            data[l].CopyTo(file, offsets[l]);
        }

        dfd.CopyTo(file, dfdAt);
        return file;
    }

    /// <summary>UASTC mode 8 (code 0x17 in 5 bits): RGBA 8 bits each, then ETC1 hints near the colour.</summary>
    private static byte[] SolidUastc(byte r, byte g, byte b)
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

    /// <summary>A single-segment Zstd frame of raw blocks (each ≤ 128 KiB).</summary>
    private static byte[] ZstdRaw(byte[] data)
    {
        var output = new List<byte>(data.Length + 16) { 0x28, 0xB5, 0x2F, 0xFD, 0xA0 };
        Span<byte> four = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(four, (uint)data.Length);
        output.AddRange(four);
        for (int at = 0; ; at += 1 << 17)
        {
            int length = Math.Min(1 << 17, data.Length - at);
            uint header = (at + length == data.Length ? 1u : 0u) | ((uint)length << 3);
            output.AddRange([(byte)header, (byte)(header >> 8), (byte)(header >> 16)]);
            output.AddRange(data.AsSpan(at, length));
            if (at + length == data.Length) return [.. output];
        }
    }

    private static ReadOnlySpan<byte> Identifier => [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly (byte R, byte G, byte B)[] Palette =
        [(233, 69, 61), (241, 163, 59), (245, 221, 87), (97, 197, 109), (65, 147, 225), (125, 95, 215), (201, 201, 201)];

    private static byte[] File(uint vk, byte model)
    {
        bool block = vk != Rgba8;
        int levels = 32 - int.LeadingZeroCount(Size);
        var data = new byte[levels][];
        for (int l = 0; l < levels; l++)
        {
            int edge = Math.Max(1, Size >> l);
            var (r, g, b) = Palette[l % Palette.Length];
            data[l] = block ? Blocks(vk, edge, r, g, b) : Texels(edge, r, g, b);
        }

        var dfd = new byte[44];
        BinaryPrimitives.WriteUInt32LittleEndian(dfd, 44);
        BinaryPrimitives.WriteUInt32LittleEndian(dfd.AsSpan(8), 2u | (40u << 16));
        (dfd[12], dfd[13], dfd[14]) = (model, 1, 2);
        if (block) (dfd[16], dfd[17]) = (3, 3);
        dfd[20] = block ? (byte)16 : (byte)4;
        byte[] kvd = [18, 0, 0, 0, .. "KTXorientation\0rd\0"u8, 0, 0];
        int dfdAt = 80 + (24 * levels), kvdAt = dfdAt + dfd.Length;
        int at = Align(kvdAt + kvd.Length);
        var offsets = new int[levels];
        for (int l = levels - 1; l >= 0; l--)
        {
            offsets[l] = at;
            at = Align(at + data[l].Length);
        }

        var file = new byte[at];
        Identifier.CopyTo(file);
        // sRGB variants: the swatches are colours, so the default colour space is SRGB.
        uint srgb = vk == Rgba8 ? 43 : vk + 1;
        uint[] header = [srgb, 1, Size, Size, 0, 0, 1, (uint)levels, 0, (uint)dfdAt, 44, (uint)kvdAt, (uint)kvd.Length];
        for (int i = 0; i < header.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(12 + (4 * i)), header[i]);
        for (int l = 0; l < levels; l++)
        {
            Span<byte> entry = file.AsSpan(80 + (24 * l));
            BinaryPrimitives.WriteUInt64LittleEndian(entry, (ulong)offsets[l]);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[8..], (ulong)data[l].Length);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[16..], (ulong)data[l].Length);
            data[l].CopyTo(file, offsets[l]);
        }

        dfd.CopyTo(file, dfdAt);
        kvd.CopyTo(file, kvdAt);
        return file;
    }

    private static int Align(int value) => (value + 15) & ~15;

    private static byte[] Texels(int edge, byte r, byte g, byte b)
    {
        var bytes = new byte[edge * edge * 4];
        for (int i = 0; i < bytes.Length; i += 4) (bytes[i], bytes[i + 1], bytes[i + 2], bytes[i + 3]) = (r, g, b, 255);
        return bytes;
    }

    private static byte[] Blocks(uint vk, int edge, byte r, byte g, byte b)
    {
        var block = new byte[16];
        if (vk == Astc)
        {
            // LDR void-extent block: one UNORM16 colour, no extent.
            BinaryPrimitives.WriteUInt64LittleEndian(block, 0xFFFF_FFFF_FFFF_FDFC);
            ushort[] c = [(ushort)(r * 257), (ushort)(g * 257), (ushort)(b * 257), 65535];
            for (int i = 0; i < 4; i++) BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(8 + (2 * i)), c[i]);
        }
        else if (vk == Bc7)
        {
            // Mode 6: equal 7-bit endpoints with p-bit 1, all indices 0.
            int bit = 0;
            void Write(uint value, int count)
            {
                for (int i = 0; i < count; i++, bit++)
                    if (((value >> i) & 1) != 0) block[bit >> 3] |= (byte)(1 << (bit & 7));
            }

            Write(1u << 6, 7);
            foreach (byte c in new[] { r, g, b, (byte)255 })
            {
                Write((uint)(c >> 1), 7);
                Write((uint)(c >> 1), 7);
            }

            Write(1, 1);
            Write(1, 1);
        }
        else
        {
            // ETC2 RGBA8: EAC alpha 255 (multiplier 0), individual-mode colour with 4-bit endpoints.
            block[0] = 255;
            (block[8], block[9], block[10]) = ((byte)((r >> 4) * 17), (byte)((g >> 4) * 17), (byte)((b >> 4) * 17));
        }

        int count = ((edge + 3) / 4) * ((edge + 3) / 4);
        var bytes = new byte[count * 16];
        for (int i = 0; i < count; i++) block.CopyTo(bytes, i * 16);
        return bytes;
    }
}
