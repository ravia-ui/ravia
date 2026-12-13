// Ported from three.js r186 (test/unit/src/math/Quaternion.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): isQuaternion, properties/_onChange/_onChangeCallback (no onChange, plan A5; the x/y/z/w
// tests keep their non-callback assertions), toJSON. "iterable" is ported as Deconstruct.
// three.js identity() is MakeIdentity() (the static Identity property owns the name).
// Float precision: Number.EPSILON tolerances of the slerp skeleton become FloatEps (single precision).

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Math;

public sealed class QuaternionTests
{
    private const float FloatEps = 1e-6f;

    private static readonly EulerOrder[] Orders = [EulerOrder.XYZ, EulerOrder.YXZ, EulerOrder.ZXY, EulerOrder.ZYX, EulerOrder.YZX, EulerOrder.XZY];
    private static readonly Euler EulerAngles = new(0.1f, -0.3f, 0.25f);

    private static Quaternion QSub(in Quaternion a, in Quaternion b)
    {
        Quaternion result = new();
        result.Copy(a);
        result.X -= b.X;
        result.Y -= b.Y;
        result.Z -= b.Z;
        result.W -= b.W;
        return result;
    }

    private readonly record struct SlerpResult(float X, float Y, float Z, float W, float Length, float DotA, float DotB)
    {
        public bool IsEqual(float x, float y, float z, float w, float maxError = FloatEps) =>
            MathF.Abs(x - X) <= maxError && MathF.Abs(y - Y) <= maxError && MathF.Abs(z - Z) <= maxError && MathF.Abs(w - W) <= maxError;
    }

    private static SlerpResult DoSlerpObject(float[] aArr, float[] bArr, float t)
    {
        Quaternion a = new Quaternion().FromArray(aArr),
            b = new Quaternion().FromArray(bArr),
            c = new Quaternion().FromArray(aArr);

        c.Slerp(b, t);
        return new SlerpResult(c.X, c.Y, c.Z, c.W, c.Length(), c.Dot(a), c.Dot(b));
    }

    private static SlerpResult DoSlerpArray(float[] a, float[] b, float t)
    {
        float[] result = [0, 0, 0, 0];
        Quaternion.SlerpFlat(result, 0, a, 0, b, 0, t);

        static float ArrDot(float[] a, float[] b) => (a[0] * b[0]) + (a[1] * b[1]) + (a[2] * b[2]) + (a[3] * b[3]);

        return new SlerpResult(result[0], result[1], result[2], result[3], MathF.Sqrt(ArrDot(result, result)), ArrDot(result, a), ArrDot(result, b));
    }

    private static void SlerpTestSkeleton(Func<float[], float[], float, SlerpResult> doSlerp, float maxError)
    {
        float[] a = [0.6753410084407496f, 0.4087830051091744f, 0.32856700410659473f, 0.5185120064806223f];
        float[] b = [0.6602792107657797f, 0.43647413932562285f, 0.35119011210236006f, 0.5001871596632682f];

        bool IsNormal(SlerpResult result) => MathF.Abs(1 - result.Length) <= maxError;

        SlerpResult result = doSlerp(a, b, 0);
        Assert.True(result.IsEqual(a[0], a[1], a[2], a[3], maxError), "Exactly A @ t = 0");

        result = doSlerp(a, b, 1);
        Assert.True(result.IsEqual(b[0], b[1], b[2], b[3], maxError), "Exactly B @ t = 1");

        result = doSlerp(a, b, 0.5f);
        Assert.True(MathF.Abs(result.DotA - result.DotB) <= maxError, "Symmetry at 0.5");
        Assert.True(IsNormal(result), "Approximately normal (at 0.5)");

        result = doSlerp(a, b, 0.25f);
        Assert.True(result.DotA > result.DotB, "Interpolating at 0.25");
        Assert.True(IsNormal(result), "Approximately normal (at 0.25)");

        result = doSlerp(a, b, 0.75f);
        Assert.True(result.DotA < result.DotB, "Interpolating at 0.75");
        Assert.True(IsNormal(result), "Approximately normal (at 0.75)");

        float d = MathF.Sqrt(0.5f);

        result = doSlerp([1, 0, 0, 0], [0, 0, 1, 0], 0.5f);
        Assert.True(result.IsEqual(d, 0, d, 0), "X/Z diagonal from axes");
        Assert.True(IsNormal(result), "Approximately normal (X/Z diagonal)");

        result = doSlerp([0, d, 0, d], [0, -d, 0, d], 0.5f);
        Assert.True(result.IsEqual(0, 0, 0, 1), "W-Unit from diagonals");
        Assert.True(IsNormal(result), "Approximately normal (W-Unit)");
    }

    private static Euler ChangeEulerOrder(in Euler euler, EulerOrder order) => new(euler.X, euler.Y, euler.Z, order);

    private static void AssertClose(in Quaternion expected, in Quaternion actual, float tolerance = Eps)
    {
        Assert.True(MathF.Abs(actual.X - expected.X) <= tolerance, $"Check x: {actual.X} vs {expected.X}");
        Assert.True(MathF.Abs(actual.Y - expected.Y) <= tolerance, $"Check y: {actual.Y} vs {expected.Y}");
        Assert.True(MathF.Abs(actual.Z - expected.Z) <= tolerance, $"Check z: {actual.Z} vs {expected.Z}");
        Assert.True(MathF.Abs(actual.W - expected.W) <= tolerance, $"Check w: {actual.W} vs {expected.W}");
    }

    [Fact]
    public void Instancing()
    {
        Quaternion a = new();
        Assert.Equal(new Quaternion(0, 0, 0, 1), a);

        a = new Quaternion(X, Y, Z, W);
        Assert.Equal(X, a.X);
        Assert.Equal(Y, a.Y);
        Assert.Equal(Z, a.Z);
        Assert.Equal(W, a.W);

        // default(Quaternion) is all zero; Identity is (0, 0, 0, 1).
        Assert.Equal(0, default(Quaternion).W);
        Assert.Equal(new Quaternion(), Quaternion.Identity);
    }

    [Fact]
    public void Slerp()
    {
        SlerpTestSkeleton(DoSlerpObject, FloatEps);
    }

    [Fact]
    public void SlerpFlat()
    {
        SlerpTestSkeleton(DoSlerpArray, FloatEps);
    }

    [Fact]
    public void XYZW()
    {
        Quaternion a = new();
        Assert.Equal(0, a.X);
        Assert.Equal(1, a.W);

        a = new Quaternion(1, 2, 3);
        Assert.Equal(1, a.X);
        Assert.Equal(2, a.Y);
        Assert.Equal(3, a.Z);
        Assert.Equal(1, a.W);

        a = new Quaternion(4, 5, 6, 1);
        Assert.Equal(4, a.X);
        Assert.Equal(5, a.Y);
        Assert.Equal(6, a.Z);
        Assert.Equal(1, a.W);

        a = new Quaternion(7, 8, 9);
        a.X = 10;
        a.Y = 11;
        a.Z = 12;
        a.W = 13;
        Assert.Equal(new Quaternion(10, 11, 12, 13), a);
    }

    [Fact]
    public void Set()
    {
        Quaternion a = new();
        Assert.Equal(new Quaternion(0, 0, 0, 1), a);

        a.Set(X, Y, Z, W);
        Assert.Equal(new Quaternion(X, Y, Z, W), a);
    }

    [Fact]
    public void Clone()
    {
        Quaternion a = new Quaternion().Clone();
        Assert.Equal(new Quaternion(0, 0, 0, 1), a);

        Quaternion b = a.Set(X, Y, Z, W).Clone();
        Assert.Equal(new Quaternion(X, Y, Z, W), b);
    }

    [Fact]
    public void Copy()
    {
        Quaternion a = new(X, Y, Z, W);
        Quaternion b = new Quaternion().Copy(a);
        Assert.Equal(new Quaternion(X, Y, Z, W), b);

        // ensure that it is a true copy
        a.X = 0;
        a.Y = -1;
        a.Z = 0;
        a.W = -1;
        Assert.Equal(X, b.X);
        Assert.Equal(Y, b.Y);
    }

    [Fact]
    public void SetFromEulerSetFromQuaternion()
    {
        Vector3[] angles = [new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1)];

        // set Quaternion from Euler, then set Euler from Quaternion: test whether we get the same angles back
        foreach (EulerOrder order in Orders)
        {
            foreach (Vector3 angle in angles)
            {
                Quaternion q = new Quaternion().SetFromEuler(new Euler(angle.X, angle.Y, angle.Z, order));
                Euler eulers2 = new Euler().SetFromQuaternion(q, order);
                Vector3 newAngle = new(eulers2.X, eulers2.Y, eulers2.Z);
                Assert.True(newAngle.DistanceTo(angle) < 0.001f);
            }
        }
    }

    [Fact]
    public void SetFromAxisAngle()
    {
        // TODO: find cases to validate.
        Quaternion zero = new();

        Quaternion a = new Quaternion().SetFromAxisAngle(new Vector3(1, 0, 0), 0);
        Assert.True(a.Equals(zero));
        a = new Quaternion().SetFromAxisAngle(new Vector3(0, 1, 0), 0);
        Assert.True(a.Equals(zero));
        a = new Quaternion().SetFromAxisAngle(new Vector3(0, 0, 1), 0);
        Assert.True(a.Equals(zero));

        Quaternion b1 = new Quaternion().SetFromAxisAngle(new Vector3(1, 0, 0), MathF.PI);
        Assert.False(a.Equals(b1));
        Quaternion b2 = new Quaternion().SetFromAxisAngle(new Vector3(1, 0, 0), -MathF.PI);
        Assert.False(a.Equals(b2));

        b1.Multiply(b2);

        // float precision: cos(PI / 2) is ~-4.4e-8 in float, so compare with a tolerance (three.js uses equals()).
        AssertClose(a, b1, FloatEps);
    }

    [Fact]
    public void SetFromEulerSetFromRotationMatrix()
    {
        // ensure euler conversion for Quaternion matches that of Matrix4
        foreach (EulerOrder order in Orders)
        {
            Quaternion q = new Quaternion().SetFromEuler(ChangeEulerOrder(EulerAngles, order));
            Matrix4 m = new Matrix4().MakeRotationFromEuler(ChangeEulerOrder(EulerAngles, order));
            Quaternion q2 = new Quaternion().SetFromRotationMatrix(m);

            Assert.True(QSub(q, q2).Length() < 0.001f);
        }
    }

    [Fact]
    public void SetFromRotationMatrix()
    {
        // contrived examples purely to please the god of code coverage...
        // match conditions in various 'else [if]' blocks
        Quaternion a = new();
        Quaternion q = new Quaternion(-9, -2, 3, -4).Normalize();
        Matrix4 m = new Matrix4().MakeRotationFromQuaternion(q);
        Quaternion expected = new(0.8581163303210332f, 0.19069251784911848f, -0.2860387767736777f, 0.38138503569823695f);

        a.SetFromRotationMatrix(m);
        AssertClose(expected, a);

        q = new Quaternion(-1, -2, 1, -1).Normalize();
        m.MakeRotationFromQuaternion(q);
        expected = new Quaternion(0.37796447300922714f, 0.7559289460184544f, -0.37796447300922714f, 0.37796447300922714f);

        a.SetFromRotationMatrix(m);
        AssertClose(expected, a);
    }

    [Fact]
    public void SetFromUnitVectors()
    {
        Quaternion a = new();
        Vector3 b = new(1, 0, 0);
        Vector3 c = new(0, 1, 0);
        Quaternion expected = new(0, 0, MathF.Sqrt(2) / 2, MathF.Sqrt(2) / 2);

        a.SetFromUnitVectors(b, c);
        AssertClose(expected, a);
    }

    [Fact]
    public void AngleTo()
    {
        Quaternion a = new();
        Quaternion b = new Quaternion().SetFromEuler(new Euler(0, MathF.PI, 0));
        Quaternion c = new Quaternion().SetFromEuler(new Euler(0, MathF.PI * 2, 0));

        // float precision: three.js asserts exact equality.
        Assert.Equal(0, a.AngleTo(a));
        Assert.Equal(MathF.PI, a.AngleTo(b), 5);
        Assert.Equal(0, a.AngleTo(c), 3);
    }

    [Fact]
    public void RotateTowards()
    {
        Quaternion a = new();
        Quaternion b = new Quaternion().SetFromEuler(new Euler(0, MathF.PI, 0));
        Quaternion c = new();

        const float halfPI = MathF.PI * 0.5f;

        a.RotateTowards(b, 0);
        Assert.True(a.Equals(a));

        a.RotateTowards(b, MathF.PI * 2); // test overshoot

        // float precision: b.W = cos(PI / 2) is -4.4e-8 in float (6e-17 in double), so the slerp takes the short path
        // to -b, the same rotation; three.js asserts a.equals(b).
        Assert.True(MathF.Abs(MathF.Abs(a.Dot(b)) - 1) <= FloatEps);

        a.Set(0, 0, 0, 1);
        a.RotateTowards(b, halfPI);
        Assert.True(a.AngleTo(c) - halfPI <= Eps);
    }

    [Fact]
    public void Identity()
    {
        Quaternion a = new();

        a.Set(X, Y, Z, W);
        a.MakeIdentity();

        Assert.Equal(new Quaternion(0, 0, 0, 1), a);
    }

    [Fact]
    public void InvertConjugate()
    {
        Quaternion a = new(X, Y, Z, W);

        // TODO: add better validation here.
        Quaternion b = a.Clone().Conjugate();

        Assert.Equal(a.X, -b.X);
        Assert.Equal(a.Y, -b.Y);
        Assert.Equal(a.Z, -b.Z);
        Assert.Equal(a.W, b.W);

        Assert.Equal(b, a.Clone().Invert());
    }

    [Fact]
    public void Dot()
    {
        Quaternion a = new();
        Quaternion b = new();

        Assert.Equal(1, a.Dot(b));
        a = new Quaternion(1, 2, 3, 1);
        b = new Quaternion(3, 2, 1, 1);

        Assert.Equal(11, a.Dot(b));
    }

    [Fact]
    public void NormalizeLengthLengthSq()
    {
        Quaternion a = new(X, Y, Z, W);

        Assert.NotEqual(1, a.Length());
        Assert.NotEqual(1, a.LengthSq());
        a.Normalize();

        // float precision: three.js asserts exact equality.
        Assert.Equal(1, a.Length(), 6);
        Assert.Equal(1, a.LengthSq(), 6);

        a.Set(0, 0, 0, 0);
        Assert.Equal(0, a.LengthSq());
        Assert.Equal(0, a.Length());
        a.Normalize();
        Assert.Equal(1, a.LengthSq());
        Assert.Equal(1, a.Length());
    }

    [Fact]
    public void MultiplyQuaternionsMultiply()
    {
        Euler[] angles = [new Euler(1, 0, 0), new Euler(0, 1, 0), new Euler(0, 0, 1)];

        Quaternion q1 = new Quaternion().SetFromEuler(ChangeEulerOrder(angles[0], EulerOrder.XYZ));
        Quaternion q2 = new Quaternion().SetFromEuler(ChangeEulerOrder(angles[1], EulerOrder.XYZ));
        Quaternion q3 = new Quaternion().SetFromEuler(ChangeEulerOrder(angles[2], EulerOrder.XYZ));

        Quaternion q = new Quaternion().MultiplyQuaternions(q1, q2).Multiply(q3);

        Matrix4 m1 = new Matrix4().MakeRotationFromEuler(ChangeEulerOrder(angles[0], EulerOrder.XYZ));
        Matrix4 m2 = new Matrix4().MakeRotationFromEuler(ChangeEulerOrder(angles[1], EulerOrder.XYZ));
        Matrix4 m3 = new Matrix4().MakeRotationFromEuler(ChangeEulerOrder(angles[2], EulerOrder.XYZ));

        Matrix4 m = new Matrix4().MultiplyMatrices(m1, m2).Multiply(m3);

        Quaternion qFromM = new Quaternion().SetFromRotationMatrix(m);

        Assert.True(QSub(q, qFromM).Length() < 0.001f);
    }

    [Fact]
    public void Premultiply()
    {
        Quaternion a = new(X, Y, Z, W);
        Quaternion b = new(2 * X, -Y, -2 * Z, W);
        Quaternion expected = new(42, -32, -2, 58);

        a.Premultiply(b);
        AssertClose(expected, a);
    }

    [Fact]
    public void SlerpValues()
    {
        Quaternion a = new Quaternion(X, Y, Z, W).Normalize();
        Quaternion b = new Quaternion(W, X, Y, Z).Normalize();

        Quaternion c = a.Clone().Slerp(b, 0);
        Quaternion d = a.Clone().Slerp(b, 1);

        // float precision: sin(theta) / sin(theta) is not exactly 1 in float.
        AssertClose(a, c, FloatEps);
        AssertClose(b, d, FloatEps);

        float half = MathF.Sqrt(0.5f);

        Quaternion e = new(1, 0, 0, 0);
        Quaternion f = new(0, 0, 1, 0);
        Quaternion expected = new(half, 0, half, 0);
        Quaternion result = e.Clone().Slerp(f, 0.5f);
        AssertClose(expected, result);

        Quaternion g = new(0, half, 0, half);
        Quaternion h = new(0, -half, 0, half);
        expected = new Quaternion(0, 0, 0, 1);
        result = g.Clone().Slerp(h, 0.5f);
        AssertClose(expected, result);
    }

    [Fact]
    public void SlerpQuaternions()
    {
        Quaternion e = new(1, 0, 0, 0);
        Quaternion f = new(0, 0, 1, 0);
        Quaternion expected = new(MathF.Sqrt(0.5f), 0, MathF.Sqrt(0.5f), 0);

        Quaternion a = new();
        a.SlerpQuaternions(e, f, 0.5f);
        AssertClose(expected, a);
    }

    [Fact]
    public void Random()
    {
        Quaternion a = new();

        a.Random();

        Quaternion identity = new();
        Assert.NotEqual(identity, a);

        // float precision: three.js checks against Number.EPSILON.
        Assert.True(1 - a.Length() <= FloatEps, "produces a normalized quaternion");
    }

    [Fact]
    public void EqualsTest()
    {
        Quaternion a = new(X, Y, Z, W);
        Quaternion b = new(-X, -Y, -Z, -W);

        Assert.NotEqual(a.X, b.X);
        Assert.NotEqual(a.Y, b.Y);

        Assert.False(a.Equals(b));
        Assert.False(b.Equals(a));

        a.Copy(b);
        Assert.Equal(a.X, b.X);
        Assert.Equal(a.Y, b.Y);

        Assert.True(a.Equals(b));
        Assert.True(b.Equals(a));
        Assert.True(a.Equals((object)b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void FromArray()
    {
        Quaternion a = new();
        a.FromArray([X, Y, Z, W]);
        Assert.Equal(new Quaternion(X, Y, Z, W), a);

        a.FromArray([0, X, Y, Z, W, 0], 1);
        Assert.Equal(new Quaternion(X, Y, Z, W), a);
    }

    [Fact]
    public void ToArray()
    {
        Quaternion a = new(X, Y, Z, W);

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
    public void MultiplyVector3()
    {
        Euler[] angles = [new Euler(1, 0, 0), new Euler(0, 1, 0), new Euler(0, 0, 1)];

        // ensure euler conversion for Quaternion matches that of Matrix4
        foreach (EulerOrder order in Orders)
        {
            foreach (Euler angle in angles)
            {
                Quaternion q = new Quaternion().SetFromEuler(ChangeEulerOrder(angle, order));
                Matrix4 m = new Matrix4().MakeRotationFromEuler(ChangeEulerOrder(angle, order));

                Vector3 v0 = new(1, 0, 0);
                Vector3 qv = v0.Clone().ApplyQuaternion(q);
                Vector3 mv = v0.Clone().ApplyMatrix4(m);

                Assert.True(qv.DistanceTo(mv) < 0.001f);
            }
        }
    }

    [Fact]
    public void Iterable()
    {
        Quaternion q = new(0, 0.5f, 0.7f, 1);
        (float x, float y, float z, float w) = q;
        Assert.Equal(0, x);
        Assert.Equal(0.5f, y);
        Assert.Equal(0.7f, z);
        Assert.Equal(1, w);
    }

    // ----- Ravia additions: ported methods the three.js suite does not cover -----

    [Fact]
    public void MultiplyQuaternionsFlat()
    {
        Quaternion a = new Quaternion().SetFromEuler(new Euler(0.2f, 0.4f, 0.6f));
        Quaternion b = new Quaternion().SetFromEuler(new Euler(-0.5f, 0.1f, 0.3f));
        Quaternion expected = new Quaternion().MultiplyQuaternions(a, b);

        float[] src = new float[8];
        a.ToArray(src);
        b.ToArray(src, 4);
        float[] dst = new float[5];

        Span<float> returned = Quaternion.MultiplyQuaternionsFlat(dst, 1, src, 0, src, 4);
        Assert.Equal(5, returned.Length);
        AssertClose(expected, new Quaternion().FromArray(dst, 1), FloatEps);
    }

    [Fact]
    public void SlerpFlatEqualAndOppositeInputs()
    {
        float[] dst = new float[4];

        // identical inputs are copied unchanged
        float[] q = [0.5f, 0.5f, 0.5f, 0.5f];
        Quaternion.SlerpFlat(dst, 0, q, 0, q, 0, 0.3f);
        Assert.Equal(q, dst);

        // a negative dot product takes the short path
        Quaternion a = new Quaternion().SetFromAxisAngle(new Vector3(0, 1, 0), 0.2f);
        Quaternion b = new Quaternion().SetFromAxisAngle(new Vector3(0, 1, 0), 0.6f);
        Quaternion negB = new(-b.X, -b.Y, -b.Z, -b.W);
        float[] src0 = a.ToArray();
        float[] src1 = negB.ToArray();
        Quaternion.SlerpFlat(dst, 0, src0, 0, src1, 0, 0.5f);
        Quaternion expected = new Quaternion().SetFromAxisAngle(new Vector3(0, 1, 0), 0.4f);
        AssertClose(expected, new Quaternion().FromArray(dst), FloatEps);

        // Slerp also flips a negative dot product
        Quaternion c = a.Clone().Slerp(negB, 0.5f);
        AssertClose(expected, c, FloatEps);
    }

    [Fact]
    public void SetFromUnitVectorsOpposite()
    {
        Quaternion a = new();
        a.SetFromUnitVectors(new Vector3(1, 0, 0), new Vector3(-1, 0, 0));
        Vector3 v = new Vector3(1, 0, 0).ApplyQuaternion(a);
        Assert.True(v.DistanceTo(new Vector3(-1, 0, 0)) < Eps);

        a.SetFromUnitVectors(new Vector3(0, 0, 1), new Vector3(0, 0, -1));
        v = new Vector3(0, 0, 1).ApplyQuaternion(a);
        Assert.True(v.DistanceTo(new Vector3(0, 0, -1)) < Eps);
    }

    [Fact]
    public void SetFromRotationMatrixAllBranches()
    {
        // trace > 0, m11 largest, m22 largest and m33 largest branches round-trip through the matrix
        Quaternion[] inputs =
        [
            new Quaternion().SetFromAxisAngle(new Vector3(0, 1, 0), 0.3f),
            new Quaternion().SetFromAxisAngle(new Vector3(1, 0, 0), 3f),
            new Quaternion().SetFromAxisAngle(new Vector3(0, 1, 0), 3f),
            new Quaternion().SetFromAxisAngle(new Vector3(0, 0, 1), 3f),
        ];

        foreach (Quaternion input in inputs)
        {
            Matrix4 m = new Matrix4().MakeRotationFromQuaternion(input);
            Quaternion q = new Quaternion().SetFromRotationMatrix(m);
            Assert.True(MathF.Abs(MathF.Abs(q.Dot(input)) - 1) < Eps);
        }
    }

    [Fact]
    public void Conversions()
    {
        Quaternion q = (0.1f, 0.2f, 0.3f, 0.9f);
        System.Numerics.Quaternion n = (System.Numerics.Quaternion)q;
        Assert.Equal(new System.Numerics.Quaternion(0.1f, 0.2f, 0.3f, 0.9f), n);
        Assert.Equal(q, (Quaternion)n);
        Assert.Equal("(1, 2, 3, 4)", new Quaternion(1, 2, 3, 4).ToString());
    }

    [Fact]
    public void FromBufferAttribute()
    {
        Quaternion a = new();
        var attribute = new Float32BufferAttribute(
            [
                0, 0, 0, 1,
                .7f, 0, 0, .7f,
                0, .7f, 0, .7f,
            ],
            4);

        a.FromBufferAttribute(attribute, 0);
        Assert.Equal(0, a.X, Eps);
        Assert.Equal(0, a.Y, Eps);
        Assert.Equal(0, a.Z, Eps);
        Assert.Equal(1, a.W, Eps);

        a.FromBufferAttribute(attribute, 1);
        Assert.Equal(.7f, a.X, Eps);
        Assert.Equal(0, a.Y, Eps);
        Assert.Equal(0, a.Z, Eps);
        Assert.Equal(.7f, a.W, Eps);

        a.FromBufferAttribute(attribute, 2);
        Assert.Equal(0, a.X, Eps);
        Assert.Equal(.7f, a.Y, Eps);
        Assert.Equal(0, a.Z, Eps);
        Assert.Equal(.7f, a.W, Eps);
    }
}
