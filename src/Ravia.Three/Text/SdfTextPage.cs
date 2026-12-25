namespace Ravia.Three.SdfText;

/// <summary>A 256 KiB texture filled with glyph tiles, row by row.</summary>
internal sealed class SdfTextPage
{
    /// <summary>Bytes of a page: 512² distances or 256² colours.</summary>
    internal const int Bytes = 256 * 1024;

    private int _x;
    private int _y;
    private int _rowHeight;

    internal SdfTextPage(bool color)
    {
        Color = color;
        Side = color ? 256 : 512;
        Pixels = new byte[Bytes];
        Texture = new DataTexture(Pixels, Side, Side,
            color ? ThreeConstants.RGBAFormat : ThreeConstants.RedFormat,
            magFilter: ThreeConstants.LinearFilter,
            minFilter: ThreeConstants.LinearFilter,
            colorSpace: color ? ColorSpace.SRGB : ColorSpace.NoColorSpace);
    }

    internal bool Color { get; }

    internal int Side { get; }

    internal byte[] Pixels { get; }

    internal DataTexture Texture { get; }

    /// <summary>Pixels changed since the last upload request.</summary>
    internal bool Changed { get; set; }

    /// <summary>Takes free space for a tile; false when the page is full.</summary>
    internal bool TryPlace(int width, int height, out int x, out int y)
    {
        bool newRow = _x + width > Side;
        x = newRow ? 0 : _x;
        y = newRow ? _y + _rowHeight : _y;
        if (width > Side || y + height > Side)
        {
            return false;
        }

        _rowHeight = newRow ? height : Math.Max(_rowHeight, height);
        _x = x + width;
        _y = y;
        return true;
    }

    /// <summary>Clears a slot and writes a tile into its top left corner.</summary>
    internal void Write(int x, int y, int slotWidth, int slotHeight, ReadOnlySpan<byte> tile, int width, int height)
    {
        int texel = Color ? 4 : 1;
        for (int row = 0; row < slotHeight; row++)
        {
            Span<byte> target = Pixels.AsSpan((((y + row) * Side) + x) * texel, slotWidth * texel);
            target.Clear();
            if (row < height)
            {
                tile.Slice(row * width * texel, width * texel).CopyTo(target);
            }
        }

        Changed = true;
    }
}
