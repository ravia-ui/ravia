namespace Ravia.WebView;

/// <summary>
/// Owned zero-LOH straight-alpha RGBA8 occlusion snapshot backed by <see cref="UnmanagedByteBuffer"/> (never a managed
/// <c>byte[]</c>, capped at <see cref="WebViewSnapshotHelper.MaxSnapshotEdgePx"/> px longest edge, <c>≤ 4 MiB</c>).
/// </summary>
public sealed class WebViewSnapshotResult : IDisposable
{
    private readonly UnmanagedByteBuffer _buffer;

    /// <summary>Creates a snapshot taking ownership of <paramref name="buffer"/>.</summary>
    public WebViewSnapshotResult(UnmanagedByteBuffer buffer, uint width, uint height)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (width == 0 || height == 0 ||
            width > WebViewSnapshotHelper.MaxSnapshotEdgePx ||
            height > WebViewSnapshotHelper.MaxSnapshotEdgePx)
        {
            buffer.Dispose();
            throw new ArgumentOutOfRangeException(
                nameof(width),
                $"Snapshot dimensions {width}x{height} must be within 1..{WebViewSnapshotHelper.MaxSnapshotEdgePx}.");
        }

        ulong expectedBytes = (ulong)width * height * 4UL;
        if (expectedBytes > (ulong)buffer.Length)
        {
            buffer.Dispose();
            throw new ArgumentException(
                $"Snapshot buffer length {buffer.Length} is smaller than required {expectedBytes} bytes for {width}x{height} RGBA8.",
                nameof(buffer));
        }

        _buffer = buffer;
        Width = width;
        Height = height;
    }

    /// <summary>Snapshot width in pixels (<c>1..1024</c>).</summary>
    public uint Width { get; }

    /// <summary>Snapshot height in pixels (<c>1..1024</c>).</summary>
    public uint Height { get; }

    /// <summary>Straight-alpha RGBA8 pixels in unmanaged memory (valid until <see cref="Dispose"/>).</summary>
    public ReadOnlySpan<byte> Rgba8 => _buffer.WrittenSpan;

    /// <summary>True when disposed or empty.</summary>
    public bool IsEmpty => _buffer.Length == 0 || Width == 0 || Height == 0;

    /// <inheritdoc />
    public void Dispose() => _buffer.Dispose();
}

/// <summary>
/// Pure, zero-LOH helpers for 1-shot occlusion snapshot sizing and premultiplied-to-straight RGBA8 conversion.
/// </summary>
public static class WebViewSnapshotHelper
{
    /// <summary>Default maximum longest-edge pixel dimension for 1-shot occlusion snapshots (<c>1024</c> px, <c>≤ 4 MiB</c>).</summary>
    public const int MaxSnapshotEdgePx = 1024;

    /// <summary>Maximum uncompressed RGBA8 payload size for a capped snapshot (<c>4 MiB</c>).</summary>
    public const int MaxSnapshotBytes = MaxSnapshotEdgePx * MaxSnapshotEdgePx * 4;

    /// <summary>
    /// Computes aspect-preserving integer pixel dimensions clamped so <c>max(width, height) &lt;= maxEdgePx</c>.
    /// Returns <c>(0, 0)</c> for non-positive or non-finite input dimensions.
    /// </summary>
    public static (uint Width, uint Height) ComputeCappedDimensions(
        double sourceWidth,
        double sourceHeight,
        int maxEdgePx = MaxSnapshotEdgePx)
    {
        if (!double.IsFinite(sourceWidth) || !double.IsFinite(sourceHeight) ||
            sourceWidth <= 0d || sourceHeight <= 0d)
        {
            return (0u, 0u);
        }

        int cap = Math.Clamp(maxEdgePx, 1, MaxSnapshotEdgePx);
        double maxSide = Math.Max(sourceWidth, sourceHeight);
        double scale = maxSide > cap ? cap / maxSide : 1d;
        uint w = (uint)Math.Clamp((int)Math.Round(sourceWidth * scale), 1, cap);
        uint h = (uint)Math.Clamp((int)Math.Round(sourceHeight * scale), 1, cap);
        return (w, h);
    }

    /// <summary>
    /// Converts premultiplied RGBA8 pixels in <paramref name="rgba8"/> to straight-alpha RGBA8 in place (0 B GC).
    /// </summary>
    public static void UnpremultiplyRgba8InPlace(Span<byte> rgba8)
    {
        int len = rgba8.Length & ~3;
        for (int i = 0; i < len; i += 4)
        {
            byte a = rgba8[i + 3];
            if (a == 255)
            {
                continue;
            }

            if (a == 0)
            {
                rgba8[i] = 0;
                rgba8[i + 1] = 0;
                rgba8[i + 2] = 0;
                continue;
            }

            int half = a >> 1;
            int r = (rgba8[i] * 255 + half) / a;
            int g = (rgba8[i + 1] * 255 + half) / a;
            int b = (rgba8[i + 2] * 255 + half) / a;
            rgba8[i] = r > 255 ? (byte)255 : (byte)r;
            rgba8[i + 1] = g > 255 ? (byte)255 : (byte)g;
            rgba8[i + 2] = b > 255 ? (byte)255 : (byte)b;
        }
    }

    /// <summary>
    /// Copies native RGBA8 pixel bytes into a newly allocated zero-LOH <see cref="UnmanagedByteBuffer"/>, optionally
    /// unpremultiplying alpha in place. Returns <c>null</c> when dimensions or byte counts are invalid.
    /// </summary>
    public static unsafe WebViewSnapshotResult? CopyFromNativeRgba8(
        byte* source,
        int byteLength,
        uint width,
        uint height,
        bool isPremultiplied = true)
    {
        if (source == null || width == 0 || height == 0 ||
            width > MaxSnapshotEdgePx || height > MaxSnapshotEdgePx)
        {
            return null;
        }

        ulong expected = (ulong)width * height * 4UL;
        if (expected > int.MaxValue || byteLength < (int)expected)
        {
            return null;
        }

        int count = (int)expected;
        var buffer = new UnmanagedByteBuffer(count);
        try
        {
            Span<byte> dst = buffer.GetWritableSpan(count)[..count];
            new ReadOnlySpan<byte>(source, count).CopyTo(dst);
            buffer.SetLength(count);
            if (isPremultiplied)
            {
                UnpremultiplyRgba8InPlace(dst);
            }

            return new WebViewSnapshotResult(buffer, width, height);
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }
}
