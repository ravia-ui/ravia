namespace Ravia.MapLibre;

/// <summary>
/// Rendered static map snapshot returned by <see cref="MapLibreController.RequestStillImageAsync"/>.
/// Stores RGBA8 pixels in an unmanaged <see cref="System.Runtime.InteropServices.NativeMemory"/>
/// buffer (zero LOH managed array allocation on readback) and provides NativeAOT PNG export.
/// Dispose after use to promptly release unmanaged pixel memory.
/// </summary>
public sealed class MapStillImage : IDisposable
{
    private OwnedRgbaBuffer? _buffer;
    private bool _disposed;

    internal MapStillImage(OwnedRgbaBuffer buffer, float scaleFactor, bool isPremultiplied)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        _buffer = buffer;
        Width = buffer.Width;
        Height = buffer.Height;
        ScaleFactor = scaleFactor;
        IsPremultiplied = isPremultiplied;
    }

    /// <summary>Physical image width in pixels.</summary>
    public uint Width { get; }

    /// <summary>Physical image height in pixels.</summary>
    public uint Height { get; }

    /// <summary>Scale factor used when rendering the snapshot.</summary>
    public float ScaleFactor { get; }

    /// <summary>True when <see cref="Pixels"/> stores premultiplied RGBA8 channels (standard MapLibre readback).</summary>
    public bool IsPremultiplied { get; }

    /// <summary>
    /// Tightly packed RGBA8 pixels (<c>Width * Height * 4</c> bytes, top-to-bottom).
    /// Throws <see cref="ObjectDisposedException"/> after <see cref="Dispose"/>.
    /// </summary>
    public ReadOnlySpan<byte> Pixels
    {
        get
        {
            ThrowIfDisposed();
            return _buffer!.AsSpan();
        }
    }

    /// <summary>Copies <see cref="Pixels"/> into a newly allocated managed <see cref="byte"/> array.</summary>
    public byte[] ToRgbaArray()
    {
        ThrowIfDisposed();
        return _buffer!.CopyToManagedArrayForMock();
    }

    /// <summary>Encodes this snapshot as a standard straight-RGBA8 PNG byte array.</summary>
    public byte[] EncodePng()
    {
        ThrowIfDisposed();
        return MapLibrePngEncoder.EncodeRgba8(_buffer!.AsSpan(), Width, Height, IsPremultiplied);
    }

    /// <summary>Streams this snapshot as a standard straight-RGBA8 PNG into <paramref name="destination"/>.</summary>
    public void WritePng(Stream destination)
    {
        ThrowIfDisposed();
        MapLibrePngEncoder.WriteRgba8(_buffer!.AsSpan(), Width, Height, IsPremultiplied, destination);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        OwnedRgbaBuffer? buf = Interlocked.Exchange(ref _buffer, null);
        buf?.Dispose();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed || _buffer is null, this);
}
