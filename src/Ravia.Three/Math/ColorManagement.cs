// Ported from three.js r186 (src/math/ColorManagement.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia supports exactly the two color spaces three.js defines by default (sRGB and linear-sRGB, both with Rec. 709
// primaries and a D65 white point), so the `spaces` registry and `define()` are not ported and conversions between
// them reduce to the sRGB transfer function. getToneMappingMode/_getMatrix/_getDrawingBufferColorSpace/
// _getUnpackColorSpace are renderer internals and arrive with the renderer.

namespace Ravia.Three;

/// <summary>Color space transfer functions (three.js <c>LinearTransfer</c>/<c>SRGBTransfer</c>).</summary>
public enum ColorSpaceTransfer
{
    /// <summary>Linear transfer (three.js <c>LinearTransfer = 'linear'</c>).</summary>
    Linear = 0,

    /// <summary>sRGB transfer (three.js <c>SRGBTransfer = 'srgb'</c>).</summary>
    SRGB = 1,
}

/// <summary>
/// Global color management settings and conversions (three.js <c>ColorManagement</c>). Like three.js the state is
/// process-wide.
/// </summary>
public static class ColorManagement
{
    private static readonly float[] Rec709Primaries = [0.640f, 0.330f, 0.300f, 0.600f, 0.150f, 0.060f];
    private static readonly float[] Rec709LuminanceCoefficients = [0.2126f, 0.7152f, 0.0722f];
    private static readonly float[] D65 = [0.3127f, 0.3290f];

    /// <summary>Whether color management is enabled (three.js default <c>true</c>).</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>The working color space (three.js default <see cref="ColorSpace.LinearSRGB"/>).</summary>
    public static ColorSpace WorkingColorSpace { get; set; } = ColorSpace.LinearSRGB;

    /// <summary>Converts the given color from the source color space to the target color space.</summary>
    public static ref Color Convert(ref Color color, ColorSpace sourceColorSpace, ColorSpace targetColorSpace)
    {
        if (!Enabled || sourceColorSpace == targetColorSpace
            || sourceColorSpace == ColorSpace.NoColorSpace || targetColorSpace == ColorSpace.NoColorSpace)
        {
            return ref color;
        }

        if (GetTransfer(sourceColorSpace) == ColorSpaceTransfer.SRGB)
        {
            color.R = SRGBToLinear(color.R);
            color.G = SRGBToLinear(color.G);
            color.B = SRGBToLinear(color.B);
        }

        // Both supported color spaces share the Rec. 709 primaries, so no XYZ round trip is needed.
        if (GetTransfer(targetColorSpace) == ColorSpaceTransfer.SRGB)
        {
            color.R = LinearToSRGB(color.R);
            color.G = LinearToSRGB(color.G);
            color.B = LinearToSRGB(color.B);
        }

        return ref color;
    }

    /// <summary>Converts the given color from the working color space to the target color space.</summary>
    public static ref Color WorkingToColorSpace(ref Color color, ColorSpace targetColorSpace) =>
        ref Convert(ref color, WorkingColorSpace, targetColorSpace);

    /// <summary>Converts the given color from the source color space to the working color space.</summary>
    public static ref Color ColorSpaceToWorking(ref Color color, ColorSpace sourceColorSpace) =>
        ref Convert(ref color, sourceColorSpace, WorkingColorSpace);

    /// <summary>Converts from the working color space (three.js deprecated name of <see cref="WorkingToColorSpace"/>).</summary>
    public static ref Color FromWorkingColorSpace(ref Color color, ColorSpace targetColorSpace) =>
        ref WorkingToColorSpace(ref color, targetColorSpace);

    /// <summary>Converts to the working color space (three.js deprecated name of <see cref="ColorSpaceToWorking"/>).</summary>
    public static ref Color ToWorkingColorSpace(ref Color color, ColorSpace sourceColorSpace) =>
        ref ColorSpaceToWorking(ref color, sourceColorSpace);

    /// <summary>
    /// Returns the chromaticity coordinates <c>[rx, ry, gx, gy, bx, by]</c> of the color space's primaries (Rec. 709
    /// for both supported color spaces).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The color space is <see cref="ColorSpace.NoColorSpace"/> or unknown.</exception>
    public static ReadOnlySpan<float> GetPrimaries(ColorSpace colorSpace)
    {
        ThrowIfUnsupported(colorSpace);
        return Rec709Primaries;
    }

    /// <summary>Returns the reference white point <c>[x, y]</c> of the color space (D65).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The color space is <see cref="ColorSpace.NoColorSpace"/> or unknown.</exception>
    public static ReadOnlySpan<float> GetWhitePoint(ColorSpace colorSpace)
    {
        ThrowIfUnsupported(colorSpace);
        return D65;
    }

    /// <summary>Returns the transfer function of the color space (<see cref="ColorSpace.NoColorSpace"/> is linear).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The color space is unknown.</exception>
    public static ColorSpaceTransfer GetTransfer(ColorSpace colorSpace) => colorSpace switch
    {
        ColorSpace.NoColorSpace => ColorSpaceTransfer.Linear,
        ColorSpace.LinearSRGB => ColorSpaceTransfer.Linear,
        ColorSpace.SRGB => ColorSpaceTransfer.SRGB,
        _ => throw new ArgumentOutOfRangeException(nameof(colorSpace), colorSpace, "THREE.ColorManagement: unknown color space."),
    };

    /// <summary>Writes the RGB luminance coefficients of the working color space into <paramref name="target"/>.</summary>
    public static ref Vector3 GetLuminanceCoefficients(ref Vector3 target) =>
        ref GetLuminanceCoefficients(ref target, WorkingColorSpace);

    /// <summary>Writes the RGB luminance coefficients of the given color space into <paramref name="target"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The color space is <see cref="ColorSpace.NoColorSpace"/> or unknown.</exception>
    public static ref Vector3 GetLuminanceCoefficients(ref Vector3 target, ColorSpace colorSpace)
    {
        ThrowIfUnsupported(colorSpace);
        return ref target.FromArray(Rec709LuminanceCoefficients);
    }

    /// <summary>Converts an sRGB-encoded component to linear (three.js <c>SRGBToLinear</c>).</summary>
    public static float SRGBToLinear(float c) =>
        c < 0.04045f ? c * 0.0773993808f : (float)System.Math.Pow((c * 0.9478672986) + 0.0521327014, 2.4);

    /// <summary>Converts a linear component to sRGB encoding (three.js <c>LinearToSRGB</c>).</summary>
    public static float LinearToSRGB(float c) =>
        c < 0.0031308f ? c * 12.92f : (float)((1.055 * System.Math.Pow(c, 0.41666)) - 0.055);

    private static void ThrowIfUnsupported(ColorSpace colorSpace)
    {
        if (colorSpace is not (ColorSpace.SRGB or ColorSpace.LinearSRGB))
        {
            throw new ArgumentOutOfRangeException(nameof(colorSpace), colorSpace, "THREE.ColorManagement: unsupported color space.");
        }
    }
}
