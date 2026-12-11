using System.Runtime.InteropServices;

namespace Ravia.Gpu;

internal static unsafe partial class NativeMethods
{
    [LibraryImport(LibraryName, EntryPoint = "ravia_font_register_memory")]
    internal static partial RaviaStatus FontRegisterMemory(
        nint context,
        ushort familyId,
        byte* fontBytesPtr,
        uint fontBytesLen);

    [LibraryImport(LibraryName, EntryPoint = "ravia_font_register_file")]
    internal static partial RaviaStatus FontRegisterFile(
        nint context,
        ushort familyId,
        byte* pathUtf8Ptr,
        uint pathUtf8Len);

    [LibraryImport(LibraryName, EntryPoint = "ravia_font_clear_custom")]
    internal static partial RaviaStatus FontClearCustom(nint context);

    [LibraryImport(LibraryName, EntryPoint = "ravia_font_get_fallback_stats")]
    internal static partial RaviaStatus FontGetFallbackStats(
        nint context,
        RaviaFontFallbackStats* outStats);

    [LibraryImport(LibraryName, EntryPoint = "ravia_font_set_os_fallback_enabled")]
    internal static partial RaviaStatus FontSetOsFallbackEnabled(
        nint context,
        byte enabled);

    [LibraryImport(LibraryName, EntryPoint = "ravia_text_hit_test_ext")]
    internal static partial RaviaStatus TextHitTestExt(
        nint context,
        byte* utf8Ptr,
        uint utf8Len,
        NodeExt* nodeExtPtr,
        RichTextSpan* spansPtr,
        uint spanCount,
        float logicalX,
        float logicalY,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        byte noWrap,
        float dpiScale,
        float osTextScale,
        uint* outByteIndex,
        uint* outSpanIndex,
        ushort* outLinkId);

    [LibraryImport(LibraryName, EntryPoint = "ravia_text_measure_selection_ext")]
    internal static partial RaviaStatus TextMeasureSelectionExt(
        nint context,
        byte* utf8Ptr,
        uint utf8Len,
        NodeExt* nodeExtPtr,
        RichTextSpan* spansPtr,
        uint spanCount,
        uint startByte,
        uint endByte,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        byte noWrap,
        float dpiScale,
        float osTextScale,
        SelectionRect* outRects,
        uint capacity,
        uint* outCount);
}
