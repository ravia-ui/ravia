using System.Runtime.InteropServices;

namespace Ravia.Gpu;

/// <summary>
/// Blittable native YUV plane submission descriptor matching <c>RaviaVideoYuvPlanesDesc</c> (<c>64</c> bytes, align <c>8</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RaviaVideoYuvPlanesDescNative
{
    public VideoFrameMeta Meta;
    public byte* YPtr;
    public byte* UvPtr;
    public uint YStrideBytes;
    public uint UvStrideBytes;
    public uint YByteLen;
    public uint UvByteLen;
}

internal static unsafe partial class NativeMethods
{
    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_set_transparent_swapchain")]
    internal static partial RaviaStatus SurfaceSetTransparentSwapchain(nint surface, uint enabled);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_video_create")]
    internal static partial RaviaStatus SurfaceVideoCreate(nint surface, VideoHandle* outHandle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_video_destroy")]
    internal static partial RaviaStatus SurfaceVideoDestroy(nint surface, VideoHandle handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_video_submit_yuv_planes")]
    internal static partial RaviaStatus SurfaceVideoSubmitYuvPlanes(
        nint surface,
        VideoHandle handle,
        RaviaVideoYuvPlanesDescNative* desc);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_video_import_apple_pixel_buffer")]
    internal static partial RaviaStatus SurfaceVideoImportApplePixelBuffer(
        nint surface,
        VideoHandle handle,
        nint pixelBuffer,
        VideoFrameMeta* overrideMeta);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_video_import_android_hardware_buffer")]
    internal static partial RaviaStatus SurfaceVideoImportAndroidHardwareBuffer(
        nint surface,
        VideoHandle handle,
        nint hardwareBuffer);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_video_set_budget")]
    internal static partial RaviaStatus SurfaceVideoSetBudget(nint surface, ulong maxBytes);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_video_purge")]
    internal static partial RaviaStatus SurfaceVideoPurge(nint surface, uint aggressive);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_video_get_stats")]
    internal static partial RaviaStatus SurfaceVideoGetStats(nint surface, VideoGpuStats* outStats);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_video_create")]
    internal static partial RaviaStatus HeadlessVideoCreate(nint headless, VideoHandle* outHandle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_video_destroy")]
    internal static partial RaviaStatus HeadlessVideoDestroy(nint headless, VideoHandle handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_video_submit_yuv_planes")]
    internal static partial RaviaStatus HeadlessVideoSubmitYuvPlanes(
        nint headless,
        VideoHandle handle,
        RaviaVideoYuvPlanesDescNative* desc);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_video_import_apple_pixel_buffer")]
    internal static partial RaviaStatus HeadlessVideoImportApplePixelBuffer(
        nint headless,
        VideoHandle handle,
        nint pixelBuffer,
        VideoFrameMeta* overrideMeta);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_video_import_android_hardware_buffer")]
    internal static partial RaviaStatus HeadlessVideoImportAndroidHardwareBuffer(
        nint headless,
        VideoHandle handle,
        nint hardwareBuffer);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_video_set_budget")]
    internal static partial RaviaStatus HeadlessVideoSetBudget(nint headless, ulong maxBytes);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_video_purge")]
    internal static partial RaviaStatus HeadlessVideoPurge(nint headless, uint aggressive);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_video_get_stats")]
    internal static partial RaviaStatus HeadlessVideoGetStats(nint headless, VideoGpuStats* outStats);
}
