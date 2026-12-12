using System.Runtime.InteropServices;

namespace Ravia.Gpu;

internal static unsafe partial class NativeMethods
{
    [LibraryImport(LibraryName, EntryPoint = "ravia_animated_image_is_animated")]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    internal static partial uint AnimatedImageIsAnimated(byte* bytesPtr, nuint bytesLen);

    [LibraryImport(LibraryName, EntryPoint = "ravia_image_is_compressed")]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    internal static partial uint ImageIsCompressed(byte* bytesPtr, nuint bytesLen);

    [LibraryImport(LibraryName, EntryPoint = "ravia_animated_image_decode")]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    internal static partial RaviaStatus AnimatedImageDecode(
        byte* bytesPtr,
        nuint bytesLen,
        uint maxWidthPx,
        uint maxHeightPx,
        uint maxEdgePx,
        nint* outAnim,
        AnimatedImageMetadata* outInfo);

    [LibraryImport(LibraryName, EntryPoint = "ravia_animated_image_free")]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    internal static partial void AnimatedImageFree(nint anim);

    [LibraryImport(LibraryName, EntryPoint = "ravia_animated_image_frame_info")]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    internal static partial RaviaStatus AnimatedImageFrameInfo(
        nint anim,
        uint frameIndex,
        AnimatedImageFrameInfo* outInfo);

    [LibraryImport(LibraryName, EntryPoint = "ravia_animated_image_stage_frame")]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    internal static partial RaviaStatus AnimatedImageStageFrame(
        nint ctx,
        nint anim,
        uint frameIndex,
        ImageHandle existingHandle,
        ImageHandle* outHandle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_image_update_rgba8")]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    internal static partial RaviaStatus ImageUpdateRgba8(
        nint ctx,
        ImageHandle handle,
        byte* rgbaPtr,
        nuint rgbaLen,
        uint width,
        uint height);

    [LibraryImport(LibraryName, EntryPoint = "ravia_image_decode_compressed")]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    internal static partial RaviaStatus ImageDecodeCompressed(
        byte* bytesPtr,
        nuint bytesLen,
        nint* outDecoded,
        CompressedImageMetadata* outInfo);

    [LibraryImport(LibraryName, EntryPoint = "ravia_image_compressed_free")]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    internal static partial void ImageCompressedFree(nint decoded);

    [LibraryImport(LibraryName, EntryPoint = "ravia_image_stage_compressed")]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    internal static partial RaviaStatus ImageStageCompressed(
        nint ctx,
        nint decoded,
        ImageHandle* outHandle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_context_drain_failed_images")]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    internal static partial RaviaStatus ContextDrainFailedImages(
        nint ctx,
        ImageHandle* outHandles,
        nuint capacity,
        nuint* outCount);

    [LibraryImport(LibraryName, EntryPoint = "ravia_gpu_supported_compressed_formats")]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    internal static partial RaviaStatus GpuSupportedCompressedFormats(
        nint rendererPtr,
        uint isSurface,
        uint* outMask);
}
