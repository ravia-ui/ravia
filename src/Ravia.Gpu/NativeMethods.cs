using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: DisableRuntimeMarshalling]

namespace Ravia.Gpu;

/// <summary>
/// Source-generated NativeAOT-compatible P/Invoke declarations for <c>ravia_native</c>.
/// </summary>
internal static unsafe partial class NativeMethods
{
    private const string LibraryName = "ravia_native";

    static NativeMethods()
    {
        if (OperatingSystem.IsIOS())
        {
            NativeLibrary.SetDllImportResolver(typeof(NativeMethods).Assembly, ResolveIosStaticLibrary);
        }
    }

    [ExcludeFromCodeCoverage]
    private static nint ResolveIosStaticLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath) =>
        string.Equals(libraryName, LibraryName, StringComparison.Ordinal)
            ? NativeLibrary.GetMainProgramHandle()
            : nint.Zero;

    [LibraryImport(LibraryName, EntryPoint = "ravia_context_create")]
    internal static partial RaviaStatus ContextCreate(nint* outContext);

    [LibraryImport(LibraryName, EntryPoint = "ravia_context_destroy")]
    internal static partial RaviaStatus ContextDestroy(nint context);

    [LibraryImport(LibraryName, EntryPoint = "ravia_layout_compute")]
    internal static partial RaviaStatus LayoutCompute(nint context, FramePacket* packet);

    [LibraryImport(LibraryName, EntryPoint = "ravia_context_get_layout_solve_count")]
    internal static partial RaviaStatus ContextGetLayoutSolveCount(nint context, ulong* outCount);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_create")]
    internal static partial RaviaStatus SurfaceCreate(RaviaSurfaceDesc* desc, nint* outSurface);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_resize")]
    internal static partial RaviaStatus SurfaceResize(nint surface, uint physicalWidth, uint physicalHeight);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_set_present_mode")]
    internal static partial RaviaStatus SurfaceSetPresentMode(nint surface, RaviaPresentMode presentMode);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_set_theme")]
    internal static partial RaviaStatus SurfaceSetTheme(nint surface, ThemePalette* palette);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_render_frame")]
    internal static partial RaviaStatus SurfaceRenderFrame(
        nint surface,
        nint context,
        FramePacket* packet,
        RaviaRenderStats* outStats);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_redraw_cached")]
    internal static partial RaviaStatus SurfaceRedrawCached(nint surface, RaviaRenderStats* outStats);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_capture_rgba8")]
    internal static partial RaviaStatus SurfaceCaptureRgba8(
        nint surface,
        byte* outRgba,
        uint outRgbaLen,
        uint* outWidth,
        uint* outHeight,
        RaviaRenderStats* outStats);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_destroy")]
    internal static partial RaviaStatus SurfaceDestroy(nint surface);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_create")]
    internal static partial RaviaStatus HeadlessCreate(uint width, uint height, nint* outHeadless);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_render_rgba8")]
    internal static partial RaviaStatus HeadlessRenderRgba8(
        nint headless,
        nint context,
        FramePacket* packet,
        ThemePalette* palette,
        byte* outRgba,
        uint outRgbaLen,
        RaviaRenderStats* outStats);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_set_theme_and_redraw_rgba8")]
    internal static partial RaviaStatus HeadlessSetThemeAndRedrawRgba8(
        nint headless,
        ThemePalette* palette,
        byte* outRgba,
        uint outRgbaLen,
        RaviaRenderStats* outStats);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_destroy")]
    internal static partial RaviaStatus HeadlessDestroy(nint headless);

    [LibraryImport(LibraryName, EntryPoint = "ravia_text_measure_caret_x")]
    internal static partial RaviaStatus TextMeasureCaretX(
        nint context,
        byte* utf8Ptr,
        uint utf8Len,
        uint byteIndex,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        float* outCaretX);

    [LibraryImport(LibraryName, EntryPoint = "ravia_text_hit_test_x")]
    internal static partial RaviaStatus TextHitTestX(
        nint context,
        byte* utf8Ptr,
        uint utf8Len,
        float logicalX,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        uint* outByteIndex);

    [LibraryImport(LibraryName, EntryPoint = "ravia_text_measure_multiline_caret")]
    internal static partial RaviaStatus TextMeasureMultilineCaret(
        nint context,
        byte* utf8Ptr,
        uint utf8Len,
        uint byteIndex,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        MultilineCaretMetrics* outMetrics);

    [LibraryImport(LibraryName, EntryPoint = "ravia_text_hit_test_multiline")]
    internal static partial RaviaStatus TextHitTestMultiline(
        nint context,
        byte* utf8Ptr,
        uint utf8Len,
        float logicalX,
        float logicalY,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        uint* outByteIndex);

    [LibraryImport(LibraryName, EntryPoint = "ravia_text_measure_multiline_selection")]
    internal static partial RaviaStatus TextMeasureMultilineSelection(
        nint context,
        byte* utf8Ptr,
        uint utf8Len,
        uint startByte,
        uint endByte,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        SelectionRect* outRects,
        uint capacity,
        uint* outCount);

    [LibraryImport(LibraryName, EntryPoint = "ravia_image_decode")]
    internal static partial RaviaStatus ImageDecode(
        byte* encodedBytes,
        nuint encodedLen,
        uint maxTargetPx,
        RaviaImageDecoderMode decoderMode,
        nint* outDecoded,
        RaviaDecodedImageInfo* outInfo);

    [LibraryImport(LibraryName, EntryPoint = "ravia_decoded_image_free")]
    internal static partial RaviaStatus DecodedImageFree(nint decoded);

    [LibraryImport(LibraryName, EntryPoint = "ravia_image_stage")]
    internal static partial RaviaStatus ImageStage(
        nint context,
        nint decoded,
        ImageHandle* outHandle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_image_release")]
    internal static partial RaviaStatus ImageRelease(
        nint context,
        ImageHandle handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_context_drain_evicted_images")]
    internal static partial RaviaStatus ContextDrainEvictedImages(
        nint context,
        ImageHandle* outHandles,
        uint capacity,
        uint* outCount);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_set_image_cache_budget")]
    internal static partial RaviaStatus SurfaceSetImageCacheBudget(nint surface, ulong maxBytes);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_trim_image_cache")]
    internal static partial RaviaStatus SurfaceTrimImageCache(nint surface, nint context, byte aggressive);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_get_image_cache_stats")]
    internal static partial RaviaStatus SurfaceGetImageCacheStats(nint surface, RaviaImageCacheStats* outStats);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_set_image_cache_budget")]
    internal static partial RaviaStatus HeadlessSetImageCacheBudget(nint headless, ulong maxBytes);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_trim_image_cache")]
    internal static partial RaviaStatus HeadlessTrimImageCache(nint headless, nint context, byte aggressive);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_get_image_cache_stats")]
    internal static partial RaviaStatus HeadlessGetImageCacheStats(nint headless, RaviaImageCacheStats* outStats);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_detach_context")]
    internal static partial RaviaStatus SurfaceDetachContext(nint surface, nint context);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_detach_context")]
    internal static partial RaviaStatus HeadlessDetachContext(nint headless, nint context);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_is_edr_active")]
    internal static partial RaviaStatus SurfaceIsEdrActive(nint surface, byte* outEdrActive);
}
