// Ported from three.js r186 (test/unit/src/math/Vector4.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): isVector4. "iterable" is ported as Deconstruct.
// setLength() without an argument (NaN in JS) is ported as SetLength(float.NaN).

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Math;

public sealed class Vector4Tests
{
    private static void AssertClose(in Vector4 expected, in Vector4 actual, float tolerance = Eps)
    {
        Assert.True(MathF.Abs(actual.X - expected.X) <= tolerance, $"Check x: {actual.X} vs {expected.X}");
        Assert.True(MathF.Abs(actual.Y - expected.Y) <= tolerance, $"Check y: {actual.Y} vs {expected.Y}");
        Assert.True(MathF.Abs(actual.Z - expected.Z) <= tolerance, $"Check z: {actual.Z} vs {expected.Z}");
        Assert.True(MathF.Abs(actual.W - expected.W) <= tolerance, $"Check w: {actual.W} vs {expected.W}");
    }

    [Fact]
    public void Instancing()
    {
        Vector4 a = new();
        Assert.Equal(new Vector4(0, 0, 0, 1), a);

        a = new Vector4(X, Y, Z, W);
        Assert.Equal(X, a.X);
        Assert.Equal(Y, a.Y);
        Assert.Equal(Z, a.Z);
        Assert.Equal(W, a.W);
    }

    [Fact]
    public void Set()
    {
        Vector4 a = new();
        a.Set(X, Y, Z, W);
        Assert.Equal(new Vector4(X, Y, Z, W), a);
    }

    [Fact]
    public void SetX()
    {
        Vector4 a = new();
        a.SetX(X);
        Assert.Equal(X, a.X);
    }

    [Fact]
    public void SetY()
    {
        Vector4 a = new();
        a.SetY(Y);
        Assert.Equal(Y, a.Y);
    }

    [Fact]
    public void SetZ()
    {
        Vector4 a = new();
        a.SetZ(Z);
        Assert.Equal(Z, a.Z);
    }

    [Fact]
    public void SetW()
    {
        Vector4 a = new();
        a.SetW(W);
        Assert.Equal(W, a.W);
    }

    [Fact]
    public void Copy()
    {
        Vector4 a = new(X, Y, Z, W);
        Vector4 b = new Vector4().Copy(a);
        Assert.Equal(new Vector4(X, Y, Z, W), b);

        // ensure that it is a true copy
        a.X = 0;
        a.Y = -1;
        a.Z = -2;
        a.W = -3;
        Assert.Equal(new Vector4(X, Y, Z, W), b);
    }

    [Fact]
    public void Add()
    {
        Vector4 a = new(X, Y, Z, W);
        Vector4 b = new(-X, -Y, -Z, -W);

        a.Add(b);
        Assert.Equal(new Vector4(0, 0, 0, 0), a);
    }

    [Fact]
    public void AddVectors()
    {
        Vector4 b = new(-X, -Y, -Z, -W);
        Vector4 c = new Vector4().AddVectors(b, b);
        Assert.Equal(new Vector4(-2 * X, -2 * Y, -2 * Z, -2 * W), c);
    }

    [Fact]
    public void AddScaledVector()
    {
        Vector4 a = new(X, Y, Z, W);
        Vector4 b = new(6, 7, 8, 9);
        const float s = 3;

        a.AddScaledVector(b, s);
        Assert.Equal(new Vector4(X + (b.X * s), Y + (b.Y * s), Z + (b.Z * s), W + (b.W * s)), a);
    }

    [Fact]
    public void Sub()
    {
        Vector4 a = new(X, Y, Z, W);
        Vector4 b = new(-X, -Y, -Z, -W);

        a.Sub(b);
        Assert.Equal(new Vector4(2 * X, 2 * Y, 2 * Z, 2 * W), a);
    }

    [Fact]
    public void SubVectors()
    {
        Vector4 a = new(X, Y, Z, W);
        Vector4 c = new Vector4().SubVectors(a, a);
        Assert.Equal(new Vector4(0, 0, 0, 0), c);
    }

    [Fact]
    public void ApplyMatrix4()
    {
        Vector4 a = new(X, Y, Z, W);
        Matrix4 m = new Matrix4().MakeRotationX(MathF.PI);
        Vector4 expected = new(2, -3, -4, 5);

        a.ApplyMatrix4(m);
        AssertClose(expected, a);

        a.Set(X, Y, Z, W);
        m.MakeTranslation(5, 7, 11);
        expected.Set(27, 38, 59, 5);

        a.ApplyMatrix4(m);
        AssertClose(expected, a);

        a.Set(X, Y, Z, W);
        m.Set(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 1, 0);
        expected.Set(2, 3, 4, 4);

        a.ApplyMatrix4(m);
        AssertClose(expected, a);

        a.Set(X, Y, Z, W);
        m.Set(2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47, 53);
        expected.Set(68, 224, 442, 664);

        a.ApplyMatrix4(m);
        AssertClose(expected, a);
    }

    [Fact]
    public void Divide()
    {
        Vector4 a = new(7, 8, 9, 0);
        Vector4 b = new(2, 2, 3, 4);

        a.Divide(b);
        Assert.Equal(3.5f, a.X);
        Assert.Equal(4.0f, a.Y);
        Assert.Equal(3.0f, a.Z);
        Assert.Equal(0.0f, a.W);
    }

    [Fact]
    public void SetFromMatrixPosition()
    {
        Vector4 a = new();
        Matrix4 m = new Matrix4().Set(2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47, 53);

        a.SetFromMatrixPosition(m);
        Assert.Equal(new Vector4(7, 19, 37, 53), a);
    }

    [Fact]
    public void ClampScalar()
    {
        Vector4 a = new(-0.1f, 0.01f, 0.5f, 1.5f);
        Vector4 clamped = new(0.1f, 0.1f, 0.5f, 1.0f);

        a.ClampScalar(0.1f, 1.0f);
        AssertClose(clamped, a);
    }

    [Fact]
    public void Negate()
    {
        Vector4 a = new(X, Y, Z, W);

        a.Negate();
        Assert.Equal(new Vector4(-X, -Y, -Z, -W), a);
    }

    [Fact]
    public void Dot()
    {
        Vector4 a = new(X, Y, Z, W);
        Vector4 b = new(-X, -Y, -Z, -W);
        Vector4 c = new(0, 0, 0, 0);

        float result = a.Dot(b);
        Assert.Equal((-X * X) - (Y * Y) - (Z * Z) - (W * W), result);

        result = a.Dot(c);
        Assert.Equal(0, result);
    }

    [Fact]
    public void ManhattanLength()
    {
        Vector4 a = new(X, 0, 0, 0);
        Vector4 b = new(0, -Y, 0, 0);
        Vector4 c = new(0, 0, Z, 0);
        Vector4 d = new(0, 0, 0, W);
        Vector4 e = new(0, 0, 0, 0);

        Assert.Equal(X, a.ManhattanLength());
        Assert.Equal(Y, b.ManhattanLength());
        Assert.Equal(Z, c.ManhattanLength());
        Assert.Equal(W, d.ManhattanLength());
        Assert.Equal(0, e.ManhattanLength());

        a.Set(X, Y, Z, W);
        Assert.Equal(MathF.Abs(X) + MathF.Abs(Y) + MathF.Abs(Z) + MathF.Abs(W), a.ManhattanLength());
    }

    [Fact]
    public void Normalize()
    {
        Vector4 a = new(X, 0, 0, 0);
        Vector4 b = new(0, -Y, 0, 0);
        Vector4 c = new(0, 0, Z, 0);
        Vector4 d = new(0, 0, 0, -W);

        a.Normalize();
        Assert.Equal(1, a.Length());
        Assert.Equal(1, a.X);

        b.Normalize();
        Assert.Equal(1, b.Length());
        Assert.Equal(-1, b.Y);

        c.Normalize();
        Assert.Equal(1, c.Length());
        Assert.Equal(1, c.Z);

        d.Normalize();
        Assert.Equal(1, d.Length());
        Assert.Equal(-1, d.W);
    }

    [Fact]
    public void SetLength()
    {
        Vector4 a = new(X, 0, 0, 0);
        Assert.Equal(X, a.Length());
        a.SetLength(Y);
        Assert.Equal(Y, a.Length());

        a = new Vector4(0, 0, 0, 0);
        Assert.Equal(0, a.Length());
        a.SetLength(Y);
        Assert.Equal(0, a.Length());
        a.SetLength(float.NaN);
        Assert.True(float.IsNaN(a.Length()));
    }

    [Fact]
    public void EqualsTest()
    {
        Vector4 a = new(X, 0, Z, 0);
        Vector4 b = new(0, -Y, 0, -W);

        Assert.NotEqual(a.X, b.X);
        Assert.NotEqual(a.Y, b.Y);
        Assert.NotEqual(a.Z, b.Z);
        Assert.NotEqual(a.W, b.W);

        Assert.False(a.Equals(b));
        Assert.False(b.Equals(a));

        a.Copy(b);
        Assert.True(a.Equals(b));
        Assert.True(b.Equals(a));
        Assert.True(a.Equals((object)b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void FromArray()
    {
        Vector4 a = new();
        float[] array = [1, 2, 3, 4, 5, 6, 7, 8];

        a.FromArray(array);
        Assert.Equal(new Vector4(1, 2, 3, 4), a);

        a.FromArray(array, 4);
        Assert.Equal(new Vector4(5, 6, 7, 8), a);
    }

    [Fact]
    public void ToArray()
    {
        Vector4 a = new(X, Y, Z, W);

        float[] array = a.ToArray();
        Assert.Equal([X, Y, Z, W], array);

        array = new float[4];
        a.ToArray(array);
        Assert.Equal([X, Y, Z, W], array);

        array = new float[5];
        a.ToArray(array, 1);
        Assert.Equal([0, X, Y, Z, W], array);
    }

    [Fact]
    public void SetXSetYSetZSetW()
    {
        Vector4 a = new();
        a.SetX(X);
        a.SetY(Y);
        a.SetZ(Z);
        a.SetW(W);
        Assert.Equal(new Vector4(X, Y, Z, W), a);
    }

    [Fact]
    public void SetComponentGetComponent()
    {
        Vector4 a = new();
        a.SetComponent(0, 1);
        a.SetComponent(1, 2);
        a.SetComponent(2, 3);
        a.SetComponent(3, 4);
        Assert.Equal(1, a.GetComponent(0));
        Assert.Equal(2, a.GetComponent(1));
        Assert.Equal(3, a.GetComponent(2));
        Assert.Equal(4, a.GetComponent(3));
    }

    [Fact]
    public void SetComponentGetComponentExceptions()
    {
        Vector4 a = new();

        Assert.Throws<ArgumentOutOfRangeException>(() => a.SetComponent(4, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => a.GetComponent(4));
    }

    [Fact]
    public void SetScalarAddScalarSubScalar()
    {
        Vector4 a = new();
        const float s = 3;

        a.SetScalar(s);
        Assert.Equal(new Vector4(s, s, s, s), a);

        a.AddScalar(s);
        Assert.Equal(new Vector4(2 * s, 2 * s, 2 * s, 2 * s), a);

        a.SubScalar(2 * s);
        Assert.Equal(new Vector4(0, 0, 0, 0), a);
    }

    [Fact]
    public void MultiplyScalarDivideScalar()
    {
        Vector4 a = new(X, Y, Z, W);
        Vector4 b = new(-X, -Y, -Z, -W);

        a.MultiplyScalar(-2);
        Assert.Equal(new Vector4(X * -2, Y * -2, Z * -2, W * -2), a);

        b.MultiplyScalar(-2);
        Assert.Equal(new Vector4(2 * X, 2 * Y, 2 * Z, 2 * W), b);

        a.DivideScalar(-2);
        Assert.Equal(new Vector4(X, Y, Z, W), a);

        b.DivideScalar(-2);
        Assert.Equal(new Vector4(-X, -Y, -Z, -W), b);
    }

    [Fact]
    public void MinMaxClamp()
    {
        Vector4 a = new(X, Y, Z, W);
        Vector4 b = new(-X, -Y, -Z, -W);
        Vector4 c = new();

        c.Copy(a).Min(b);
        Assert.Equal(new Vector4(-X, -Y, -Z, -W), c);

        c.Copy(a).Max(b);
        Assert.Equal(new Vector4(X, Y, Z, W), c);

        c.Set(-2 * X, 2 * Y, -2 * Z, 2 * W);
        c.Clamp(b, a);
        Assert.Equal(new Vector4(-X, Y, -Z, W), c);
    }

    [Fact]
    public void LengthLengthSq()
    {
        Vector4 a = new(X, 0, 0, 0);
        Vector4 b = new(0, -Y, 0, 0);
        Vector4 c = new(0, 0, Z, 0);
        Vector4 d = new(0, 0, 0, W);
        Vector4 e = new(0, 0, 0, 0);

        Assert.Equal(X, a.Length());
        Assert.Equal(X * X, a.LengthSq());
        Assert.Equal(Y, b.Length());
        Assert.Equal(Y * Y, b.LengthSq());
        Assert.Equal(Z, c.Length());
        Assert.Equal(Z * Z, c.LengthSq());
        Assert.Equal(W, d.Length());
        Assert.Equal(W * W, d.LengthSq());
        Assert.Equal(0, e.Length());
        Assert.Equal(0, e.LengthSq());

        a.Set(X, Y, Z, W);
        Assert.Equal(MathF.Sqrt((X * X) + (Y * Y) + (Z * Z) + (W * W)), a.Length());
        Assert.Equal((X * X) + (Y * Y) + (Z * Z) + (W * W), a.LengthSq());
    }

    [Fact]
    public void LerpClone()
    {
        Vector4 a = new(X, 0, Z, 0);
        Vector4 b = new(0, -Y, 0, -W);

        Assert.True(a.Lerp(a, 0).Equals(a.Lerp(a, 0.5f)));
        Assert.True(a.Lerp(a, 0).Equals(a.Lerp(a, 1)));

        Assert.True(a.Clone().Lerp(b, 0).Equals(a));

        Assert.Equal(X * 0.5f, a.Clone().Lerp(b, 0.5f).X);
        Assert.Equal(-Y * 0.5f, a.Clone().Lerp(b, 0.5f).Y);
        Assert.Equal(Z * 0.5f, a.Clone().Lerp(b, 0.5f).Z);
        Assert.Equal(-W * 0.5f, a.Clone().Lerp(b, 0.5f).W);

        Assert.True(a.Clone().Lerp(b, 1).Equals(b));
    }

    [Fact]
    public void Iterable()
    {
        Vector4 v = new(0, 0.3f, 0.7f, 1);
        (float v0, float v1, float v2, float v3) = v;
        Assert.Equal(0, v0);
        Assert.Equal(0.3f, v1);
        Assert.Equal(0.7f, v2);
        Assert.Equal(1, v3);
    }

    // ----- Ravia additions: ported methods the three.js suite does not cover -----

    [Fact]
    public void WidthHeightAliases()
    {
        Vector4 a = new(1, 2, 3, 4);
        Assert.Equal(3, a.Width);
        Assert.Equal(4, a.Height);

        a.Width = 30;
        a.Height = 40;
        Assert.Equal(new Vector4(1, 2, 30, 40), a);
    }

    [Fact]
    public void SetAxisAngleFromQuaternion()
    {
        Quaternion q = new();
        q.SetFromAxisAngle(new Vector3(0, 0, 1), MathF.PI / 2);

        Vector4 a = new();
        a.SetAxisAngleFromQuaternion(q);
        AssertClose(new Vector4(0, 0, 1, MathF.PI / 2), a);

        // Identity: arbitrary axis (1, 0, 0), angle 0.
        a.SetAxisAngleFromQuaternion(new Quaternion());
        AssertClose(new Vector4(1, 0, 0, 0), a);
    }

    [Fact]
    public void SetAxisAngleFromRotationMatrix()
    {
        Vector4 a = new();

        // Identity: arbitrary axis, zero angle.
        a.SetAxisAngleFromRotationMatrix(new Matrix4());
        Assert.Equal(new Vector4(1, 0, 0, 0), a);

        // Generic rotation.
        Matrix4 m = new Matrix4().MakeRotationAxis(new Vector3(0, 1, 0), 0.5f);
        a.SetAxisAngleFromRotationMatrix(m);
        AssertClose(new Vector4(0, 1, 0, 0.5f), a);

        // 180-degree singularities about each axis.
        a.SetAxisAngleFromRotationMatrix(new Matrix4().MakeRotationX(MathF.PI));
        AssertClose(new Vector4(1, 0, 0, MathF.PI), a);

        a.SetAxisAngleFromRotationMatrix(new Matrix4().MakeRotationY(MathF.PI));
        AssertClose(new Vector4(0, 1, 0, MathF.PI), a);

        a.SetAxisAngleFromRotationMatrix(new Matrix4().MakeRotationZ(MathF.PI));
        AssertClose(new Vector4(0, 0, 1, MathF.PI), a);
    }

    [Fact]
    public void RoundingAndClampLength()
    {
        Assert.Equal(new Vector4(-1, 0, 1, 2), new Vector4(-0.5f, 0.5f, 1.5f, 2.2f).Floor());
        Assert.Equal(new Vector4(0, 1, 2, 3), new Vector4(-0.5f, 0.5f, 1.5f, 2.2f).Ceil());
        Assert.Equal(new Vector4(0, 1, 2, 2), new Vector4(-0.5f, 0.5f, 1.5f, 2.2f).Round());
        Assert.Equal(new Vector4(0, 0, 1, 2), new Vector4(-0.5f, 0.5f, 1.5f, 2.2f).RoundToZero());

        Vector4 a = new(0, 0, 0, 10);
        a.ClampLength(1, 2);
        Assert.Equal(new Vector4(0, 0, 0, 2), a);

        Vector4 b = new(1, 1, 1, 1);
        Assert.Equal(1, b.Multiply(new Vector4(2, 2, 2, 2)).Lerp(new Vector4(0, 0, 0, 0), 0.5f).X);
    }

    [Fact]
    public void RandomAndConversions()
    {
        Vector4 a = new();
        a.Random();
        Assert.InRange(a.X, 0, 1);
        Assert.InRange(a.W, 0, 1);

        Vector4 t = (1f, 2f, 3f, 4f);
        System.Numerics.Vector4 n = (System.Numerics.Vector4)t;
        Assert.Equal(new System.Numerics.Vector4(1, 2, 3, 4), n);
        Assert.Equal(t, (Vector4)n);
        Assert.Equal("(1, 2, 3, 4)", t.ToString());
    }

    [Fact]
    public void FromBufferAttribute()
    {
        Vector4 a = new();
        var attr = new Float32BufferAttribute([1, 2, 3, 4, 5, 6, 7, 8], 4);

        a.FromBufferAttribute(attr, 0);
        Assert.Equal(1, a.X);
        Assert.Equal(2, a.Y);
        Assert.Equal(3, a.Z);
        Assert.Equal(4, a.W);

        a.FromBufferAttribute(attr, 1);
        Assert.Equal(5, a.X);
        Assert.Equal(6, a.Y);
        Assert.Equal(7, a.Z);
        Assert.Equal(8, a.W);
    }
}
