// Ported from three.js r186 (src/math/Color.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Not ported: isColor, toJSON (use GetHex), fromBufferAttribute (arrives with BufferAttribute). three.js
// set(r, g, b) with three numbers maps to Set(float, float, float); set(value) is split into typed overloads.
// HSL math runs in double precision (like JavaScript) before storing floats.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Ravia.Three;

/// <summary>An HSL triple with all components in [0, 1] (the three.js <c>{ h, s, l }</c> target object).</summary>
public struct HSL : IEquatable<HSL>
{
    /// <summary>Hue in [0, 1].</summary>
    public float H;

    /// <summary>Saturation in [0, 1].</summary>
    public float S;

    /// <summary>Lightness in [0, 1].</summary>
    public float L;

    /// <summary>Constructs an HSL triple.</summary>
    public HSL(float h, float s, float l)
    {
        H = h;
        S = s;
        L = l;
    }

    /// <inheritdoc />
    public readonly bool Equals(HSL other) => other.H == H && other.S == S && other.L == L;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is HSL other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(H, S, L);
}

/// <summary>
/// A color (three.js <c>Color</c>) stored as linear-sRGB (the working color space) float components. A mutable
/// struct whose in-place methods return <c>ref this</c>. <c>new Color()</c> is white; <c>default(Color)</c> is black.
/// Converts implicitly from <c>0xRRGGBB</c> hex integers and CSS strings (<c>"hotpink"</c>, <c>"#ff0000"</c>,
/// <c>"rgb(255, 0, 0)"</c>, <c>"hsl(0, 100%, 50%)"</c>), which are interpreted as sRGB like three.js.
/// </summary>
public partial struct Color : IEquatable<Color>
{
    /// <summary>Red channel value between 0 and 1 (working color space).</summary>
    public float R;

    /// <summary>Green channel value between 0 and 1 (working color space).</summary>
    public float G;

    /// <summary>Blue channel value between 0 and 1 (working color space).</summary>
    public float B;

    /// <summary>Constructs white (1, 1, 1).</summary>
    public Color()
    {
        R = 1;
        G = 1;
        B = 1;
    }

    /// <summary>Constructs a color from a <c>0xRRGGBB</c> sRGB hex value.</summary>
    public Color(int hex)
        : this() => SetHex(hex);

    /// <summary>Constructs a color from a <c>0xRRGGBB</c> sRGB hex value.</summary>
    public Color(uint hex)
        : this() => SetHex(hex);

    /// <summary>Constructs a color from RGB components in the working color space.</summary>
    public Color(float r, float g, float b)
    {
        R = r;
        G = g;
        B = b;
    }

    /// <summary>
    /// Constructs a color from a CSS-style string (see <see cref="SetStyle(ReadOnlySpan{char}, ColorSpace)"/>).
    /// A <see langword="null"/> string yields white.
    /// </summary>
    public Color(string? style)
        : this()
    {
        if (style is null)
        {
            Debug.WriteLine("THREE.Color: null style string; using white.");
            return;
        }

        SetStyle(style.AsSpan());
    }

    /// <summary>Converts a <c>0xRRGGBB</c> sRGB hex value to a color.</summary>
    public static implicit operator Color(int hex) => new(hex);

    /// <summary>Converts a CSS-style string to a color (<see langword="null"/> yields white).</summary>
    public static implicit operator Color(string? style) => new(style);

    /// <summary>Copies the given color (three.js <c>set(color)</c>).</summary>
    [UnscopedRef]
    public ref Color Set(in Color color) => ref Copy(color);

    /// <summary>Sets this color from a <c>0xRRGGBB</c> sRGB hex value (three.js <c>set(hex)</c>).</summary>
    [UnscopedRef]
    public ref Color Set(int hex) => ref SetHex(hex);

    /// <summary>Sets this color from a CSS-style string (three.js <c>set(style)</c>).</summary>
    [UnscopedRef]
    public ref Color Set(string? style)
    {
        if (style is null)
        {
            Debug.WriteLine("THREE.Color: null style string ignored.");
            return ref this;
        }

        return ref SetStyle(style.AsSpan());
    }

    /// <summary>Sets the RGB components in the working color space (three.js <c>set(r, g, b)</c>).</summary>
    [UnscopedRef]
    public ref Color Set(float r, float g, float b) => ref SetRGB(r, g, b);

    /// <summary>Sets all three color components to the given value.</summary>
    [UnscopedRef]
    public ref Color SetScalar(float scalar)
    {
        R = scalar;
        G = scalar;
        B = scalar;
        return ref this;
    }

    /// <summary>Sets this color from a <c>0xRRGGBB</c> hex value interpreted in <paramref name="colorSpace"/>.</summary>
    [UnscopedRef]
    public ref Color SetHex(int hex, ColorSpace colorSpace = ColorSpace.SRGB)
    {
        R = ((hex >> 16) & 255) / 255f;
        G = ((hex >> 8) & 255) / 255f;
        B = (hex & 255) / 255f;
        ColorManagement.ColorSpaceToWorking(ref this, colorSpace);
        return ref this;
    }

    /// <summary>Sets this color from a <c>0xRRGGBB</c> hex value interpreted in <paramref name="colorSpace"/>.</summary>
    [UnscopedRef]
    public ref Color SetHex(uint hex, ColorSpace colorSpace = ColorSpace.SRGB) => ref SetHex(unchecked((int)hex), colorSpace);

    /// <summary>Sets the RGB components, given in the working color space.</summary>
    [UnscopedRef]
    public ref Color SetRGB(float r, float g, float b)
    {
        R = r;
        G = g;
        B = b;
        return ref this;
    }

    /// <summary>Sets the RGB components, given in <paramref name="colorSpace"/>.</summary>
    [UnscopedRef]
    public ref Color SetRGB(float r, float g, float b, ColorSpace colorSpace)
    {
        R = r;
        G = g;
        B = b;
        ColorManagement.ColorSpaceToWorking(ref this, colorSpace);
        return ref this;
    }

    /// <summary>Sets this color from HSL values in [0, 1], given in the working color space.</summary>
    [UnscopedRef]
    public ref Color SetHSL(float h, float s, float l) => ref SetHSL(h, s, l, ColorManagement.WorkingColorSpace);

    /// <summary>Sets this color from HSL values in [0, 1], given in <paramref name="colorSpace"/>.</summary>
    [UnscopedRef]
    public ref Color SetHSL(float h, float s, float l, ColorSpace colorSpace) =>
        ref SetHSLCore(h, s, l, colorSpace);

    /// <summary>Copies the given color into this instance.</summary>
    [UnscopedRef]
    public ref Color Copy(in Color color)
    {
        R = color.R;
        G = color.G;
        B = color.B;
        return ref this;
    }

    /// <summary>Returns a copy of this color.</summary>
    public readonly Color Clone() => this;

    /// <summary>Copies the given color, converting it from sRGB to linear.</summary>
    [UnscopedRef]
    public ref Color CopySRGBToLinear(in Color color)
    {
        R = ColorManagement.SRGBToLinear(color.R);
        G = ColorManagement.SRGBToLinear(color.G);
        B = ColorManagement.SRGBToLinear(color.B);
        return ref this;
    }

    /// <summary>Copies the given color, converting it from linear to sRGB.</summary>
    [UnscopedRef]
    public ref Color CopyLinearToSRGB(in Color color)
    {
        R = ColorManagement.LinearToSRGB(color.R);
        G = ColorManagement.LinearToSRGB(color.G);
        B = ColorManagement.LinearToSRGB(color.B);
        return ref this;
    }

    /// <summary>Converts this color from sRGB to linear.</summary>
    [UnscopedRef]
    public ref Color ConvertSRGBToLinear() => ref CopySRGBToLinear(this);

    /// <summary>Converts this color from linear to sRGB.</summary>
    [UnscopedRef]
    public ref Color ConvertLinearToSRGB() => ref CopyLinearToSRGB(this);

    /// <summary>Returns the hexadecimal value (<c>0xRRGGBB</c>) of this color in <paramref name="colorSpace"/>.</summary>
    public readonly int GetHex(ColorSpace colorSpace = ColorSpace.SRGB)
    {
        Color c = this;
        ColorManagement.WorkingToColorSpace(ref c, colorSpace);
        return (RoundJs(MathUtils.Clamp(c.R * 255, 0, 255)) * 65536)
            + (RoundJs(MathUtils.Clamp(c.G * 255, 0, 255)) * 256)
            + RoundJs(MathUtils.Clamp(c.B * 255, 0, 255));
    }

    /// <summary>
    /// Writes the six lower-case hex digits of this color (e.g. <c>ff0000</c>) into <paramref name="destination"/>
    /// and returns the written slice. Allocation-free.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is shorter than six characters.</exception>
    public readonly Span<char> GetHexString(Span<char> destination, ColorSpace colorSpace = ColorSpace.SRGB)
    {
        if (destination.Length < 6)
        {
            throw new ArgumentException("THREE.Color: destination must hold 6 characters.", nameof(destination));
        }

        int hex = GetHex(colorSpace);
        for (int i = 5; i >= 0; i--)
        {
            int nibble = hex & 0xF;
            destination[i] = (char)(nibble < 10 ? '0' + nibble : 'a' + nibble - 10);
            hex >>= 4;
        }

        return destination[..6];
    }

    /// <summary>
    /// Returns the six lower-case hex digits of this color (e.g. <c>ff0000</c>). Allocates a string; setup-time
    /// convenience — use <see cref="GetHexString(Span{char}, ColorSpace)"/> on hot paths.
    /// </summary>
    public readonly string GetHexString(ColorSpace colorSpace = ColorSpace.SRGB)
    {
        Span<char> buffer = stackalloc char[6];
        return new string(GetHexString(buffer, colorSpace));
    }

    /// <summary>Writes the HSL representation of this color (in the working color space) into <paramref name="target"/>.</summary>
    public readonly ref HSL GetHSL(ref HSL target) => ref GetHSL(ref target, ColorManagement.WorkingColorSpace);

    /// <summary>Writes the HSL representation of this color in <paramref name="colorSpace"/> into <paramref name="target"/>.</summary>
    public readonly ref HSL GetHSL(ref HSL target, ColorSpace colorSpace)
    {
        Color c = this;
        ColorManagement.WorkingToColorSpace(ref c, colorSpace);
        double r = c.R, g = c.G, b = c.B;
        double max = System.Math.Max(r, System.Math.Max(g, b));
        double min = System.Math.Min(r, System.Math.Min(g, b));
        double hue, saturation;
        double lightness = (min + max) / 2.0;

        if (min == max)
        {
            hue = 0;
            saturation = 0;
        }
        else
        {
            double delta = max - min;
            saturation = lightness <= 0.5 ? delta / (max + min) : delta / (2 - max - min);
            if (max == r)
            {
                hue = ((g - b) / delta) + (g < b ? 6 : 0);
            }
            else if (max == g)
            {
                hue = ((b - r) / delta) + 2;
            }
            else
            {
                hue = ((r - g) / delta) + 4;
            }

            hue /= 6;
        }

        target.H = (float)hue;
        target.S = (float)saturation;
        target.L = (float)lightness;
        return ref target;
    }

    /// <summary>Writes the RGB values of this color in the working color space into <paramref name="target"/>.</summary>
    public readonly ref Color GetRGB(ref Color target) => ref GetRGB(ref target, ColorManagement.WorkingColorSpace);

    /// <summary>Writes the RGB values of this color in <paramref name="colorSpace"/> into <paramref name="target"/>.</summary>
    public readonly ref Color GetRGB(ref Color target, ColorSpace colorSpace)
    {
        Color c = this;
        ColorManagement.WorkingToColorSpace(ref c, colorSpace);
        target.R = c.R;
        target.G = c.G;
        target.B = c.B;
        return ref target;
    }

    /// <summary>
    /// Returns the CSS style string of this color (<c>rgb(255,0,0)</c> for sRGB, CSS Color 4 <c>color(...)</c>
    /// otherwise). Allocates a string; setup-time only.
    /// </summary>
    public readonly string GetStyle(ColorSpace colorSpace = ColorSpace.SRGB)
    {
        Color c = this;
        ColorManagement.WorkingToColorSpace(ref c, colorSpace);
        if (colorSpace != ColorSpace.SRGB)
        {
            string name = colorSpace == ColorSpace.LinearSRGB ? "srgb-linear" : string.Empty;
            return string.Create(CultureInfo.InvariantCulture, $"color({name} {c.R:F3} {c.G:F3} {c.B:F3})");
        }

        return string.Create(CultureInfo.InvariantCulture, $"rgb({RoundJs(c.R * 255)},{RoundJs(c.G * 255)},{RoundJs(c.B * 255)})");
    }

    /// <summary>Adds the given HSL values to this color's HSL values.</summary>
    [UnscopedRef]
    public ref Color OffsetHSL(float h, float s, float l)
    {
        HSL hsl = default;
        GetHSL(ref hsl);
        return ref SetHSL(hsl.H + h, hsl.S + s, hsl.L + l);
    }

    /// <summary>Adds the RGB values of the given color to this color.</summary>
    [UnscopedRef]
    public ref Color Add(in Color color)
    {
        R += color.R;
        G += color.G;
        B += color.B;
        return ref this;
    }

    /// <summary>Sets this color to the sum of the given colors.</summary>
    [UnscopedRef]
    public ref Color AddColors(in Color color1, in Color color2)
    {
        R = color1.R + color2.R;
        G = color1.G + color2.G;
        B = color1.B + color2.B;
        return ref this;
    }

    /// <summary>Adds the given scalar to all RGB components.</summary>
    [UnscopedRef]
    public ref Color AddScalar(float s)
    {
        R += s;
        G += s;
        B += s;
        return ref this;
    }

    /// <summary>Subtracts the given color, clamping each component at 0.</summary>
    [UnscopedRef]
    public ref Color Sub(in Color color)
    {
        R = MathF.Max(0, R - color.R);
        G = MathF.Max(0, G - color.G);
        B = MathF.Max(0, B - color.B);
        return ref this;
    }

    /// <summary>Multiplies this color component-wise by the given color.</summary>
    [UnscopedRef]
    public ref Color Multiply(in Color color)
    {
        R *= color.R;
        G *= color.G;
        B *= color.B;
        return ref this;
    }

    /// <summary>Multiplies all RGB components by the given scalar.</summary>
    [UnscopedRef]
    public ref Color MultiplyScalar(float s)
    {
        R *= s;
        G *= s;
        B *= s;
        return ref this;
    }

    /// <summary>Linearly interpolates this color toward the given color by <paramref name="alpha"/>.</summary>
    [UnscopedRef]
    public ref Color Lerp(in Color color, float alpha)
    {
        R += (color.R - R) * alpha;
        G += (color.G - G) * alpha;
        B += (color.B - B) * alpha;
        return ref this;
    }

    /// <summary>Sets this color to the linear interpolation of the given colors.</summary>
    [UnscopedRef]
    public ref Color LerpColors(in Color color1, in Color color2, float alpha)
    {
        R = color1.R + ((color2.R - color1.R) * alpha);
        G = color1.G + ((color2.G - color1.G) * alpha);
        B = color1.B + ((color2.B - color1.B) * alpha);
        return ref this;
    }

    /// <summary>Linearly interpolates this color toward the given color in HSL space.</summary>
    [UnscopedRef]
    public ref Color LerpHSL(in Color color, float alpha)
    {
        HSL a = default;
        HSL b = default;
        GetHSL(ref a);
        color.GetHSL(ref b);
        float h = MathUtils.Lerp(a.H, b.H, alpha);
        float s = MathUtils.Lerp(a.S, b.S, alpha);
        float l = MathUtils.Lerp(a.L, b.L, alpha);
        SetHSL(h, s, l);
        return ref this;
    }

    /// <summary>Sets the RGB components from the x, y and z components of the given vector.</summary>
    [UnscopedRef]
    public ref Color SetFromVector3(in Vector3 v)
    {
        R = v.X;
        G = v.Y;
        B = v.Z;
        return ref this;
    }

    /// <summary>Transforms this color with the given 3x3 matrix.</summary>
    [UnscopedRef]
    public ref Color ApplyMatrix3(in Matrix3 m)
    {
        float r = R, g = G, b = B;
        ReadOnlySpan<float> e = m.Elements;
        R = (e[0] * r) + (e[3] * g) + (e[6] * b);
        G = (e[1] * r) + (e[4] * g) + (e[7] * b);
        B = (e[2] * r) + (e[5] * g) + (e[8] * b);
        return ref this;
    }

    /// <inheritdoc />
    public readonly bool Equals(Color other) => other.R == R && other.G == G && other.B == B;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Color other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(R, G, B);

    /// <summary>Sets the RGB components from <paramref name="array"/> starting at <paramref name="offset"/>.</summary>
    [UnscopedRef]
    public ref Color FromArray(ReadOnlySpan<float> array, int offset = 0)
    {
        R = array[offset];
        G = array[offset + 1];
        B = array[offset + 2];
        return ref this;
    }

    /// <summary>Writes the RGB components into <paramref name="array"/> starting at <paramref name="offset"/>.</summary>
    public readonly Span<float> ToArray(Span<float> array, int offset = 0)
    {
        array[offset] = R;
        array[offset + 1] = G;
        array[offset + 2] = B;
        return array;
    }

    /// <summary>Returns the RGB components as a new array. Allocates; setup-time.</summary>
    public readonly float[] ToArray() => [R, G, B];

    /// <summary>Deconstructs into the RGB components (three.js iterator).</summary>
    public readonly void Deconstruct(out float r, out float g, out float b)
    {
        r = R;
        g = G;
        b = B;
    }

    /// <inheritdoc />
    public override readonly string ToString() => $"Color({R}, {G}, {B})";

    // JavaScript Math.round: rounds half up (toward +Infinity).
    private static int RoundJs(float value) => (int)MathF.Floor(value + 0.5f);

    private static double Hue2Rgb(double p, double q, double t)
    {
        if (t < 0)
        {
            t += 1;
        }

        if (t > 1)
        {
            t -= 1;
        }

        if (t < 1.0 / 6)
        {
            return p + ((q - p) * 6 * t);
        }

        if (t < 1.0 / 2)
        {
            return q;
        }

        if (t < 2.0 / 3)
        {
            return p + ((q - p) * 6 * ((2.0 / 3) - t));
        }

        return p;
    }

    [UnscopedRef]
    private ref Color SetHSLCore(double h, double s, double l, ColorSpace colorSpace)
    {
        // h, s, l ranges are in 0.0 - 1.0
        h = ((h % 1) + 1) % 1;
        s = System.Math.Max(0, System.Math.Min(1, s));
        l = System.Math.Max(0, System.Math.Min(1, l));

        if (s == 0)
        {
            R = G = B = (float)l;
        }
        else
        {
            double p = l <= 0.5 ? l * (1 + s) : l + s - (l * s);
            double q = (2 * l) - p;
            R = (float)Hue2Rgb(q, p, h + (1.0 / 3));
            G = (float)Hue2Rgb(q, p, h);
            B = (float)Hue2Rgb(q, p, h - (1.0 / 3));
        }

        ColorManagement.ColorSpaceToWorking(ref this, colorSpace);
        return ref this;
    }
}
