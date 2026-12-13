// Ported from three.js r186 (test/unit/src/math/Matrix4.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): isMatrix4. three.js identity() is MakeIdentity() (the static Identity property owns the name).
// "equals" passes 17 arguments to set() in JS (the 17th is ignored); the port passes 16.

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Math;

public sealed class Matrix4Tests
{
    private static bool MatrixEquals4(in Matrix4 a, in Matrix4 b, float tolerance = 0.0001f) =>
        Matrix3Tests.MatrixEquals(a.Elements, b.Elements, tolerance);

    // from Euler.js
    private static bool EulerEquals(in Euler a, in Euler b, float tolerance = 0.0001f)
    {
        float diff = MathF.Abs(a.X - b.X) + MathF.Abs(a.Y - b.Y) + MathF.Abs(a.Z - b.Z);
        return diff < tolerance;
    }

    private static void AssertElements(in Matrix4 m, params float[] expected) =>
        Assert.Equal(expected, ((ReadOnlySpan<float>)m.Elements).ToArray());

    [Fact]
    public void Instancing()
    {
        Matrix4 a = new();
        Assert.Equal(1, a.Determinant());

        Matrix4 b = new Matrix4().Set(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        AssertElements(b, 0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15);
        Assert.False(MatrixEquals4(a, b));

        Matrix4 c = new(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        AssertElements(c, 0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15);
        Assert.False(MatrixEquals4(a, c));

        // default(Matrix4) is all zero; Identity is the identity.
        Assert.Equal(0, default(Matrix4).Determinant());
        Assert.Equal(new Matrix4(), Matrix4.Identity);
    }

    [Fact]
    public void Set()
    {
        Matrix4 b = new();
        Assert.Equal(1, b.Determinant());

        b.Set(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        AssertElements(b, 0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15);
    }

    [Fact]
    public void Identity()
    {
        Matrix4 b = new Matrix4().Set(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        AssertElements(b, 0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15);

        Matrix4 a = new();
        Assert.False(MatrixEquals4(a, b));

        b.MakeIdentity();
        Assert.True(MatrixEquals4(a, b));
    }

    [Fact]
    public void Clone()
    {
        Matrix4 a = new Matrix4().Set(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        Matrix4 b = a.Clone();

        Assert.True(MatrixEquals4(a, b));

        // ensure that it is a true copy
        a.Elements[0] = 2;
        Assert.False(MatrixEquals4(a, b));
    }

    [Fact]
    public void Copy()
    {
        Matrix4 a = new Matrix4().Set(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        Matrix4 b = new Matrix4().Copy(a);

        Assert.True(MatrixEquals4(a, b));

        // ensure that it is a true copy
        a.Elements[0] = 2;
        Assert.False(MatrixEquals4(a, b));
    }

    [Fact]
    public void SetFromMatrix3()
    {
        Matrix3 a = new Matrix3().Set(
            0, 1, 2,
            3, 4, 5,
            6, 7, 8);
        Matrix4 b = new();
        Matrix4 c = new Matrix4().Set(
            0, 1, 2, 0,
            3, 4, 5, 0,
            6, 7, 8, 0,
            0, 0, 0, 1);

        b.SetFromMatrix3(a);
        Assert.True(b.Equals(c));
    }

    [Fact]
    public void CopyPosition()
    {
        Matrix4 a = new Matrix4().Set(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16);
        Matrix4 b = new Matrix4().Set(1, 2, 3, 0, 5, 6, 7, 0, 9, 10, 11, 0, 13, 14, 15, 16);

        Assert.False(MatrixEquals4(a, b), "a and b initially not equal");

        b.CopyPosition(a);
        Assert.True(MatrixEquals4(a, b), "a and b equal after copyPosition()");
    }

    [Fact]
    public void MakeBasisExtractBasis()
    {
        Vector3[] identityBasis = [new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1)];
        Matrix4 a = new Matrix4().MakeBasis(identityBasis[0], identityBasis[1], identityBasis[2]);
        Matrix4 identity = new();
        Assert.True(MatrixEquals4(a, identity));

        Vector3[][] testBases = [[new Vector3(0, 1, 0), new Vector3(-1, 0, 0), new Vector3(0, 0, 1)]];
        foreach (Vector3[] testBasis in testBases)
        {
            Matrix4 b = new Matrix4().MakeBasis(testBasis[0], testBasis[1], testBasis[2]);
            Vector3[] outBasis = [new Vector3(), new Vector3(), new Vector3()];
            b.ExtractBasis(ref outBasis[0], ref outBasis[1], ref outBasis[2]);

            // check what goes in, is what comes out.
            for (int j = 0; j < outBasis.Length; j++)
            {
                Assert.True(outBasis[j].Equals(testBasis[j]));
            }

            // get the basis out the hard war
            for (int j = 0; j < identityBasis.Length; j++)
            {
                outBasis[j].Copy(identityBasis[j]);
                outBasis[j].ApplyMatrix4(b);
            }

            // did the multiply method of basis extraction work?
            for (int j = 0; j < outBasis.Length; j++)
            {
                Assert.True(outBasis[j].Equals(testBasis[j]));
            }
        }
    }

    [Fact]
    public void MakeRotationFromEulerExtractRotation()
    {
        Euler[] testValues =
        [
            new Euler(0, 0, 0, EulerOrder.XYZ),
            new Euler(1, 0, 0, EulerOrder.XYZ),
            new Euler(0, 1, 0, EulerOrder.ZYX),
            new Euler(0, 0, 0.5f, EulerOrder.YZX),
            new Euler(0, 0, -0.5f, EulerOrder.YZX),
        ];

        for (int i = 0; i < testValues.Length; i++)
        {
            Euler v = testValues[i];

            Matrix4 m = new Matrix4().MakeRotationFromEuler(v);

            Euler v2 = new Euler().SetFromRotationMatrix(m, v.Order);
            Matrix4 m2 = new Matrix4().MakeRotationFromEuler(v2);

            Assert.True(MatrixEquals4(m, m2, Eps), $"makeRotationFromEuler #{i}: original and Euler-derived matrices are equal");
            Assert.True(EulerEquals(v, v2, Eps), $"makeRotationFromEuler #{i}: original and matrix-derived Eulers are equal");

            Matrix4 m3 = new Matrix4().ExtractRotation(m2);
            Euler v3 = new Euler().SetFromRotationMatrix(m3, v.Order);

            Assert.True(MatrixEquals4(m, m3, Eps), $"extractRotation #{i}: original and extracted matrices are equal");
            Assert.True(EulerEquals(v, v3, Eps), $"extractRotation #{i}: original and extracted Eulers are equal");
        }
    }

    [Fact]
    public void LookAt()
    {
        Matrix4 a = new();
        Matrix4 expected = new Matrix4().MakeIdentity();
        Vector3 eye = new(0, 0, 0);
        Vector3 target = new(0, 1, -1);
        Vector3 up = new(0, 1, 0);

        a.LookAt(eye, target, up);
        Euler rotation = new Euler().SetFromRotationMatrix(a);
        Assert.True(MathF.Abs((rotation.X * (180 / MathF.PI)) - 45) < 0.1f, "Check the rotation");

        // eye and target are in the same position
        eye.Copy(target);
        a.LookAt(eye, target, up);
        Assert.True(MatrixEquals4(a, expected), "Check the result for eye == target");

        // up and z are parallel
        eye.Set(0, 1, 0);
        target.Set(0, 0, 0);
        a.LookAt(eye, target, up);
        expected.Set(
            1, 0, 0, 0,
            0, 0.0001f, 1, 0,
            0, -1, 0.0001f, 0,
            0, 0, 0, 1);
        Assert.True(MatrixEquals4(a, expected), "Check the result for when up and z are parallel");
    }

    [Fact]
    public void Multiply()
    {
        Matrix4 lhs = new Matrix4().Set(2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47, 53);
        Matrix4 rhs = new Matrix4().Set(59, 61, 67, 71, 73, 79, 83, 89, 97, 101, 103, 107, 109, 113, 127, 131);

        lhs.Multiply(rhs);
        AssertElements(lhs, 1585, 5318, 10514, 15894, 1655, 5562, 11006, 16634, 1787, 5980, 11840, 17888, 1861, 6246, 12378, 18710);
    }

    [Fact]
    public void Premultiply()
    {
        Matrix4 lhs = new Matrix4().Set(2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47, 53);
        Matrix4 rhs = new Matrix4().Set(59, 61, 67, 71, 73, 79, 83, 89, 97, 101, 103, 107, 109, 113, 127, 131);

        rhs.Premultiply(lhs);
        AssertElements(rhs, 1585, 5318, 10514, 15894, 1655, 5562, 11006, 16634, 1787, 5980, 11840, 17888, 1861, 6246, 12378, 18710);
    }

    [Fact]
    public void MultiplyMatrices()
    {
        Matrix4 lhs = new Matrix4().Set(2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47, 53);
        Matrix4 rhs = new Matrix4().Set(59, 61, 67, 71, 73, 79, 83, 89, 97, 101, 103, 107, 109, 113, 127, 131);
        Matrix4 ans = new();

        ans.MultiplyMatrices(lhs, rhs);
        AssertElements(ans, 1585, 5318, 10514, 15894, 1655, 5562, 11006, 16634, 1787, 5980, 11840, 17888, 1861, 6246, 12378, 18710);
    }

    [Fact]
    public void MultiplyScalar()
    {
        Matrix4 b = new Matrix4().Set(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        AssertElements(b, 0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15);

        b.MultiplyScalar(2);
        AssertElements(b, 0 * 2, 4 * 2, 8 * 2, 12 * 2, 1 * 2, 5 * 2, 9 * 2, 13 * 2, 2 * 2, 6 * 2, 10 * 2, 14 * 2, 3 * 2, 7 * 2, 11 * 2, 15 * 2);
    }

    [Fact]
    public void Determinant()
    {
        Matrix4 a = new();
        Assert.Equal(1, a.Determinant());

        a.Elements[0] = 2;
        Assert.Equal(2, a.Determinant());

        a.Elements[0] = 0;
        Assert.Equal(0, a.Determinant());

        // calculated via http://www.euclideanspace.com/maths/algebra/matrix/functions/determinant/fourD/index.htm
        a.Set(2, 3, 4, 5, -1, -21, -3, -4, 6, 7, 8, 10, -8, -9, -10, -12);
        Assert.Equal(76, a.Determinant());
    }

    [Fact]
    public void DeterminantAffine()
    {
        // for affine matrices (the typical object world matrix), the 3x3 result
        // equals the full 4x4 determinant since the bottom row is [ 0, 0, 0, 1 ]
        Matrix4 a = new();
        Vector3 position = new(5, -2, 3);
        Quaternion quaternion = new Quaternion().SetFromEuler(new Euler(0.1f, -0.7f, 1.3f));

        // translation + rotation + non-uniform scale
        a.Compose(position, quaternion, new Vector3(2, 3, 0.5f));
        Assert.True(MathF.Abs(a.DeterminantAffine() - a.Determinant()) <= Eps, "Affine matrix");

        // reflection (negative scale on one axis flips the winding order)
        a.Compose(position, quaternion, new Vector3(2, 3, -0.5f));
        Assert.True(a.DeterminantAffine() < 0, "Reflection produces a negative determinant");
        Assert.True(MathF.Abs(a.DeterminantAffine() - a.Determinant()) <= Eps, "Reflection matrix");

        // shear
        a.Multiply(new Matrix4().MakeShear(0.5f, 0, 0.2f, 0, 0.7f, 0));
        Assert.True(MathF.Abs(a.DeterminantAffine() - a.Determinant()) <= Eps, "Shear matrix");
    }

    [Fact]
    public void DeterminantAffineProjectiveMatrix()
    {
        // for non-affine (projective) matrices, the bottom row is not [ 0, 0, 0, 1 ]
        // and so the 3x3 result generally differs from the full 4x4 determinant
        Matrix4 a = new Matrix4().MakePerspective(-1, 1, 1, -1, 1, 100);
        Assert.True(MathF.Abs(a.DeterminantAffine() - a.Determinant()) > Eps);
    }

    [Fact]
    public void Transpose()
    {
        Matrix4 a = new();
        Matrix4 b = a.Clone().Transpose();
        Assert.True(MatrixEquals4(a, b));

        b = new Matrix4().Set(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        Matrix4 c = b.Clone().Transpose();
        Assert.False(MatrixEquals4(b, c));
        c.Transpose();
        Assert.True(MatrixEquals4(b, c));
    }

    [Fact]
    public void SetPosition()
    {
        Matrix4 a = new Matrix4().Set(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        Vector3 b = new(-1, -2, -3);
        Matrix4 c = new Matrix4().Set(0, 1, 2, -1, 4, 5, 6, -2, 8, 9, 10, -3, 12, 13, 14, 15);

        a.SetPosition(b);
        Assert.True(MatrixEquals4(a, c));

        Matrix4 d = new Matrix4().Set(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        Matrix4 e = new Matrix4().Set(0, 1, 2, -1, 4, 5, 6, -2, 8, 9, 10, -3, 12, 13, 14, 15);

        d.SetPosition(-1, -2, -3);
        Assert.True(MatrixEquals4(d, e));
    }

    [Fact]
    public void Invert()
    {
        Matrix4 zero = new Matrix4().Set(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        Matrix4 identity = new();

        Matrix4 a = new();
        Matrix4 b = new Matrix4().Set(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

        a.Copy(b).Invert();
        Assert.True(MatrixEquals4(a, zero));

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
            new Matrix4().MakePerspective(-1, 1, 1, -1, 1, 1000),
            new Matrix4().MakePerspective(-16, 16, 9, -9, 0.1f, 10000),
            new Matrix4().MakeTranslation(1, 2, 3),
        ];

        foreach (Matrix4 m in testMatrices)
        {
            Matrix4 mInverse = new Matrix4().Copy(m).Invert();
            Matrix4 mSelfInverse = m.Clone();
            mSelfInverse.Copy(mSelfInverse).Invert();

            // self-inverse should the same as inverse
            Assert.True(MatrixEquals4(mSelfInverse, mInverse));

            // the determinant of the inverse should be the reciprocal
            Assert.True(MathF.Abs((m.Determinant() * mInverse.Determinant()) - 1) < 0.0001f);

            Matrix4 mProduct = new Matrix4().MultiplyMatrices(m, mInverse);

            // the determinant of the identity matrix is 1
            Assert.True(MathF.Abs(mProduct.Determinant() - 1) < 0.0001f);
            Assert.True(MatrixEquals4(mProduct, identity));
        }
    }

    [Fact]
    public void Scale()
    {
        Matrix4 a = new Matrix4().Set(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16);
        Vector3 b = new(2, 3, 4);
        Matrix4 c = new Matrix4().Set(2, 6, 12, 4, 10, 18, 28, 8, 18, 30, 44, 12, 26, 42, 60, 16);

        a.Scale(b);
        Assert.True(MatrixEquals4(a, c));
    }

    [Fact]
    public void GetMaxScaleOnAxis()
    {
        Matrix4 a = new Matrix4().Set(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16);
        float expected = MathF.Sqrt((3 * 3) + (7 * 7) + (11 * 11));

        Assert.True(MathF.Abs(a.GetMaxScaleOnAxis() - expected) <= Eps, "Check result");
    }

    [Fact]
    public void MakeTranslation()
    {
        Matrix4 a = new();
        Vector3 b = new(2, 3, 4);
        Matrix4 c = new Matrix4().Set(1, 0, 0, 2, 0, 1, 0, 3, 0, 0, 1, 4, 0, 0, 0, 1);

        a.MakeTranslation(b.X, b.Y, b.Z);
        Assert.True(MatrixEquals4(a, c));

        a.MakeTranslation(b);
        Assert.True(MatrixEquals4(a, c));
    }

    [Fact]
    public void MakeRotationX()
    {
        Matrix4 a = new();
        float b = MathF.Sqrt(3) / 2;
        Matrix4 c = new Matrix4().Set(1, 0, 0, 0, 0, b, -0.5f, 0, 0, 0.5f, b, 0, 0, 0, 0, 1);

        a.MakeRotationX(MathF.PI / 6);
        Assert.True(MatrixEquals4(a, c));
    }

    [Fact]
    public void MakeRotationY()
    {
        Matrix4 a = new();
        float b = MathF.Sqrt(3) / 2;
        Matrix4 c = new Matrix4().Set(b, 0, 0.5f, 0, 0, 1, 0, 0, -0.5f, 0, b, 0, 0, 0, 0, 1);

        a.MakeRotationY(MathF.PI / 6);
        Assert.True(MatrixEquals4(a, c));
    }

    [Fact]
    public void MakeRotationZ()
    {
        Matrix4 a = new();
        float b = MathF.Sqrt(3) / 2;
        Matrix4 c = new Matrix4().Set(b, -0.5f, 0, 0, 0.5f, b, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);

        a.MakeRotationZ(MathF.PI / 6);
        Assert.True(MatrixEquals4(a, c));
    }

    [Fact]
    public void MakeRotationAxis()
    {
        Vector3 axis = new Vector3(1.5f, 0.0f, 1.0f).Normalize();
        float radians = MathUtils.DegToRad(45);
        Matrix4 a = new Matrix4().MakeRotationAxis(axis, radians);

        Matrix4 expected = new Matrix4().Set(
            0.9098790095958609f, -0.39223227027636803f, 0.13518148560620882f, 0,
            0.39223227027636803f, 0.7071067811865476f, -0.588348405414552f, 0,
            0.13518148560620882f, 0.588348405414552f, 0.7972277715906868f, 0,
            0, 0, 0, 1);

        Assert.True(MatrixEquals4(a, expected), "Check numeric result");
    }

    [Fact]
    public void MakeScale()
    {
        Matrix4 a = new();
        Matrix4 c = new Matrix4().Set(2, 0, 0, 0, 0, 3, 0, 0, 0, 0, 4, 0, 0, 0, 0, 1);

        a.MakeScale(2, 3, 4);
        Assert.True(MatrixEquals4(a, c));
    }

    [Fact]
    public void MakeShear()
    {
        Matrix4 a = new();
        Matrix4 c = new Matrix4().Set(1, 3, 5, 0, 1, 1, 6, 0, 2, 4, 1, 0, 0, 0, 0, 1);

        a.MakeShear(1, 2, 3, 4, 5, 6);
        Assert.True(MatrixEquals4(a, c));
    }

    [Fact]
    public void ComposeDecompose()
    {
        Vector3[] tValues =
        [
            new Vector3(),
            new Vector3(3, 0, 0),
            new Vector3(0, 4, 0),
            new Vector3(0, 0, 5),
            new Vector3(-6, 0, 0),
            new Vector3(0, -7, 0),
            new Vector3(0, 0, -8),
            new Vector3(-2, 5, -9),
            new Vector3(-2, -5, -9),
        ];

        Vector3[] sValues =
        [
            new Vector3(1, 1, 1),
            new Vector3(2, 2, 2),
            new Vector3(1, -1, 1),
            new Vector3(-1, 1, 1),
            new Vector3(1, 1, -1),
            new Vector3(2, -2, 1),
            new Vector3(-1, 2, -2),
            new Vector3(-1, -1, -1),
            new Vector3(-2, -2, -2),
        ];

        Quaternion[] rValues =
        [
            new Quaternion(),
            new Quaternion().SetFromEuler(new Euler(1, 1, 0)),
            new Quaternion().SetFromEuler(new Euler(1, -1, 1)),
            new Quaternion(0, 0.9238795292366128f, 0, 0.38268342717215614f),
        ];

        foreach (Vector3 t in tValues)
        {
            foreach (Vector3 s in sValues)
            {
                foreach (Quaternion r in rValues)
                {
                    Matrix4 m = new Matrix4().Compose(t, r, s);
                    Vector3 t2 = new();
                    Quaternion r2 = new();
                    Vector3 s2 = new();

                    m.Decompose(ref t2, ref r2, ref s2);

                    Matrix4 m2 = new Matrix4().Compose(t2, r2, s2);

                    Assert.True(MatrixEquals4(m, m2));
                }
            }
        }
    }

    [Fact]
    public void MakePerspective()
    {
        Matrix4 a = new Matrix4().MakePerspective(-1, 1, -1, 1, 1, 100);
        Matrix4 expected = new Matrix4().Set(
            1, 0, 0, 0,
            0, -1, 0, 0,
            0, 0, -101f / 99, -200f / 99,
            0, 0, -1, 0);
        Assert.True(MatrixEquals4(a, expected), "Check result");
    }

    [Fact]
    public void MakeOrthographic()
    {
        Matrix4 a = new Matrix4().MakeOrthographic(-1, 1, -1, 1, 1, 100);
        Matrix4 expected = new Matrix4().Set(
            1, 0, 0, 0,
            0, -1, 0, 0,
            0, 0, -2f / 99, -101f / 99,
            0, 0, 0, 1);
        Assert.True(MatrixEquals4(a, expected), "Check result");
    }

    [Fact]
    public void EqualsTest()
    {
        Matrix4 a = new Matrix4().Set(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        Matrix4 b = new Matrix4().Set(0, -1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);

        Assert.False(a.Equals(b), "Check that a does not equal b");
        Assert.False(b.Equals(a), "Check that b does not equal a");

        a.Copy(b);
        Assert.True(a.Equals(b), "Check that a equals b after copy()");
        Assert.True(b.Equals(a), "Check that b equals a after copy()");
        Assert.True(a.Equals((object)b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void FromArray()
    {
        Matrix4 a = new();
        Matrix4 b = new Matrix4().Set(1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15, 4, 8, 12, 16);

        a.FromArray([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        Assert.True(a.Equals(b));
    }

    [Fact]
    public void ToArray()
    {
        Matrix4 a = new Matrix4().Set(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16);
        float[] noOffset = [1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15, 4, 8, 12, 16];
        float[] withOffset = [0, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15, 4, 8, 12, 16];

        float[] array = a.ToArray();
        Assert.Equal(noOffset, array);

        array = new float[16];
        a.ToArray(array);
        Assert.Equal(noOffset, array);

        array = new float[17];
        a.ToArray(array, 1);
        Assert.Equal(withOffset, array);
    }

    // ----- Ravia additions: r186 coordinate systems / reversed depth and other untested paths -----

    [Fact]
    public void MakePerspectiveCoordinateSystemsAndReversedDepth()
    {
        Matrix4 a = new Matrix4().MakePerspective(-1, 1, -1, 1, 1, 100, CoordinateSystem.WebGPU);
        Matrix4 expected = new Matrix4().Set(
            1, 0, 0, 0,
            0, -1, 0, 0,
            0, 0, -100f / 99, -100f / 99,
            0, 0, -1, 0);
        Assert.True(MatrixEquals4(a, expected), "WebGPU");

        a.MakePerspective(-1, 1, -1, 1, 1, 100, CoordinateSystem.WebGL, reversedDepth: true);
        expected.Set(
            1, 0, 0, 0,
            0, -1, 0, 0,
            0, 0, 1f / 99, 100f / 99,
            0, 0, -1, 0);
        Assert.True(MatrixEquals4(a, expected), "reversed depth");

        Assert.Throws<ArgumentOutOfRangeException>(() => new Matrix4().MakePerspective(-1, 1, -1, 1, 1, 100, (CoordinateSystem)1234));
    }

    [Fact]
    public void MakeOrthographicCoordinateSystemsAndReversedDepth()
    {
        Matrix4 a = new Matrix4().MakeOrthographic(-1, 1, -1, 1, 1, 100, CoordinateSystem.WebGPU);
        Matrix4 expected = new Matrix4().Set(
            1, 0, 0, 0,
            0, -1, 0, 0,
            0, 0, -1f / 99, -1f / 99,
            0, 0, 0, 1);
        Assert.True(MatrixEquals4(a, expected), "WebGPU");

        a.MakeOrthographic(-1, 1, -1, 1, 1, 100, CoordinateSystem.WebGPU, reversedDepth: true);
        expected.Set(
            1, 0, 0, 0,
            0, -1, 0, 0,
            0, 0, 1f / 99, 100f / 99,
            0, 0, 0, 1);
        Assert.True(MatrixEquals4(a, expected), "reversed depth");

        Assert.Throws<ArgumentOutOfRangeException>(() => new Matrix4().MakeOrthographic(-1, 1, -1, 1, 1, 100, (CoordinateSystem)1234));
    }

    [Fact]
    public void MakeRotationFromQuaternionMatchesEuler()
    {
        Euler e = new(0.3f, -0.6f, 1.1f, EulerOrder.YXZ);
        Quaternion q = new Quaternion().SetFromEuler(e);

        Matrix4 fromQ = new Matrix4().MakeRotationFromQuaternion(q);
        Matrix4 fromE = new Matrix4().MakeRotationFromEuler(e);
        Assert.True(MatrixEquals4(fromQ, fromE));

        // every Euler order round-trips through the matrix
        for (int order = 0; order < 6; order++)
        {
            Euler eo = new(0.3f, -0.6f, 1.1f, (EulerOrder)order);
            Matrix4 m = new Matrix4().MakeRotationFromEuler(eo);
            Matrix4 mq = new Matrix4().MakeRotationFromQuaternion(new Quaternion().SetFromEuler(eo));
            Assert.True(MatrixEquals4(m, mq), $"order {(EulerOrder)order}");
        }
    }

    [Fact]
    public void SingularMatrices()
    {
        Matrix4 singular = new Matrix4().MakeScale(0, 1, 1);
        Vector3 x = new(9, 9, 9), y = new(9, 9, 9), z = new(9, 9, 9);

        singular.ExtractBasis(ref x, ref y, ref z);
        Assert.Equal(new Vector3(1, 0, 0), x);
        Assert.Equal(new Vector3(0, 1, 0), y);
        Assert.Equal(new Vector3(0, 0, 1), z);

        Matrix4 r = new Matrix4().MakeTranslation(1, 2, 3);
        r.ExtractRotation(singular);
        Assert.True(r.Equals(Matrix4.Identity));

        Vector3 p = default, s = default;
        Quaternion q = default;
        singular.SetPosition(4, 5, 6).Decompose(ref p, ref q, ref s);
        Assert.Equal(new Vector3(4, 5, 6), p);
        Assert.Equal(new Vector3(1, 1, 1), s);
        Assert.Equal(Quaternion.Identity, q);
    }

    [Fact]
    public void NumericsConversion()
    {
        Matrix4 m = new Matrix4().Compose(new Vector3(1, 2, 3), new Quaternion().SetFromEuler(new Euler(0.1f, 0.2f, 0.3f)), new Vector3(1, 2, 3));
        System.Numerics.Matrix4x4 n = (System.Numerics.Matrix4x4)m;
        Assert.Equal(new System.Numerics.Vector3(1, 2, 3), n.Translation);

        // System.Numerics transforms row vectors: the same point lands in the same place.
        Vector3 p = new Vector3(0.5f, -1, 2).ApplyMatrix4(m);
        System.Numerics.Vector3 pn = System.Numerics.Vector3.Transform(new System.Numerics.Vector3(0.5f, -1, 2), n);
        Assert.Equal(p.X, pn.X, 4);
        Assert.Equal(p.Y, pn.Y, 4);
        Assert.Equal(p.Z, pn.Z, 4);

        Assert.True(((Matrix4)n).Equals(m));
        Assert.StartsWith("[", m.ToString(), StringComparison.Ordinal);
    }
    [Fact]
    public void SteadyStateMathAllocatesZeroBytes()
    {
        static float Work()
        {
            Vector3 position = new(1, 2, 3), scale = new(1, 2, 3), target = new(4, 5, 6);
            Quaternion q = new Quaternion().SetFromEuler(new Euler(0.1f, 0.2f, 0.3f, EulerOrder.ZXY));
            Matrix4 m = new Matrix4().Compose(position, q, scale);
            m.Decompose(ref position, ref q, ref scale);
            m.Invert().Transpose().Multiply(new Matrix4().MakePerspective(-1, 1, 1, -1, 0.1f, 100, CoordinateSystem.WebGPU));
            m.LookAt(position, target, new Vector3(0, 1, 0)).ExtractRotation(m);
            Euler e = new Euler().SetFromRotationMatrix(m).Reorder(EulerOrder.YXZ);
            q.Slerp(new Quaternion().SetFromUnitVectors(new Vector3(1, 0, 0), new Vector3(0, 1, 0)), 0.5f);
            Matrix3 n = new Matrix3().GetNormalMatrix(m);
            Vector3 v = new Vector3(1, 1, 1).ApplyEuler(e).ApplyNormalMatrix(n).ApplyMatrix4(m).ProjectOnPlane(target);
            Vector4 v4 = new Vector4().SetAxisAngleFromRotationMatrix(new Matrix4().MakeRotationAxis(new Vector3(0, 0, 1), 0.4f));
            Span<float> flat = stackalloc float[8];
            q.ToArray(flat);
            Quaternion.SlerpFlat(flat, 0, flat, 0, flat, 4, 0.5f);
            return v.X + v4.W + flat[0] + MathUtils.Clamp(e.X, -1, 1);
        }

        float sink = Work();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            sink += Work();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.False(float.IsInfinity(sink));
    }
}
