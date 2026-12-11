using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Blittable multi-line caret measurement result returned by <see cref="ITextMetricsProvider.MeasureMultilineCaret(ReadOnlySpan{byte}, int, float, float, float, ushort, float)"/>
/// (<c>24</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct MultilineCaretMetrics : IEquatable<MultilineCaretMetrics>
{
    /// <summary>Caret logical X offset relative to text origin (offset <c>0</c>).</summary>
    public readonly float X;

    /// <summary>Caret visual line top logical Y offset (offset <c>4</c>).</summary>
    public readonly float Y;

    /// <summary>Logical line height in points (offset <c>8</c>).</summary>
    public readonly float LineHeight;

    /// <summary>Zero-based visual line index containing the caret (offset <c>12</c>).</summary>
    public readonly uint VisualLineIndex;

    /// <summary>Total wrapped visual line count (<c>&gt;= 1</c>, offset <c>16</c>).</summary>
    public readonly uint LineCount;

    /// <summary>Total logical content height across all wrapped visual lines (offset <c>20</c>).</summary>
    public readonly float ContentHeight;

    /// <summary>Creates a <see cref="MultilineCaretMetrics"/>.</summary>
    public MultilineCaretMetrics(
        float x,
        float y,
        float lineHeight,
        uint visualLineIndex,
        uint lineCount,
        float contentHeight)
    {
        X = x;
        Y = y;
        LineHeight = lineHeight;
        VisualLineIndex = visualLineIndex;
        LineCount = lineCount;
        ContentHeight = contentHeight;
    }

    /// <inheritdoc />
    public bool Equals(MultilineCaretMetrics other) =>
        BitConverter.SingleToInt32Bits(X) == BitConverter.SingleToInt32Bits(other.X) &&
        BitConverter.SingleToInt32Bits(Y) == BitConverter.SingleToInt32Bits(other.Y) &&
        BitConverter.SingleToInt32Bits(LineHeight) == BitConverter.SingleToInt32Bits(other.LineHeight) &&
        VisualLineIndex == other.VisualLineIndex &&
        LineCount == other.LineCount &&
        BitConverter.SingleToInt32Bits(ContentHeight) == BitConverter.SingleToInt32Bits(other.ContentHeight);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is MultilineCaretMetrics other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        BitConverter.SingleToInt32Bits(X),
        BitConverter.SingleToInt32Bits(Y),
        BitConverter.SingleToInt32Bits(LineHeight),
        VisualLineIndex,
        LineCount,
        BitConverter.SingleToInt32Bits(ContentHeight));

    /// <summary>Equality operator.</summary>
    public static bool operator ==(MultilineCaretMetrics left, MultilineCaretMetrics right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(MultilineCaretMetrics left, MultilineCaretMetrics right) => !left.Equals(right);
}

/// <summary>
/// Blittable per-visual-line selection highlight rectangle returned by
/// <see cref="ITextMetricsProvider.MeasureMultilineSelectionRects(ReadOnlySpan{byte}, int, int, float, float, float, ushort, float, Span{SelectionRect})"/> (<c>16</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct SelectionRect : IEquatable<SelectionRect>
{
    /// <summary>Logical left edge relative to text origin (offset <c>0</c>).</summary>
    public readonly float X;

    /// <summary>Logical top edge relative to text origin (offset <c>4</c>).</summary>
    public readonly float Y;

    /// <summary>Logical highlight width in points (offset <c>8</c>).</summary>
    public readonly float Width;

    /// <summary>Logical highlight height in points (offset <c>12</c>).</summary>
    public readonly float Height;

    /// <summary>Creates a <see cref="SelectionRect"/>.</summary>
    public SelectionRect(float x, float y, float width, float height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    /// <inheritdoc />
    public bool Equals(SelectionRect other) =>
        BitConverter.SingleToInt32Bits(X) == BitConverter.SingleToInt32Bits(other.X) &&
        BitConverter.SingleToInt32Bits(Y) == BitConverter.SingleToInt32Bits(other.Y) &&
        BitConverter.SingleToInt32Bits(Width) == BitConverter.SingleToInt32Bits(other.Width) &&
        BitConverter.SingleToInt32Bits(Height) == BitConverter.SingleToInt32Bits(other.Height);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is SelectionRect other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        BitConverter.SingleToInt32Bits(X),
        BitConverter.SingleToInt32Bits(Y),
        BitConverter.SingleToInt32Bits(Width),
        BitConverter.SingleToInt32Bits(Height));

    /// <summary>Equality operator.</summary>
    public static bool operator ==(SelectionRect left, SelectionRect right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(SelectionRect left, SelectionRect right) => !left.Equals(right);
}
