// Ported from three.js r186 (test/unit/src/math/Vector2.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): isVector2.
// "iterable" is ported as Deconstruct. setLength() without an argument (NaN in JS) is ported as SetLength(float.NaN).

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Math;

public sealed class Vector2Tests
{
    [Fact]
    public void Instancing()
    {
        Vector2 a = new();
        Assert.Equal(0, a.X);
        Assert.Equal(0, a.Y);

        a = new Vector2(X, Y);
        Assert.Equal(X, a.X);
        Assert.Equal(Y, a.Y);
    }

    [Fact]
    public void Properties()
    {
        Vector2 a = new(0, 0);
        const float width = 100;
        const float height = 200;

        a.Width = width;
        a.Height = height;
        Assert.Equal(width, a.X);
        Assert.Equal(height, a.Y);

        a.Set(width, height);
        Assert.Equal(width, a.Width);
        Assert.Equal(height, a.Height);
    }

    [Fact]
    public void Set()
    {
        Vector2 a = new();
        Assert.Equal(0, a.X);
        Assert.Equal(0, a.Y);

        a.Set(X, Y);
        Assert.Equal(X, a.X);
        Assert.Equal(Y, a.Y);
    }

    [Fact]
    public void Copy()
    {
        Vector2 a = new(X, Y);
        Vector2 b = new();
        b.Copy(a);
        Assert.Equal(X, b.X);
        Assert.Equal(Y, b.Y);

        // ensure that it is a true copy
        a.X = 0;
        a.Y = -1;
        Assert.Equal(X, b.X);
        Assert.Equal(Y, b.Y);
    }

    [Fact]
    public void Add()
    {
        Vector2 a = new(X, Y);
        Vector2 b = new(-X, -Y);

        a.Add(b);
        Assert.Equal(0, a.X);
        Assert.Equal(0, a.Y);

        Vector2 c = new();
        c.AddVectors(b, b);
        Assert.Equal(-2 * X, c.X);
        Assert.Equal(-2 * Y, c.Y);
    }

    [Fact]
    public void AddScaledVector()
    {
        Vector2 a = new(X, Y);
        Vector2 b = new(2, 3);
        const float s = 3;

        a.AddScaledVector(b, s);
        Assert.Equal(X + (b.X * s), a.X);
        Assert.Equal(Y + (b.Y * s), a.Y);
    }

    [Fact]
    public void Sub()
    {
        Vector2 a = new(X, Y);
        Vector2 b = new(-X, -Y);

        a.Sub(b);
        Assert.Equal(2 * X, a.X);
        Assert.Equal(2 * Y, a.Y);

        Vector2 c = new();
        c.SubVectors(a, a);
        Assert.Equal(0, c.X);
        Assert.Equal(0, c.Y);
    }

    [Fact]
    public void ApplyMatrix3()
    {
        Vector2 a = new(X, Y);
        Matrix3 m = new Matrix3().Set(2, 3, 5, 7, 11, 13, 17, 19, 23);

        a.ApplyMatrix3(m);
        Assert.Equal(18, a.X);
        Assert.Equal(60, a.Y);
    }

    [Fact]
    public void Negate()
    {
        Vector2 a = new(X, Y);

        a.Negate();
        Assert.Equal(-X, a.X);
        Assert.Equal(-Y, a.Y);
    }

    [Fact]
    public void Dot()
    {
        Vector2 a = new(X, Y);
        Vector2 b = new(-X, -Y);
        Vector2 c = new();

        float result = a.Dot(b);
        Assert.Equal((-X * X) - (Y * Y), result);

        result = a.Dot(c);
        Assert.Equal(0, result);
    }

    [Fact]
    public void Cross()
    {
        Vector2 a = new(X, Y);
        Vector2 b = new(2 * X, -Y);
        const float answer = -18;
        float crossed = a.Cross(b);

        Assert.True(MathF.Abs(answer - crossed) <= Eps, "Check cross");
    }

    [Fact]
    public void ManhattanLength()
    {
        Vector2 a = new(X, 0);
        Vector2 b = new(0, -Y);
        Vector2 c = new();

        Assert.Equal(X, a.ManhattanLength());
        Assert.Equal(Y, b.ManhattanLength());
        Assert.Equal(0, c.ManhattanLength());

        a.Set(X, Y);
        Assert.Equal(MathF.Abs(X) + MathF.Abs(Y), a.ManhattanLength());
    }

    [Fact]
    public void Normalize()
    {
        Vector2 a = new(X, 0);
        Vector2 b = new(0, -Y);

        a.Normalize();
        Assert.Equal(1, a.Length());
        Assert.Equal(1, a.X);

        b.Normalize();
        Assert.Equal(1, b.Length());
        Assert.Equal(-1, b.Y);
    }

    [Fact]
    public void AngleTo()
    {
        Vector2 a = new(-0.18851655680720186f, 0.9820700116639124f);
        Vector2 b = new(0.18851655680720186f, -0.9820700116639124f);

        // float precision: acos near ±1 loses digits, so compare with a tolerance (three.js asserts exact equality).
        Assert.Equal(0, a.AngleTo(a), 3);
        Assert.Equal(MathF.PI, a.AngleTo(b), 3);

        Vector2 vx = new(1, 0);
        Vector2 vy = new(0, 1);

        Assert.Equal(MathF.PI / 2, vx.AngleTo(vy));
        Assert.Equal(MathF.PI / 2, vy.AngleTo(vx));

        Assert.True(MathF.Abs(vx.AngleTo(new Vector2(1, 1)) - (MathF.PI / 4)) < 0.0000001f);
    }

    [Fact]
    public void SetLength()
    {
        Vector2 a = new(X, 0);
        Assert.Equal(X, a.Length());
        a.SetLength(Y);
        Assert.Equal(Y, a.Length());

        a = new Vector2(0, 0);
        Assert.Equal(0, a.Length());
        a.SetLength(Y);
        Assert.Equal(0, a.Length());
        a.SetLength(float.NaN);
        Assert.True(float.IsNaN(a.Length()));
    }

    [Fact]
    public void EqualsTest()
    {
        Vector2 a = new(X, 0);
        Vector2 b = new(0, -Y);

        Assert.NotEqual(a.X, b.X);
        Assert.NotEqual(a.Y, b.Y);

        Assert.False(a.Equals(b));
        Assert.False(b.Equals(a));

        a.Copy(b);
        Assert.Equal(a.X, b.X);
        Assert.Equal(a.Y, b.Y);

        Assert.True(a.Equals(b));
        Assert.True(b.Equals(a));
    }

    [Fact]
    public void FromArray()
    {
        Vector2 a = new();
        float[] array = [1, 2, 3, 4];

        a.FromArray(array);
        Assert.Equal(1, a.X);
        Assert.Equal(2, a.Y);

        a.FromArray(array, 2);
        Assert.Equal(3, a.X);
        Assert.Equal(4, a.Y);
    }

    [Fact]
    public void ToArray()
    {
        Vector2 a = new(X, Y);

        float[] array = a.ToArray();
        Assert.Equal(X, array[0]);
        Assert.Equal(Y, array[1]);

        array = new float[2];
        a.ToArray(array);
        Assert.Equal(X, array[0]);
        Assert.Equal(Y, array[1]);

        array = new float[3];
        a.ToArray(array, 1);
        Assert.Equal(0, array[0]);
        Assert.Equal(X, array[1]);
        Assert.Equal(Y, array[2]);
    }

    [Fact]
    public void SetXSetY()
    {
        Vector2 a = new();
        Assert.Equal(0, a.X);
        Assert.Equal(0, a.Y);

        a.SetX(X);
        a.SetY(Y);
        Assert.Equal(X, a.X);
        Assert.Equal(Y, a.Y);
    }

    [Fact]
    public void SetComponentGetComponent()
    {
        Vector2 a = new();
        Assert.Equal(0, a.X);
        Assert.Equal(0, a.Y);

        a.SetComponent(0, 1);
        a.SetComponent(1, 2);
        Assert.Equal(1, a.GetComponent(0));
        Assert.Equal(2, a.GetComponent(1));
    }

    [Fact]
    public void MultiplyDivideScalar()
    {
        Vector2 a = new(X, Y);
        Vector2 b = new(-X, -Y);

        a.MultiplyScalar(-2);
        Assert.Equal(X * -2, a.X);
        Assert.Equal(Y * -2, a.Y);

        b.MultiplyScalar(-2);
        Assert.Equal(2 * X, b.X);
        Assert.Equal(2 * Y, b.Y);

        a.DivideScalar(-2);
        Assert.Equal(X, a.X);
        Assert.Equal(Y, a.Y);

        b.DivideScalar(-2);
        Assert.Equal(-X, b.X);
        Assert.Equal(-Y, b.Y);
    }

    [Fact]
    public void MinMaxClamp()
    {
        Vector2 a = new(X, Y);
        Vector2 b = new(-X, -Y);
        Vector2 c = new();

        c.Copy(a).Min(b);
        Assert.Equal(-X, c.X);
        Assert.Equal(-Y, c.Y);

        c.Copy(a).Max(b);
        Assert.Equal(X, c.X);
        Assert.Equal(Y, c.Y);

        c.Set(-2 * X, 2 * Y);
        c.Clamp(b, a);
        Assert.Equal(-X, c.X);
        Assert.Equal(Y, c.Y);

        c.Set(-2 * X, 2 * X);
        c.ClampScalar(-X, X);
        Assert.Equal(-X, c.X);
        Assert.Equal(X, c.Y);
    }

    [Fact]
    public void Rounding()
    {
        static Vector2 Floor(float x, float y) => new Vector2(x, y).Floor();
        static Vector2 Ceil(float x, float y) => new Vector2(x, y).Ceil();
        static Vector2 Round(float x, float y) => new Vector2(x, y).Round();
        static Vector2 RoundToZero(float x, float y) => new Vector2(x, y).RoundToZero();

        Assert.Equal(new Vector2(-1, 0), Floor(-0.1f, 0.1f));
        Assert.Equal(new Vector2(-1, 0), Floor(-0.5f, 0.5f));
        Assert.Equal(new Vector2(-1, 0), Floor(-0.9f, 0.9f));

        Assert.Equal(new Vector2(0, 1), Ceil(-0.1f, 0.1f));
        Assert.Equal(new Vector2(0, 1), Ceil(-0.5f, 0.5f));
        Assert.Equal(new Vector2(0, 1), Ceil(-0.9f, 0.9f));

        Assert.Equal(new Vector2(0, 0), Round(-0.1f, 0.1f));
        Assert.Equal(new Vector2(0, 1), Round(-0.5f, 0.5f));
        Assert.Equal(new Vector2(-1, 1), Round(-0.9f, 0.9f));

        Assert.Equal(new Vector2(0, 0), RoundToZero(-0.1f, 0.1f));
        Assert.Equal(new Vector2(0, 0), RoundToZero(-0.5f, 0.5f));
        Assert.Equal(new Vector2(0, 0), RoundToZero(-0.9f, 0.9f));
        Assert.Equal(new Vector2(-1, 1), RoundToZero(-1.1f, 1.1f));
        Assert.Equal(new Vector2(-1, 1), RoundToZero(-1.5f, 1.5f));
        Assert.Equal(new Vector2(-1, 1), RoundToZero(-1.9f, 1.9f));
    }

    [Fact]
    public void LengthLengthSq()
    {
        Vector2 a = new(X, 0);
        Vector2 b = new(0, -Y);
        Vector2 c = new();

        Assert.Equal(X, a.Length());
        Assert.Equal(X * X, a.LengthSq());
        Assert.Equal(Y, b.Length());
        Assert.Equal(Y * Y, b.LengthSq());
        Assert.Equal(0, c.Length());
        Assert.Equal(0, c.LengthSq());

        a.Set(X, Y);
        Assert.Equal(MathF.Sqrt((X * X) + (Y * Y)), a.Length());
        Assert.Equal((X * X) + (Y * Y), a.LengthSq());
    }

    [Fact]
    public void DistanceToDistanceToSquared()
    {
        Vector2 a = new(X, 0);
        Vector2 b = new(0, -Y);
        Vector2 c = new();

        Assert.Equal(X, a.DistanceTo(c));
        Assert.Equal(X * X, a.DistanceToSquared(c));

        Assert.Equal(Y, b.DistanceTo(c));
        Assert.Equal(Y * Y, b.DistanceToSquared(c));
    }

    [Fact]
    public void LerpClone()
    {
        Vector2 a = new(X, 0);
        Vector2 b = new(0, -Y);

        Assert.True(a.Lerp(a, 0).Equals(a.Lerp(a, 0.5f)));
        Assert.True(a.Lerp(a, 0).Equals(a.Lerp(a, 1)));

        Vector2 c = a.Clone();
        Assert.True(c.Lerp(b, 0).Equals(a));

        c = a.Clone();
        Assert.Equal(X * 0.5f, c.Lerp(b, 0.5f).X);

        c = a.Clone();
        Assert.Equal(-Y * 0.5f, c.Lerp(b, 0.5f).Y);

        c = a.Clone();
        Assert.True(c.Lerp(b, 1).Equals(b));
    }

    [Fact]
    public void SetComponentGetComponentExceptions()
    {
        Vector2 a = new(0, 0);

        Assert.Throws<ArgumentOutOfRangeException>(() => a.SetComponent(2, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => a.GetComponent(2));
    }

    [Fact]
    public void SetScalarAddScalarSubScalar()
    {
        Vector2 a = new(1, 1);
        const float s = 3;

        a.SetScalar(s);
        Assert.Equal(s, a.X);
        Assert.Equal(s, a.Y);

        a.AddScalar(s);
        Assert.Equal(2 * s, a.X);
        Assert.Equal(2 * s, a.Y);

        a.SubScalar(2 * s);
        Assert.Equal(0, a.X);
        Assert.Equal(0, a.Y);
    }

    [Fact]
    public void MultiplyDivide()
    {
        Vector2 a = new(X, Y);
        Vector2 b = new(2 * X, 2 * Y);
        Vector2 c = new(4 * X, 4 * Y);

        a.Multiply(b);
        Assert.Equal(X * b.X, a.X);
        Assert.Equal(Y * b.Y, a.Y);

        b.Divide(c);
        Assert.Equal(0.5f, b.X);
        Assert.Equal(0.5f, b.Y);
    }

    [Fact]
    public void Iterable()
    {
        Vector2 v = new(0, 1);
        (float v0, float v1) = v;
        Assert.Equal(0, v0);
        Assert.Equal(1, v1);
    }
    // ----- Ravia additions: ported methods the three.js suite does not cover -----

    [Fact]
    public void AngleAndRotateAround()
    {
        Assert.Equal(0, new Vector2(1, 0).Angle(), 6);
        Assert.Equal(MathF.PI / 2, new Vector2(0, 1).Angle(), 6);
        Assert.Equal(3 * MathF.PI / 2, new Vector2(0, -1).Angle(), 5);

        Vector2 a = new(2, 1);
        a.RotateAround(new Vector2(1, 1), MathF.PI / 2);
        Assert.Equal(1, a.X, 5);
        Assert.Equal(2, a.Y, 5);
    }

    [Fact]
    public void ClampLengthLerpVectorsManhattanDistance()
    {
        Vector2 a = new(0, 10);
        a.ClampLength(1, 2);
        Assert.Equal(new Vector2(0, 2), a);
        Assert.Equal(new Vector2(0, 0), new Vector2().ClampLength(1, 2));

        Vector2 b = new Vector2().LerpVectors(new Vector2(0, 0), new Vector2(4, 8), 0.25f);
        Assert.Equal(new Vector2(1, 2), b);

        Assert.Equal(X + Y, new Vector2(X, Y).ManhattanDistanceTo(new Vector2(0, 0)));
    }

    [Fact]
    public void RandomAndConversions()
    {
        Vector2 a = new();
        a.Random();
        Assert.InRange(a.X, 0, 1);
        Assert.InRange(a.Y, 0, 1);

        Vector2 t = (1f, 2f);
        System.Numerics.Vector2 n = (System.Numerics.Vector2)t;
        Assert.Equal(new System.Numerics.Vector2(1, 2), n);
        Assert.Equal(t, (Vector2)n);
        Assert.Equal("(1, 2)", t.ToString());
        Assert.True(t.Equals((object)new Vector2(1, 2)));
        Assert.Equal(t.GetHashCode(), new Vector2(1, 2).GetHashCode());
    }

    [Fact]
    public void FromBufferAttribute()
    {
        Vector2 a = new();
        var attr = new Float32BufferAttribute([1, 2, 3, 4], 2);

        a.FromBufferAttribute(attr, 0);
        Assert.Equal(1, a.X);
        Assert.Equal(2, a.Y);

        a.FromBufferAttribute(attr, 1);
        Assert.Equal(3, a.X);
        Assert.Equal(4, a.Y);
    }
}
