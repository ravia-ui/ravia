namespace Ravia.Testing;

/// <summary>
/// Straight-alpha <c>Rgba8Unorm</c> pixel buffer (<c>Width × Height × 4</c> bytes, row-major)
/// used for headless screenshot readback, PNG encoding/decoding, and golden/mockup diffing.
/// </summary>
public sealed class RgbaImage
{
    /// <summary>Creates an <see cref="RgbaImage"/> wrapping a copied or owned <paramref name="pixels"/> buffer.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when dimensions are non-positive or buffer length does not match <c>width * height * 4</c>.</exception>
    public RgbaImage(int width, int height, byte[] pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        long expectedLong = (long)width * height * 4L;
        if (expectedLong != pixels.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pixels),
                $"Expected {expectedLong} RGBA8 bytes for {width}x{height} image, got {pixels.Length}.");
        }

        Width = width;
        Height = height;
        Pixels = pixels;
    }

    /// <summary>Image width in physical pixels.</summary>
    public int Width { get; }

    /// <summary>Image height in physical pixels.</summary>
    public int Height { get; }

    /// <summary>Contiguous row-major <c>Rgba8Unorm</c> byte array (<c>Width × Height × 4</c>).</summary>
    public byte[] Pixels { get; }

    /// <summary>Reads the RGBA pixel at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public (byte R, byte G, byte B, byte A) ReadPixel(int x, int y)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(x);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(x, Width);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y, Height);
        int idx = ((y * Width) + x) * 4;
        return (Pixels[idx], Pixels[idx + 1], Pixels[idx + 2], Pixels[idx + 3]);
    }

    /// <summary>Returns a cropped copy of the integer pixel rectangle clamped to image bounds.</summary>
    public RgbaImage Crop(int x, int y, int width, int height)
    {
        int x0 = Math.Clamp(x, 0, Width - 1);
        int y0 = Math.Clamp(y, 0, Height - 1);
        int x1 = Math.Clamp(x + width, x0 + 1, Width);
        int y1 = Math.Clamp(y + height, y0 + 1, Height);
        int outW = x1 - x0;
        int outH = y1 - y0;
        byte[] dst = new byte[outW * outH * 4];
        for (int row = 0; row < outH; row++)
        {
            int srcOff = (((y0 + row) * Width) + x0) * 4;
            int dstOff = row * outW * 4;
            Buffer.BlockCopy(Pixels, srcOff, dst, dstOff, outW * 4);
        }

        return new RgbaImage(outW, outH, dst);
    }

    /// <summary>Encodes this image to PNG bytes using the pure-C# <see cref="PngCodec"/>.</summary>
    public byte[] ToPngBytes() => PngCodec.EncodeRgba8(this);

    /// <summary>Encodes and saves this image as a PNG file at <paramref name="path"/> (creating parent directories if needed).</summary>
    public void SavePng(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllBytes(path, PngCodec.EncodeRgba8(this));
    }

    /// <summary>Loads and decodes a PNG file from <paramref name="path"/> using the pure-C# <see cref="PngCodec"/>.</summary>
    public static RgbaImage LoadPng(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return PngCodec.Decode(File.ReadAllBytes(path));
    }
}
