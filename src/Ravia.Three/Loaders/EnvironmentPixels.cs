using System.Runtime.InteropServices;
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>Borrow with DangerousAddRef through submit. The owner is the aggregate decode result.</summary>
internal readonly struct DecodedSourceImage(SafeHandle handle, int width, int height)
{
    internal SafeHandle Handle { get; } = handle;
    internal int Width { get; } = width;
    internal int Height { get; } = height;

    internal bool TryGetPixels(out ulong pointer, out ulong length)
    {
        if (Handle is DecodedImageHandle native)
        {
            return native.TryGetPixels(out pointer, out length);
        }

        var hdr = (RadiancePixels)Handle;
        pointer = (ulong)hdr.DangerousGetHandle();
        length = (ulong)hdr.ByteCount;
        return !hdr.IsClosed && pointer != 0;
    }
}

/// <summary>Unmanaged interleaved RGBA Half or Float pixels, owned independently of the encoded source.</summary>
internal sealed unsafe class RadiancePixels : SafeHandle
{
    private static long s_bytes;

    internal RadiancePixels(int byteCount)
        : base(0, ownsHandle: true)
    {
        SetHandle((nint)NativeMemory.Alloc((nuint)byteCount));
        ByteCount = byteCount;
        Interlocked.Add(ref s_bytes, byteCount);
    }

    internal int ByteCount { get; }
    internal static long LiveBytes => Interlocked.Read(ref s_bytes);
    internal Span<byte> Bytes => new((void*)handle, ByteCount);

    public override bool IsInvalid => handle == 0;

    protected override bool ReleaseHandle()
    {
        NativeMemory.Free((void*)handle);
        Interlocked.Add(ref s_bytes, -ByteCount);
        try
        {
            DecodedImageHandle.Released?.Invoke();
        }
        catch (Exception ex)
        {
            // Do not let a scheduling failure escape the SafeHandle finalizer.
            System.Diagnostics.Debug.WriteLine(ex);
        }

        return true;
    }
}

/// <summary>One indivisible D9 claim on an HDR image or a complete cube.</summary>
internal sealed class EnvironmentPixels(int count) : IDisposable
{
    internal DecodedSourceImage[] Views { get; } = new DecodedSourceImage[count];
    internal TextureImage[] Images { get; } = new TextureImage[count];
    internal int Type { get; set; }
    internal long Bytes { get; set; }

    public void Dispose()
    {
        foreach (DecodedSourceImage image in Views)
        {
            image.Handle?.Dispose();
        }
    }
}
