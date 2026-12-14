using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

/// <summary>
/// Owns one native <c>RaviaDecodedImage*</c> (straight-alpha RGBA8 pixels decoded on a worker by
/// <c>ravia_image_decode_fit</c>, plan m10b F2b D9) and frees it exactly once with <c>ravia_decoded_image_free</c>,
/// from <see cref="SafeHandle.Dispose()"/> or the AOT-safe critical finalizer. Owned by a <see cref="TextureSource"/>
/// and shared by every texture and renderer using it; pixels never enter the managed heap.
/// </summary>
/// <remarks>
/// A renderer reads the pixel view with <see cref="TryGetPixels"/> while holding <see cref="SafeHandle.DangerousAddRef"/>
/// until its submit returns, so a concurrent dispose (finalizer, another thread) cannot free the bytes mid-upload.
/// </remarks>
internal sealed class DecodedImageHandle : SafeHandle
{
    private static int s_live;
    private static long s_liveBytes;

    /// <summary>Wraps a decoded image of <paramref name="width"/> × <paramref name="height"/> RGBA8 texels.</summary>
    internal DecodedImageHandle(nint decoded, int width, int height)
        : base(nint.Zero, ownsHandle: true)
    {
        SetHandle(decoded);
        Width = width;
        Height = height;
        ByteCount = (long)width * height * 4;
        _ = Interlocked.Increment(ref s_live);
        _ = Interlocked.Add(ref s_liveBytes, ByteCount);
    }

    /// <summary>Number of decoded images currently alive in the process (test hook, plan D9).</summary>
    internal static int Live => Volatile.Read(ref s_live);

    /// <summary>Total RGBA8 bytes of the live decoded images (the decode scheduler's pending-bytes gate).</summary>
    internal static long LiveBytes => Interlocked.Read(ref s_liveBytes);

    /// <summary>
    /// Called (on any thread, including the finalizer thread) after a handle was freed, so the decode scheduler can
    /// start a decode that waited on the pending-bytes gate. Internal only; an exception it throws is caught and
    /// dropped by <see cref="ReleaseHandle"/> (an unhandled exception on the finalizer thread would end the process).
    /// </summary>
    internal static Action? Released { get; set; }

    /// <summary>Decoded width in texels.</summary>
    internal int Width { get; }

    /// <summary>Decoded height in texels.</summary>
    internal int Height { get; }

    /// <summary>RGBA8 byte size (<c>width × height × 4</c>).</summary>
    internal long ByteCount { get; }

    /// <inheritdoc />
    public override bool IsInvalid => handle == nint.Zero;

    /// <summary>
    /// Reads the pixel view of the live image (<c>ravia_three_decoded_image_pixels</c>). The caller must hold a
    /// <see cref="SafeHandle.DangerousAddRef"/> for as long as it uses the pointer. Allocation-free.
    /// </summary>
    internal unsafe bool TryGetPixels(out ulong pointer, out ulong length)
    {
        ulong p = 0;
        ulong n = 0;
        bool ok = !IsClosed && ThreeNative.DecodedImagePixels(handle, &p, &n) == ThreeNativeStatus.Ok;
        pointer = p;
        length = n;
        return ok && p != 0 && n == (ulong)ByteCount;
    }

    /// <inheritdoc />
    protected override bool ReleaseHandle()
    {
        ThreeNativeStatus status = ThreeNative.DecodedImageFree(handle);
        _ = Interlocked.Decrement(ref s_live);
        _ = Interlocked.Add(ref s_liveBytes, -ByteCount);
        try
        {
            Released?.Invoke();
        }
        catch (Exception ex)
        {
            // A finalizer-thread exception would terminate the process; a waiting decode starts on the next request.
            System.Diagnostics.Debug.WriteLine($"DecodedImageHandle.Released threw: {ex.Message}");
        }

        return status == ThreeNativeStatus.Ok;
    }
}
