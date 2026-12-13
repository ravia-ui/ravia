// Ported from three.js r186 (test/unit/src/math/MathUtils.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Float precision: three.js asserts strict double equality; values that are not exactly representable in float
// (lerp 1.4, damp, degToRad/radToDeg) are compared with a tolerance. Extra tests cover seededRandom (exact
// Mulberry32 values computed with three.js r186), setQuaternionFromProperEuler and normalize/denormalize, which
// the three.js suite does not test.

using System.Text.RegularExpressions;
using Xunit;

namespace Ravia.Three.Tests.Math;

public sealed partial class MathUtilsTests
{
    [GeneratedRegex("[A-Z0-9]{8}-[A-Z0-9]{4}-4[A-Z0-9]{3}-[A-Z0-9]{4}-[A-Z0-9]{12}", RegexOptions.IgnoreCase)]
    private static partial Regex UuidRegex();

    [Fact]
    public void GenerateUUID()
    {
        string a = MathUtils.GenerateUUID();
        Assert.Matches(UuidRegex(), a);
        Assert.Equal(a.ToLowerInvariant(), a);
    }

    [Fact]
    public void Clamp()
    {
        Assert.Equal(0.5f, MathUtils.Clamp(0.5f, 0, 1));
        Assert.Equal(0, MathUtils.Clamp(0, 0, 1));
        Assert.Equal(0, MathUtils.Clamp(-0.1f, 0, 1));
        Assert.Equal(1, MathUtils.Clamp(1.1f, 0, 1));
    }

    [Fact]
    public void EuclideanModulo()
    {
        Assert.True(float.IsNaN(MathUtils.EuclideanModulo(6, 0)));
        Assert.Equal(0, MathUtils.EuclideanModulo(6, 1));
        Assert.Equal(0, MathUtils.EuclideanModulo(6, 2));
        Assert.Equal(1, MathUtils.EuclideanModulo(6, 5));
        Assert.Equal(0, MathUtils.EuclideanModulo(6, 6));
        Assert.Equal(6, MathUtils.EuclideanModulo(6, 7));
    }

    [Fact]
    public void MapLinear()
    {
        Assert.Equal(5, MathUtils.MapLinear(0.5f, 0, 1, 0, 10));
        Assert.Equal(0, MathUtils.MapLinear(0.0f, 0, 1, 0, 10));
        Assert.Equal(10, MathUtils.MapLinear(1.0f, 0, 1, 0, 10));
    }

    [Fact]
    public void InverseLerp()
    {
        Assert.Equal(0.5f, MathUtils.InverseLerp(1, 2, 1.5f));
        Assert.Equal(1, MathUtils.InverseLerp(1, 2, 2));
        Assert.Equal(0, MathUtils.InverseLerp(1, 2, 1));
        Assert.Equal(0, MathUtils.InverseLerp(1, 1, 1));
    }

    [Fact]
    public void Lerp()
    {
        Assert.Equal(1, MathUtils.Lerp(1, 2, 0));
        Assert.Equal(2, MathUtils.Lerp(1, 2, 1));
        Assert.Equal(1.4f, MathUtils.Lerp(1, 2, 0.4f), 6);
    }

    [Fact]
    public void Damp()
    {
        Assert.Equal(1, MathUtils.Damp(1, 2, 0, 0.016f));
        Assert.Equal(1.1478562110337887f, MathUtils.Damp(1, 2, 10, 0.016f), 6);
    }

    [Fact]
    public void Pingpong()
    {
        Assert.Equal(0.5f, MathUtils.Pingpong(2.5f));
        Assert.Equal(1.5f, MathUtils.Pingpong(2.5f, 2));
        Assert.Equal(0.5f, MathUtils.Pingpong(-1.5f));
    }

    [Fact]
    public void Smoothstep()
    {
        Assert.Equal(0, MathUtils.Smoothstep(-1, 0, 2));
        Assert.Equal(0, MathUtils.Smoothstep(0, 0, 2));
        Assert.Equal(0.15625f, MathUtils.Smoothstep(0.5f, 0, 2));
        Assert.Equal(0.5f, MathUtils.Smoothstep(1, 0, 2));
        Assert.Equal(0.84375f, MathUtils.Smoothstep(1.5f, 0, 2));
        Assert.Equal(1, MathUtils.Smoothstep(2, 0, 2));
        Assert.Equal(1, MathUtils.Smoothstep(3, 0, 2));
    }

    [Fact]
    public void Smootherstep()
    {
        Assert.Equal(0, MathUtils.Smootherstep(-1, 0, 2));
        Assert.Equal(0, MathUtils.Smootherstep(0, 0, 2));
        Assert.Equal(0.103515625f, MathUtils.Smootherstep(0.5f, 0, 2));
        Assert.Equal(0.5f, MathUtils.Smootherstep(1, 0, 2));
        Assert.Equal(0.896484375f, MathUtils.Smootherstep(1.5f, 0, 2));
        Assert.Equal(1, MathUtils.Smootherstep(2, 0, 2));
        Assert.Equal(1, MathUtils.Smootherstep(3, 0, 2));
    }

    [Fact]
    public void RandInt()
    {
        const int low = 1, high = 3;
        int a = MathUtils.RandInt(low, high);

        Assert.True(a >= low);
        Assert.True(a <= high);
    }

    [Fact]
    public void RandFloat()
    {
        const float low = 1, high = 3;
        float a = MathUtils.RandFloat(low, high);

        Assert.True(a >= low);
        Assert.True(a <= high);
    }

    [Fact]
    public void RandFloatSpread()
    {
        float a = MathUtils.RandFloatSpread(3);

        Assert.True(a > -3f / 2);
        Assert.True(a < 3f / 2);
    }

    [Fact]
    public void DegToRad()
    {
        Assert.Equal(0, MathUtils.DegToRad(0));
        Assert.Equal(MathF.PI / 2, MathUtils.DegToRad(90), 6);
        Assert.Equal(MathF.PI, MathUtils.DegToRad(180), 6);
        Assert.Equal(MathF.PI * 2, MathUtils.DegToRad(360), 6);
    }

    [Fact]
    public void RadToDeg()
    {
        Assert.Equal(0, MathUtils.RadToDeg(0));
        Assert.Equal(90, MathUtils.RadToDeg(MathF.PI / 2), 4);
        Assert.Equal(180, MathUtils.RadToDeg(MathF.PI), 4);
        Assert.Equal(360, MathUtils.RadToDeg(MathF.PI * 2), 4);
    }

    [Fact]
    public void IsPowerOfTwo()
    {
        Assert.False(MathUtils.IsPowerOfTwo(0));
        Assert.True(MathUtils.IsPowerOfTwo(1));
        Assert.True(MathUtils.IsPowerOfTwo(2));
        Assert.False(MathUtils.IsPowerOfTwo(3));
        Assert.True(MathUtils.IsPowerOfTwo(4));
        Assert.True(MathUtils.IsPowerOfTwo(System.Math.Pow(2, 40)));
        Assert.False(MathUtils.IsPowerOfTwo(3 * System.Math.Pow(2, 32)));
    }

    [Fact]
    public void CeilPowerOfTwo()
    {
        Assert.Equal(1, MathUtils.CeilPowerOfTwo(1));
        Assert.Equal(4, MathUtils.CeilPowerOfTwo(3));
        Assert.Equal(4, MathUtils.CeilPowerOfTwo(4));
    }

    [Fact]
    public void FloorPowerOfTwo()
    {
        Assert.Equal(1, MathUtils.FloorPowerOfTwo(1));
        Assert.Equal(2, MathUtils.FloorPowerOfTwo(3));
        Assert.Equal(4, MathUtils.FloorPowerOfTwo(4));
    }

    [Fact]
    public void SeededRandom_MatchesThreeJsMulberry32()
    {
        // Values from three.js r186: seededRandom(1234567) then two seededRandom() calls.
        Assert.Equal(0.6074679309967905f, MathUtils.SeededRandom(1234567));
        Assert.Equal(0.19144689152017236f, MathUtils.SeededRandom());
        Assert.Equal(0.43751312675885856f, MathUtils.SeededRandom());

        // Reseeding restarts the sequence.
        Assert.Equal(0.6074679309967905f, MathUtils.SeededRandom(1234567));
    }

    [Fact]
    public void SetQuaternionFromProperEuler_MatchesAxisAngleForSingleRotation()
    {
        Quaternion q = new();
        Quaternion expected = new();

        // XYX with only the first angle is a rotation about X by a.
        MathUtils.SetQuaternionFromProperEuler(ref q, 0.5f, 0, 0, "XYX");
        expected.SetFromAxisAngle(new Vector3(1, 0, 0), 0.5f);
        Assert.Equal(expected.X, q.X, 6);
        Assert.Equal(expected.W, q.W, 6);

        // ZYZ with only the middle angle is a rotation about Y by b.
        MathUtils.SetQuaternionFromProperEuler(ref q, 0, 0.7f, 0, "ZYZ");
        expected.SetFromAxisAngle(new Vector3(0, 1, 0), 0.7f);
        Assert.Equal(expected.Y, q.Y, 6);
        Assert.Equal(expected.W, q.W, 6);

        // Every proper order yields a unit quaternion.
        foreach (string order in new[] { "XYX", "YZY", "ZXZ", "XZX", "YXY", "ZYZ" })
        {
            MathUtils.SetQuaternionFromProperEuler(ref q, 0.3f, 0.6f, 0.9f, order);
            Assert.Equal(1, q.Length(), 5);
        }

        // Unknown orders leave the quaternion unchanged.
        q.Set(1, 2, 3, 4);
        MathUtils.SetQuaternionFromProperEuler(ref q, 0.3f, 0.6f, 0.9f, "XYZ");
        Assert.Equal(new Quaternion(1, 2, 3, 4), q);
    }

    [Fact]
    public void NormalizeDenormalize()
    {
        Assert.Equal(0.25f, MathUtils.Denormalize<float>(0.25f));
        Assert.Equal(1, MathUtils.Denormalize<byte>(255));
        Assert.Equal(1, MathUtils.Denormalize<ushort>(65535));
        Assert.Equal(1, MathUtils.Denormalize<uint>(4294967295f));
        Assert.Equal(-1, MathUtils.Denormalize<sbyte>(-128));
        Assert.Equal(-1, MathUtils.Denormalize<short>(-32768));
        Assert.Equal(-1, MathUtils.Denormalize<int>(-2147483648f));
        Assert.Throws<NotSupportedException>(() => MathUtils.Denormalize<long>(1));

        Assert.Equal(0.25f, MathUtils.Normalize<float>(0.25f));
        Assert.Equal(255, MathUtils.Normalize<byte>(1));
        Assert.Equal(128, MathUtils.Normalize<byte>(0.5f));
        Assert.Equal(65535, MathUtils.Normalize<ushort>(1));
        Assert.Equal(-127, MathUtils.Normalize<sbyte>(-1));
        Assert.Equal(-32767, MathUtils.Normalize<short>(-1));
        Assert.Equal(2147483647f, MathUtils.Normalize<int>(1));
        Assert.Equal(4294967295f, MathUtils.Normalize<uint>(1));
        Assert.Throws<NotSupportedException>(() => MathUtils.Normalize<long>(1));
    }
}
