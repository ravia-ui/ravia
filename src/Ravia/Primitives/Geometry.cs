using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Four-sided logical-pixel spacing or inset rect (<c>16</c> bytes, align <c>4</c>).
/// </summary>
/// <remarks>
/// For <see cref="Style.Inset"/>, <see cref="float.NaN"/> represents <c>auto</c> so
/// <see cref="Auto"/> preserves Taffy's <c>LengthPercentageAuto::Auto</c> semantics.
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public readonly struct Edges : IEquatable<Edges>
{
    /// <summary>Top edge value in logical pixels (or <see cref="float.NaN"/> for auto inset).</summary>
    public readonly float Top;

    /// <summary>Right edge value in logical pixels (or <see cref="float.NaN"/> for auto inset).</summary>
    public readonly float Right;

    /// <summary>Bottom edge value in logical pixels (or <see cref="float.NaN"/> for auto inset).</summary>
    public readonly float Bottom;

    /// <summary>Left edge value in logical pixels (or <see cref="float.NaN"/> for auto inset).</summary>
    public readonly float Left;

    /// <summary>Creates an <see cref="Edges"/> value with explicit side values.</summary>
    public Edges(float top, float right, float bottom, float left)
    {
        Top = top;
        Right = right;
        Bottom = bottom;
        Left = left;
    }

    /// <summary>All four sides set to <c>0</c>.</summary>
    public static Edges Zero => new(0f, 0f, 0f, 0f);

    /// <summary>All four sides set to <see cref="float.NaN"/> (<c>auto</c> inset).</summary>
    public static Edges Auto => new(float.NaN, float.NaN, float.NaN, float.NaN);

    /// <summary>Sets all four sides to the same value.</summary>
    public static Edges All(float value) => new(value, value, value, value);

    /// <summary>Sets top/bottom to <paramref name="vertical"/> and left/right to <paramref name="horizontal"/>.</summary>
    public static Edges Symmetric(float vertical, float horizontal) => new(vertical, horizontal, vertical, horizontal);

    /// <inheritdoc />
    public bool Equals(Edges other) =>
        BitConverter.SingleToInt32Bits(Top) == BitConverter.SingleToInt32Bits(other.Top) &&
        BitConverter.SingleToInt32Bits(Right) == BitConverter.SingleToInt32Bits(other.Right) &&
        BitConverter.SingleToInt32Bits(Bottom) == BitConverter.SingleToInt32Bits(other.Bottom) &&
        BitConverter.SingleToInt32Bits(Left) == BitConverter.SingleToInt32Bits(other.Left);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Edges other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        BitConverter.SingleToInt32Bits(Top),
        BitConverter.SingleToInt32Bits(Right),
        BitConverter.SingleToInt32Bits(Bottom),
        BitConverter.SingleToInt32Bits(Left));

    /// <summary>Equality operator.</summary>
    public static bool operator ==(Edges left, Edges right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(Edges left, Edges right) => !left.Equals(right);
}

/// <summary>
/// Four-corner logical border radii (<c>16</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct Corners : IEquatable<Corners>
{
    /// <summary>Top-left radius in logical pixels.</summary>
    public readonly float TopLeft;

    /// <summary>Top-right radius in logical pixels.</summary>
    public readonly float TopRight;

    /// <summary>Bottom-right radius in logical pixels.</summary>
    public readonly float BottomRight;

    /// <summary>Bottom-left radius in logical pixels.</summary>
    public readonly float BottomLeft;

    /// <summary>Creates a <see cref="Corners"/> value with explicit corner radii.</summary>
    public Corners(float topLeft, float topRight, float bottomRight, float bottomLeft)
    {
        TopLeft = topLeft;
        TopRight = topRight;
        BottomRight = bottomRight;
        BottomLeft = bottomLeft;
    }

    /// <summary>All corners set to <c>0</c>.</summary>
    public static Corners Zero => new(0f, 0f, 0f, 0f);

    /// <summary>Sets all four corners to the same logical radius.</summary>
    public static Corners All(float radius) => new(radius, radius, radius, radius);

    /// <inheritdoc />
    public bool Equals(Corners other) =>
        BitConverter.SingleToInt32Bits(TopLeft) == BitConverter.SingleToInt32Bits(other.TopLeft) &&
        BitConverter.SingleToInt32Bits(TopRight) == BitConverter.SingleToInt32Bits(other.TopRight) &&
        BitConverter.SingleToInt32Bits(BottomRight) == BitConverter.SingleToInt32Bits(other.BottomRight) &&
        BitConverter.SingleToInt32Bits(BottomLeft) == BitConverter.SingleToInt32Bits(other.BottomLeft);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Corners other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        BitConverter.SingleToInt32Bits(TopLeft),
        BitConverter.SingleToInt32Bits(TopRight),
        BitConverter.SingleToInt32Bits(BottomRight),
        BitConverter.SingleToInt32Bits(BottomLeft));

    /// <summary>Equality operator.</summary>
    public static bool operator ==(Corners left, Corners right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(Corners left, Corners right) => !left.Equals(right);
}

/// <summary>
/// Compact blittable color reference (<c>8</c> bytes, align <c>4</c>) resolving either a GPU
/// <see cref="ThemePalette"/> slot (<c>0..63</c>) or an inline literal <c>0xRRGGBBAA</c> color.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct ColorToken : IEquatable<ColorToken>
{
    /// <summary>Sentinel <see cref="PaletteIndex"/> indicating <see cref="LiteralRgba8"/> should be used.</summary>
    public const ushort LiteralPaletteSentinel = 0xFFFF;

    /// <summary>Palette slot index (<c>0..63</c>) or <see cref="LiteralPaletteSentinel"/>.</summary>
    public readonly ushort PaletteIndex;

    /// <summary>Reserved alignment padding (always <c>0</c>).</summary>
    public readonly ushort Reserved;

    /// <summary>Packed <c>0xRRGGBBAA</c> perceptual sRGB color used when <see cref="IsLiteral"/> is true.</summary>
    public readonly uint LiteralRgba8;

    /// <summary>Creates a raw <see cref="ColorToken"/>.</summary>
    public ColorToken(ushort paletteIndex, ushort reserved, uint literalRgba8)
    {
        PaletteIndex = paletteIndex;
        Reserved = reserved;
        LiteralRgba8 = literalRgba8;
    }

    /// <summary>Transparent color bound to <see cref="ThemeColorId.Transparent"/>.</summary>
    public static ColorToken Transparent => FromTheme(ThemeColorId.Transparent);

    /// <summary>Returns <c>true</c> when this token carries a literal RGBA8 value rather than a palette slot.</summary>
    public bool IsLiteral => PaletteIndex == LiteralPaletteSentinel;

    /// <summary>Returns <c>true</c> when this token resolves to a non-transparent color.</summary>
    public bool IsVisible => IsLiteral ? (LiteralRgba8 & 0xFF) != 0 : PaletteIndex != 0;

    /// <summary>Creates a color token referencing a <see cref="ThemePalette"/> slot for O(1) theme swaps.</summary>
    public static ColorToken FromTheme(ThemeColorId colorId) => new((ushort)colorId, 0, 0);

    /// <summary>Creates a literal RGBA8 color token.</summary>
    public static ColorToken FromRgba(byte r, byte g, byte b, byte a = 255) =>
        new(LiteralPaletteSentinel, 0, ((uint)r << 24) | ((uint)g << 16) | ((uint)b << 8) | a);

    /// <summary>Creates a literal color token from a packed <c>0xRRGGBBAA</c> integer.</summary>
    public static ColorToken FromHexRgba(uint rgba8) => new(LiteralPaletteSentinel, 0, rgba8);

    /// <inheritdoc />
    public bool Equals(ColorToken other) =>
        PaletteIndex == other.PaletteIndex &&
        Reserved == other.Reserved &&
        LiteralRgba8 == other.LiteralRgba8;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ColorToken other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(PaletteIndex, Reserved, LiteralRgba8);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(ColorToken left, ColorToken right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(ColorToken left, ColorToken right) => !left.Equals(right);
}
