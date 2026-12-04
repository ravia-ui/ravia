using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Semantic color slot indices (<c>0..63</c>) resolved inside the GPU <see cref="ThemePalette"/> uniform buffer.
/// </summary>
public enum ThemeColorId : ushort
{
    /// <summary>Fully transparent color (slot 0).</summary>
    Transparent = 0,

    /// <summary>Root application background fill.</summary>
    AppBackground = 1,

    /// <summary>Primary card or surface background.</summary>
    Surface = 2,

    /// <summary>Elevated header, footer, or pill surface.</summary>
    SurfaceElevated = 3,

    /// <summary>Subtle 1px structural border.</summary>
    BorderSubtle = 4,

    /// <summary>Emphasized border.</summary>
    BorderStrong = 5,

    /// <summary>Primary high-contrast body and title text.</summary>
    TextPrimary = 6,

    /// <summary>Secondary label text.</summary>
    TextSecondary = 7,

    /// <summary>Muted helper or detail text.</summary>
    TextMuted = 8,

    /// <summary>Primary brand accent.</summary>
    Accent = 9,

    /// <summary>Subtle accent tint background.</summary>
    AccentMuted = 10,

    /// <summary>Positive status indicator color.</summary>
    StatusSuccess = 11,

    /// <summary>Card drop-shadow tint.</summary>
    Shadow = 12,

    /// <summary>Live telemetry badge fill.</summary>
    BadgeBackground = 13,

    /// <summary>Live telemetry badge border.</summary>
    BadgeBorder = 14,

    /// <summary>Live telemetry badge text.</summary>
    BadgeText = 15,

    /// <summary>Primary brand accent in hover state.</summary>
    AccentHover = 16,

    /// <summary>Primary brand accent in pressed/active state.</summary>
    AccentPressed = 17,

    /// <summary>Interactive surface fill in hover state.</summary>
    SurfaceHover = 18,

    /// <summary>Keyboard focus indicator ring/border color.</summary>
    FocusRing = 19,

    /// <summary>Destructive or error semantic color.</summary>
    Danger = 20,

    /// <summary>Warning or caution semantic color.</summary>
    Warning = 21,

    /// <summary>Text selection highlight fill color.</summary>
    Selection = 22,

    /// <summary>ScrollView overlay scrollbar thumb color.</summary>
    ScrollbarThumb = 23,
}

/// <summary>
/// Perceptual sRGB floating-point RGBA color (<c>16</c> bytes, align <c>4</c>) stored inside <see cref="ThemePalette"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct ThemeColorRgba : IEquatable<ThemeColorRgba>
{
    /// <summary>Red channel in <c>[0, 1]</c>.</summary>
    public readonly float R;

    /// <summary>Green channel in <c>[0, 1]</c>.</summary>
    public readonly float G;

    /// <summary>Blue channel in <c>[0, 1]</c>.</summary>
    public readonly float B;

    /// <summary>Alpha channel in <c>[0, 1]</c>.</summary>
    public readonly float A;

    /// <summary>Creates a floating-point perceptual sRGB color.</summary>
    public ThemeColorRgba(float r, float g, float b, float a)
    {
        R = r;
        G = g;
        B = b;
        A = a;
    }

    /// <summary>Creates a perceptual sRGB float color from 8-bit channels.</summary>
    public static ThemeColorRgba FromRgba8(byte r, byte g, byte b, byte a = 255) =>
        new(r / 255f, g / 255f, b / 255f, a / 255f);

    /// <summary>Creates a perceptual sRGB float color from packed <c>0xRRGGBBAA</c>.</summary>
    public static ThemeColorRgba FromHexRgba(uint rgba8) =>
        FromRgba8(
            (byte)((rgba8 >> 24) & 0xFF),
            (byte)((rgba8 >> 16) & 0xFF),
            (byte)((rgba8 >> 8) & 0xFF),
            (byte)(rgba8 & 0xFF));

    /// <summary>Linearly interpolates two perceptual sRGB colors by clamped <paramref name="t"/> in <c>[0, 1]</c> (0 B GC).</summary>
    public static ThemeColorRgba Lerp(in ThemeColorRgba from, in ThemeColorRgba to, float t)
    {
        float k = float.IsFinite(t) ? Math.Clamp(t, 0f, 1f) : 1f;
        return new ThemeColorRgba(
            from.R + ((to.R - from.R) * k),
            from.G + ((to.G - from.G) * k),
            from.B + ((to.B - from.B) * k),
            from.A + ((to.A - from.A) * k));
    }

    /// <summary>Packs this color into <c>0xRRGGBBAA</c> with clamping and nearest-integer rounding (0 B GC).</summary>
    public uint ToHexRgba()
    {
        uint r = (uint)Math.Clamp((int)MathF.Round(R * 255f), 0, 255);
        uint g = (uint)Math.Clamp((int)MathF.Round(G * 255f), 0, 255);
        uint b = (uint)Math.Clamp((int)MathF.Round(B * 255f), 0, 255);
        uint a = (uint)Math.Clamp((int)MathF.Round(A * 255f), 0, 255);
        return (r << 24) | (g << 16) | (b << 8) | a;
    }

    /// <inheritdoc />
    public bool Equals(ThemeColorRgba other) =>
        BitConverter.SingleToInt32Bits(R) == BitConverter.SingleToInt32Bits(other.R) &&
        BitConverter.SingleToInt32Bits(G) == BitConverter.SingleToInt32Bits(other.G) &&
        BitConverter.SingleToInt32Bits(B) == BitConverter.SingleToInt32Bits(other.B) &&
        BitConverter.SingleToInt32Bits(A) == BitConverter.SingleToInt32Bits(other.A);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ThemeColorRgba other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        BitConverter.SingleToInt32Bits(R),
        BitConverter.SingleToInt32Bits(G),
        BitConverter.SingleToInt32Bits(B),
        BitConverter.SingleToInt32Bits(A));

    /// <summary>Equality operator.</summary>
    public static bool operator ==(ThemeColorRgba left, ThemeColorRgba right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(ThemeColorRgba left, ThemeColorRgba right) => !left.Equals(right);
}

/// <summary>
/// GPU uniform buffer palette (<c>1,024</c> bytes, <c>64 × vec4&lt;f32&gt;</c>) enabling O(1) Light/Dark theme swaps.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct ThemePalette
{
    /// <summary>Total number of color slots in a palette.</summary>
    public const int SlotCount = 64;

    /// <summary>Total float elements (<c>64 × 4</c>).</summary>
    public const int FloatCount = SlotCount * 4;

    /// <summary>Contiguous perceptual sRGB float array (<c>1,024</c> bytes).</summary>
    public fixed float Colors[FloatCount];

    /// <summary>Gets the RGBA color stored at <paramref name="slotIndex"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="slotIndex"/> is outside <c>0..63</c>.</exception>
    public readonly ThemeColorRgba GetColor(int slotIndex)
    {
        if ((uint)slotIndex >= SlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slotIndex));
        }

        int offset = slotIndex * 4;
        return new ThemeColorRgba(Colors[offset], Colors[offset + 1], Colors[offset + 2], Colors[offset + 3]);
    }

    /// <summary>Gets the RGBA color stored at <paramref name="colorId"/>.</summary>
    public readonly ThemeColorRgba GetColor(ThemeColorId colorId) => GetColor((int)colorId);

    /// <summary>Resolves a <see cref="ColorToken"/> (palette slot with optional alpha scale or inline literal) to its perceptual sRGB RGBA color.</summary>
    public readonly ThemeColorRgba Resolve(ColorToken token)
    {
        if (token.IsLiteral)
        {
            return ThemeColorRgba.FromHexRgba(token.LiteralRgba8);
        }

        if (token.PaletteIndex >= SlotCount)
        {
            return default;
        }

        ThemeColorRgba color = GetColor(token.PaletteIndex);
        if (token.HasThemeAlphaScale)
        {
            return new ThemeColorRgba(color.R, color.G, color.B, color.A * token.ThemeAlphaMultiplier);
        }

        return color;
    }

    /// <summary>Sets the RGBA color stored at <paramref name="slotIndex"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="slotIndex"/> is outside <c>0..63</c>.</exception>
    public void SetColor(int slotIndex, ThemeColorRgba color)
    {
        if ((uint)slotIndex >= SlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slotIndex));
        }

        int offset = slotIndex * 4;
        Colors[offset] = color.R;
        Colors[offset + 1] = color.G;
        Colors[offset + 2] = color.B;
        Colors[offset + 3] = color.A;
    }

    /// <summary>Sets the RGBA color stored at <paramref name="colorId"/>.</summary>
    public void SetColor(ThemeColorId colorId, ThemeColorRgba color) => SetColor((int)colorId, color);
}
