namespace Ravia.Gpu;

public sealed unsafe partial class RaviaGpuContext : IAnimatedImageDecoderBackend
{
    /// <summary>Bitmask bit <c>0</c> returned by <see cref="GetSupportedCompressedFormats(RaviaHeadlessRenderer)"/>: <c>BC7</c> supported.</summary>
    public const uint CompressedFormatMaskBc7 = 1u << 0;

    /// <summary>Bitmask bit <c>1</c> returned by <see cref="GetSupportedCompressedFormats(RaviaHeadlessRenderer)"/>: <c>ASTC</c> supported.</summary>
    public const uint CompressedFormatMaskAstc = 1u << 1;

    /// <summary>Queries the GPU compressed texture feature bitmask on a headless renderer.</summary>
    public static uint GetSupportedCompressedFormats(RaviaHeadlessRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        return renderer.GetSupportedCompressedFormats();
    }

    /// <summary>Queries the GPU compressed texture feature bitmask on a live swapchain surface.</summary>
    public static uint GetSupportedCompressedFormats(RaviaGpuSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return surface.GetSupportedCompressedFormats();
    }

    /// <inheritdoc />
    public bool IsAnimatedImage(ReadOnlySpan<byte> encodedBytes)
    {
        if (encodedBytes.IsEmpty)
        {
            return false;
        }

        fixed (byte* ptr = encodedBytes)
        {
            return NativeMethods.AnimatedImageIsAnimated(ptr, (nuint)encodedBytes.Length) != 0;
        }
    }

    /// <inheritdoc />
    public bool IsCompressedTexture(ReadOnlySpan<byte> encodedBytes)
    {
        if (encodedBytes.IsEmpty)
        {
            return false;
        }

        fixed (byte* ptr = encodedBytes)
        {
            return NativeMethods.ImageIsCompressed(ptr, (nuint)encodedBytes.Length) != 0;
        }
    }

    /// <inheritdoc />
    public bool TryDecodeAnimatedOffThread(
        ReadOnlySpan<byte> encodedBytes,
        uint maxWidthPx,
        uint maxHeightPx,
        uint maxEdgePx,
        out nint animatedPtr,
        out AnimatedImageMetadata metadata)
    {
        animatedPtr = 0;
        metadata = default;
        if (encodedBytes.IsEmpty)
        {
            return false;
        }

        fixed (byte* ptr = encodedBytes)
        {
            nint nativePtr = 0;
            AnimatedImageMetadata info = default;
            RaviaStatus status = NativeMethods.AnimatedImageDecode(
                ptr,
                (nuint)encodedBytes.Length,
                maxWidthPx,
                maxHeightPx,
                maxEdgePx,
                &nativePtr,
                &info);
            if (status != RaviaStatus.Ok || nativePtr == 0)
            {
                return false;
            }

            animatedPtr = nativePtr;
            metadata = info;
            return true;
        }
    }

    /// <inheritdoc />
    public void FreeAnimated(nint animatedPtr)
    {
        if (animatedPtr != 0)
        {
            NativeMethods.AnimatedImageFree(animatedPtr);
        }
    }

    /// <inheritdoc />
    public bool TryGetAnimatedFrameInfo(nint animatedPtr, uint frameIndex, out AnimatedImageFrameInfo info)
    {
        info = default;
        if (animatedPtr == 0)
        {
            return false;
        }

        AnimatedImageFrameInfo nativeInfo = default;
        RaviaStatus status = NativeMethods.AnimatedImageFrameInfo(animatedPtr, frameIndex, &nativeInfo);
        if (status != RaviaStatus.Ok)
        {
            return false;
        }

        info = nativeInfo;
        return true;
    }

    /// <inheritdoc />
    public bool TryStageAnimatedFrameOnUiThread(
        nint animatedPtr,
        uint frameIndex,
        ImageHandle existingHandle,
        out ImageHandle handle)
    {
        handle = ImageHandle.None;
        if (_handle == 0 || animatedPtr == 0)
        {
            return false;
        }

        ImageHandle staged = ImageHandle.None;
        RaviaStatus status = NativeMethods.AnimatedImageStageFrame(
            _handle,
            animatedPtr,
            frameIndex,
            existingHandle,
            &staged);
        if (status != RaviaStatus.Ok || !staged.IsValid)
        {
            return false;
        }

        handle = staged;
        return true;
    }

    /// <inheritdoc />
    public bool TryDecodeCompressedOffThread(
        ReadOnlySpan<byte> encodedBytes,
        out nint compressedPtr,
        out CompressedImageMetadata metadata)
    {
        compressedPtr = 0;
        metadata = default;
        if (encodedBytes.IsEmpty)
        {
            return false;
        }

        fixed (byte* ptr = encodedBytes)
        {
            nint nativePtr = 0;
            CompressedImageMetadata info = default;
            RaviaStatus status = NativeMethods.ImageDecodeCompressed(
                ptr,
                (nuint)encodedBytes.Length,
                &nativePtr,
                &info);
            if (status != RaviaStatus.Ok || nativePtr == 0)
            {
                return false;
            }

            compressedPtr = nativePtr;
            metadata = info;
            return true;
        }
    }

    /// <inheritdoc />
    public void FreeCompressed(nint compressedPtr)
    {
        if (compressedPtr != 0)
        {
            NativeMethods.ImageCompressedFree(compressedPtr);
        }
    }

    /// <inheritdoc />
    public bool TryStageCompressedOnUiThread(nint compressedPtr, out ImageHandle handle)
    {
        handle = ImageHandle.None;
        if (compressedPtr == 0)
        {
            return false;
        }

        if (_handle == 0)
        {
            NativeMethods.ImageCompressedFree(compressedPtr);
            return false;
        }

        ImageHandle staged = ImageHandle.None;
        RaviaStatus status = NativeMethods.ImageStageCompressed(_handle, compressedPtr, &staged);
        if (status != RaviaStatus.Ok || !staged.IsValid)
        {
            return false;
        }

        handle = staged;
        return true;
    }

    /// <inheritdoc />
    public int DrainFailedImages(Span<ImageHandle> destination)
    {
        if (_handle == 0 || destination.IsEmpty)
        {
            return 0;
        }

        fixed (ImageHandle* ptr = destination)
        {
            nuint count = 0;
            RaviaStatus status = NativeMethods.ContextDrainFailedImages(
                _handle,
                ptr,
                (nuint)destination.Length,
                &count);
            return status == RaviaStatus.Ok ? checked((int)count) : 0;
        }
    }

    /// <inheritdoc />
    public bool TryUpdateRgba8OnUiThread(
        ImageHandle handle,
        ReadOnlySpan<byte> rgba8,
        uint width,
        uint height)
    {
        if (_handle == 0 || !handle.IsValid || rgba8.IsEmpty)
        {
            return false;
        }

        fixed (byte* ptr = rgba8)
        {
            return NativeMethods.ImageUpdateRgba8(
                _handle,
                handle,
                ptr,
                (nuint)rgba8.Length,
                width,
                height) == RaviaStatus.Ok;
        }
    }
}

public sealed unsafe partial class RaviaHeadlessRenderer
{
    /// <summary>Queries the GPU compressed texture feature bitmask (<c>bit 0 = BC7</c>, <c>bit 1 = ASTC</c>).</summary>
    public uint GetSupportedCompressedFormats()
    {
        lock (_nativeLock)
        {
            nint handle = GetHandle();
            uint mask = 0;
            RaviaStatus status = NativeMethods.GpuSupportedCompressedFormats(handle, 0u, &mask);
            return status == RaviaStatus.Ok ? mask : 0u;
        }
    }
}

public sealed unsafe partial class RaviaGpuSurface
{
    /// <summary>Queries the GPU compressed texture feature bitmask (<c>bit 0 = BC7</c>, <c>bit 1 = ASTC</c>).</summary>
    public uint GetSupportedCompressedFormats()
    {
        lock (_nativeLock)
        {
            nint handle = GetHandle();
            uint mask = 0;
            RaviaStatus status = NativeMethods.GpuSupportedCompressedFormats(handle, 1u, &mask);
            return status == RaviaStatus.Ok ? mask : 0u;
        }
    }
}
