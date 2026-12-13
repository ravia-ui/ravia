// Ported from three.js r186 (test/unit/utils/math-constants.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

namespace Ravia.Three.Tests.Math;

/// <summary>Shared constants of the three.js math unit tests. Vector members return fresh copies.</summary>
internal static class MathConstants
{
    public const float X = 2;
    public const float Y = 3;
    public const float Z = 4;
    public const float W = 5;

    /// <summary>three.js test epsilon (<c>eps = 0.0001</c>).</summary>
    public const float Eps = 0.0001f;

    public static Vector2 NegInf2 => new(float.NegativeInfinity, float.NegativeInfinity);

    public static Vector2 PosInf2 => new(float.PositiveInfinity, float.PositiveInfinity);

    public static Vector2 NegOne2 => new(-1, -1);

    public static Vector2 Zero2 => new(0, 0);

    public static Vector2 One2 => new(1, 1);

    public static Vector2 Two2 => new(2, 2);

    public static Vector3 NegInf3 => new(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

    public static Vector3 PosInf3 => new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);

    public static Vector3 Zero3 => new(0, 0, 0);

    public static Vector3 One3 => new(1, 1, 1);

    public static Vector3 Two3 => new(2, 2, 2);
}
