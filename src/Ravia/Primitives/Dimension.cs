using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Unit tag for <see cref="Dimension"/> matching the native <c>ravia_native</c> ABI.
/// </summary>
public enum DimensionUnit : uint
{
    /// <summary>Automatic sizing determined by content or Flexbox layout.</summary>
    Auto = 0,

    /// <summary>Fixed logical pixels (scaled by per-window DPI).</summary>
    Pixels = 1,

    /// <summary>Percentage of the parent container's size (<c>0..100</c>).</summary>
    Percent = 2,
}

/// <summary>
/// Inline non-boxing tagged union representing a Flexbox length (<c>8</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct Dimension : IEquatable<Dimension>
{
    /// <summary>The dimension unit discriminant.</summary>
    public readonly DimensionUnit Unit;

    /// <summary>The numeric magnitude (ignored when <see cref="Unit"/> is <see cref="DimensionUnit.Auto"/>).</summary>
    public readonly float Value;

    /// <summary>Creates a dimension with an explicit unit and value.</summary>
    /// <param name="unit">The dimension unit.</param>
    /// <param name="value">The numeric value.</param>
    public Dimension(DimensionUnit unit, float value)
    {
        Unit = unit;
        Value = value;
    }

    /// <summary>Automatic dimension.</summary>
    public static Dimension Auto => new(DimensionUnit.Auto, 0f);

    /// <summary>Creates a logical-pixel dimension.</summary>
    /// <param name="pixels">Logical pixels.</param>
    public static Dimension Px(float pixels) => new(DimensionUnit.Pixels, pixels);

    /// <summary>Creates a percentage dimension (<c>100f</c> = 100%).</summary>
    /// <param name="percent">Percentage value from 0 to 100.</param>
    public static Dimension Percent(float percent) => new(DimensionUnit.Percent, percent);

    /// <inheritdoc />
    public bool Equals(Dimension other) => Unit == other.Unit && BitConverter.SingleToInt32Bits(Value) == BitConverter.SingleToInt32Bits(other.Value);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Dimension other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Unit, BitConverter.SingleToInt32Bits(Value));

    /// <summary>Equality operator.</summary>
    public static bool operator ==(Dimension left, Dimension right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(Dimension left, Dimension right) => !left.Equals(right);
}
