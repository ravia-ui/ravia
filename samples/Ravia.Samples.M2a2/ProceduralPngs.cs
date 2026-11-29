using System.Buffers.Binary;
using System.IO.Compression;

namespace Ravia.Samples.M2a2;

/// <summary>
/// Minimal pure-C# NativeAOT PNG encoder generating deterministic offline showcase assets
/// (brand icon, 640×200 mountain sunset hero banner, and 48×48 geometric avatar tiles).
/// </summary>
internal static class ProceduralPngs
{
    public static byte[] CreateLogoPng()
    {
        const int size = 64;
        byte[] rgba = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - 31.5f;
                float dy = y - 31.5f;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                int idx = (y * size + x) * 4;
                if (dist <= 28f)
                {
                    float t = (x + y) / (size * 2f);
                    rgba[idx] = (byte)(35 + t * 80);
                    rgba[idx + 1] = (byte)(145 + t * 90);
                    rgba[idx + 2] = (byte)(245 - t * 40);
                    rgba[idx + 3] = 255;
                }
                else
                {
                    rgba[idx + 3] = 0;
                }
            }
        }

        return EncodeRgbaPng(size, size, rgba);
    }

    public static byte[] CreateHeroBannerPng()
    {
        const int w = 640;
        const int h = 200;
        byte[] rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            float ty = y / (float)(h - 1);
            for (int x = 0; x < w; x++)
            {
                float tx = x / (float)(w - 1);
                // Sunset sky gradient + layered mountain silhouettes.
                float ridge1 = 0.62f + 0.14f * MathF.Sin(tx * 9.5f) + 0.06f * MathF.Cos(tx * 21f);
                float ridge2 = 0.76f + 0.10f * MathF.Sin(tx * 14f + 1.4f);

                byte r, g, b;
                if (ty > ridge2)
                {
                    r = 18;
                    g = 24;
                    b = 42;
                }
                else if (ty > ridge1)
                {
                    r = 36;
                    g = 48;
                    b = 82;
                }
                else
                {
                    r = (byte)(24 + ty * 205);
                    g = (byte)(44 + ty * 95);
                    b = (byte)(118 + (1f - ty) * 110);
                }

                int idx = (y * w + x) * 4;
                rgba[idx] = r;
                rgba[idx + 1] = g;
                rgba[idx + 2] = b;
                rgba[idx + 3] = 255;
            }
        }

        return EncodeRgbaPng(w, h, rgba);
    }

    public static byte[] CreateAvatarPng(int paletteIndex)
    {
        const int size = 64;
        byte[] rgba = new byte[size * size * 4];
        float hue = (paletteIndex * 47 % 360) / 360f;
        (byte br, byte bg, byte bb) = HsvToRgb(hue, 0.68f, 0.88f);
        (byte ar, byte ag, byte ab) = HsvToRgb((hue + 0.14f) % 1f, 0.55f, 0.96f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x - 31.5f) / 31.5f;
                float ny = (y - 31.5f) / 31.5f;
                float t = (nx + ny + 2f) * 0.25f;
                bool ring = MathF.Abs(MathF.Sqrt(nx * nx + ny * ny) - 0.52f) < 0.10f;
                int idx = (y * size + x) * 4;
                rgba[idx] = ring ? (byte)255 : (byte)(br + (ar - br) * t);
                rgba[idx + 1] = ring ? (byte)255 : (byte)(bg + (ag - bg) * t);
                rgba[idx + 2] = ring ? (byte)255 : (byte)(bb + (ab - bb) * t);
                rgba[idx + 3] = 255;
            }
        }

        return EncodeRgbaPng(size, size, rgba);
    }

    private static (byte R, byte G, byte B) HsvToRgb(float h, float s, float v)
    {
        float c = v * s;
        float x = c * (1f - MathF.Abs((h * 6f) % 2f - 1f));
        float m = v - c;
        (float r, float g, float b) = (h * 6f) switch
        {
            < 1f => (c, x, 0f),
            < 2f => (x, c, 0f),
            < 3f => (0f, c, x),
            < 4f => (0f, x, c),
            < 5f => (x, 0f, c),
            _ => (c, 0f, x),
        };
        return ((byte)((r + m) * 255f), (byte)((g + m) * 255f), (byte)((b + m) * 255f));
    }

    private static byte[] EncodeRgbaPng(int width, int height, byte[] rgba)
    {
        using var ms = new MemoryStream(width * height + 128);
        ms.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(ms, "IHDR"u8, ihdr);

        using var idatMs = new MemoryStream();
        using (var zlib = new ZLibStream(idatMs, CompressionLevel.Fastest, leaveOpen: true))
        {
            int stride = width * 4;
            for (int y = 0; y < height; y++)
            {
                zlib.WriteByte(0); // filter None
                zlib.Write(rgba, y * stride, stride);
            }
        }

        WriteChunk(ms, "IDAT"u8, idatMs.GetBuffer().AsSpan(0, (int)idatMs.Length));
        WriteChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
        output.Write(lenBytes);
        output.Write(type);
        output.Write(data);

        uint crc = ComputeCrc32(type, data);
        BinaryPrimitives.WriteUInt32BigEndian(lenBytes, crc);
        output.Write(lenBytes);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        uint crc = 0xFFFF_FFFFu;
        crc = UpdateCrc(crc, a);
        crc = UpdateCrc(crc, b);
        return crc ^ 0xFFFF_FFFFu;
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB8_8320u : crc >> 1;
            }
        }

        return crc;
    }
}
