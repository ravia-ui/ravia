using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Loop repetition strategy for continuous animations in <see cref="AnimationPool"/>.
/// </summary>
public enum LoopMode : byte
{
    /// <summary>Play once from start to end and stop.</summary>
    Once = 0,

    /// <summary>Repeat continuously from start to end (<c>0 → 1, 0 → 1, ...</c>).</summary>
    Repeat = 1,

    /// <summary>Alternate forward and backward continuously (<c>0 → 1 → 0 → ...</c>).</summary>
    PingPong = 2,
}

/// <summary>
/// Blittable CSS cubic-Bézier timing curve (<c>16</c> bytes, align <c>4</c>) evaluated with
/// zero GC allocation via deterministic Newton-Raphson iteration with bisection fallback.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct EasingCurve : IEquatable<EasingCurve>
{
    /// <summary>Constant-speed linear curve (<c>cubic-bezier(0, 0, 1, 1)</c>).</summary>
    public static EasingCurve Linear => new(0f, 0f, 1f, 1f);

    /// <summary>Standard CSS <c>ease</c> curve (<c>cubic-bezier(0.25, 0.1, 0.25, 1.0)</c>).</summary>
    public static EasingCurve Ease => new(0.25f, 0.1f, 0.25f, 1f);

    /// <summary>Tailwind <c>ease-in</c> curve (<c>cubic-bezier(0.4, 0, 1, 1)</c>).</summary>
    public static EasingCurve EaseIn => new(0.4f, 0f, 1f, 1f);

    /// <summary>Tailwind <c>ease-out</c> curve (<c>cubic-bezier(0, 0, 0.2, 1)</c>).</summary>
    public static EasingCurve EaseOut => new(0f, 0f, 0.2f, 1f);

    /// <summary>Tailwind default <c>ease-in-out</c> curve (<c>cubic-bezier(0.4, 0, 0.2, 1)</c>).</summary>
    public static EasingCurve EaseInOut => new(0.4f, 0f, 0.2f, 1f);

    /// <summary>First control point X coordinate in <c>[0, 1]</c>.</summary>
    public readonly float X1;

    /// <summary>First control point Y coordinate.</summary>
    public readonly float Y1;

    /// <summary>Second control point X coordinate in <c>[0, 1]</c>.</summary>
    public readonly float X2;

    /// <summary>Second control point Y coordinate.</summary>
    public readonly float Y2;

    /// <summary>Creates a cubic-Bézier timing curve with control points (<paramref name="x1"/>, <paramref name="y1"/>) and (<paramref name="x2"/>, <paramref name="y2"/>).</summary>
    public EasingCurve(float x1, float y1, float x2, float y2)
    {
        X1 = float.IsFinite(x1) ? Math.Clamp(x1, 0f, 1f) : 0f;
        Y1 = float.IsFinite(y1) ? y1 : 0f;
        X2 = float.IsFinite(x2) ? Math.Clamp(x2, 0f, 1f) : 1f;
        Y2 = float.IsFinite(y2) ? y2 : 1f;
    }

    /// <summary>True when this curve is the identity linear ramp (<c>x1 == y1 &amp;&amp; x2 == y2</c>, excluding <c>default</c>).</summary>
    public bool IsLinear =>
        !(X1 == 0f && Y1 == 0f && X2 == 0f && Y2 == 0f) &&
        MathF.Abs(X1 - Y1) <= 1e-6f &&
        MathF.Abs(X2 - Y2) <= 1e-6f;

    /// <summary>
    /// Evaluates the eased output progress for normalized time <paramref name="t"/> in <c>[0, 1]</c> (0 B GC).
    /// </summary>
    public float Evaluate(float t)
    {
        if (!float.IsFinite(t) || t <= 0f)
        {
            return 0f;
        }

        if (t >= 1f)
        {
            return 1f;
        }

        // Handle default(EasingCurve) (0, 0, 0, 0) safely as EaseInOut.
        if (X1 == 0f && Y1 == 0f && X2 == 0f && Y2 == 0f)
        {
            return EaseInOut.Evaluate(t);
        }

        if (IsLinear)
        {
            return t;
        }

        double x1 = X1;
        double y1 = Y1;
        double x2 = X2;
        double y2 = Y2;

        // Solve B_x(u) = t using Newton-Raphson with bounded bisection fallback.
        double lo = 0.0;
        double hi = 1.0;
        double u = t;

        for (int i = 0; i < 8; i++)
        {
            double x = SampleCurve(u, x1, x2) - t;
            if (Math.Abs(x) < 1e-6)
            {
                break;
            }

            if (x < 0.0)
            {
                lo = u;
            }
            else
            {
                hi = u;
            }

            double dx = SampleCurveDerivative(u, x1, x2);
            if (Math.Abs(dx) > 1e-6)
            {
                double next = u - (x / dx);
                if (next > lo && next < hi)
                {
                    u = next;
                    continue;
                }
            }

            u = 0.5 * (lo + hi);
        }

        return (float)SampleCurve(u, y1, y2);
    }

    private static double SampleCurve(double u, double p1, double p2)
    {
        // ((1 - 3*p2 + 3*p1)*u + (3*p2 - 6*p1))*u + 3*p1)*u
        double a = 1.0 - (3.0 * p2) + (3.0 * p1);
        double b = (3.0 * p2) - (6.0 * p1);
        double c = 3.0 * p1;
        return ((((a * u) + b) * u) + c) * u;
    }

    private static double SampleCurveDerivative(double u, double p1, double p2)
    {
        double a = 1.0 - (3.0 * p2) + (3.0 * p1);
        double b = (3.0 * p2) - (6.0 * p1);
        double c = 3.0 * p1;
        return (((3.0 * a * u) + (2.0 * b)) * u) + c;
    }

    /// <inheritdoc />
    public bool Equals(EasingCurve other) =>
        BitConverter.SingleToInt32Bits(X1) == BitConverter.SingleToInt32Bits(other.X1) &&
        BitConverter.SingleToInt32Bits(Y1) == BitConverter.SingleToInt32Bits(other.Y1) &&
        BitConverter.SingleToInt32Bits(X2) == BitConverter.SingleToInt32Bits(other.X2) &&
        BitConverter.SingleToInt32Bits(Y2) == BitConverter.SingleToInt32Bits(other.Y2);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is EasingCurve other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        BitConverter.SingleToInt32Bits(X1),
        BitConverter.SingleToInt32Bits(Y1),
        BitConverter.SingleToInt32Bits(X2),
        BitConverter.SingleToInt32Bits(Y2));

    /// <summary>Equality operator.</summary>
    public static bool operator ==(EasingCurve left, EasingCurve right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(EasingCurve left, EasingCurve right) => !left.Equals(right);
}
