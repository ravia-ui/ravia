namespace Ravia.Controls;

/// <summary>
/// Straight-alpha 8-bit sRGB color used by <see cref="ColorPicker"/> (bytes are the source of truth; equality is
/// byte-exact). Provides HSV conversion that round-trips every 24-bit RGB value exactly, zero-GC UTF-8 hex
/// formatting/parsing, and conversion to <see cref="ColorToken"/>.
/// </summary>
/// <param name="R">Red channel (0–255).</param>
/// <param name="G">Green channel (0–255).</param>
/// <param name="B">Blue channel (0–255).</param>
/// <param name="A">Alpha channel (0–255, default opaque).</param>
public readonly record struct RgbaColor(byte R, byte G, byte B, byte A = 255)
{
    private static ReadOnlySpan<byte> HexDigits => "0123456789ABCDEF"u8;

    /// <summary>Opaque black.</summary>
    public static RgbaColor Black => new(0, 0, 0);

    /// <summary>Opaque white.</summary>
    public static RgbaColor White => new(255, 255, 255);

    /// <summary>
    /// Creates a color from hue (degrees, wrapped to <c>[0, 360)</c>), saturation and value (clamped to <c>[0, 1]</c>)
    /// and an alpha byte.
    /// </summary>
    public static RgbaColor FromHsv(float hue, float saturation, float value, byte alpha = 255)
    {
        float h = float.IsFinite(hue) ? hue - (360f * MathF.Floor(hue / 360f)) : 0f;
        float s = float.IsFinite(saturation) ? Math.Clamp(saturation, 0f, 1f) : 0f;
        float v = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
        float hh = h / 60f;
        int sector = (int)MathF.Floor(hh);
        float f = hh - sector;
        float p = v * (1f - s);
        float q = v * (1f - (s * f));
        float t = v * (1f - (s * (1f - f)));
        float r, g, b;
        switch (sector % 6)
        {
            case 0: r = v; g = t; b = p; break;
            case 1: r = q; g = v; b = p; break;
            case 2: r = p; g = v; b = t; break;
            case 3: r = p; g = q; b = v; break;
            case 4: r = t; g = p; b = v; break;
            default: r = v; g = p; b = q; break;
        }

        return new RgbaColor(ToByte(r), ToByte(g), ToByte(b), alpha);
    }

    /// <summary>
    /// Converts to hue (degrees, <c>[0, 360)</c>; <c>0</c> for greys), saturation and value (<c>[0, 1]</c>).
    /// <see cref="FromHsv"/> of the result reproduces the exact RGB bytes.
    /// </summary>
    public void ToHsv(out float hue, out float saturation, out float value)
    {
        float r = R / 255f;
        float g = G / 255f;
        float b = B / 255f;
        float max = MathF.Max(r, MathF.Max(g, b));
        float min = MathF.Min(r, MathF.Min(g, b));
        float d = max - min;
        value = max;
        saturation = max <= 0f ? 0f : d / max;
        if (d <= 0f)
        {
            hue = 0f;
            return;
        }

        float hh;
        if (max == r)
        {
            hh = ((g - b) / d) + (g < b ? 6f : 0f);
        }
        else if (max == g)
        {
            hh = ((b - r) / d) + 2f;
        }
        else
        {
            hh = ((r - g) / d) + 4f;
        }

        hue = hh * 60f;
        if (hue >= 360f)
        {
            hue -= 360f;
        }
    }

    /// <summary>Packs the color as <c>0xRRGGBBAA</c>.</summary>
    public uint ToRgba8() => ((uint)R << 24) | ((uint)G << 16) | ((uint)B << 8) | A;

    /// <summary>Unpacks a <c>0xRRGGBBAA</c> value.</summary>
    public static RgbaColor FromRgba8(uint rgba8) =>
        new((byte)(rgba8 >> 24), (byte)(rgba8 >> 16), (byte)(rgba8 >> 8), (byte)rgba8);

    /// <summary>Converts to a literal <see cref="ColorToken"/>.</summary>
    public ColorToken ToColorToken() => ColorToken.FromHexRgba(ToRgba8());

    /// <summary>
    /// Formats as uppercase UTF-8 <c>#RRGGBB</c> (7 bytes) or <c>#RRGGBBAA</c> (9 bytes) into
    /// <paramref name="destination"/>; returns the bytes written, or <c>0</c> when the span is too small.
    /// </summary>
    public int FormatHex(Span<byte> destination, bool includeAlpha)
    {
        int len = includeAlpha ? 9 : 7;
        if (destination.Length < len)
        {
            return 0;
        }

        destination[0] = (byte)'#';
        WriteByte(destination[1..], R);
        WriteByte(destination[3..], G);
        WriteByte(destination[5..], B);
        if (includeAlpha)
        {
            WriteByte(destination[7..], A);
        }

        return len;
    }

    /// <summary>
    /// Parses UTF-8 <c>RGB</c>, <c>RGBA</c>, <c>RRGGBB</c> or <c>RRGGBBAA</c> (optional leading <c>#</c>, surrounding
    /// whitespace ignored, case-insensitive). Missing alpha parses as opaque.
    /// </summary>
    public static bool TryParseHex(ReadOnlySpan<byte> utf8, out RgbaColor color)
    {
        color = default;
        int start = 0;
        int end = utf8.Length;
        while (start < end && IsSpace(utf8[start]))
        {
            start++;
        }

        while (end > start && IsSpace(utf8[end - 1]))
        {
            end--;
        }

        if (start < end && utf8[start] == (byte)'#')
        {
            start++;
        }

        ReadOnlySpan<byte> digits = utf8[start..end];
        Span<int> nibbles = stackalloc int[8];
        if (digits.Length is not (3 or 4 or 6 or 8))
        {
            return false;
        }

        for (int i = 0; i < digits.Length; i++)
        {
            int n = HexValue(digits[i]);
            if (n < 0)
            {
                return false;
            }

            nibbles[i] = n;
        }

        if (digits.Length <= 4)
        {
            byte a = digits.Length == 4 ? (byte)(nibbles[3] * 17) : (byte)255;
            color = new RgbaColor((byte)(nibbles[0] * 17), (byte)(nibbles[1] * 17), (byte)(nibbles[2] * 17), a);
            return true;
        }

        byte alpha = digits.Length == 8 ? (byte)((nibbles[6] << 4) | nibbles[7]) : (byte)255;
        color = new RgbaColor(
            (byte)((nibbles[0] << 4) | nibbles[1]),
            (byte)((nibbles[2] << 4) | nibbles[3]),
            (byte)((nibbles[4] << 4) | nibbles[5]),
            alpha);
        return true;
    }

    /// <summary>UTF-16 overload of <see cref="TryParseHex(ReadOnlySpan{byte}, out RgbaColor)"/>.</summary>
    public static bool TryParseHex(ReadOnlySpan<char> text, out RgbaColor color)
    {
        color = default;
        if (text.Length > 32)
        {
            return false;
        }

        Span<byte> utf8 = stackalloc byte[32];
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c > 0x7F)
            {
                return false;
            }

            utf8[i] = (byte)c;
        }

        return TryParseHex(utf8[..text.Length], out color);
    }

    private static byte ToByte(float unit) => (byte)MathF.Round(Math.Clamp(unit, 0f, 1f) * 255f);

    private static void WriteByte(Span<byte> dest, byte value)
    {
        dest[0] = HexDigits[value >> 4];
        dest[1] = HexDigits[value & 0xF];
    }

    private static bool IsSpace(byte c) => c is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';

    private static int HexValue(byte c) => c switch
    {
        >= (byte)'0' and <= (byte)'9' => c - '0',
        >= (byte)'a' and <= (byte)'f' => c - 'a' + 10,
        >= (byte)'A' and <= (byte)'F' => c - 'A' + 10,
        _ => -1,
    };
}
