using Ravia.Gpu;

namespace Ravia.Learn.Snippets;

public static class LaneAW2Snippets
{
    public static (int SegmentCount, float RtlStartX, float RtlEndX) MeasureBidiSelectionAndCaret()
    {
        using var ctx = new RaviaGpuContext();
        ITextMetricsProvider metrics = ctx;

        // Logical slice "lo مر" (bytes 3..10) spans an LTR -> RTL run boundary inside "Hello مرحبا World",
        // emitting 2 disjoint visual SelectionRects on the same line (never highlighting unselected "حبا").
        ReadOnlySpan<byte> mixed = "Hello مرحبا World"u8;
        Span<SelectionRect> rects = stackalloc SelectionRect[8];
        int count = metrics.MeasureSelectionExt(
            mixed,
            in NodeExt.Default,
            hasExt: false,
            ReadOnlySpan<RichTextSpan>.Empty,
            startByte: 3,
            endByte: 10,
            maxWidthLogical: 400f,
            fontSize: 16f,
            lineHeight: 22f,
            fontWeight: 400,
            noWrap: true,
            dpiScale: 2f,
            osTextScale: 1f,
            in NodeLayoutExt.Default,
            ambientRtl: false,
            rects);

        // Pure RTL single-line caret: byte 0 sits at visual right (> 0), byte len sits at visual left (~0).
        ReadOnlySpan<byte> rtl = "مرحبا"u8;
        float rtlStartX = ctx.MeasureCaretX(rtl, byteIndex: 0, 16f, 22f, 400, 2f, TextDirection.Rtl);
        float rtlEndX = ctx.MeasureCaretX(rtl, byteIndex: rtl.Length, 16f, 22f, 400, 2f, TextDirection.Rtl);
        return (count, rtlStartX, rtlEndX);
    }

    public static StyleOverride BuildPerSideBorderCardStyle() =>
        StyleOverride.Empty
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderTop(2f)
            .WithBorderLeft(6f)
            .WithTextDirection(TextDirection.Rtl);
}
