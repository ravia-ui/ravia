using System.Buffers.Binary;

namespace Ravia.Maps;

/// <summary>
/// Deterministic, zero-network procedural slippy tile generator encoding crisp RGB8 topographic
/// grid/contour tiles as spec-compliant multi-block stored-DEFLATE PNGs directly into zero-LOH
/// <see cref="UnmanagedByteBuffer"/>s. Supports synchronous Frame-1 <c>RaviaOffscreenRenderer</c>
/// export, deterministic unit tests, offline demos, and <c>ravia preview</c>.
/// </summary>
public sealed class ProceduralMapTileSource : IMapTileSource
{
    private const int DefaultResolution = 256;
    private const int MaxStoredDeflateBlock = 65_535;
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    private readonly bool _darkTheme;

    /// <summary>Creates a deterministic <see cref="ProceduralMapTileSource"/>.</summary>
    public ProceduralMapTileSource(bool darkTheme = false, int minZoom = 0, int maxZoom = 20)
    {
        _darkTheme = darkTheme;
        MinZoom = Math.Clamp(minZoom, 0, 22);
        MaxZoom = Math.Clamp(maxZoom, MinZoom, 22);
    }

    /// <inheritdoc />
    public string CacheNamespace => _darkTheme ? "procedural-dark" : "procedural-light";

    /// <inheritdoc />
    public int MinZoom { get; }

    /// <inheritdoc />
    public int MaxZoom { get; }

    /// <inheritdoc />
    public int TileSize => DefaultResolution;

    /// <inheritdoc />
    public bool SupportsRetina => false;

    /// <inheritdoc />
    public string Attribution => "Procedural Topo (Offline)";

    /// <inheritdoc />
    public ValueTask<UnmanagedByteBuffer?> FetchTileAsync(MapTileKey key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return new ValueTask<UnmanagedByteBuffer?>(TryFetchTileSync(key));
    }

    /// <inheritdoc />
    public UnmanagedByteBuffer? TryFetchTileSync(MapTileKey key) => GenerateTilePng(key, _darkTheme);

    /// <summary>Generates a valid RGB8 PNG (<c>256×256</c>) for <paramref name="key"/> into an <see cref="UnmanagedByteBuffer"/>.</summary>
    public static UnmanagedByteBuffer GenerateTilePng(MapTileKey key, bool darkTheme = false)
    {
        const int width = DefaultResolution;
        const int height = DefaultResolution;
        const int rowBytes = 1 + (width * 3); // filter byte + RGB8
        const int rawLen = rowBytes * height;

        // Worst-case PNG size: 8 sig + 25 IHDR + 12 IDAT hdr/crc + 2 zlib + 4 adler + blocks*(5+len) + 12 IEND.
        int blockCount = (rawLen + MaxStoredDeflateBlock - 1) / MaxStoredDeflateBlock;
        int idatPayloadLen = 2 + rawLen + (blockCount * 5) + 4;
        int totalPngLen = 8 + 25 + (12 + idatPayloadLen) + 12;

        var buffer = new UnmanagedByteBuffer(totalPngLen);
        using var rawBuf = new UnmanagedByteBuffer(rawLen);
        using var idatBuf = new UnmanagedByteBuffer(idatPayloadLen);
        try
        {
            Span<byte> raw = rawBuf.GetWritableSpan(rawLen).Slice(0, rawLen);
            Span<byte> idat = idatBuf.GetWritableSpan(idatPayloadLen).Slice(0, idatPayloadLen);
            PaintTopographicRgb(key, darkTheme, raw, width, height, rowBytes);
            int idatLen = WriteZlibStored(raw, idat);

            Span<byte> sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
            _ = buffer.TryAppend(sig, totalPngLen + 64);

            Span<byte> ihdr = stackalloc byte[13];
            BinaryPrimitives.WriteInt32BigEndian(ihdr.Slice(0, 4), width);
            BinaryPrimitives.WriteInt32BigEndian(ihdr.Slice(4, 4), height);
            ihdr[8] = 8; // bit depth
            ihdr[9] = 2; // color type: RGB8
            ihdr[10] = 0; // compression
            ihdr[11] = 0; // filter
            ihdr[12] = 0; // interlace
            WriteChunk(buffer, "IHDR"u8, ihdr, totalPngLen + 64);
            WriteChunk(buffer, "IDAT"u8, idat.Slice(0, idatLen), totalPngLen + 64);
            WriteChunk(buffer, "IEND"u8, ReadOnlySpan<byte>.Empty, totalPngLen + 64);
            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }

    private static void PaintTopographicRgb(
        MapTileKey key,
        bool dark,
        Span<byte> raw,
        int width,
        int height,
        int rowBytes)
    {
        int n = 1 << Math.Clamp(key.Z, 0, 20);
        double invN = 1.0 / n;
        double baseU = key.X * invN;
        double baseV = key.Y * invN;

        // Subtle base palette: land, water, ridge contour, grid line, tile border.
        (byte r, byte g, byte b) land = dark ? ((byte)28, (byte)36, (byte)46) : ((byte)238, (byte)242, (byte)235);
        (byte r, byte g, byte b) hill = dark ? ((byte)36, (byte)48, (byte)58) : ((byte)222, (byte)232, (byte)216);
        (byte r, byte g, byte b) water = dark ? ((byte)21, (byte)48, (byte)74) : ((byte)182, (byte)214, (byte)242);
        (byte r, byte g, byte b) contour = dark ? ((byte)54, (byte)72, (byte)86) : ((byte)195, (byte)208, (byte)190);
        (byte r, byte g, byte b) grid = dark ? ((byte)44, (byte)56, (byte)70) : ((byte)214, (byte)220, (byte)214);
        (byte r, byte g, byte b) border = dark ? ((byte)64, (byte)80, (byte)96) : ((byte)198, (byte)205, (byte)198);

        for (int py = 0; py < height; py++)
        {
            int rowOff = py * rowBytes;
            raw[rowOff] = 0; // PNG filter type None
            double v = baseV + ((py + 0.5) / height) * invN;
            bool isHGrid = (py & 63) == 0;
            bool isBorderY = py == 0 || py == height - 1;

            for (int px = 0; px < width; px++)
            {
                double u = baseU + ((px + 0.5) / width) * invN;
                // Deterministic smooth terrain elevation function across global Mercator space.
                double elev =
                    (Math.Sin(u * 18.0 * Math.PI) * Math.Cos(v * 14.0 * Math.PI) * 0.5) +
                    (Math.Sin((u * 42.0 + v * 28.0) * Math.PI) * 0.3) +
                    (Math.Cos((u * 88.0 - v * 64.0) * Math.PI) * 0.2);

                byte r;
                byte g;
                byte b;
                if (isBorderY || px == 0 || px == width - 1)
                {
                    (r, g, b) = border;
                }
                else if (isHGrid || (px & 63) == 0)
                {
                    (r, g, b) = grid;
                }
                else if (elev < -0.22)
                {
                    (r, g, b) = water;
                }
                else
                {
                    double band = Math.Abs((elev * 10.0) - Math.Round(elev * 10.0));
                    if (band < 0.055)
                    {
                        (r, g, b) = contour;
                    }
                    else if (elev > 0.28)
                    {
                        (r, g, b) = hill;
                    }
                    else
                    {
                        (r, g, b) = land;
                    }
                }

                int off = rowOff + 1 + (px * 3);
                raw[off] = r;
                raw[off + 1] = g;
                raw[off + 2] = b;
            }
        }
    }

    private static int WriteZlibStored(ReadOnlySpan<byte> raw, Span<byte> dst)
    {
        int pos = 0;
        // zlib header: CMF = 0x78 (deflate, 32K window), FLG = 0x01 (check bits valid, no dict).
        dst[pos++] = 0x78;
        dst[pos++] = 0x01;

        uint s1 = 1;
        uint s2 = 0;
        int offset = 0;
        while (offset < raw.Length)
        {
            int len = Math.Min(MaxStoredDeflateBlock, raw.Length - offset);
            bool isFinal = (offset + len) >= raw.Length;
            dst[pos++] = isFinal ? (byte)0x01 : (byte)0x00; // BFINAL | BTYPE=00 (stored)
            BinaryPrimitives.WriteUInt16LittleEndian(dst.Slice(pos, 2), (ushort)len);
            pos += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(dst.Slice(pos, 2), (ushort)~len);
            pos += 2;

            ReadOnlySpan<byte> slice = raw.Slice(offset, len);
            slice.CopyTo(dst.Slice(pos, len));
            pos += len;

            for (int i = 0; i < slice.Length; i++)
            {
                s1 += slice[i];
                if (s1 >= 65521u)
                {
                    s1 -= 65521u;
                }

                s2 += s1;
                if (s2 >= 65521u)
                {
                    s2 -= 65521u;
                }
            }

            offset += len;
        }

        uint adler = (s2 << 16) | s1;
        BinaryPrimitives.WriteUInt32BigEndian(dst.Slice(pos, 4), adler);
        pos += 4;
        return pos;
    }

    private static void WriteChunk(UnmanagedByteBuffer buffer, ReadOnlySpan<byte> type4, ReadOnlySpan<byte> data, int maxBytes)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(header.Slice(0, 4), data.Length);
        type4.CopyTo(header.Slice(4, 4));
        _ = buffer.TryAppend(header, maxBytes);
        if (!data.IsEmpty)
        {
            _ = buffer.TryAppend(data, maxBytes);
        }

        uint crc = ComputeCrc32(type4, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        _ = buffer.TryAppend(crcBytes, maxBytes);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> type4, ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFF_FFFFu;
        for (int i = 0; i < type4.Length; i++)
        {
            crc = Crc32Table[(crc ^ type4[i]) & 0xFFu] ^ (crc >> 8);
        }

        for (int i = 0; i < data.Length; i++)
        {
            crc = Crc32Table[(crc ^ data[i]) & 0xFFu] ^ (crc >> 8);
        }

        return crc ^ 0xFFFF_FFFFu;
    }

    private static uint[] BuildCrc32Table()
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
}
