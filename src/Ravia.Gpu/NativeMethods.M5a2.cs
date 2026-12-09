using System.Runtime.InteropServices;

namespace Ravia.Gpu;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RaviaEncodedBytes
{
    internal byte* Ptr;
    internal nuint Len;
    internal nuint Capacity;
}

internal static unsafe partial class NativeMethods
{
    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_create_from_surface")]
    internal static partial RaviaStatus HeadlessCreateFromSurface(
        nint surface,
        uint width,
        uint height,
        nint* outHeadless);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_resize")]
    internal static partial RaviaStatus HeadlessResize(
        nint headless,
        uint width,
        uint height);

    [LibraryImport(LibraryName, EntryPoint = "ravia_image_stage_rgba8")]
    internal static partial RaviaStatus ImageStageRgba8(
        nint context,
        byte* rgbaPtr,
        nuint rgbaLen,
        uint width,
        uint height,
        ImageHandle* outHandle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_image_decode_fit")]
    internal static partial RaviaStatus ImageDecodeFit(
        byte* encodedPtr,
        nuint encodedLen,
        uint maxWidthPx,
        uint maxHeightPx,
        uint maxEdgePx,
        RaviaImageDecoderMode decoderMode,
        nint* outDecoded,
        RaviaDecodedImageInfo* outInfo);

    [LibraryImport(LibraryName, EntryPoint = "ravia_svg_rasterize")]
    internal static partial RaviaStatus SvgRasterize(
        byte* svgPtr,
        nuint svgLen,
        uint maxTargetPx,
        nint* outDecoded,
        RaviaDecodedImageInfo* outInfo);

    [LibraryImport(LibraryName, EntryPoint = "ravia_svg_rasterize_fit")]
    internal static partial RaviaStatus SvgRasterizeFit(
        byte* svgPtr,
        nuint svgLen,
        uint targetWidthPx,
        uint targetHeightPx,
        nint* outDecoded,
        RaviaDecodedImageInfo* outInfo);

    [LibraryImport(LibraryName, EntryPoint = "ravia_svg_clear_custom_fonts")]
    internal static partial RaviaStatus SvgClearCustomFonts();

    [LibraryImport(LibraryName, EntryPoint = "ravia_encode_png")]
    internal static partial RaviaStatus EncodePng(
        byte* rgbaPtr,
        nuint rgbaLen,
        uint width,
        uint height,
        RaviaEncodedBytes* outBytes);

    [LibraryImport(LibraryName, EntryPoint = "ravia_encode_jpeg")]
    internal static partial RaviaStatus EncodeJpeg(
        byte* rgbaPtr,
        nuint rgbaLen,
        uint width,
        uint height,
        byte quality,
        RaviaEncodedBytes* outBytes);

    [LibraryImport(LibraryName, EntryPoint = "ravia_encoded_bytes_free")]
    internal static partial RaviaStatus EncodedBytesFree(RaviaEncodedBytes bytes);
}
