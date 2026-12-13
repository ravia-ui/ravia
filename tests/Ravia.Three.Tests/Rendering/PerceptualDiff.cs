using Ravia.Testing;

namespace Ravia.Three.Tests.Rendering;

/// <summary>Result of a <see cref="PerceptualDiff"/> comparison.</summary>
/// <param name="MaxDeltaE">Largest per-pixel ΔE (100 × OKLab distance).</param>
/// <param name="MeanDeltaE">Mean per-pixel ΔE.</param>
/// <param name="FailingRatio">Fraction of pixels whose ΔE exceeds the threshold.</param>
/// <param name="P99DeltaE">99th percentile ΔE.</param>
internal readonly record struct DiffResult(double MaxDeltaE, double MeanDeltaE, double FailingRatio, double P99DeltaE)
{
    public override string ToString() =>
        $"maxΔE {MaxDeltaE:F2}, meanΔE {MeanDeltaE:F3}, p99ΔE {P99DeltaE:F2}, failing {FailingRatio * 100:F3} %";
}

/// <summary>
/// Perceptual image comparison for the r186 goldens (plan F1b B12): ΔE = 100 × Euclidean OKLab distance between
/// sRGB pixels (ΔE ≈ 1–2 is a just-noticeable difference). Goldens hold straight RGBA (<c>getImageData</c>) and are
/// composited over the background the Ravia readback composites the premultiplied viewport onto.
/// </summary>
internal static class PerceptualDiff
{
    /// <summary>Global ceiling on any per-golden ΔE threshold.</summary>
    public const double DeltaECeiling = 6;

    /// <summary>Global ceiling on any per-golden failing-pixel ratio.</summary>
    public const double FailingRatioCeiling = 0.01;

    /// <summary>
    /// Compares <paramref name="actual"/> (opaque RGBA readback) with <paramref name="golden"/> (straight RGBA)
    /// composited over <paramref name="background"/>; a pixel fails when its ΔE exceeds <paramref name="threshold"/>.
    /// </summary>
    public static DiffResult Compare(RgbaImage golden, ReadOnlySpan<byte> actual, (byte R, byte G, byte B) background, double threshold)
    {
        int count = golden.Width * golden.Height;
        if (actual.Length != count * 4)
        {
            throw new ArgumentException("Image sizes differ.", nameof(actual));
        }

        byte[] g = golden.Pixels;
        double max = 0;
        double sum = 0;
        int failing = 0;
        var values = new double[count];
        for (int i = 0; i < count; i++)
        {
            int o = i * 4;
            double a = g[o + 3] / 255.0;
            double gr = (g[o] * a) + (background.R * (1 - a));
            double gg = (g[o + 1] * a) + (background.G * (1 - a));
            double gb = (g[o + 2] * a) + (background.B * (1 - a));
            double de = DeltaE(gr, gg, gb, actual[o], actual[o + 1], actual[o + 2]);
            values[i] = de;
            sum += de;
            max = global::System.Math.Max(max, de);
            if (de > threshold)
            {
                failing++;
            }
        }

        Array.Sort(values);
        return new DiffResult(max, sum / count, (double)failing / count, values[(int)(count * 0.99)]);
    }

    /// <summary>ΔE between two sRGB colours given as 0..255 components.</summary>
    public static double DeltaE(double r1, double g1, double b1, double r2, double g2, double b2)
    {
        (double l1, double a1, double c1) = OkLab(r1, g1, b1);
        (double l2, double a2, double c2) = OkLab(r2, g2, b2);
        double dl = l1 - l2;
        double da = a1 - a2;
        double db = c1 - c2;
        return 100 * global::System.Math.Sqrt((dl * dl) + (da * da) + (db * db));
    }

    private static (double L, double A, double B) OkLab(double r, double g, double b)
    {
        double lr = Linear(r / 255.0);
        double lg = Linear(g / 255.0);
        double lb = Linear(b / 255.0);
        double l = global::System.Math.Cbrt((0.4122214708 * lr) + (0.5363325363 * lg) + (0.0514459929 * lb));
        double m = global::System.Math.Cbrt((0.2119034982 * lr) + (0.6806995451 * lg) + (0.1073969566 * lb));
        double s = global::System.Math.Cbrt((0.0883024619 * lr) + (0.2817188376 * lg) + (0.6299787005 * lb));
        return (
            (0.2104542553 * l) + (0.7936177850 * m) - (0.0040720468 * s),
            (1.9779984951 * l) - (2.4285922050 * m) + (0.4505937099 * s),
            (0.0259040371 * l) + (0.7827717662 * m) - (0.8086757660 * s));
    }

    private static double Linear(double c) => c <= 0.04045 ? c / 12.92 : global::System.Math.Pow((c + 0.055) / 1.055, 2.4);
}
