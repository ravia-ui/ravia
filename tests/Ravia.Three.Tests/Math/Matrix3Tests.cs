// Ported from three.js r186 (test/unit/src/math/Matrix3.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): isMatrix3. three.js identity() is MakeIdentity() (the static Identity property owns the name).

using Xunit;

namespace Ravia.Three.Tests.Math;

public sealed class Matrix3Tests
{
    internal static bool MatrixEquals(ReadOnlySpan<float> b, ReadOnlySpan<float> a, float tolerance = 0.0001f)
    {
        if (a.Length != b.Length)
        {
            return false;
        }

        for (int i = 0; i < a.Length; i++)
        {
            float delta = MathF.Abs(a[i] - b[i]);
            if (delta > tolerance)
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatrixEquals3(in Matrix3 b, in Matrix3 a, float tolerance = 0.0001f) =>
        MatrixEquals(b.Elements, a.Elements, tolerance);

    private static Matrix4 ToMatrix4(in Matrix3 m3)
    {
        Matrix4 result = new();
        ref FloatBuffer16 re = ref result.Elements;
        ref readonly FloatBuffer9 me = ref m3.Elements;

        re[0] = me[0];
        re[1] = me[1];
        re[2] = me[2];
        re[4] = me[3];
        re[5] = me[4];
        re[6] = me[5];
        re[8] = me[6];
        re[9] = me[7];
        re[10] = me[8];
        return result;
    }

    private static void AssertElements(in Matrix3 m, params float[] expected) =>
        Assert.Equal(expected, ((ReadOnlySpan<float>)m.Elements).ToArray());

    [Fact]
    public void Instancing()
    {
        Matrix3 a = new();
        Assert.Equal(1, a.Determinant());

        Matrix3 b = new Matrix3().Set(0, 1, 2, 3, 4, 5, 6, 7, 8);
        AssertElements(b, 0, 3, 6, 1, 4, 7, 2, 5, 8);
        Assert.False(MatrixEquals3(a, b));

        Matrix3 c = new(0, 1, 2, 3, 4, 5, 6, 7, 8);
        AssertElements(c, 0, 3, 6, 1, 4, 7, 2, 5, 8);
        Assert.False(MatrixEquals3(a, c));

        // default(Matrix3) is all zero; Identity is the identity.
        Assert.Equal(0, default(Matrix3).Determinant());
        Assert.Equal(new Matrix3(), Matrix3.Identity);
    }

    [Fact]
    public void Set()
    {
        Matrix3 b = new();
        Assert.Equal(1, b.Determinant());

        b.Set(0, 1, 2, 3, 4, 5, 6, 7, 8);
        AssertElements(b, 0, 3, 6, 1, 4, 7, 2, 5, 8);
    }

    [Fact]
    public void Identity()
    {
        Matrix3 b = new Matrix3().Set(0, 1, 2, 3, 4, 5, 6, 7, 8);
        AssertElements(b, 0, 3, 6, 1, 4, 7, 2, 5, 8);

        Matrix3 a = new();
        Assert.False(MatrixEquals3(a, b));

        b.MakeIdentity();
        Assert.True(MatrixEquals3(a, b));
    }

    [Fact]
    public void Clone()
    {
        Matrix3 a = new Matrix3().Set(0, 1, 2, 3, 4, 5, 6, 7, 8);
        Matrix3 b = a.Clone();

        Assert.True(MatrixEquals3(a, b));

        // ensure that it is a true copy
        a.Elements[0] = 2;
        Assert.False(MatrixEquals3(a, b));
    }

    [Fact]
    public void Copy()
    {
        Matrix3 a = new Matrix3().Set(0, 1, 2, 3, 4, 5, 6, 7, 8);
        Matrix3 b = new Matrix3().Copy(a);

        Assert.True(MatrixEquals3(a, b));

        // ensure that it is a true copy
        a.Elements[0] = 2;
        Assert.False(MatrixEquals3(a, b));
    }

    [Fact]
    public void SetFromMatrix4()
    {
        Matrix4 a = new Matrix4().Set(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        Matrix3 b = new();
        Matrix3 c = new Matrix3().Set(0, 1, 2, 4, 5, 6, 8, 9, 10);

        b.SetFromMatrix4(a);
        Assert.True(b.Equals(c));
    }

    [Fact]
    public void MultiplyPremultiply()
    {
        // both simply just wrap multiplyMatrices
        Matrix3 a = new Matrix3().Set(2, 3, 5, 7, 11, 13, 17, 19, 23);
        Matrix3 b = new Matrix3().Set(29, 31, 37, 41, 43, 47, 53, 59, 61);

        a.Multiply(b);
        AssertElements(a, 446, 1343, 2491, 486, 1457, 2701, 520, 1569, 2925);

        a.Set(2, 3, 5, 7, 11, 13, 17, 19, 23);
        a.Premultiply(b);
        AssertElements(a, 904, 1182, 1556, 1131, 1489, 1967, 1399, 1845, 2435);
    }

    [Fact]
    public void MultiplyMatrices()
    {
        Matrix3 lhs = new Matrix3().Set(2, 3, 5, 7, 11, 13, 17, 19, 23);
        Matrix3 rhs = new Matrix3().Set(29, 31, 37, 41, 43, 47, 53, 59, 61);
        Matrix3 ans = new();

        ans.MultiplyMatrices(lhs, rhs);
        AssertElements(ans, 446, 1343, 2491, 486, 1457, 2701, 520, 1569, 2925);
    }

    [Fact]
    public void MultiplyScalar()
    {
        Matrix3 b = new Matrix3().Set(0, 1, 2, 3, 4, 5, 6, 7, 8);
        AssertElements(b, 0, 3, 6, 1, 4, 7, 2, 5, 8);

        b.MultiplyScalar(2);
        AssertElements(b, 0 * 2, 3 * 2, 6 * 2, 1 * 2, 4 * 2, 7 * 2, 2 * 2, 5 * 2, 8 * 2);
    }

    [Fact]
    public void Determinant()
    {
        Matrix3 a = new();
        Assert.Equal(1, a.Determinant());

        a.Elements[0] = 2;
        Assert.Equal(2, a.Determinant());

        a.Elements[0] = 0;
        Assert.Equal(0, a.Determinant());

        // calculated via http://www.euclideanspace.com/maths/algebra/matrix/functions/determinant/threeD/index.htm
        a.Set(2, 3, 4, 5, 13, 7, 8, 9, 11);
        Assert.Equal(-73, a.Determinant());
    }

    [Fact]
    public void Invert()
    {
        Matrix3 zero = new Matrix3().Set(0, 0, 0, 0, 0, 0, 0, 0, 0);
        Matrix4 identity4 = new();
        Matrix3 a = new Matrix3().Set(0, 0, 0, 0, 0, 0, 0, 0, 0);
        Matrix3 b = new();

        b.Copy(a).Invert();
        Assert.True(MatrixEquals3(b, zero), "Matrix a is zero matrix");

        Matrix4[] testMatrices =
        [
            new Matrix4().MakeRotationX(0.3f),
            new Matrix4().MakeRotationX(-0.3f),
            new Matrix4().MakeRotationY(0.3f),
            new Matrix4().MakeRotationY(-0.3f),
            new Matrix4().MakeRotationZ(0.3f),
            new Matrix4().MakeRotationZ(-0.3f),
            new Matrix4().MakeScale(1, 2, 3),
            new Matrix4().MakeScale(1f / 8, 1f / 2, 1f / 3),
        ];

        foreach (Matrix4 m in testMatrices)
        {
            a.SetFromMatrix4(m);
            Matrix3 mInverse3 = b.Copy(a).Invert();
            Matrix4 mInverse = ToMatrix4(mInverse3);

            // the determinant of the inverse should be the reciprocal
            Assert.True(MathF.Abs((a.Determinant() * mInverse3.Determinant()) - 1) < 0.0001f);
            Assert.True(MathF.Abs((m.Determinant() * mInverse.Determinant()) - 1) < 0.0001f);

            Matrix4 mProduct = new Matrix4().MultiplyMatrices(m, mInverse);
            Assert.True(MathF.Abs(mProduct.Determinant() - 1) < 0.0001f);
            Assert.True(MatrixEquals(mProduct.Elements, identity4.Elements));
        }
    }

    [Fact]
    public void Transpose()
    {
        Matrix3 a = new();
        Matrix3 b = a.Clone().Transpose();
        Assert.True(MatrixEquals3(a, b));

        b = new Matrix3().Set(0, 1, 2, 3, 4, 5, 6, 7, 8);
        Matrix3 c = b.Clone().Transpose();
        Assert.False(MatrixEquals3(b, c));
        c.Transpose();
        Assert.True(MatrixEquals3(b, c));
    }

    [Fact]
    public void GetNormalMatrix()
    {
        Matrix3 a = new();
        Matrix4 b = new Matrix4().Set(
            2, 3, 5, 7,
            11, 13, 17, 19,
            23, 29, 31, 37,
            41, 43, 47, 57);
        Matrix3 expected = new Matrix3().Set(
            -1.2857142857142856f, 0.7142857142857143f, 0.2857142857142857f,
            0.7428571428571429f, -0.7571428571428571f, 0.15714285714285714f,
            -0.19999999999999998f, 0.3f, -0.09999999999999999f);

        a.GetNormalMatrix(b);
        Assert.True(MatrixEquals3(a, expected), "Check resulting Matrix3");
    }

    [Fact]
    public void TransposeIntoArray()
    {
        Matrix3 a = new Matrix3().Set(0, 1, 2, 3, 4, 5, 6, 7, 8);
        float[] b = new float[9];

        a.TransposeIntoArray(b);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8], b);
    }

    [Fact]
    public void SetUvTransform()
    {
        Matrix3 a = new Matrix3().Set(
            0.1767766952966369f, 0.17677669529663687f, 0.32322330470336313f,
            -0.17677669529663687f, 0.1767766952966369f, 0.5f,
            0, 0, 1);

        const float centerX = 0.5f, centerY = 0.5f, offsetX = 0, offsetY = 0, repeatX = 0.25f, repeatY = 0.25f;
        const float rotation = 0.7753981633974483f;

        Matrix3 expected = new Matrix3().Set(
            0.1785355940258599f, 0.17500011904519763f, 0.32323214346447127f,
            -0.17500011904519763f, 0.1785355940258599f, 0.4982322625096689f,
            0, 0, 1);

        a.SetUvTransform(offsetX, offsetY, repeatX, repeatY, rotation, centerX, centerY);
        Assert.True(MatrixEquals3(a, expected), "Check direct method");
    }

    [Fact]
    public void MakeTranslation()
    {
        Matrix3 a = new();
        Vector2 b = new(1, 2);
        Matrix3 c = new Matrix3().Set(1, 0, 1, 0, 1, 2, 0, 0, 1);

        a.MakeTranslation(b.X, b.Y);
        Assert.True(MatrixEquals3(a, c));

        a.MakeTranslation(b);
        Assert.True(MatrixEquals3(a, c));
    }

    [Fact]
    public void EqualsTest()
    {
        Matrix3 a = new Matrix3().Set(0, 1, 2, 3, 4, 5, 6, 7, 8);
        Matrix3 b = new Matrix3().Set(0, -1, 2, 3, 4, 5, 6, 7, 8);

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
        Matrix3 b = new();
        b.FromArray([0, 1, 2, 3, 4, 5, 6, 7, 8]);
        AssertElements(b, 0, 1, 2, 3, 4, 5, 6, 7, 8);

        b = new Matrix3();
        b.FromArray([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18], 10);
        AssertElements(b, 10, 11, 12, 13, 14, 15, 16, 17, 18);
    }

    [Fact]
    public void ToArray()
    {
        Matrix3 a = new Matrix3().Set(1, 2, 3, 4, 5, 6, 7, 8, 9);
        float[] noOffset = [1, 4, 7, 2, 5, 8, 3, 6, 9];
        float[] withOffset = [0, 1, 4, 7, 2, 5, 8, 3, 6, 9];

        float[] array = a.ToArray();
        Assert.Equal(noOffset, array);

        array = new float[9];
        a.ToArray(array);
        Assert.Equal(noOffset, array);

        array = new float[10];
        a.ToArray(array, 1);
        Assert.Equal(withOffset, array);
    }

    // ----- Ravia additions: ported methods the three.js suite does not cover -----

    [Fact]
    public void ExtractBasis()
    {
        Matrix3 m = new Matrix3().Set(1, 2, 3, 4, 5, 6, 7, 8, 9);
        Vector3 x = default, y = default, z = default;

        m.ExtractBasis(ref x, ref y, ref z);
        Assert.Equal(new Vector3(1, 4, 7), x);
        Assert.Equal(new Vector3(2, 5, 8), y);
        Assert.Equal(new Vector3(3, 6, 9), z);
    }

    [Fact]
    public void MakeRotationAndScale()
    {
        Matrix3 m = new Matrix3().MakeRotation(MathF.PI / 2);
        Vector2 v = new(1, 0);
        v.ApplyMatrix3(m);
        Assert.Equal(0, v.X, 6);
        Assert.Equal(1, v.Y, 6);

        m.MakeScale(2, 3);
        Assert.True(MatrixEquals3(m, new Matrix3().Set(2, 0, 0, 0, 3, 0, 0, 0, 1)));
    }

#pragma warning disable CS0618 // deprecated three.js r185 methods are still ported
    [Fact]
    public void DeprecatedScaleRotateTranslate()
    {
        Matrix3 m = new();
        m.Scale(2, 3);
        Assert.True(MatrixEquals3(m, new Matrix3().MakeScale(2, 3)));

        m.MakeIdentity().Translate(4, 5);
        Assert.True(MatrixEquals3(m, new Matrix3().MakeTranslation(4, 5)));

        m.MakeIdentity().Rotate(0.5f);
        Assert.True(MatrixEquals3(m, new Matrix3().MakeRotation(-0.5f)));
    }
#pragma warning restore CS0618
}
