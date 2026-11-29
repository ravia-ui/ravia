namespace Ravia;

/// <summary>
/// Zero-GC proportional-font caret measurement and hit-testing seam implemented by
/// <c>Ravia.Gpu.RaviaGpuContext</c> (via <c>cosmic-text</c>) and mockable in pure unit tests.
/// </summary>
public interface ITextMetricsProvider
{
    /// <summary>
    /// Measures the logical X offset (in points) of a caret at UTF-8 <paramref name="byteIndex"/>
    /// inside single-line <paramref name="utf8Text"/> shaped at <paramref name="fontSize"/> ×
    /// <paramref name="dpiScale"/>.
    /// </summary>
    float MeasureCaretX(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale);

    /// <summary>
    /// Hit-tests <paramref name="logicalX"/> (in points) against single-line
    /// <paramref name="utf8Text"/> shaped at <paramref name="fontSize"/> ×
    /// <paramref name="dpiScale"/>, returning the nearest valid UTF-8 scalar boundary byte index.
    /// </summary>
    int HitTestX(
        ReadOnlySpan<byte> utf8Text,
        float logicalX,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale);
}
