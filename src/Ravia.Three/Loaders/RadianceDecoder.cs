// Ported from three.js r186 (examples/jsm/loaders/HDRLoader.js and src/extras/DataUtils.js),
// MIT License, Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
using System.Runtime.InteropServices;

namespace Ravia.Three;

/// <summary>Bounded Radiance RGBE reader. Decodes one scanline at a time into owned native storage.</summary>
internal static class RadianceDecoder
{
    internal static bool Matches(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith("#?RADIANCE"u8) || bytes.StartsWith("#?RGBE"u8);

    internal static DecodedSourceImage Decode(ReadOnlySpan<byte> bytes, int type, uint maxEdge, long maxBytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ReadOnlySpan<byte> header = bytes[..Math.Min(bytes.Length, 65536)];
        int offset = 0;
        ReadOnlySpan<byte> magic = Line(header, ref offset);
        if (!magic.SequenceEqual("#?RADIANCE"u8) && !magic.SequenceEqual("#?RGBE"u8))
        {
            throw new InvalidDataException("Expected a Radiance signature.");
        }

        bool format = false;
        while (true)
        {
            ReadOnlySpan<byte> line = Line(header, ref offset);
            if (line.IsEmpty)
            {
                break;
            }

            if (line.StartsWith("FORMAT="u8))
            {
                if (format || !line.SequenceEqual("FORMAT=32-bit_rle_rgbe"u8))
                {
                    throw new InvalidDataException("Unsupported or duplicate Radiance format.");
                }

                format = true;
            }
        }

        ReadOnlySpan<byte> extent = Line(header, ref offset);
        if (!format || !extent.StartsWith("-Y "u8))
        {
            throw new InvalidDataException("Missing Radiance format or unsupported orientation.");
        }

        int separator = extent.IndexOf(" +X "u8);
        if (separator <= 3)
        {
            throw new InvalidDataException("Expected -Y height +X width.");
        }

        int height = Edge(extent[3..separator], maxEdge);
        int width = Edge(extent[(separator + 4)..], maxEdge);
        bool half = type == ThreeConstants.HalfFloatType;
        int bpp = half ? 8 : 16;
        long count = (long)width * height;
        if (count > Math.Min(int.MaxValue, maxBytes) / bpp)
        {
            throw new InvalidDataException("Radiance decoded payload exceeds the configured limit.");
        }

        ReadOnlySpan<byte> body = bytes[offset..];
        bool rle = width is >= 8 and <= 32767 && body.Length >= 4 &&
            body[0] == 2 && body[1] == 2 && body[2] < 128;
        if ((!rle && body.Length != count * 4) || (rle && body.Length < height * 12L))
        {
            throw new InvalidDataException("Invalid Radiance body length.");
        }

        var pixels = new RadiancePixels((int)count * bpp);
        try
        {
            // The input edge is capped at 4096. Use one fixed-size row of planar channels for RLE.
            Span<byte> row = stackalloc byte[4 * 4096];
            Span<byte> dest = pixels.Bytes;
            for (int y = 0; y < height; y++)
            {
                token.ThrowIfCancellationRequested();
                if (rle)
                {
                    body = Scanline(body, row, width);
                }

                for (int x = 0; x < width; x++)
                {
                    if (rle)
                    {
                        ConvertPixel(row[x], row[x + width], row[x + 2 * width], row[x + 3 * width], half, dest);
                    }
                    else
                    {
                        ConvertPixel(body[0], body[1], body[2], body[3], half, dest);
                        body = body[4..];
                    }

                    dest = dest[bpp..];
                }
            }

            if (!body.IsEmpty)
            {
                throw new InvalidDataException("Unexpected data following Radiance pixels.");
            }

            return new DecodedSourceImage(pixels, width, height);
        }
        catch
        {
            pixels.Dispose();
            throw;
        }
    }

    private static ReadOnlySpan<byte> Line(ReadOnlySpan<byte> header, ref int offset)
    {
        int length = header[offset..].IndexOf((byte)'\n');
        if (length < 0)
        {
            throw new InvalidDataException("Truncated or oversized Radiance header.");
        }

        ReadOnlySpan<byte> line = header.Slice(offset, length);
        offset += length + 1;
        return line.TrimEnd((byte)'\r');
    }

    private static int Edge(ReadOnlySpan<byte> digits, uint max)
    {
        int value = 0;
        foreach (byte digit in digits)
        {
            if (digit is < 48 or > 57)
            {
                throw new InvalidDataException("Invalid Radiance dimension.");
            }

            value = value * 10 + digit - 48;
            if (value > max || value > 4096)
            {
                throw new InvalidDataException("Radiance dimension exceeds the configured limit.");
            }
        }

        return value > 0 ? value : throw new InvalidDataException("Empty Radiance image.");
    }

    private static ReadOnlySpan<byte> Scanline(ReadOnlySpan<byte> bytes, scoped Span<byte> row, int width)
    {
        if (bytes.Length < 4 || bytes[0] != 2 || bytes[1] != 2 || ((bytes[2] << 8) | bytes[3]) != width)
        {
            throw new InvalidDataException("Invalid Radiance scanline header.");
        }

        bytes = bytes[4..];
        for (int channel = 0; channel < 4; channel++)
        {
            Span<byte> output = row.Slice(channel * width, width);
            while (!output.IsEmpty)
            {
                if (bytes.Length < 2)
                {
                    throw new InvalidDataException("Truncated Radiance scanline.");
                }

                bool run = bytes[0] > 128;
                int length = run ? bytes[0] - 128 : bytes[0];
                if (length == 0 || length > output.Length || (!run && length >= bytes.Length))
                {
                    throw new InvalidDataException("Invalid Radiance run length.");
                }

                if (run)
                {
                    output[..length].Fill(bytes[1]);
                    bytes = bytes[2..];
                }
                else
                {
                    bytes.Slice(1, length).CopyTo(output);
                    bytes = bytes[(length + 1)..];
                }

                output = output[length..];
            }
        }

        return bytes;
    }

    private static void ConvertPixel(byte r, byte g, byte b, byte e, bool half, Span<byte> dest)
    {
        double scale = Math.ScaleB(1, e - 128) / 255;
        if (half)
        {
            Span<ushort> output = MemoryMarshal.Cast<byte, ushort>(dest[..8]);
            output[0] = Pack(r * scale);
            output[1] = Pack(g * scale);
            output[2] = Pack(b * scale);
            output[3] = 0x3c00;
        }
        else
        {
            Span<float> output = MemoryMarshal.Cast<byte, float>(dest[..16]);
            output[0] = (float)(r * scale);
            output[1] = (float)(g * scale);
            output[2] = (float)(b * scale);
            output[3] = 1;
        }
    }

    // DataUtils.toHalfFloat truncates the mantissa rather than rounding it to nearest as a Half cast would.
    private static ushort Pack(double value)
    {
        int bits = BitConverter.SingleToInt32Bits((float)Math.Min(65504, value));
        int exponent = (bits >> 23) - 127;
        int fraction = bits & 0x7fffff;
        return exponent switch
        {
            < -24 => 0,
            < -14 => (ushort)((0x800000 | fraction) >> (-exponent - 1)),
            _ => (ushort)(((exponent + 15) << 10) | (fraction >> 13)),
        };
    }
}
