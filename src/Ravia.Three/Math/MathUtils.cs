// Ported from three.js r186 (src/math/MathUtils.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

namespace Ravia.Three;

/// <summary>A collection of math utility functions (three.js <c>MathUtils</c>), in <see cref="float"/> precision.</summary>
public static class MathUtils
{
    /// <summary>Multiply a value in degrees by this constant to convert it to radians.</summary>
    public const float DEG2RAD = MathF.PI / 180f;

    /// <summary>Multiply a value in radians by this constant to convert it to degrees.</summary>
    public const float RAD2DEG = 180f / MathF.PI;

    // Module-level PRNG state of three.js's seededRandom (Mulberry32). Not synchronized: like three.js, SeededRandom is
    // deterministic only when called from one thread.
    private static int s_seed = 1234567;

    /// <summary>
    /// Generates a random version-4 UUID string formatted like three.js (lowercase, 8-4-4-4-12).
    /// Allocates the string; setup-time only.
    /// </summary>
    public static string GenerateUUID() => Guid.NewGuid().ToString("D");

    /// <summary>Clamps <paramref name="value"/> to lie between <paramref name="min"/> and <paramref name="max"/>.</summary>
    public static float Clamp(float value, float min, float max) => MathF.Max(min, MathF.Min(max, value));

    /// <summary>Computes the Euclidean modulo of <paramref name="n"/> and <paramref name="m"/>: <c>((n % m) + m) % m</c>.</summary>
    public static float EuclideanModulo(float n, float m) => ((n % m) + m) % m;

    /// <summary>Performs a linear mapping of <paramref name="x"/> from range [a1, a2] to range [b1, b2].</summary>
    public static float MapLinear(float x, float a1, float a2, float b1, float b2) => b1 + ((x - a1) * (b2 - b1) / (a2 - a1));

    /// <summary>Returns the percentage in [0, 1] (inclusive) of <paramref name="value"/> between <paramref name="x"/> and <paramref name="y"/>.</summary>
    public static float InverseLerp(float x, float y, float value) => x != y ? (value - x) / (y - x) : 0f;

    /// <summary>Returns a value linearly interpolated from two known points based on the interval <paramref name="t"/>.</summary>
    public static float Lerp(float x, float y, float t) => ((1 - t) * x) + (t * y);

    /// <summary>Smoothly interpolates a number from <paramref name="x"/> towards <paramref name="y"/> in a spring-like manner (frame-rate independent).</summary>
    public static float Damp(float x, float y, float lambda, float dt) => Lerp(x, y, 1 - MathF.Exp(-lambda * dt));

    /// <summary>Returns a value that alternates between 0 and <paramref name="length"/>.</summary>
    public static float Pingpong(float x, float length = 1) => length - MathF.Abs(EuclideanModulo(x, length * 2) - length);

    /// <summary>Returns a value in [0, 1] that represents the percentage <paramref name="x"/> has moved between <paramref name="min"/> and <paramref name="max"/>, smoothed.</summary>
    public static float Smoothstep(float x, float min, float max)
    {
        if (x <= min)
        {
            return 0;
        }

        if (x >= max)
        {
            return 1;
        }

        x = (x - min) / (max - min);
        return x * x * (3 - (2 * x));
    }

    /// <summary>A variation of <see cref="Smoothstep"/> with zero first and second derivatives at the edges.</summary>
    public static float Smootherstep(float x, float min, float max)
    {
        if (x <= min)
        {
            return 0;
        }

        if (x >= max)
        {
            return 1;
        }

        x = (x - min) / (max - min);
        return x * x * x * ((x * ((x * 6) - 15)) + 10);
    }

    /// <summary>Returns a random integer in the interval [<paramref name="low"/>, <paramref name="high"/>].</summary>
    public static int RandInt(int low, int high) => (int)Random.Shared.NextInt64(low, (long)high + 1);

    /// <summary>Returns a random float in the interval [<paramref name="low"/>, <paramref name="high"/>).</summary>
    public static float RandFloat(float low, float high) => low + (Random.Shared.NextSingle() * (high - low));

    /// <summary>Returns a random float in the interval [-range/2, range/2].</summary>
    public static float RandFloatSpread(float range) => range * (0.5f - Random.Shared.NextSingle());

    /// <summary>Returns a deterministic pseudo-random float in [0, 1) (Mulberry32, three.js's algorithm and default seed).</summary>
    public static float SeededRandom() => (float)NextSeeded();

    /// <summary>Reseeds the generator with <paramref name="s"/> and returns a pseudo-random float in [0, 1).</summary>
    public static float SeededRandom(int s)
    {
        s_seed = s;
        return (float)NextSeeded();
    }

    /// <summary>Converts degrees to radians.</summary>
    public static float DegToRad(float degrees) => degrees * DEG2RAD;

    /// <summary>Converts radians to degrees.</summary>
    public static float RadToDeg(float radians) => radians * RAD2DEG;

    /// <summary>Returns <see langword="true"/> if <paramref name="value"/> is a positive integer power of two.</summary>
    public static bool IsPowerOfTwo(double value) =>
        value > 0 && double.IsInteger(value) && Math.Pow(2, JsRound(Math.Log2(value))) == value;

    /// <summary>Returns the smallest power of two greater than or equal to <paramref name="value"/>.</summary>
    public static double CeilPowerOfTwo(double value) => Math.Pow(2, Math.Ceiling(Math.Log(value) / Math.Log(2)));

    /// <summary>Returns the largest power of two less than or equal to <paramref name="value"/>.</summary>
    public static double FloorPowerOfTwo(double value) => Math.Pow(2, Math.Floor(Math.Log(value) / Math.Log(2)));

    /// <summary>
    /// Sets <paramref name="q"/> from the intrinsic proper Euler angles <paramref name="a"/>, <paramref name="b"/>,
    /// <paramref name="c"/> in the given <paramref name="order"/> (<c>"XYX"</c>, <c>"YZY"</c>, <c>"ZXZ"</c>,
    /// <c>"XZX"</c>, <c>"YXY"</c> or <c>"ZYZ"</c>). Unknown orders leave <paramref name="q"/> unchanged and log a warning.
    /// </summary>
    public static void SetQuaternionFromProperEuler(ref Quaternion q, float a, float b, float c, ReadOnlySpan<char> order)
    {
        float c2 = MathF.Cos(b / 2);
        float s2 = MathF.Sin(b / 2);
        float c13 = MathF.Cos((a + c) / 2);
        float s13 = MathF.Sin((a + c) / 2);
        float c1_3 = MathF.Cos((a - c) / 2);
        float s1_3 = MathF.Sin((a - c) / 2);
        float c3_1 = MathF.Cos((c - a) / 2);
        float s3_1 = MathF.Sin((c - a) / 2);

        switch (order)
        {
            case "XYX":
                q.Set(c2 * s13, s2 * c1_3, s2 * s1_3, c2 * c13);
                break;
            case "YZY":
                q.Set(s2 * s1_3, c2 * s13, s2 * c1_3, c2 * c13);
                break;
            case "ZXZ":
                q.Set(s2 * c1_3, s2 * s1_3, c2 * s13, c2 * c13);
                break;
            case "XZX":
                q.Set(c2 * s13, s2 * s3_1, s2 * c3_1, c2 * c13);
                break;
            case "YXY":
                q.Set(s2 * c3_1, c2 * s13, s2 * s3_1, c2 * c13);
                break;
            case "ZYZ":
                q.Set(s2 * s3_1, s2 * c3_1, c2 * s13, c2 * c13);
                break;
            default:
                System.Diagnostics.Debug.WriteLine("THREE.MathUtils: .setQuaternionFromProperEuler() encountered an unknown order.");
                break;
        }
    }

    /// <summary>
    /// Denormalizes <paramref name="value"/> stored in an array of element type <typeparamref name="T"/>
    /// (<see cref="float"/>, <see cref="uint"/>, <see cref="ushort"/>, <see cref="byte"/>, <see cref="int"/>,
    /// <see cref="short"/> or <see cref="sbyte"/>) into the float range.
    /// </summary>
    /// <exception cref="NotSupportedException">The component type is not supported.</exception>
    public static float Denormalize<T>(float value)
        where T : unmanaged
    {
        if (typeof(T) == typeof(float))
        {
            return value;
        }

        if (typeof(T) == typeof(uint))
        {
            return (float)(value / 4294967295.0);
        }

        if (typeof(T) == typeof(ushort))
        {
            return value / 65535.0f;
        }

        if (typeof(T) == typeof(byte))
        {
            return value / 255.0f;
        }

        if (typeof(T) == typeof(int))
        {
            return (float)Math.Max(value / 2147483647.0, -1.0);
        }

        if (typeof(T) == typeof(short))
        {
            return MathF.Max(value / 32767.0f, -1.0f);
        }

        if (typeof(T) == typeof(sbyte))
        {
            return MathF.Max(value / 127.0f, -1.0f);
        }

        throw new NotSupportedException("THREE.MathUtils: Invalid component type.");
    }

    /// <summary>
    /// Normalizes the float <paramref name="value"/> to the integer range of element type <typeparamref name="T"/>
    /// (see <see cref="Denormalize{T}(float)"/> for the supported types). The result is returned as a float.
    /// </summary>
    /// <exception cref="NotSupportedException">The component type is not supported.</exception>
    public static float Normalize<T>(float value)
        where T : unmanaged
    {
        if (typeof(T) == typeof(float))
        {
            return value;
        }

        if (typeof(T) == typeof(uint))
        {
            return (float)JsRound(value * 4294967295.0);
        }

        if (typeof(T) == typeof(ushort))
        {
            return (float)JsRound(value * 65535.0);
        }

        if (typeof(T) == typeof(byte))
        {
            return (float)JsRound(value * 255.0);
        }

        if (typeof(T) == typeof(int))
        {
            return (float)JsRound(value * 2147483647.0);
        }

        if (typeof(T) == typeof(short))
        {
            return (float)JsRound(value * 32767.0);
        }

        if (typeof(T) == typeof(sbyte))
        {
            return (float)JsRound(value * 127.0);
        }

        throw new NotSupportedException("THREE.MathUtils: Invalid component type.");
    }

    /// <summary>JavaScript <c>Math.round</c> semantics (halves round towards +∞), unlike <see cref="MathF.Round(float)"/>.</summary>
    internal static float JsRound(float x)
    {
        float f = MathF.Floor(x);
        return x - f >= 0.5f ? f + 1 : f;
    }

    /// <summary>JavaScript <c>Math.round</c> semantics in double precision.</summary>
    internal static double JsRound(double x)
    {
        double f = Math.Floor(x);
        return x - f >= 0.5 ? f + 1 : f;
    }

    private static double NextSeeded()
    {
        // Mulberry32, bit-exact with three.js (Math.imul == wrapping int multiply, >>> == unsigned shift).
        unchecked
        {
            s_seed += 0x6D2B79F5;
            int t = s_seed;
            t = (t ^ (int)((uint)t >> 15)) * (t | 1);
            t ^= t + ((t ^ (int)((uint)t >> 7)) * (t | 61));
            return (uint)(t ^ (int)((uint)t >> 14)) / 4294967296.0;
        }
    }
}
