using System.Runtime.InteropServices;

namespace Ravia.Gpu;

internal static unsafe partial class NativeMethods
{
    [LibraryImport(LibraryName, EntryPoint = "ravia_renderer_query_capabilities")]
    internal static partial RaviaStatus RendererQueryCapabilities(RaviaNativeRendererCapabilities* outCaps);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_create_with_report")]
    internal static partial RaviaStatus SurfaceCreateWithReport(
        RaviaSurfaceDesc* desc,
        RaviaAdapterAttemptInfo* attemptsOut,
        uint attemptsCap,
        RaviaGpuSelectionReport* outReport,
        nint* outSurface);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_create_with_report")]
    internal static partial RaviaStatus HeadlessCreateWithReport(
        uint width,
        uint height,
        RaviaSurfaceFlags flags,
        RaviaAdapterAttemptInfo* attemptsOut,
        uint attemptsCap,
        RaviaGpuSelectionReport* outReport,
        nint* outHeadless);

    [LibraryImport(LibraryName, EntryPoint = "ravia_software_create")]
    internal static partial RaviaStatus SoftwareCreate(
        RaviaSoftwareRendererOptions* options,
        nint* outRenderer);

    [LibraryImport(LibraryName, EntryPoint = "ravia_software_resize")]
    internal static partial RaviaStatus SoftwareResize(
        nint renderer,
        uint width,
        uint height);

    [LibraryImport(LibraryName, EntryPoint = "ravia_software_set_theme")]
    internal static partial RaviaStatus SoftwareSetTheme(
        nint renderer,
        ThemePalette* palette);

    [LibraryImport(LibraryName, EntryPoint = "ravia_software_render_frame")]
    internal static partial RaviaStatus SoftwareRenderFrame(
        nint renderer,
        nint context,
        FramePacket* packet,
        ThemePalette* palette,
        RaviaRenderStats* outStats);

    [LibraryImport(LibraryName, EntryPoint = "ravia_software_acquire_pixels")]
    internal static partial RaviaStatus SoftwareAcquirePixels(
        nint renderer,
        RaviaCpuPixelBufferView* outView);

    [LibraryImport(LibraryName, EntryPoint = "ravia_software_release_pixels")]
    internal static partial RaviaStatus SoftwareReleasePixels(nint renderer);

    [LibraryImport(LibraryName, EntryPoint = "ravia_software_copy_rgba8")]
    internal static partial RaviaStatus SoftwareCopyRgba8(
        nint renderer,
        byte* outRgba,
        uint outRgbaLen,
        uint* outWidth,
        uint* outHeight);

    [LibraryImport(LibraryName, EntryPoint = "ravia_software_set_image_cache_budget")]
    internal static partial RaviaStatus SoftwareSetImageCacheBudget(
        nint renderer,
        ulong maxBytes);

    [LibraryImport(LibraryName, EntryPoint = "ravia_software_trim_image_cache")]
    internal static partial RaviaStatus SoftwareTrimImageCache(
        nint renderer,
        nint context,
        byte aggressive);

    [LibraryImport(LibraryName, EntryPoint = "ravia_software_get_image_cache_stats")]
    internal static partial RaviaStatus SoftwareGetImageCacheStats(
        nint renderer,
        RaviaImageCacheStats* outStats);

    [LibraryImport(LibraryName, EntryPoint = "ravia_software_detach_context")]
    internal static partial RaviaStatus SoftwareDetachContext(
        nint renderer,
        nint context);

    [LibraryImport(LibraryName, EntryPoint = "ravia_software_destroy")]
    internal static partial RaviaStatus SoftwareDestroy(nint renderer);
}
