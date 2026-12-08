using System.Runtime.InteropServices;

namespace Ravia.Gpu;

internal static unsafe partial class NativeMethods
{
    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_import_apple_iosurface")]
    internal static partial RaviaStatus SurfaceViewportImportAppleIoSurface(
        nint surface,
        GpuViewportHandle handle,
        nint ioSurfaceRef,
        uint expectedWidth,
        uint expectedHeight,
        uint flags,
        nint releaseCallback,
        nint releaseContext);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_import_android_hardware_buffer")]
    internal static partial RaviaStatus SurfaceViewportImportAndroidHardwareBuffer(
        nint surface,
        GpuViewportHandle handle,
        nint hardwareBufferPtr,
        int fenceFd,
        uint expectedWidth,
        uint expectedHeight,
        uint flags,
        nint releaseCallback,
        nint releaseContext);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_upload_rgba8")]
    internal static partial RaviaStatus SurfaceViewportUploadRgba8(
        nint surface,
        GpuViewportHandle handle,
        byte* rgbaPtr,
        uint rgbaLen,
        uint width,
        uint height,
        uint strideBytes,
        uint flags);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_clear_external_backing")]
    internal static partial RaviaStatus SurfaceViewportClearExternalBacking(
        nint surface,
        GpuViewportHandle handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_poll_external")]
    internal static partial RaviaStatus SurfaceViewportPollExternal(nint surface);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_import_apple_iosurface")]
    internal static partial RaviaStatus HeadlessViewportImportAppleIoSurface(
        nint headless,
        GpuViewportHandle handle,
        nint ioSurfaceRef,
        uint expectedWidth,
        uint expectedHeight,
        uint flags,
        nint releaseCallback,
        nint releaseContext);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_import_android_hardware_buffer")]
    internal static partial RaviaStatus HeadlessViewportImportAndroidHardwareBuffer(
        nint headless,
        GpuViewportHandle handle,
        nint hardwareBufferPtr,
        int fenceFd,
        uint expectedWidth,
        uint expectedHeight,
        uint flags,
        nint releaseCallback,
        nint releaseContext);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_upload_rgba8")]
    internal static partial RaviaStatus HeadlessViewportUploadRgba8(
        nint headless,
        GpuViewportHandle handle,
        byte* rgbaPtr,
        uint rgbaLen,
        uint width,
        uint height,
        uint strideBytes,
        uint flags);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_clear_external_backing")]
    internal static partial RaviaStatus HeadlessViewportClearExternalBacking(
        nint headless,
        GpuViewportHandle handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_poll_external")]
    internal static partial RaviaStatus HeadlessViewportPollExternal(nint headless);
}
