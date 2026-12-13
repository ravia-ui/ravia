// Ported from three.js r186 (src/math/Matrix4.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Core matrix operations; transform builders (rotation, translation, compose/decompose, projections) live in
// Matrix4.Transforms.cs.

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>
/// A 4x4 matrix (three.js <c>Matrix4</c>). <see cref="Elements"/> is column-major like three.js; <see cref="Set"/>
/// takes row-major arguments. <c>new Matrix4()</c> is the identity; <c>default(Matrix4)</c> is all zero.
/// </summary>
public partial struct Matrix4 : IEquatable<Matrix4>
{
    /// <summary>The matrix elements in column-major order.</summary>
    public FloatBuffer16 Elements;

    /// <summary>Constructs an identity matrix (three.js default).</summary>
    public Matrix4()
    {
        Elements[0] = 1;
        Elements[5] = 1;
        Elements[10] = 1;
        Elements[15] = 1;
    }

    /// <summary>Constructs a matrix from row-major values.</summary>
    public Matrix4(
        float n11, float n12, float n13, float n14,
        float n21, float n22, float n23, float n24,
        float n31, float n32, float n33, float n34,
        float n41, float n42, float n43, float n44)
    {
        Set(n11, n12, n13, n14, n21, n22, n23, n24, n31, n32, n33, n34, n41, n42, n43, n44);
    }

    /// <summary>The identity matrix.</summary>
    public static Matrix4 Identity => new();

    /// <summary>Sets the elements of the matrix; arguments are in row-major order.</summary>
    [UnscopedRef]
    public ref Matrix4 Set(
        float n11, float n12, float n13, float n14,
        float n21, float n22, float n23, float n24,
        float n31, float n32, float n33, float n34,
        float n41, float n42, float n43, float n44)
    {
        ref FloatBuffer16 te = ref Elements;
        te[0] = n11; te[4] = n12; te[8] = n13; te[12] = n14;
        te[1] = n21; te[5] = n22; te[9] = n23; te[13] = n24;
        te[2] = n31; te[6] = n32; te[10] = n33; te[14] = n34;
        te[3] = n41; te[7] = n42; te[11] = n43; te[15] = n44;
        return ref this;
    }

    /// <summary>
    /// Sets this matrix to the 4x4 identity matrix (three.js <c>identity()</c>; renamed because the static
    /// <see cref="Identity"/> property owns the name).
    /// </summary>
    [UnscopedRef]
    public ref Matrix4 MakeIdentity() => ref Set(
        1, 0, 0, 0,
        0, 1, 0, 0,
        0, 0, 1, 0,
        0, 0, 0, 1);

    /// <summary>Returns a matrix with copied values from this instance.</summary>
    public readonly Matrix4 Clone() => this;

    /// <summary>Copies the values of the given matrix to this instance.</summary>
    [UnscopedRef]
    public ref Matrix4 Copy(in Matrix4 m)
    {
        Elements = m.Elements;
        return ref this;
    }

    /// <summary>Copies the translation component of the given matrix into this matrix's translation component.</summary>
    [UnscopedRef]
    public ref Matrix4 CopyPosition(in Matrix4 m)
    {
        ref FloatBuffer16 te = ref Elements;
        ref readonly FloatBuffer16 me = ref m.Elements;
        te[12] = me[12];
        te[13] = me[13];
        te[14] = me[14];
        return ref this;
    }

    /// <summary>Set the upper 3x3 elements of this matrix to the values of the given 3x3 matrix.</summary>
    [UnscopedRef]
    public ref Matrix4 SetFromMatrix3(in Matrix3 m)
    {
        ref readonly FloatBuffer9 me = ref m.Elements;
        return ref Set(
            me[0], me[3], me[6], 0,
            me[1], me[4], me[7], 0,
            me[2], me[5], me[8], 0,
            0, 0, 0, 1);
    }

    /// <summary>
    /// Extracts the basis of this matrix into the three axis vectors provided. A singular upper 3x3 yields the
    /// standard basis.
    /// </summary>
    [UnscopedRef]
    public ref Matrix4 ExtractBasis(ref Vector3 xAxis, ref Vector3 yAxis, ref Vector3 zAxis)
    {
        if (DeterminantAffine() == 0)
        {
            xAxis.Set(1, 0, 0);
            yAxis.Set(0, 1, 0);
            zAxis.Set(0, 0, 1);
            return ref this;
        }

        xAxis.SetFromMatrixColumn(this, 0);
        yAxis.SetFromMatrixColumn(this, 1);
        zAxis.SetFromMatrixColumn(this, 2);
        return ref this;
    }

    /// <summary>Sets the given basis vectors to this matrix.</summary>
    [UnscopedRef]
    public ref Matrix4 MakeBasis(in Vector3 xAxis, in Vector3 yAxis, in Vector3 zAxis) => ref Set(
        xAxis.X, yAxis.X, zAxis.X, 0,
        xAxis.Y, yAxis.Y, zAxis.Y, 0,
        xAxis.Z, yAxis.Z, zAxis.Z, 0,
        0, 0, 0, 1);

    /// <summary>Post-multiplies this matrix by the given 4x4 matrix.</summary>
    [UnscopedRef]
    public ref Matrix4 Multiply(in Matrix4 m) => ref MultiplyMatrices(this, m);

    /// <summary>Pre-multiplies this matrix by the given 4x4 matrix.</summary>
    [UnscopedRef]
    public ref Matrix4 Premultiply(in Matrix4 m) => ref MultiplyMatrices(m, this);

    /// <summary>Multiples the given 4x4 matrices (<c>a * b</c>) and stores the result in this matrix.</summary>
    [UnscopedRef]
    public ref Matrix4 MultiplyMatrices(in Matrix4 a, in Matrix4 b)
    {
        ref readonly FloatBuffer16 ae = ref a.Elements;
        ref readonly FloatBuffer16 be = ref b.Elements;

        float a11 = ae[0], a12 = ae[4], a13 = ae[8], a14 = ae[12];
        float a21 = ae[1], a22 = ae[5], a23 = ae[9], a24 = ae[13];
        float a31 = ae[2], a32 = ae[6], a33 = ae[10], a34 = ae[14];
        float a41 = ae[3], a42 = ae[7], a43 = ae[11], a44 = ae[15];

        float b11 = be[0], b12 = be[4], b13 = be[8], b14 = be[12];
        float b21 = be[1], b22 = be[5], b23 = be[9], b24 = be[13];
        float b31 = be[2], b32 = be[6], b33 = be[10], b34 = be[14];
        float b41 = be[3], b42 = be[7], b43 = be[11], b44 = be[15];

        ref FloatBuffer16 te = ref Elements;
        te[0] = (a11 * b11) + (a12 * b21) + (a13 * b31) + (a14 * b41);
        te[4] = (a11 * b12) + (a12 * b22) + (a13 * b32) + (a14 * b42);
        te[8] = (a11 * b13) + (a12 * b23) + (a13 * b33) + (a14 * b43);
        te[12] = (a11 * b14) + (a12 * b24) + (a13 * b34) + (a14 * b44);

        te[1] = (a21 * b11) + (a22 * b21) + (a23 * b31) + (a24 * b41);
        te[5] = (a21 * b12) + (a22 * b22) + (a23 * b32) + (a24 * b42);
        te[9] = (a21 * b13) + (a22 * b23) + (a23 * b33) + (a24 * b43);
        te[13] = (a21 * b14) + (a22 * b24) + (a23 * b34) + (a24 * b44);

        te[2] = (a31 * b11) + (a32 * b21) + (a33 * b31) + (a34 * b41);
        te[6] = (a31 * b12) + (a32 * b22) + (a33 * b32) + (a34 * b42);
        te[10] = (a31 * b13) + (a32 * b23) + (a33 * b33) + (a34 * b43);
        te[14] = (a31 * b14) + (a32 * b24) + (a33 * b34) + (a34 * b44);

        te[3] = (a41 * b11) + (a42 * b21) + (a43 * b31) + (a44 * b41);
        te[7] = (a41 * b12) + (a42 * b22) + (a43 * b32) + (a44 * b42);
        te[11] = (a41 * b13) + (a42 * b23) + (a43 * b33) + (a44 * b43);
        te[15] = (a41 * b14) + (a42 * b24) + (a43 * b34) + (a44 * b44);
        return ref this;
    }

    /// <summary>Multiplies every component of the matrix by the given scalar.</summary>
    [UnscopedRef]
    public ref Matrix4 MultiplyScalar(float s)
    {
        ref FloatBuffer16 te = ref Elements;
        for (int i = 0; i < FloatBuffer16.Length; i++)
        {
            te[i] *= s;
        }

        return ref this;
    }

    /// <summary>Computes and returns the determinant of this matrix.</summary>
    public readonly float Determinant()
    {
        ref readonly FloatBuffer16 te = ref Elements;

        float n11 = te[0], n12 = te[4], n13 = te[8], n14 = te[12];
        float n21 = te[1], n22 = te[5], n23 = te[9], n24 = te[13];
        float n31 = te[2], n32 = te[6], n33 = te[10], n34 = te[14];
        float n41 = te[3], n42 = te[7], n43 = te[11], n44 = te[15];

        float t11 = (n23 * n34) - (n24 * n33);
        float t12 = (n22 * n34) - (n24 * n32);
        float t13 = (n22 * n33) - (n23 * n32);

        float t21 = (n21 * n34) - (n24 * n31);
        float t22 = (n21 * n33) - (n23 * n31);
        float t23 = (n21 * n32) - (n22 * n31);

        return (n11 * ((n42 * t11) - (n43 * t12) + (n44 * t13))) -
            (n12 * ((n41 * t11) - (n43 * t21) + (n44 * t22))) +
            (n13 * ((n41 * t12) - (n42 * t21) + (n44 * t23))) -
            (n14 * ((n41 * t13) - (n42 * t22) + (n43 * t23)));
    }

    /// <summary>Computes the determinant of the upper 3x3 (affine) part of this matrix.</summary>
    public readonly float DeterminantAffine()
    {
        ref readonly FloatBuffer16 te = ref Elements;

        float n11 = te[0], n12 = te[4], n13 = te[8];
        float n21 = te[1], n22 = te[5], n23 = te[9];
        float n31 = te[2], n32 = te[6], n33 = te[10];

        return (n11 * ((n22 * n33) - (n23 * n32))) -
            (n12 * ((n21 * n33) - (n23 * n31))) +
            (n13 * ((n21 * n32) - (n22 * n31)));
    }

    /// <summary>Transposes this matrix in place.</summary>
    [UnscopedRef]
    public ref Matrix4 Transpose()
    {
        ref FloatBuffer16 te = ref Elements;
        float tmp;

        tmp = te[1]; te[1] = te[4]; te[4] = tmp;
        tmp = te[2]; te[2] = te[8]; te[8] = tmp;
        tmp = te[6]; te[6] = te[9]; te[9] = tmp;

        tmp = te[3]; te[3] = te[12]; te[12] = tmp;
        tmp = te[7]; te[7] = te[13]; te[13] = tmp;
        tmp = te[11]; te[11] = te[14]; te[14] = tmp;
        return ref this;
    }

    /// <summary>Sets the position component of this matrix from the given vector.</summary>
    [UnscopedRef]
    public ref Matrix4 SetPosition(in Vector3 v) => ref SetPosition(v.X, v.Y, v.Z);

    /// <summary>Sets the position component of this matrix from the given coordinates.</summary>
    [UnscopedRef]
    public ref Matrix4 SetPosition(float x, float y, float z)
    {
        ref FloatBuffer16 te = ref Elements;
        te[12] = x;
        te[13] = y;
        te[14] = z;
        return ref this;
    }

    /// <summary>Inverts this matrix, using the analytic method. A matrix with determinant zero becomes the zero matrix.</summary>
    [UnscopedRef]
    public ref Matrix4 Invert()
    {
        // based on https://github.com/toji/gl-matrix
        ref FloatBuffer16 te = ref Elements;
        float n11 = te[0], n21 = te[1], n31 = te[2], n41 = te[3],
            n12 = te[4], n22 = te[5], n32 = te[6], n42 = te[7],
            n13 = te[8], n23 = te[9], n33 = te[10], n43 = te[11],
            n14 = te[12], n24 = te[13], n34 = te[14], n44 = te[15],

            t1 = (n11 * n22) - (n21 * n12),
            t2 = (n11 * n32) - (n31 * n12),
            t3 = (n11 * n42) - (n41 * n12),
            t4 = (n21 * n32) - (n31 * n22),
            t5 = (n21 * n42) - (n41 * n22),
            t6 = (n31 * n42) - (n41 * n32),
            t7 = (n13 * n24) - (n23 * n14),
            t8 = (n13 * n34) - (n33 * n14),
            t9 = (n13 * n44) - (n43 * n14),
            t10 = (n23 * n34) - (n33 * n24),
            t11 = (n23 * n44) - (n43 * n24),
            t12 = (n33 * n44) - (n43 * n34);

        float det = (t1 * t12) - (t2 * t11) + (t3 * t10) + (t4 * t9) - (t5 * t8) + (t6 * t7);

        if (det == 0)
        {
            return ref Set(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        }

        float detInv = 1 / det;

        te[0] = ((n22 * t12) - (n32 * t11) + (n42 * t10)) * detInv;
        te[1] = ((n31 * t11) - (n21 * t12) - (n41 * t10)) * detInv;
        te[2] = ((n24 * t6) - (n34 * t5) + (n44 * t4)) * detInv;
        te[3] = ((n33 * t5) - (n23 * t6) - (n43 * t4)) * detInv;

        te[4] = ((n32 * t9) - (n12 * t12) - (n42 * t8)) * detInv;
        te[5] = ((n11 * t12) - (n31 * t9) + (n41 * t8)) * detInv;
        te[6] = ((n34 * t3) - (n14 * t6) - (n44 * t2)) * detInv;
        te[7] = ((n13 * t6) - (n33 * t3) + (n43 * t2)) * detInv;

        te[8] = ((n12 * t11) - (n22 * t9) + (n42 * t7)) * detInv;
        te[9] = ((n21 * t9) - (n11 * t11) - (n41 * t7)) * detInv;
        te[10] = ((n14 * t5) - (n24 * t3) + (n44 * t1)) * detInv;
        te[11] = ((n23 * t3) - (n13 * t5) - (n43 * t1)) * detInv;

        te[12] = ((n22 * t8) - (n12 * t10) - (n32 * t7)) * detInv;
        te[13] = ((n11 * t10) - (n21 * t8) + (n31 * t7)) * detInv;
        te[14] = ((n24 * t2) - (n14 * t4) - (n34 * t1)) * detInv;
        te[15] = ((n13 * t4) - (n23 * t2) + (n33 * t1)) * detInv;
        return ref this;
    }

    /// <summary>Multiplies the columns of this matrix by the given vector.</summary>
    [UnscopedRef]
    public ref Matrix4 Scale(in Vector3 v)
    {
        ref FloatBuffer16 te = ref Elements;
        float x = v.X, y = v.Y, z = v.Z;

        te[0] *= x; te[4] *= y; te[8] *= z;
        te[1] *= x; te[5] *= y; te[9] *= z;
        te[2] *= x; te[6] *= y; te[10] *= z;
        te[3] *= x; te[7] *= y; te[11] *= z;
        return ref this;
    }

    /// <summary>Gets the maximum scale value of the three axes.</summary>
    public readonly float GetMaxScaleOnAxis()
    {
        ref readonly FloatBuffer16 te = ref Elements;

        float scaleXSq = (te[0] * te[0]) + (te[1] * te[1]) + (te[2] * te[2]);
        float scaleYSq = (te[4] * te[4]) + (te[5] * te[5]) + (te[6] * te[6]);
        float scaleZSq = (te[8] * te[8]) + (te[9] * te[9]) + (te[10] * te[10]);

        return MathF.Sqrt(MathF.Max(scaleXSq, MathF.Max(scaleYSq, scaleZSq)));
    }

    /// <summary>Returns <see langword="true"/> if this matrix is equal to the given one (strict element equality).</summary>
    public readonly bool Equals(Matrix4 other)
    {
        for (int i = 0; i < FloatBuffer16.Length; i++)
        {
            if (Elements[i] != other.Elements[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Matrix4 other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
    {
        HashCode hash = default;
        for (int i = 0; i < FloatBuffer16.Length; i++)
        {
            hash.Add(Elements[i]);
        }

        return hash.ToHashCode();
    }

    /// <summary>Sets the elements of the matrix from the given column-major array.</summary>
    [UnscopedRef]
    public ref Matrix4 FromArray(ReadOnlySpan<float> array, int offset = 0)
    {
        array.Slice(offset, FloatBuffer16.Length).CopyTo(Elements);
        return ref this;
    }

    /// <summary>Writes the elements of this matrix to the given array (column-major).</summary>
    public readonly Span<float> ToArray(Span<float> array, int offset = 0)
    {
        ((ReadOnlySpan<float>)Elements).CopyTo(array.Slice(offset, FloatBuffer16.Length));
        return array;
    }

    /// <summary>Returns the elements as a new column-major array. Allocates; setup-time only.</summary>
    public readonly float[] ToArray() => ((ReadOnlySpan<float>)Elements).ToArray();

    /// <inheritdoc />
    public override readonly string ToString()
    {
        ref readonly FloatBuffer16 e = ref Elements;
        return $"[{e[0]}, {e[4]}, {e[8]}, {e[12]}; {e[1]}, {e[5]}, {e[9]}, {e[13]}; {e[2]}, {e[6]}, {e[10]}, {e[14]}; {e[3]}, {e[7]}, {e[11]}, {e[15]}]";
    }

    /// <summary>
    /// Converts to <see cref="System.Numerics.Matrix4x4"/>. <c>System.Numerics</c> uses row vectors, so its row-major
    /// memory layout equals three.js's column-major <see cref="Elements"/> (translation in <c>M41..M43</c>).
    /// </summary>
    public static explicit operator System.Numerics.Matrix4x4(in Matrix4 m)
    {
        ref readonly FloatBuffer16 e = ref m.Elements;
        return new System.Numerics.Matrix4x4(
            e[0], e[1], e[2], e[3],
            e[4], e[5], e[6], e[7],
            e[8], e[9], e[10], e[11],
            e[12], e[13], e[14], e[15]);
    }

    /// <summary>Converts from <see cref="System.Numerics.Matrix4x4"/> (see the opposite conversion for the layout).</summary>
    public static explicit operator Matrix4(in System.Numerics.Matrix4x4 m)
    {
        Matrix4 r = default;
        ref FloatBuffer16 e = ref r.Elements;
        e[0] = m.M11; e[1] = m.M12; e[2] = m.M13; e[3] = m.M14;
        e[4] = m.M21; e[5] = m.M22; e[6] = m.M23; e[7] = m.M24;
        e[8] = m.M31; e[9] = m.M32; e[10] = m.M33; e[11] = m.M34;
        e[12] = m.M41; e[13] = m.M42; e[14] = m.M43; e[15] = m.M44;
        return r;
    }
}
