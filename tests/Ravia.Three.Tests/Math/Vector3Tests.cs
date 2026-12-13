// Ported from three.js r186 (test/unit/src/math/Vector3.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): isVector3. "iterable" is ported as Deconstruct.
// setFromSpherical/setFromCylindrical are ported against SetFromSphericalCoords/SetFromCylindricalCoords
// (Spherical/Cylindrical arrive later). setLength() without an argument (NaN in JS) is ported as SetLength(float.NaN).

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Math;

public sealed class Vector3Tests
{
    private static void AssertClose(in Vector3 expected, in Vector3 actual, float tolerance = Eps)
    {
        Assert.True(MathF.Abs(actual.X - expected.X) <= tolerance, $"Check x: {actual.X} vs {expected.X}");
        Assert.True(MathF.Abs(actual.Y - expected.Y) <= tolerance, $"Check y: {actual.Y} vs {expected.Y}");
        Assert.True(MathF.Abs(actual.Z - expected.Z) <= tolerance, $"Check z: {actual.Z} vs {expected.Z}");
    }

    [Fact]
    public void Instancing()
    {
        Vector3 a = new();
        Assert.Equal(0, a.X);
        Assert.Equal(0, a.Y);
        Assert.Equal(0, a.Z);

        a = new Vector3(X, Y, Z);
        Assert.Equal(X, a.X);
        Assert.Equal(Y, a.Y);
        Assert.Equal(Z, a.Z);
    }

    [Fact]
    public void Set()
    {
        Vector3 a = new();
        Assert.Equal(Zero3, a);

        a.Set(X, Y, Z);
        Assert.Equal(X, a.X);
        Assert.Equal(Y, a.Y);
        Assert.Equal(Z, a.Z);

        // set(x, y) keeps z (sprite.scale.set(x, y))
        a.Set(1, 2);
        Assert.Equal(new Vector3(1, 2, Z), a);
    }

    [Fact]
    public void Copy()
    {
        Vector3 a = new(X, Y, Z);
        Vector3 b = new();
        b.Copy(a);
        Assert.Equal(new Vector3(X, Y, Z), b);

        // ensure that it is a true copy
        a.X = 0;
        a.Y = -1;
        a.Z = -2;
        Assert.Equal(new Vector3(X, Y, Z), b);
    }

    [Fact]
    public void Add()
    {
        Vector3 a = new(X, Y, Z);
        Vector3 b = new(-X, -Y, -Z);

        a.Add(b);
        Assert.Equal(Zero3, a);

        Vector3 c = new Vector3().AddVectors(b, b);
        Assert.Equal(new Vector3(-2 * X, -2 * Y, -2 * Z), c);
    }

    [Fact]
    public void AddScaledVector()
    {
        Vector3 a = new(X, Y, Z);
        Vector3 b = new(2, 3, 4);
        const float s = 3;

        a.AddScaledVector(b, s);
        Assert.Equal(X + (b.X * s), a.X);
        Assert.Equal(Y + (b.Y * s), a.Y);
        Assert.Equal(Z + (b.Z * s), a.Z);
    }

    [Fact]
    public void Sub()
    {
        Vector3 a = new(X, Y, Z);
        Vector3 b = new(-X, -Y, -Z);

        a.Sub(b);
        Assert.Equal(new Vector3(2 * X, 2 * Y, 2 * Z), a);

        Vector3 c = new Vector3().SubVectors(a, a);
        Assert.Equal(Zero3, c);
    }

    [Fact]
    public void MultiplyVectors()
    {
        Vector3 a = new(X, Y, Z);
        Vector3 b = new(2, 3, -5);

        Vector3 c = new Vector3().MultiplyVectors(a, b);
        Assert.Equal(X * 2, c.X);
        Assert.Equal(Y * 3, c.Y);
        Assert.Equal(Z * -5, c.Z);
    }

    [Fact]
    public void ApplyEuler()
    {
        Vector3 a = new(X, Y, Z);
        Euler euler = new(90, -45, 0);
        Vector3 expected = new(-2.352970120501014f, -4.7441750936226645f, 0.9779234597246458f);

        a.ApplyEuler(euler);
        AssertClose(expected, a);
    }

    [Fact]
    public void ApplyAxisAngle()
    {
        Vector3 a = new(X, Y, Z);
        Vector3 axis = new(0, 1, 0);
        const float angle = MathF.PI / 4.0f;
        Vector3 expected = new(3 * MathF.Sqrt(2), 3, MathF.Sqrt(2));

        a.ApplyAxisAngle(axis, angle);
        AssertClose(expected, a);
    }

    [Fact]
    public void ApplyMatrix3()
    {
        Vector3 a = new(X, Y, Z);
        Matrix3 m = new Matrix3().Set(2, 3, 5, 7, 11, 13, 17, 19, 23);

        a.ApplyMatrix3(m);
        Assert.Equal(33, a.X);
        Assert.Equal(99, a.Y);
        Assert.Equal(183, a.Z);
    }

    [Fact]
    public void ApplyMatrix4()
    {
        Vector3 a = new(X, Y, Z);
        Vector4 b = new(X, Y, Z, 1);

        Matrix4 m = new Matrix4().MakeRotationX(MathF.PI);
        a.ApplyMatrix4(m);
        b.ApplyMatrix4(m);
        Assert.Equal(b.X / b.W, a.X);
        Assert.Equal(b.Y / b.W, a.Y);
        Assert.Equal(b.Z / b.W, a.Z);

        m = new Matrix4().MakeTranslation(3, 2, 1);
        a.ApplyMatrix4(m);
        b.ApplyMatrix4(m);
        Assert.Equal(b.X / b.W, a.X);
        Assert.Equal(b.Y / b.W, a.Y);
        Assert.Equal(b.Z / b.W, a.Z);

        m = new Matrix4().Set(
            1, 0, 0, 0,
            0, 1, 0, 0,
            0, 0, 1, 0,
            0, 0, 1, 0);
        a.ApplyMatrix4(m);
        b.ApplyMatrix4(m);
        Assert.Equal(b.X / b.W, a.X);
        Assert.Equal(b.Y / b.W, a.Y);
        Assert.Equal(b.Z / b.W, a.Z);
    }

    [Fact]
    public void ApplyQuaternion()
    {
        Vector3 a = new(X, Y, Z);

        a.ApplyQuaternion(new Quaternion());
        Assert.Equal(X, a.X);
        Assert.Equal(Y, a.Y);
        Assert.Equal(Z, a.Z);
    }

    [Fact]
    public void TransformDirection()
    {
        Vector3 a = new(X, Y, Z);
        Matrix4 m = new();
        Vector3 transformed = new(0.3713906763541037f, 0.5570860145311556f, 0.7427813527082074f);

        a.TransformDirection(m);
        AssertClose(transformed, a);
    }

    [Fact]
    public void ClampScalar()
    {
        Vector3 a = new(-0.01f, 0.5f, 1.5f);
        Vector3 clamped = new(0.1f, 0.5f, 1.0f);

        a.ClampScalar(0.1f, 1.0f);
        AssertClose(clamped, a, 0.001f);
    }

    [Fact]
    public void Negate()
    {
        Vector3 a = new(X, Y, Z);

        a.Negate();
        Assert.Equal(new Vector3(-X, -Y, -Z), a);
    }

    [Fact]
    public void Dot()
    {
        Vector3 a = new(X, Y, Z);
        Vector3 b = new(-X, -Y, -Z);
        Vector3 c = new();

        float result = a.Dot(b);
        Assert.Equal((-X * X) - (Y * Y) - (Z * Z), result);

        result = a.Dot(c);
        Assert.Equal(0, result);
    }

    [Fact]
    public void ManhattanLength()
    {
        Vector3 a = new(X, 0, 0);
        Vector3 b = new(0, -Y, 0);
        Vector3 c = new(0, 0, Z);
        Vector3 d = new();

        Assert.Equal(X, a.ManhattanLength());
        Assert.Equal(Y, b.ManhattanLength());
        Assert.Equal(Z, c.ManhattanLength());
        Assert.Equal(0, d.ManhattanLength());

        a.Set(X, Y, Z);
        Assert.Equal(MathF.Abs(X) + MathF.Abs(Y) + MathF.Abs(Z), a.ManhattanLength());
    }

    [Fact]
    public void Normalize()
    {
        Vector3 a = new(X, 0, 0);
        Vector3 b = new(0, -Y, 0);
        Vector3 c = new(0, 0, Z);

        a.Normalize();
        Assert.Equal(1, a.Length());
        Assert.Equal(1, a.X);

        b.Normalize();
        Assert.Equal(1, b.Length());
        Assert.Equal(-1, b.Y);

        c.Normalize();
        Assert.Equal(1, c.Length());
        Assert.Equal(1, c.Z);
    }

    [Fact]
    public void SetLength()
    {
        Vector3 a = new(X, 0, 0);
        Assert.Equal(X, a.Length());
        a.SetLength(Y);
        Assert.Equal(Y, a.Length());

        a = new Vector3(0, 0, 0);
        Assert.Equal(0, a.Length());
        a.SetLength(Y);
        Assert.Equal(0, a.Length());
        a.SetLength(float.NaN);
        Assert.True(float.IsNaN(a.Length()));
    }

    [Fact]
    public void Cross()
    {
        Vector3 a = new(X, Y, Z);
        Vector3 b = new(2 * X, -Y, 0.5f * Z);
        Vector3 crossed = new(18, 12, -18);

        a.Cross(b);
        AssertClose(crossed, a);
    }

    [Fact]
    public void CrossVectors()
    {
        Vector3 a = new(X, Y, Z);
        Vector3 b = new(X, -Y, Z);
        Vector3 c = new();
        Vector3 crossed = new(24, 0, -12);

        c.CrossVectors(a, b);
        AssertClose(crossed, c);
    }

    [Fact]
    public void ProjectOnVector()
    {
        Vector3 a = new(1, 0, 0);
        Vector3 b = new();
        Vector3 normal = new(10, 0, 0);

        Assert.True(b.Copy(a).ProjectOnVector(normal).Equals(new Vector3(1, 0, 0)));

        a.Set(0, 1, 0);
        Assert.True(b.Copy(a).ProjectOnVector(normal).Equals(new Vector3(0, 0, 0)));

        a.Set(0, 0, -1);
        Assert.True(b.Copy(a).ProjectOnVector(normal).Equals(new Vector3(0, 0, 0)));

        a.Set(-1, 0, 0);
        Assert.True(b.Copy(a).ProjectOnVector(normal).Equals(new Vector3(-1, 0, 0)));

        // Projecting onto the zero vector yields zero.
        Assert.Equal(Zero3, b.Copy(a).ProjectOnVector(Zero3));
    }

    [Fact]
    public void ProjectOnPlane()
    {
        Vector3 a = new(1, 0, 0);
        Vector3 b = new();
        Vector3 normal = new(1, 0, 0);

        Assert.True(b.Copy(a).ProjectOnPlane(normal).Equals(new Vector3(0, 0, 0)));

        a.Set(0, 1, 0);
        Assert.True(b.Copy(a).ProjectOnPlane(normal).Equals(new Vector3(0, 1, 0)));

        a.Set(0, 0, -1);
        Assert.True(b.Copy(a).ProjectOnPlane(normal).Equals(new Vector3(0, 0, -1)));

        a.Set(-1, 0, 0);
        Assert.True(b.Copy(a).ProjectOnPlane(normal).Equals(new Vector3(0, 0, 0)));
    }

    [Fact]
    public void Reflect()
    {
        Vector3 a = new();
        Vector3 normal = new(0, 1, 0);
        Vector3 b = new();

        a.Set(0, -1, 0);
        Assert.True(b.Copy(a).Reflect(normal).Equals(new Vector3(0, 1, 0)));

        a.Set(1, -1, 0);
        Assert.True(b.Copy(a).Reflect(normal).Equals(new Vector3(1, 1, 0)));

        a.Set(1, -1, 0);
        normal.Set(0, -1, 0);
        Assert.True(b.Copy(a).Reflect(normal).Equals(new Vector3(1, 1, 0)));
    }

    [Fact]
    public void AngleTo()
    {
        Vector3 a = new(0, -0.18851655680720186f, 0.9820700116639124f);
        Vector3 b = new(0, 0.18851655680720186f, -0.9820700116639124f);

        // float precision: acos near ±1 loses digits, so compare with a tolerance (three.js asserts exact equality).
        Assert.Equal(0, a.AngleTo(a), 3);
        Assert.Equal(MathF.PI, a.AngleTo(b), 3);

        Vector3 vx = new(1, 0, 0);
        Vector3 vy = new(0, 1, 0);
        Vector3 vz = new(0, 0, 1);

        Assert.Equal(MathF.PI / 2, vx.AngleTo(vy));
        Assert.Equal(MathF.PI / 2, vx.AngleTo(vz));
        Assert.Equal(MathF.PI / 2, vz.AngleTo(vx));

        Assert.True(MathF.Abs(vx.AngleTo(new Vector3(1, 1, 0)) - (MathF.PI / 4)) < 0.0000001f);

        // A zero-length vector yields PI / 2.
        Assert.Equal(MathF.PI / 2, vx.AngleTo(Zero3));
    }

    [Fact]
    public void SetFromSpherical()
    {
        Vector3 a = new();
        float phi = MathF.Acos(-0.5f);
        float theta = MathF.Sqrt(MathF.PI) * phi;
        Vector3 expected = new(-4.677914006701843f, -5, -7.288149322420796f);

        a.SetFromSphericalCoords(10, phi, theta);

        // float precision: theta ≈ 3.71 rad amplifies float rounding beyond 1e-4.
        AssertClose(expected, a, 0.001f);
    }

    [Fact]
    public void SetFromCylindrical()
    {
        Vector3 a = new();
        Vector3 expected = new(3.826834323650898f, 20, 9.238795325112868f);

        a.SetFromCylindricalCoords(10, MathF.PI * 0.125f, 20);
        AssertClose(expected, a);
    }

    [Fact]
    public void SetFromMatrixPosition()
    {
        Vector3 a = new();
        Matrix4 m = new Matrix4().Set(2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47, 53);

        a.SetFromMatrixPosition(m);
        Assert.Equal(new Vector3(7, 19, 37), a);
    }

    [Fact]
    public void SetFromMatrixScale()
    {
        Vector3 a = new();
        Matrix4 m = new Matrix4().Set(2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47, 53);
        Vector3 expected = new(25.573423705088842f, 31.921779399024736f, 35.70714214271425f);

        a.SetFromMatrixScale(m);
        AssertClose(expected, a);
    }

    [Fact]
    public void SetFromMatrixColumn()
    {
        Vector3 a = new();
        Matrix4 m = new Matrix4().Set(2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47, 53);

        a.SetFromMatrixColumn(m, 0);
        Assert.Equal(new Vector3(2, 11, 23), a);

        a.SetFromMatrixColumn(m, 2);
        Assert.Equal(new Vector3(5, 17, 31), a);
    }

    [Fact]
    public void EqualsTest()
    {
        Vector3 a = new(X, 0, Z);
        Vector3 b = new(0, -Y, 0);

        Assert.NotEqual(a.X, b.X);
        Assert.NotEqual(a.Y, b.Y);
        Assert.NotEqual(a.Z, b.Z);

        Assert.False(a.Equals(b));
        Assert.False(b.Equals(a));

        a.Copy(b);
        Assert.Equal(a.X, b.X);
        Assert.Equal(a.Y, b.Y);
        Assert.Equal(a.Z, b.Z);

        Assert.True(a.Equals(b));
        Assert.True(b.Equals(a));
        Assert.True(a.Equals((object)b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void FromArray()
    {
        Vector3 a = new();
        float[] array = [1, 2, 3, 4, 5, 6];

        a.FromArray(array);
        Assert.Equal(new Vector3(1, 2, 3), a);

        a.FromArray(array, 3);
        Assert.Equal(new Vector3(4, 5, 6), a);
    }

    [Fact]
    public void ToArray()
    {
        Vector3 a = new(X, Y, Z);

        float[] array = a.ToArray();
        Assert.Equal([X, Y, Z], array);

        array = new float[3];
        a.ToArray(array);
        Assert.Equal([X, Y, Z], array);

        array = new float[4];
        a.ToArray(array, 1);
        Assert.Equal([0, X, Y, Z], array);
    }

    [Fact]
    public void RandomDirection()
    {
        Vector3 vec = new();
        vec.RandomDirection();
        Vector3 zero = new();

        Assert.NotEqual(zero, vec);

        // float precision: three.js checks against Number.EPSILON.
        Assert.True(MathF.Abs(1 - vec.Length()) <= 1e-6f, "produces a unit vector");
    }

    [Fact]
    public void SetXSetYSetZ()
    {
        Vector3 a = new();
        Assert.Equal(Zero3, a);

        a.SetX(X);
        a.SetY(Y);
        a.SetZ(Z);
        Assert.Equal(new Vector3(X, Y, Z), a);
    }

    [Fact]
    public void SetComponentGetComponent()
    {
        Vector3 a = new();
        Assert.Equal(Zero3, a);

        a.SetComponent(0, 1);
        a.SetComponent(1, 2);
        a.SetComponent(2, 3);
        Assert.Equal(1, a.GetComponent(0));
        Assert.Equal(2, a.GetComponent(1));
        Assert.Equal(3, a.GetComponent(2));
    }

    [Fact]
    public void SetComponentGetComponentExceptions()
    {
        Vector3 a = new();

        Assert.Throws<ArgumentOutOfRangeException>(() => a.SetComponent(3, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => a.GetComponent(3));
    }

    [Fact]
    public void MinMaxClamp()
    {
        Vector3 a = new(X, Y, Z);
        Vector3 b = new(-X, -Y, -Z);
        Vector3 c = new();

        c.Copy(a).Min(b);
        Assert.Equal(new Vector3(-X, -Y, -Z), c);

        c.Copy(a).Max(b);
        Assert.Equal(new Vector3(X, Y, Z), c);

        c.Set(-2 * X, 2 * Y, -2 * Z);
        c.Clamp(b, a);
        Assert.Equal(new Vector3(-X, Y, -Z), c);
    }

    [Fact]
    public void DistanceToDistanceToSquared()
    {
        Vector3 a = new(X, 0, 0);
        Vector3 b = new(0, -Y, 0);
        Vector3 c = new(0, 0, Z);
        Vector3 d = new();

        Assert.Equal(X, a.DistanceTo(d));
        Assert.Equal(X * X, a.DistanceToSquared(d));

        Assert.Equal(Y, b.DistanceTo(d));
        Assert.Equal(Y * Y, b.DistanceToSquared(d));

        Assert.Equal(Z, c.DistanceTo(d));
        Assert.Equal(Z * Z, c.DistanceToSquared(d));
    }

    [Fact]
    public void SetScalarAddScalarSubScalar()
    {
        Vector3 a = new();
        const float s = 3;

        a.SetScalar(s);
        Assert.Equal(new Vector3(s, s, s), a);

        a.AddScalar(s);
        Assert.Equal(new Vector3(2 * s, 2 * s, 2 * s), a);

        a.SubScalar(2 * s);
        Assert.Equal(Zero3, a);
    }

    [Fact]
    public void MultiplyDivide()
    {
        Vector3 a = new(X, Y, Z);
        Vector3 b = new(2 * X, 2 * Y, 2 * Z);
        Vector3 c = new(4 * X, 4 * Y, 4 * Z);

        a.Multiply(b);
        Assert.Equal(X * b.X, a.X);
        Assert.Equal(Y * b.Y, a.Y);
        Assert.Equal(Z * b.Z, a.Z);

        b.Divide(c);
        AssertClose(new Vector3(0.5f, 0.5f, 0.5f), b);
    }

    [Fact]
    public void MultiplyDivideScalar()
    {
        Vector3 a = new(X, Y, Z);
        Vector3 b = new(-X, -Y, -Z);

        a.MultiplyScalar(-2);
        Assert.Equal(new Vector3(X * -2, Y * -2, Z * -2), a);

        b.MultiplyScalar(-2);
        Assert.Equal(new Vector3(2 * X, 2 * Y, 2 * Z), b);

        a.DivideScalar(-2);
        Assert.Equal(new Vector3(X, Y, Z), a);

        b.DivideScalar(-2);
        Assert.Equal(new Vector3(-X, -Y, -Z), b);
    }

    [Fact]
    public void LengthLengthSq()
    {
        Vector3 a = new(X, 0, 0);
        Vector3 b = new(0, -Y, 0);
        Vector3 c = new(0, 0, Z);
        Vector3 d = new();

        Assert.Equal(X, a.Length());
        Assert.Equal(X * X, a.LengthSq());
        Assert.Equal(Y, b.Length());
        Assert.Equal(Y * Y, b.LengthSq());
        Assert.Equal(Z, c.Length());
        Assert.Equal(Z * Z, c.LengthSq());
        Assert.Equal(0, d.Length());
        Assert.Equal(0, d.LengthSq());

        a.Set(X, Y, Z);
        Assert.Equal(MathF.Sqrt((X * X) + (Y * Y) + (Z * Z)), a.Length());
        Assert.Equal((X * X) + (Y * Y) + (Z * Z), a.LengthSq());
    }

    [Fact]
    public void LerpClone()
    {
        Vector3 a = new(X, 0, Z);
        Vector3 b = new(0, -Y, 0);

        Assert.True(a.Lerp(a, 0).Equals(a.Lerp(a, 0.5f)));
        Assert.True(a.Lerp(a, 0).Equals(a.Lerp(a, 1)));

        Assert.True(a.Clone().Lerp(b, 0).Equals(a));

        Assert.Equal(X * 0.5f, a.Clone().Lerp(b, 0.5f).X);
        Assert.Equal(-Y * 0.5f, a.Clone().Lerp(b, 0.5f).Y);
        Assert.Equal(Z * 0.5f, a.Clone().Lerp(b, 0.5f).Z);

        Assert.True(a.Clone().Lerp(b, 1).Equals(b));
    }

    [Fact]
    public void Iterable()
    {
        Vector3 v = new(0, 0.5f, 1);
        (float v0, float v1, float v2) = v;
        Assert.Equal(0, v0);
        Assert.Equal(0.5f, v1);
        Assert.Equal(1, v2);
    }

    // ----- Ravia additions: ported methods the three.js suite does not cover -----

    [Fact]
    public void Rounding()
    {
        Assert.Equal(new Vector3(-1, 0, 1), new Vector3(-0.5f, 0.5f, 1.5f).Floor());
        Assert.Equal(new Vector3(0, 1, 2), new Vector3(-0.5f, 0.5f, 1.5f).Ceil());
        Assert.Equal(new Vector3(0, 1, 2), new Vector3(-0.5f, 0.5f, 1.5f).Round());
        Assert.Equal(new Vector3(-1, 0, 1), new Vector3(-1.5f, 0.5f, 1.9f).RoundToZero());
    }

    [Fact]
    public void ClampLengthAndManhattanDistance()
    {
        Vector3 a = new(0, 0, 10);
        a.ClampLength(1, 2);
        Assert.Equal(new Vector3(0, 0, 2), a);

        a.Set(0, 0, 0.1f).ClampLength(1, 2);
        Assert.Equal(1, a.Length(), 6);

        // A zero vector stays zero.
        Assert.Equal(Zero3, new Vector3().ClampLength(1, 2));

        Assert.Equal(X + Y + Z, new Vector3(X, Y, Z).ManhattanDistanceTo(new Vector3(0, 0, 0)));
    }

    [Fact]
    public void ApplyNormalMatrixAndMatrix3Column()
    {
        Matrix3 m = new Matrix3().Set(2, 0, 0, 0, 3, 0, 0, 0, 4);
        Vector3 a = new(1, 1, 0);
        a.ApplyNormalMatrix(m);
        AssertClose(new Vector3(2 / MathF.Sqrt(13), 3 / MathF.Sqrt(13), 0), a);

        m.Set(2, 3, 5, 7, 11, 13, 17, 19, 23);
        a.SetFromMatrix3Column(m, 1);
        Assert.Equal(new Vector3(3, 11, 19), a);
    }

    [Fact]
    public void SetFromEulerAndRandom()
    {
        Vector3 a = new();
        a.SetFromEuler(new Euler(1, 2, 3, EulerOrder.ZYX));
        Assert.Equal(new Vector3(1, 2, 3), a);

        a.Random();
        Assert.InRange(a.X, 0, 1);
        Assert.InRange(a.Y, 0, 1);
        Assert.InRange(a.Z, 0, 1);
    }

    [Fact]
    public void Conversions()
    {
        Vector3 a = (1f, 2f, 3f);
        Assert.Equal(new Vector3(1, 2, 3), a);

        System.Numerics.Vector3 n = (System.Numerics.Vector3)a;
        Assert.Equal(new System.Numerics.Vector3(1, 2, 3), n);
        Assert.Equal(a, (Vector3)n);
        Assert.Equal("(1, 2, 3)", a.ToString());
    }

    [Fact]
    public void FromBufferAttribute()
    {
        Vector3 a = new();
        var attr = new Float32BufferAttribute([1, 2, 3, 4, 5, 6], 3);

        a.FromBufferAttribute(attr, 0);
        Assert.Equal(1, a.X);
        Assert.Equal(2, a.Y);
        Assert.Equal(3, a.Z);

        a.FromBufferAttribute(attr, 1);
        Assert.Equal(4, a.X);
        Assert.Equal(5, a.Y);
        Assert.Equal(6, a.Z);
    }

    [Fact]
    public void ProjectUnproject()
    {
        var a = new Vector3(X, Y, Z);
        var camera = new PerspectiveCamera(75, 16f / 9, 0.1f, 300.0f);
        var projected = new Vector3(-0.36653213611158914f, -0.9774190296309043f, 1.0506835611870624f);

        a.Project(camera);
        Assert.True(MathF.Abs(a.X - projected.X) <= Eps, "project: check x");
        Assert.True(MathF.Abs(a.Y - projected.Y) <= Eps, "project: check y");
        Assert.True(MathF.Abs(a.Z - projected.Z) <= Eps, "project: check z");

        a.Unproject(camera);
        Assert.True(MathF.Abs(a.X - X) <= Eps, "unproject: check x");
        Assert.True(MathF.Abs(a.Y - Y) <= Eps, "unproject: check y");
        Assert.True(MathF.Abs(a.Z - Z) <= Eps, "unproject: check z");
    }
}
