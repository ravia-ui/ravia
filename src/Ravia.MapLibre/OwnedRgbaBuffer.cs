using System.Runtime.InteropServices;

namespace Ravia.MapLibre;

/// <summary>
/// Unmanaged <see cref="NativeMemory"/>-backed tightly packed premultiplied RGBA8 pixel buffer
/// eliminating managed LOH allocations during straight→premultiplied conversion, pre-style
/// command queueing, and still-image texture readback.
/// </summary>
internal sealed unsafe class OwnedRgbaBuffer : IDisposable
{
    private nint _ptr;

    public uint Width { get; }
    public uint Height { get; }
    public uint Stride { get; }
    public nuint ByteLength { get; }

    public byte* Pointer => (byte*)Volatile.Read(ref _ptr);

    private OwnedRgbaBuffer(byte* ptr, uint width, uint height, uint stride, nuint byteLength)
    {
        _ptr = (nint)ptr;
        Width = width;
        Height = height;
        Stride = stride;
        ByteLength = byteLength;
    }

    ~OwnedRgbaBuffer() => Free();

    public static OwnedRgbaBuffer CreatePremultipliedCopy(in MapImageData image, string paramName)
    {
        image.ValidateOrThrow(paramName);
        uint w = image.Width;
        uint h = image.Height;
        uint srcStride = image.EffectiveStride;
        uint dstStride = checked(w * 4u);
        nuint totalBytes = checked((nuint)dstStride * h);

        byte* dst = (byte*)NativeMemory.Alloc(totalBytes);
        try
        {
            ReadOnlySpan<byte> src = image.Pixels.Span;
            if (image.IsPremultiplied)
            {
                for (uint y = 0; y < h; y++)
                {
                    ReadOnlySpan<byte> srcRow = src.Slice((int)(y * srcStride), (int)dstStride);
                    var dstRow = new Span<byte>(dst + ((nuint)y * dstStride), (int)dstStride);
                    srcRow.CopyTo(dstRow);
                }
            }
            else
            {
                for (uint y = 0; y < h; y++)
                {
                    ReadOnlySpan<byte> srcRow = src.Slice((int)(y * srcStride), (int)dstStride);
                    byte* dstRow = dst + ((nuint)y * dstStride);
                    for (int x = 0; x < (int)dstStride; x += 4)
                    {
                        byte a = srcRow[x + 3];
                        if (a == 255)
                        {
                            dstRow[x] = srcRow[x];
                            dstRow[x + 1] = srcRow[x + 1];
                            dstRow[x + 2] = srcRow[x + 2];
                            dstRow[x + 3] = 255;
                        }
                        else if (a == 0)
                        {
                            dstRow[x] = 0;
                            dstRow[x + 1] = 0;
                            dstRow[x + 2] = 0;
                            dstRow[x + 3] = 0;
                        }
                        else
                        {
                            dstRow[x] = (byte)(((srcRow[x] * a) + 127) / 255);
                            dstRow[x + 1] = (byte)(((srcRow[x + 1] * a) + 127) / 255);
                            dstRow[x + 2] = (byte)(((srcRow[x + 2] * a) + 127) / 255);
                            dstRow[x + 3] = a;
                        }
                    }
                }
            }

            return new OwnedRgbaBuffer(dst, w, h, dstStride, totalBytes);
        }
        catch
        {
            NativeMemory.Free(dst);
            throw;
        }
    }

    /// <summary>
    /// Copies <paramref name="height"/> rows of tightly packed <c>width * 4</c> premultiplied RGBA8
    /// bytes from a potentially row-padded native buffer (<paramref name="srcStride"/> &gt;= <c>width * 4</c>)
    /// into a zero-LOH unmanaged <see cref="NativeMemory"/> allocation.
    /// </summary>
    public static OwnedRgbaBuffer CreateFromPremultipliedPtr(
        byte* src,
        nuint srcByteLength,
        uint width,
        uint height,
        uint srcStride)
    {
        if (src is null || width == 0 || height == 0)
        {
            throw new InvalidOperationException("Native readback produced an empty image buffer.");
        }

        uint dstStride = checked(width * 4u);
        uint effectiveStride = srcStride >= dstStride ? srcStride : dstStride;
        nuint requiredSrcBytes = checked((nuint)(height - 1u) * effectiveStride + dstStride);
        if (srcByteLength < requiredSrcBytes)
        {
            throw new InvalidOperationException(
                $"Native readback buffer length ({srcByteLength} B) is smaller than required ({requiredSrcBytes} B for {width}x{height}, stride {effectiveStride}).");
        }

        nuint totalBytes = checked((nuint)dstStride * height);
        byte* dst = (byte*)NativeMemory.Alloc(totalBytes);
        try
        {
            if (effectiveStride == dstStride)
            {
                Buffer.MemoryCopy(src, dst, totalBytes, totalBytes);
            }
            else
            {
                for (uint y = 0; y < height; y++)
                {
                    Buffer.MemoryCopy(
                        src + ((nuint)y * effectiveStride),
                        dst + ((nuint)y * dstStride),
                        dstStride,
                        dstStride);
                }
            }

            return new OwnedRgbaBuffer(dst, width, height, dstStride, totalBytes);
        }
        catch
        {
            NativeMemory.Free(dst);
            throw;
        }
    }

    /// <summary>
    /// Allocates an unmanaged buffer of <paramref name="width"/> × <paramref name="height"/> RGBA8
    /// pixels directly from a tightly packed span (used by <see cref="MockMapLibreEngine"/> snapshots).
    /// </summary>
    public static OwnedRgbaBuffer CreateFromTightSpan(uint width, uint height, ReadOnlySpan<byte> rgba)
    {
        uint dstStride = checked(width * 4u);
        nuint totalBytes = checked((nuint)dstStride * height);
        if ((nuint)rgba.Length < totalBytes)
        {
            throw new ArgumentException("Pixel span is smaller than width * height * 4.", nameof(rgba));
        }

        byte* dst = (byte*)NativeMemory.Alloc(totalBytes);
        try
        {
            rgba.Slice(0, checked((int)totalBytes)).CopyTo(new Span<byte>(dst, checked((int)totalBytes)));
            return new OwnedRgbaBuffer(dst, width, height, dstStride, totalBytes);
        }
        catch
        {
            NativeMemory.Free(dst);
            throw;
        }
    }

    public ReadOnlySpan<byte> AsSpan()
    {
        byte* ptr = Pointer;
        if (ptr is null || ByteLength == 0)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        return new ReadOnlySpan<byte>(ptr, checked((int)ByteLength));
    }

    public byte[] CopyToManagedArrayForMock()
    {
        byte* ptr = Pointer;
        if (ptr is null || ByteLength == 0)
        {
            return Array.Empty<byte>();
        }

        int len = checked((int)ByteLength);
        byte[] arr = new byte[len];
        new ReadOnlySpan<byte>(ptr, len).CopyTo(arr);
        return arr;
    }

    public void Dispose()
    {
        Free();
        GC.SuppressFinalize(this);
    }

    private void Free()
    {
        nint ptr = Interlocked.Exchange(ref _ptr, 0);
        if (ptr != 0)
        {
            NativeMemory.Free((void*)ptr);
        }
    }
}
