namespace Ravia.Gpu;

/// <summary>Encoded output format produced by <see cref="RaviaOffscreenRenderer"/>.</summary>
public enum RaviaImageFormat : byte
{
    /// <summary>Lossless straight-alpha RGBA8 PNG.</summary>
    Png = 1,

    /// <summary>Baseline RGB8 JPEG (alpha composited over opaque white).</summary>
    Jpeg = 2,
}

/// <summary>
/// Unmanaged encoded PNG or JPEG image buffer produced by <see cref="RaviaOffscreenRenderer"/>.
/// Streams directly to disk or <see cref="Stream"/> via <see cref="AsSpan"/> without allocating
/// managed LOH <c>byte[]</c> arrays. Dispose deterministically when done.
/// </summary>
public sealed unsafe class RaviaEncodedImage : IDisposable
{
    private RaviaEncodedBytes _bytes;
    private int _disposed;

    internal RaviaEncodedImage(RaviaEncodedBytes bytes, uint width, uint height, RaviaImageFormat format)
    {
        _bytes = bytes;
        Width = width;
        Height = height;
        Format = format;
    }

    /// <summary>Image width in physical pixels.</summary>
    public uint Width { get; }

    /// <summary>Image height in physical pixels.</summary>
    public uint Height { get; }

    /// <summary>Encoded output format.</summary>
    public RaviaImageFormat Format { get; }

    /// <summary>Number of encoded bytes in the unmanaged buffer.</summary>
    public int ByteLength
    {
        get
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            return checked((int)_bytes.Len);
        }
    }

    /// <summary>Returns a zero-copy read-only span over the unmanaged encoded bytes.</summary>
    public ReadOnlySpan<byte> AsSpan()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_bytes.Ptr == null || _bytes.Len == 0)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        return new ReadOnlySpan<byte>(_bytes.Ptr, checked((int)_bytes.Len));
    }

    /// <summary>Writes the encoded bytes directly into <paramref name="destination"/> with zero LOH allocations.</summary>
    public void CopyTo(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ReadOnlySpan<byte> span = AsSpan();
        if (!span.IsEmpty)
        {
            destination.Write(span);
        }
    }

    /// <summary>Writes the encoded bytes directly to <paramref name="filePath"/> with zero LOH allocations.</summary>
    public void SaveToFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ReadOnlySpan<byte> span = AsSpan();
        using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        if (!span.IsEmpty)
        {
            fs.Write(span);
        }
    }

    /// <summary>Copies the encoded bytes into a new managed <c>byte[]</c>.</summary>
    public byte[] ToArray() => AsSpan().ToArray();

    /// <inheritdoc />
    public void Dispose()
    {
        ReleaseNative();
        GC.SuppressFinalize(this);
    }

    /// <summary>Finalizer ensuring unmanaged Rust memory is released if callers forget to dispose.</summary>
    ~RaviaEncodedImage()
    {
        ReleaseNative();
    }

    private void ReleaseNative()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            RaviaEncodedBytes toFree = _bytes;
            _bytes = default;
            if (toFree.Ptr != null && toFree.Capacity > 0)
            {
                _ = NativeMethods.EncodedBytesFree(toFree);
            }
        }
    }
}
