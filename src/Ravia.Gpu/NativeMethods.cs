using System.Runtime.InteropServices;

namespace Ravia.Gpu;

/// <summary>
/// Source-generated NativeAOT-compatible P/Invoke declarations for <c>ravia_native</c>.
/// </summary>
internal static unsafe partial class NativeMethods
{
    private const string LibraryName = "ravia_native";

    [LibraryImport(LibraryName, EntryPoint = "ravia_context_create")]
    internal static partial RaviaStatus ContextCreate(nint* outContext);

    [LibraryImport(LibraryName, EntryPoint = "ravia_context_destroy")]
    internal static partial RaviaStatus ContextDestroy(nint context);

    [LibraryImport(LibraryName, EntryPoint = "ravia_layout_compute")]
    internal static partial RaviaStatus LayoutCompute(nint context, FramePacket* packet);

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
}
