using System.Runtime.InteropServices;

namespace Ravia.Gpu;

internal static unsafe partial class NativeMethods
{
    [LibraryImport(LibraryName, EntryPoint = "ravia_text_measure_caret_x_bidi")]
    internal static partial RaviaStatus TextMeasureCaretXBidi(
        nint context,
        byte* utf8Ptr,
        uint utf8Len,
        uint byteIndex,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        byte textDirection,
        float* outX);

    [LibraryImport(LibraryName, EntryPoint = "ravia_text_hit_test_x_bidi")]
    internal static partial RaviaStatus TextHitTestXBidi(
        nint context,
        byte* utf8Ptr,
        uint utf8Len,
        float logicalX,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        byte textDirection,
        uint* outByteIndex);

    [LibraryImport(LibraryName, EntryPoint = "ravia_text_measure_multiline_caret_bidi")]
    internal static partial RaviaStatus TextMeasureMultilineCaretBidi(
        nint context,
        byte* utf8Ptr,
        uint utf8Len,
        uint byteIndex,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        byte textDirection,
        MultilineCaretMetrics* outMetrics);

    [LibraryImport(LibraryName, EntryPoint = "ravia_text_hit_test_multiline_bidi")]
    internal static partial RaviaStatus TextHitTestMultilineBidi(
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
        byte textDirection,
        uint* outByteIndex);

    [LibraryImport(LibraryName, EntryPoint = "ravia_text_measure_multiline_selection_bidi")]
    internal static partial RaviaStatus TextMeasureMultilineSelectionBidi(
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
        byte textDirection,
        SelectionRect* outRects,
        uint capacity,
        uint* outCount);

    [LibraryImport(LibraryName, EntryPoint = "ravia_text_hit_test_ext_bidi")]
    internal static partial RaviaStatus TextHitTestExtBidi(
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
        NodeLayoutExt* layoutExtPtr,
        byte ambientRtl,
        uint* outByteIndex,
        uint* outSpanIndex,
        ushort* outLinkId);

    [LibraryImport(LibraryName, EntryPoint = "ravia_text_measure_selection_ext_bidi")]
    internal static partial RaviaStatus TextMeasureSelectionExtBidi(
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
        NodeLayoutExt* layoutExtPtr,
        byte ambientRtl,
        SelectionRect* outRects,
        uint capacity,
        uint* outCount);
}
