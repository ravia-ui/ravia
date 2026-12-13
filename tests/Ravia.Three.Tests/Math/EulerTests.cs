// Ported from three.js r186 (test/unit/src/math/Euler.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): isEuler, _onChange, _onChangeCallback, "set/get properties, check callbacks" and
// "clone/copy, check callbacks" callback steps (no onChange, plan A5; their value assertions are kept).
// The x/y/z/order tests keep their non-callback assertions. "iterable" is ported as Deconstruct.
// Orders are EulerOrder values; toArray/fromArray store the order as its numeric value (three.js stores the string).

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Math;

public sealed class EulerTests
{
    private static readonly Euler EulerZero = new(0, 0, 0, EulerOrder.XYZ);
    private static readonly Euler EulerAxyz = new(1, 0, 0, EulerOrder.XYZ);
    private static readonly Euler EulerAzyx = new(0, 1, 0, EulerOrder.ZYX);

    private static bool MatrixEquals4(in Matrix4 a, in Matrix4 b, float tolerance = 0.0001f) =>
        Matrix3Tests.MatrixEquals(a.Elements, b.Elements, tolerance);

    private static bool QuatEquals(in Quaternion a, in Quaternion b, float tolerance = 0.0001f)
    {
        float diff = MathF.Abs(a.X - b.X) + MathF.Abs(a.Y - b.Y) + MathF.Abs(a.Z - b.Z) + MathF.Abs(a.W - b.W);
        return diff < tolerance;
    }

    [Fact]
    public void Instancing()
    {
        Euler a = new();
        Assert.True(a.Equals(EulerZero));
        Assert.False(a.Equals(EulerAxyz));
        Assert.False(a.Equals(EulerAzyx));
    }

    [Fact]
    public void DefaultOrder()
    {
        Assert.Equal(EulerOrder.XYZ, Euler.DefaultOrder);
    }

    [Fact]
    public void XValue()
    {
        Euler a = new();
        Assert.Equal(0, a.X);

        a = new Euler(1, 2, 3);
        Assert.Equal(1, a.X);

        a = new Euler(4, 5, 6, EulerOrder.XYZ);
        Assert.Equal(4, a.X);

        a = new Euler(7, 8, 9, EulerOrder.XYZ);
        a.X = 10;
        Assert.Equal(10, a.X);
    }

    [Fact]
    public void YValue()
    {
        Euler a = new();
        Assert.Equal(0, a.Y);

        a = new Euler(1, 2, 3);
        Assert.Equal(2, a.Y);

        a = new Euler(4, 5, 6, EulerOrder.XYZ);
        Assert.Equal(5, a.Y);

        a = new Euler(7, 8, 9, EulerOrder.XYZ);
        a.Y = 10;
        Assert.Equal(10, a.Y);
    }

    [Fact]
    public void ZValue()
    {
        Euler a = new();
        Assert.Equal(0, a.Z);

        a = new Euler(1, 2, 3);
        Assert.Equal(3, a.Z);

        a = new Euler(4, 5, 6, EulerOrder.XYZ);
        Assert.Equal(6, a.Z);

        a = new Euler(7, 8, 9, EulerOrder.XYZ);
        a.Z = 10;
        Assert.Equal(10, a.Z);
    }

    [Fact]
    public void OrderValue()
    {
        Euler a = new();
        Assert.Equal(Euler.DefaultOrder, a.Order);

        a = new Euler(1, 2, 3);
        Assert.Equal(Euler.DefaultOrder, a.Order);

        a = new Euler(4, 5, 6, EulerOrder.YZX);
        Assert.Equal(EulerOrder.YZX, a.Order);

        a = new Euler(7, 8, 9, EulerOrder.YZX);
        a.Order = EulerOrder.ZXY;
        Assert.Equal(EulerOrder.ZXY, a.Order);
    }

    [Fact]
    public void CloneCopyEquals()
    {
        Euler a = EulerAxyz.Clone();
        Assert.True(a.Equals(EulerAxyz));
        Assert.False(a.Equals(EulerZero));
        Assert.False(a.Equals(EulerAzyx));

        a.Copy(EulerAzyx);
        Assert.True(a.Equals(EulerAzyx));
        Assert.False(a.Equals(EulerAxyz));
        Assert.False(a.Equals(EulerZero));
    }

    [Fact]
    public void QuaternionSetFromEulerEulerSetFromQuaternion()
    {
        Euler[] testValues = [EulerZero, EulerAxyz, EulerAzyx];
        foreach (Euler v in testValues)
        {
            Quaternion q = new Quaternion().SetFromEuler(v);

            Euler v2 = new Euler().SetFromQuaternion(q, v.Order);
            Quaternion q2 = new Quaternion().SetFromEuler(v2);
            Assert.True(QuatEquals(q, q2));
        }
    }

    [Fact]
    public void Matrix4MakeRotationFromEulerEulerSetFromRotationMatrix()
    {
        Euler[] testValues = [EulerZero, EulerAxyz, EulerAzyx];
        foreach (Euler v in testValues)
        {
            Matrix4 m = new Matrix4().MakeRotationFromEuler(v);

            Euler v2 = new Euler().SetFromRotationMatrix(m, v.Order);
            Matrix4 m2 = new Matrix4().MakeRotationFromEuler(v2);
            Assert.True(MatrixEquals4(m, m2, 0.0001f));
        }
    }

    [Fact]
    public void Reorder()
    {
        Euler[] testValues = [EulerZero, EulerAxyz, EulerAzyx];
        foreach (Euler value in testValues)
        {
            Euler v = value;
            Quaternion q = new Quaternion().SetFromEuler(v);

            v.Reorder(EulerOrder.YZX);
            Quaternion q2 = new Quaternion().SetFromEuler(v);
            Assert.True(QuatEquals(q, q2));
            Assert.Equal(EulerOrder.YZX, v.Order);

            v.Reorder(EulerOrder.ZXY);
            Quaternion q3 = new Quaternion().SetFromEuler(v);
            Assert.True(QuatEquals(q, q3));
            Assert.Equal(EulerOrder.ZXY, v.Order);
        }
    }

    [Fact]
    public void SetGetProperties()
    {
        Euler a = new();

        a.X = 1;
        a.Y = 2;
        a.Z = 3;
        a.Order = EulerOrder.ZYX;

        Assert.Equal(1, a.X);
        Assert.Equal(2, a.Y);
        Assert.Equal(3, a.Z);
        Assert.Equal(EulerOrder.ZYX, a.Order);
    }

    [Fact]
    public void CloneCopy()
    {
        Euler b = new(4, 5, 6, EulerOrder.XZY);

        Euler a = b.Clone();
        Assert.True(a.Equals(b), "clone: check if a equals b");

        a = new Euler(1, 2, 3, EulerOrder.ZXY);
        a.Copy(b);
        Assert.True(a.Equals(b), "copy: check if a equals b");
    }

    [Fact]
    public void ToArray()
    {
        const EulerOrder order = EulerOrder.YXZ;
        Euler a = new(X, Y, Z, order);

        float[] array = a.ToArray();
        Assert.Equal([X, Y, Z, (float)order], array);

        array = new float[4];
        a.ToArray(array);
        Assert.Equal([X, Y, Z, (float)order], array);

        array = new float[5];
        a.ToArray(array, 1);
        Assert.Equal([0, X, Y, Z, (float)order], array);
    }

    [Fact]
    public void FromArrayIgnoresInvalidOrder()
    {
        // Not in three.js's suite: an out-of-range order keeps the current one.
        var a = new Euler(0, 0, 0, EulerOrder.YXZ);
        a.FromArray([1f, 2f, 3f, 42f]);
        Assert.Equal(EulerOrder.YXZ, a.Order);
        Assert.Equal(1f, a.X);
    }

    [Fact]
    public void FromArray()
    {
        Euler a = new();
        float[] array = [X, Y, Z];

        a.FromArray(array);
        Assert.Equal(X, a.X);
        Assert.Equal(Y, a.Y);
        Assert.Equal(Z, a.Z);
        Assert.Equal(EulerOrder.XYZ, a.Order);

        a = new Euler();
        array = [X, Y, Z, (float)EulerOrder.ZXY];
        a.FromArray(array);
        Assert.Equal(X, a.X);
        Assert.Equal(Y, a.Y);
        Assert.Equal(Z, a.Z);
        Assert.Equal(EulerOrder.ZXY, a.Order);
    }

    [Fact]
    public void Iterable()
    {
        Euler e = new(0.5f, 0.75f, 1, EulerOrder.YZX);
        (float x, float y, float z, EulerOrder order) = e;
        Assert.Equal(0.5f, x);
        Assert.Equal(0.75f, y);
        Assert.Equal(1, z);
        Assert.Equal(EulerOrder.YZX, order);
    }

    // ----- Ravia additions: ported methods the three.js suite does not cover -----

    [Fact]
    public void SetFromRotationMatrixAllOrdersAndGimbalLock()
    {
        for (int i = 0; i < 6; i++)
        {
            EulerOrder order = (EulerOrder)i;

            // regular case round-trips
            Euler e = new(0.3f, -0.4f, 0.5f, order);
            Matrix4 m = new Matrix4().MakeRotationFromEuler(e);
            Euler back = new Euler().SetFromRotationMatrix(m, order);
            Assert.True(MatrixEquals4(m, new Matrix4().MakeRotationFromEuler(back)), $"order {order}");

            // gimbal lock: the middle angle at +/- 90 degrees still reproduces the matrix
            Euler locked = order switch
            {
                EulerOrder.XYZ or EulerOrder.ZYX => new Euler(0.3f, MathF.PI / 2, 0.2f, order),
                EulerOrder.YXZ or EulerOrder.ZXY => new Euler(MathF.PI / 2, 0.3f, 0.2f, order),
                _ => new Euler(0.3f, 0.2f, MathF.PI / 2, order),
            };
            m.MakeRotationFromEuler(locked);
            back.SetFromRotationMatrix(m, order);
            Assert.True(MatrixEquals4(m, new Matrix4().MakeRotationFromEuler(back), 0.001f), $"locked order {order}");
        }
    }

    [Fact]
    public void SetFromVector3AndOverloads()
    {
        Euler a = new(0, 0, 0, EulerOrder.ZYX);
        a.SetFromVector3(new Vector3(1, 2, 3));
        Assert.Equal(new Euler(1, 2, 3, EulerOrder.ZYX), a);

        a.SetFromVector3(new Vector3(4, 5, 6), EulerOrder.YZX);
        Assert.Equal(new Euler(4, 5, 6, EulerOrder.YZX), a);

        a.Set(7, 8, 9);
        Assert.Equal(new Euler(7, 8, 9, EulerOrder.YZX), a);

        // SetFromRotationMatrix / SetFromQuaternion without an order keep the current one
        Quaternion q = new Quaternion().SetFromEuler(new Euler(0.1f, 0.2f, 0.3f, EulerOrder.YZX));
        a.SetFromQuaternion(q);
        Assert.Equal(EulerOrder.YZX, a.Order);
        Assert.Equal(0.1f, a.X, 5);

        a.SetFromRotationMatrix(new Matrix4().MakeRotationFromQuaternion(q));
        Assert.Equal(0.3f, a.Z, 5);
    }

    [Fact]
    public void EqualityAndConversions()
    {
        Euler a = (1f, 2f, 3f);
        Assert.Equal(new Euler(1, 2, 3, EulerOrder.XYZ), a);

        Euler b = (1f, 2f, 3f, EulerOrder.ZXY);
        Assert.False(a.Equals(b));
        Assert.False(a.Equals((object)b));
        Assert.NotEqual(a.GetHashCode(), new Euler(9, 9, 9).GetHashCode());
        Assert.Equal("(1, 2, 3, ZXY)", b.ToString());

        Vector3 v = new Vector3().SetFromEuler(b);
        Assert.Equal(new Vector3(1, 2, 3), v);
    }
}
