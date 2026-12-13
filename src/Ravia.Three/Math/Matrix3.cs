// Ported from three.js r186 (src/math/Matrix3.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>
/// A 3x3 matrix (three.js <c>Matrix3</c>). <see cref="Elements"/> is column-major like three.js; <see cref="Set"/>
/// takes row-major arguments. <c>new Matrix3()</c> is the identity; <c>default(Matrix3)</c> is all zero.
/// </summary>
public struct Matrix3 : IEquatable<Matrix3>
{
    /// <summary>The matrix elements in column-major order.</summary>
    public FloatBuffer9 Elements;

    /// <summary>Constructs an identity matrix (three.js default).</summary>
    public Matrix3()
    {
        Elements[0] = 1;
        Elements[4] = 1;
        Elements[8] = 1;
    }

    /// <summary>Constructs a matrix from row-major values.</summary>
    public Matrix3(float n11, float n12, float n13, float n21, float n22, float n23, float n31, float n32, float n33)
    {
        Set(n11, n12, n13, n21, n22, n23, n31, n32, n33);
    }

    /// <summary>The identity matrix.</summary>
    public static Matrix3 Identity => new();

    /// <summary>Sets the elements of the matrix; arguments are in row-major order.</summary>
    [UnscopedRef]
    public ref Matrix3 Set(float n11, float n12, float n13, float n21, float n22, float n23, float n31, float n32, float n33)
    {
        ref FloatBuffer9 te = ref Elements;
        te[0] = n11; te[1] = n21; te[2] = n31;
        te[3] = n12; te[4] = n22; te[5] = n32;
        te[6] = n13; te[7] = n23; te[8] = n33;
        return ref this;
    }

    /// <summary>
    /// Sets this matrix to the 3x3 identity matrix (three.js <c>identity()</c>; renamed because the static
    /// <see cref="Identity"/> property owns the name).
    /// </summary>
    [UnscopedRef]
    public ref Matrix3 MakeIdentity() => ref Set(1, 0, 0, 0, 1, 0, 0, 0, 1);

    /// <summary>Copies the values of the given matrix to this instance.</summary>
    [UnscopedRef]
    public ref Matrix3 Copy(in Matrix3 m)
    {
        Elements = m.Elements;
        return ref this;
    }

    /// <summary>Extracts the basis of this matrix into the three axis vectors provided.</summary>
    [UnscopedRef]
    public ref Matrix3 ExtractBasis(ref Vector3 xAxis, ref Vector3 yAxis, ref Vector3 zAxis)
    {
        xAxis.SetFromMatrix3Column(this, 0);
        yAxis.SetFromMatrix3Column(this, 1);
        zAxis.SetFromMatrix3Column(this, 2);
        return ref this;
    }

    /// <summary>Set this matrix to the upper 3x3 matrix of the given 4x4 matrix.</summary>
    [UnscopedRef]
    public ref Matrix3 SetFromMatrix4(in Matrix4 m)
    {
        ref readonly FloatBuffer16 me = ref m.Elements;
        return ref Set(
            me[0], me[4], me[8],
            me[1], me[5], me[9],
            me[2], me[6], me[10]);
    }

    /// <summary>Post-multiplies this matrix by the given 3x3 matrix.</summary>
    [UnscopedRef]
    public ref Matrix3 Multiply(in Matrix3 m) => ref MultiplyMatrices(this, m);

    /// <summary>Pre-multiplies this matrix by the given 3x3 matrix.</summary>
    [UnscopedRef]
    public ref Matrix3 Premultiply(in Matrix3 m) => ref MultiplyMatrices(m, this);

    /// <summary>Multiples the given 3x3 matrices (<c>a * b</c>) and stores the result in this matrix.</summary>
    [UnscopedRef]
    public ref Matrix3 MultiplyMatrices(in Matrix3 a, in Matrix3 b)
    {
        ref readonly FloatBuffer9 ae = ref a.Elements;
        ref readonly FloatBuffer9 be = ref b.Elements;

        float a11 = ae[0], a12 = ae[3], a13 = ae[6];
        float a21 = ae[1], a22 = ae[4], a23 = ae[7];
        float a31 = ae[2], a32 = ae[5], a33 = ae[8];

        float b11 = be[0], b12 = be[3], b13 = be[6];
        float b21 = be[1], b22 = be[4], b23 = be[7];
        float b31 = be[2], b32 = be[5], b33 = be[8];

        ref FloatBuffer9 te = ref Elements;
        te[0] = (a11 * b11) + (a12 * b21) + (a13 * b31);
        te[3] = (a11 * b12) + (a12 * b22) + (a13 * b32);
        te[6] = (a11 * b13) + (a12 * b23) + (a13 * b33);

        te[1] = (a21 * b11) + (a22 * b21) + (a23 * b31);
        te[4] = (a21 * b12) + (a22 * b22) + (a23 * b32);
        te[7] = (a21 * b13) + (a22 * b23) + (a23 * b33);

        te[2] = (a31 * b11) + (a32 * b21) + (a33 * b31);
        te[5] = (a31 * b12) + (a32 * b22) + (a33 * b32);
        te[8] = (a31 * b13) + (a32 * b23) + (a33 * b33);
        return ref this;
    }

    /// <summary>Multiplies every component of the matrix by the given scalar.</summary>
    [UnscopedRef]
    public ref Matrix3 MultiplyScalar(float s)
    {
        ref FloatBuffer9 te = ref Elements;
        for (int i = 0; i < FloatBuffer9.Length; i++)
        {
            te[i] *= s;
        }

        return ref this;
    }

    /// <summary>Computes and returns the determinant of this matrix.</summary>
    public readonly float Determinant()
    {
        ref readonly FloatBuffer9 te = ref Elements;
        float a = te[0], b = te[1], c = te[2],
            d = te[3], e = te[4], f = te[5],
            g = te[6], h = te[7], i = te[8];
        return (a * e * i) - (a * f * h) - (b * d * i) + (b * f * g) + (c * d * h) - (c * e * g);
    }

    /// <summary>Inverts this matrix, using the analytic method. A matrix with determinant zero becomes the zero matrix.</summary>
    [UnscopedRef]
    public ref Matrix3 Invert()
    {
        ref FloatBuffer9 te = ref Elements;
        float n11 = te[0], n21 = te[1], n31 = te[2],
            n12 = te[3], n22 = te[4], n32 = te[5],
            n13 = te[6], n23 = te[7], n33 = te[8],
            t11 = (n33 * n22) - (n32 * n23),
            t12 = (n32 * n13) - (n33 * n12),
            t13 = (n23 * n12) - (n22 * n13),
            det = (n11 * t11) + (n21 * t12) + (n31 * t13);

        if (det == 0)
        {
            return ref Set(0, 0, 0, 0, 0, 0, 0, 0, 0);
        }

        float detInv = 1 / det;
        te[0] = t11 * detInv;
        te[1] = ((n31 * n23) - (n33 * n21)) * detInv;
        te[2] = ((n32 * n21) - (n31 * n22)) * detInv;
        te[3] = t12 * detInv;
        te[4] = ((n33 * n11) - (n31 * n13)) * detInv;
        te[5] = ((n31 * n12) - (n32 * n11)) * detInv;
        te[6] = t13 * detInv;
        te[7] = ((n21 * n13) - (n23 * n11)) * detInv;
        te[8] = ((n22 * n11) - (n21 * n12)) * detInv;
        return ref this;
    }

    /// <summary>Transposes this matrix in place.</summary>
    [UnscopedRef]
    public ref Matrix3 Transpose()
    {
        ref FloatBuffer9 m = ref Elements;
        float tmp;
        tmp = m[1]; m[1] = m[3]; m[3] = tmp;
        tmp = m[2]; m[2] = m[6]; m[6] = tmp;
        tmp = m[5]; m[5] = m[7]; m[7] = tmp;
        return ref this;
    }

    /// <summary>Computes the normal matrix (the inverse transpose of the upper-left 3x3) of the given 4x4 matrix.</summary>
    [UnscopedRef]
    public ref Matrix3 GetNormalMatrix(in Matrix4 matrix4) => ref SetFromMatrix4(matrix4).Invert().Transpose();

    /// <summary>Transposes this matrix into the supplied array, and returns itself unchanged.</summary>
    [UnscopedRef]
    public ref Matrix3 TransposeIntoArray(Span<float> r)
    {
        ref readonly FloatBuffer9 m = ref Elements;
        r[0] = m[0];
        r[1] = m[3];
        r[2] = m[6];
        r[3] = m[1];
        r[4] = m[4];
        r[5] = m[7];
        r[6] = m[2];
        r[7] = m[5];
        r[8] = m[8];
        return ref this;
    }

    /// <summary>Sets the UV transform matrix from offset, repeat, rotation, and center.</summary>
    [UnscopedRef]
    public ref Matrix3 SetUvTransform(float tx, float ty, float sx, float sy, float rotation, float cx, float cy)
    {
        float c = MathF.Cos(rotation);
        float s = MathF.Sin(rotation);
        return ref Set(
            sx * c, sx * s, (-sx * ((c * cx) + (s * cy))) + cx + tx,
            -sy * s, sy * c, (-sy * ((-s * cx) + (c * cy))) + cy + ty,
            0, 0, 1);
    }

    /// <summary>Scales this matrix with the given scalar values.</summary>
    [UnscopedRef]
    [Obsolete("Matrix3.Scale() is deprecated (three.js r185). Use MakeScale() instead.")]
    public ref Matrix3 Scale(float sx, float sy)
    {
        Matrix3 m3 = default;
        m3.MakeScale(sx, sy);
        Premultiply(m3);
        return ref this;
    }

    /// <summary>Rotates this matrix by the given angle.</summary>
    [UnscopedRef]
    [Obsolete("Matrix3.Rotate() is deprecated (three.js r185). Use MakeRotation() instead.")]
    public ref Matrix3 Rotate(float theta)
    {
        Matrix3 m3 = default;
        m3.MakeRotation(-theta);
        Premultiply(m3);
        return ref this;
    }

    /// <summary>Translates this matrix by the given scalar values.</summary>
    [UnscopedRef]
    [Obsolete("Matrix3.Translate() is deprecated (three.js r185). Use MakeTranslation() instead.")]
    public ref Matrix3 Translate(float tx, float ty)
    {
        Matrix3 m3 = default;
        m3.MakeTranslation(tx, ty);
        Premultiply(m3);
        return ref this;
    }

    /// <summary>Sets this matrix as a 2D translation transform.</summary>
    [UnscopedRef]
    public ref Matrix3 MakeTranslation(Vector2 v) => ref MakeTranslation(v.X, v.Y);

    /// <summary>Sets this matrix as a 2D translation transform.</summary>
    [UnscopedRef]
    public ref Matrix3 MakeTranslation(float x, float y) => ref Set(
        1, 0, x,
        0, 1, y,
        0, 0, 1);

    /// <summary>Sets this matrix as a 2D rotational transformation (counterclockwise, radians).</summary>
    [UnscopedRef]
    public ref Matrix3 MakeRotation(float theta)
    {
        float c = MathF.Cos(theta);
        float s = MathF.Sin(theta);
        return ref Set(
            c, -s, 0,
            s, c, 0,
            0, 0, 1);
    }

    /// <summary>Sets this matrix as a 2D scale transform.</summary>
    [UnscopedRef]
    public ref Matrix3 MakeScale(float x, float y) => ref Set(
        x, 0, 0,
        0, y, 0,
        0, 0, 1);

    /// <summary>Returns <see langword="true"/> if this matrix is equal to the given one (strict element equality).</summary>
    public readonly bool Equals(Matrix3 other)
    {
        for (int i = 0; i < FloatBuffer9.Length; i++)
        {
            if (Elements[i] != other.Elements[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Matrix3 other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
    {
        HashCode hash = default;
        for (int i = 0; i < FloatBuffer9.Length; i++)
        {
            hash.Add(Elements[i]);
        }

        return hash.ToHashCode();
    }

    /// <summary>Sets the elements of the matrix from the given column-major array.</summary>
    [UnscopedRef]
    public ref Matrix3 FromArray(ReadOnlySpan<float> array, int offset = 0)
    {
        array.Slice(offset, FloatBuffer9.Length).CopyTo(Elements);
        return ref this;
    }

    /// <summary>Writes the elements of this matrix to the given array (column-major).</summary>
    public readonly Span<float> ToArray(Span<float> array, int offset = 0)
    {
        ((ReadOnlySpan<float>)Elements).CopyTo(array.Slice(offset, FloatBuffer9.Length));
        return array;
    }

    /// <summary>Returns the elements as a new column-major array. Allocates; setup-time only.</summary>
    public readonly float[] ToArray() => ((ReadOnlySpan<float>)Elements).ToArray();

    /// <summary>Returns a matrix with copied values from this instance.</summary>
    public readonly Matrix3 Clone() => this;

    /// <inheritdoc />
    public override readonly string ToString()
    {
        ref readonly FloatBuffer9 e = ref Elements;
        return $"[{e[0]}, {e[3]}, {e[6]}; {e[1]}, {e[4]}, {e[7]}; {e[2]}, {e[5]}, {e[8]}]";
    }
}
