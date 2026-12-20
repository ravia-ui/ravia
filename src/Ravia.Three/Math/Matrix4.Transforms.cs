// Ported from three.js r186 (src/math/Matrix4.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Transform builders of Matrix4: rotation, translation, scale, shear, compose/decompose, lookAt and projections.

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

public partial struct Matrix4
{
    /// <summary>
    /// Extracts the rotation component of the given matrix into this matrix's rotation component. A singular
    /// upper 3x3 yields the identity.
    /// </summary>
    [UnscopedRef]
    public ref Matrix4 ExtractRotation(in Matrix4 m)
    {
        if (m.DeterminantAffine() == 0)
        {
            return ref MakeIdentity();
        }

        ref readonly FloatBuffer16 me = ref m.Elements;
        Vector3 v1 = default;

        float scaleX = 1 / v1.SetFromMatrixColumn(m, 0).Length();
        float scaleY = 1 / v1.SetFromMatrixColumn(m, 1).Length();
        float scaleZ = 1 / v1.SetFromMatrixColumn(m, 2).Length();

        // Read all source values first so that m may alias this.
        float m0 = me[0], m1 = me[1], m2 = me[2];
        float m4 = me[4], m5 = me[5], m6 = me[6];
        float m8 = me[8], m9 = me[9], m10 = me[10];

        ref FloatBuffer16 te = ref Elements;
        te[0] = m0 * scaleX;
        te[1] = m1 * scaleX;
        te[2] = m2 * scaleX;
        te[3] = 0;

        te[4] = m4 * scaleY;
        te[5] = m5 * scaleY;
        te[6] = m6 * scaleY;
        te[7] = 0;

        te[8] = m8 * scaleZ;
        te[9] = m9 * scaleZ;
        te[10] = m10 * scaleZ;
        te[11] = 0;

        te[12] = 0;
        te[13] = 0;
        te[14] = 0;
        te[15] = 1;
        return ref this;
    }

    /// <summary>
    /// Sets the rotation component (the upper left 3x3) of this matrix to the rotation specified by the given Euler
    /// angles; the rest of the matrix is set to the identity.
    /// </summary>
    [UnscopedRef]
    public ref Matrix4 MakeRotationFromEuler(in Euler euler)
    {
        ref FloatBuffer16 te = ref Elements;

        float x = euler.X, y = euler.Y, z = euler.Z;
        float a = MathF.Cos(x), b = MathF.Sin(x);
        float c = MathF.Cos(y), d = MathF.Sin(y);
        float e = MathF.Cos(z), f = MathF.Sin(z);

        switch (euler.Order)
        {
            case EulerOrder.XYZ:
                {
                    float ae = a * e, af = a * f, be = b * e, bf = b * f;

                    te[0] = c * e;
                    te[4] = -c * f;
                    te[8] = d;

                    te[1] = af + (be * d);
                    te[5] = ae - (bf * d);
                    te[9] = -b * c;

                    te[2] = bf - (ae * d);
                    te[6] = be + (af * d);
                    te[10] = a * c;
                    break;
                }

            case EulerOrder.YXZ:
                {
                    float ce = c * e, cf = c * f, de = d * e, df = d * f;

                    te[0] = ce + (df * b);
                    te[4] = (de * b) - cf;
                    te[8] = a * d;

                    te[1] = a * f;
                    te[5] = a * e;
                    te[9] = -b;

                    te[2] = (cf * b) - de;
                    te[6] = df + (ce * b);
                    te[10] = a * c;
                    break;
                }

            case EulerOrder.ZXY:
                {
                    float ce = c * e, cf = c * f, de = d * e, df = d * f;

                    te[0] = ce - (df * b);
                    te[4] = -a * f;
                    te[8] = de + (cf * b);

                    te[1] = cf + (de * b);
                    te[5] = a * e;
                    te[9] = df - (ce * b);

                    te[2] = -a * d;
                    te[6] = b;
                    te[10] = a * c;
                    break;
                }

            case EulerOrder.ZYX:
                {
                    float ae = a * e, af = a * f, be = b * e, bf = b * f;

                    te[0] = c * e;
                    te[4] = (be * d) - af;
                    te[8] = (ae * d) + bf;

                    te[1] = c * f;
                    te[5] = (bf * d) + ae;
                    te[9] = (af * d) - be;

                    te[2] = -d;
                    te[6] = b * c;
                    te[10] = a * c;
                    break;
                }

            case EulerOrder.YZX:
                {
                    float ac = a * c, ad = a * d, bc = b * c, bd = b * d;

                    te[0] = c * e;
                    te[4] = bd - (ac * f);
                    te[8] = (bc * f) + ad;

                    te[1] = f;
                    te[5] = a * e;
                    te[9] = -b * e;

                    te[2] = -d * e;
                    te[6] = (ad * f) + bc;
                    te[10] = ac - (bd * f);
                    break;
                }

            case EulerOrder.XZY:
                {
                    float ac = a * c, ad = a * d, bc = b * c, bd = b * d;

                    te[0] = c * e;
                    te[4] = -f;
                    te[8] = d * e;

                    te[1] = (ac * f) + bd;
                    te[5] = a * e;
                    te[9] = (ad * f) - bc;

                    te[2] = (bc * f) - ad;
                    te[6] = b * e;
                    te[10] = (bd * f) + ac;
                    break;
                }
        }

        // bottom row
        te[3] = 0;
        te[7] = 0;
        te[11] = 0;

        // last column
        te[12] = 0;
        te[13] = 0;
        te[14] = 0;
        te[15] = 1;
        return ref this;
    }

    /// <summary>Sets the rotation component of this matrix to the rotation specified by the given quaternion.</summary>
    [UnscopedRef]
    public ref Matrix4 MakeRotationFromQuaternion(in Quaternion q)
    {
        Vector3 zero = default;
        Vector3 one = new(1, 1, 1);
        Compose(zero, q, one);
        return ref this;
    }

    /// <summary>
    /// Sets the rotation component of the transformation matrix, looking from <paramref name="eye"/> towards
    /// <paramref name="target"/>, and oriented by the <paramref name="up"/>-direction.
    /// </summary>
    [UnscopedRef]
    public ref Matrix4 LookAt(in Vector3 eye, in Vector3 target, in Vector3 up)
    {
        ref FloatBuffer16 te = ref Elements;
        Vector3 x = default, y = default, z = default;

        z.SubVectors(eye, target);

        if (z.LengthSq() == 0)
        {
            // eye and target are in the same position
            z.Z = 1;
        }

        z.Normalize();
        x.CrossVectors(up, z);

        if (x.LengthSq() == 0)
        {
            // up and z are parallel
            if (MathF.Abs(up.Z) == 1)
            {
                z.X += 0.0001f;
            }
            else
            {
                z.Z += 0.0001f;
            }

            z.Normalize();
            x.CrossVectors(up, z);
        }

        x.Normalize();
        y.CrossVectors(z, x);

        te[0] = x.X; te[4] = y.X; te[8] = z.X;
        te[1] = x.Y; te[5] = y.Y; te[9] = z.Y;
        te[2] = x.Z; te[6] = y.Z; te[10] = z.Z;
        return ref this;
    }

    /// <summary>Sets this matrix as a translation transform from the given vector.</summary>
    [UnscopedRef]
    public ref Matrix4 MakeTranslation(in Vector3 v) => ref MakeTranslation(v.X, v.Y, v.Z);

    /// <summary>Sets this matrix as a translation transform from the given coordinates.</summary>
    [UnscopedRef]
    public ref Matrix4 MakeTranslation(float x, float y, float z) => ref Set(
        1, 0, 0, x,
        0, 1, 0, y,
        0, 0, 1, z,
        0, 0, 0, 1);

    /// <summary>Sets this matrix as a rotational transformation around the X axis by the given angle (radians).</summary>
    [UnscopedRef]
    public ref Matrix4 MakeRotationX(float theta)
    {
        float c = MathF.Cos(theta), s = MathF.Sin(theta);
        return ref Set(
            1, 0, 0, 0,
            0, c, -s, 0,
            0, s, c, 0,
            0, 0, 0, 1);
    }

    /// <summary>Sets this matrix as a rotational transformation around the Y axis by the given angle (radians).</summary>
    [UnscopedRef]
    public ref Matrix4 MakeRotationY(float theta)
    {
        float c = MathF.Cos(theta), s = MathF.Sin(theta);
        return ref Set(
            c, 0, s, 0,
            0, 1, 0, 0,
            -s, 0, c, 0,
            0, 0, 0, 1);
    }

    /// <summary>Sets this matrix as a rotational transformation around the Z axis by the given angle (radians).</summary>
    [UnscopedRef]
    public ref Matrix4 MakeRotationZ(float theta)
    {
        float c = MathF.Cos(theta), s = MathF.Sin(theta);
        return ref Set(
            c, -s, 0, 0,
            s, c, 0, 0,
            0, 0, 1, 0,
            0, 0, 0, 1);
    }

    /// <summary>Sets this matrix as a rotational transformation around the given (normalized) axis by the given angle.</summary>
    [UnscopedRef]
    public ref Matrix4 MakeRotationAxis(in Vector3 axis, float angle)
    {
        // Based on http://www.gamedev.net/reference/articles/article1199.asp
        float c = MathF.Cos(angle);
        float s = MathF.Sin(angle);
        float t = 1 - c;
        float x = axis.X, y = axis.Y, z = axis.Z;
        float tx = t * x, ty = t * y;

        return ref Set(
            (tx * x) + c, (tx * y) - (s * z), (tx * z) + (s * y), 0,
            (tx * y) + (s * z), (ty * y) + c, (ty * z) - (s * x), 0,
            (tx * z) - (s * y), (ty * z) + (s * x), (t * z * z) + c, 0,
            0, 0, 0, 1);
    }

    /// <summary>Sets this matrix as a scale transformation.</summary>
    [UnscopedRef]
    public ref Matrix4 MakeScale(float x, float y, float z) => ref Set(
        x, 0, 0, 0,
        0, y, 0, 0,
        0, 0, z, 0,
        0, 0, 0, 1);

    /// <summary>Sets this matrix as a shear transformation.</summary>
    [UnscopedRef]
    public ref Matrix4 MakeShear(float xy, float xz, float yx, float yz, float zx, float zy) => ref Set(
        1, yx, zx, 0,
        xy, 1, zy, 0,
        xz, yz, 1, 0,
        0, 0, 0, 1);

    /// <summary>Sets this matrix to the transformation composed of the given position, rotation (quaternion) and scale.</summary>
    [UnscopedRef]
    public ref Matrix4 Compose(in Vector3 position, in Quaternion quaternion, in Vector3 scale)
    {
        ref FloatBuffer16 te = ref Elements;

        float x = quaternion.X, y = quaternion.Y, z = quaternion.Z, w = quaternion.W;
        float x2 = x + x, y2 = y + y, z2 = z + z;
        float xx = x * x2, xy = x * y2, xz = x * z2;
        float yy = y * y2, yz = y * z2, zz = z * z2;
        float wx = w * x2, wy = w * y2, wz = w * z2;

        float sx = scale.X, sy = scale.Y, sz = scale.Z;
        float px = position.X, py = position.Y, pz = position.Z;

        te[0] = (1 - (yy + zz)) * sx;
        te[1] = (xy + wz) * sx;
        te[2] = (xz - wy) * sx;
        te[3] = 0;

        te[4] = (xy - wz) * sy;
        te[5] = (1 - (xx + zz)) * sy;
        te[6] = (yz + wx) * sy;
        te[7] = 0;

        te[8] = (xz + wy) * sz;
        te[9] = (yz - wx) * sz;
        te[10] = (1 - (xx + yy)) * sz;
        te[11] = 0;

        te[12] = px;
        te[13] = py;
        te[14] = pz;
        te[15] = 1;
        return ref this;
    }

    /// <summary>
    /// Decomposes this matrix into its position, rotation and scale components. A singular upper 3x3 yields scale
    /// (1, 1, 1) and the identity rotation.
    /// </summary>
    [UnscopedRef]
    public ref Matrix4 Decompose(ref Vector3 position, ref Quaternion quaternion, ref Vector3 scale)
    {
        ref readonly FloatBuffer16 te = ref Elements;

        position.X = te[12];
        position.Y = te[13];
        position.Z = te[14];

        float det = DeterminantAffine();

        if (det == 0)
        {
            scale.Set(1, 1, 1);
            quaternion.MakeIdentity();
            return ref this;
        }

        Vector3 v1 = default;
        float sx = v1.Set(te[0], te[1], te[2]).Length();
        float sy = v1.Set(te[4], te[5], te[6]).Length();
        float sz = v1.Set(te[8], te[9], te[10]).Length();

        // if determinant is negative, we need to invert one scale
        if (det < 0)
        {
            sx = -sx;
        }

        // scale the rotation part
        Matrix4 m1 = this;

        float invSX = 1 / sx;
        float invSY = 1 / sy;
        float invSZ = 1 / sz;

        m1.Elements[0] *= invSX;
        m1.Elements[1] *= invSX;
        m1.Elements[2] *= invSX;

        m1.Elements[4] *= invSY;
        m1.Elements[5] *= invSY;
        m1.Elements[6] *= invSY;

        m1.Elements[8] *= invSZ;
        m1.Elements[9] *= invSZ;
        m1.Elements[10] *= invSZ;

        quaternion.SetFromRotationMatrix(m1);

        scale.X = sx;
        scale.Y = sy;
        scale.Z = sz;
        return ref this;
    }

    /// <summary>
    /// Creates a perspective projection matrix. <paramref name="coordinateSystem"/> selects the clip-space depth
    /// range; <paramref name="reversedDepth"/> maps near to 1 and far to 0.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The coordinate system is invalid.</exception>
    [UnscopedRef]
    public ref Matrix4 MakePerspective(float left, float right, float top, float bottom, float near, float far, CoordinateSystem coordinateSystem = CoordinateSystem.WebGL, bool reversedDepth = false)
    {
        ref FloatBuffer16 te = ref Elements;

        float x = 2 * near / (right - left);
        float y = 2 * near / (top - bottom);

        float a = (right + left) / (right - left);
        float b = (top + bottom) / (top - bottom);

        float c, d;

        if (float.IsPositiveInfinity(far))
        {
            c = reversedDepth ? 0 : -1;
            d = reversedDepth ? near : coordinateSystem switch
            {
                CoordinateSystem.WebGL => -2 * near,
                CoordinateSystem.WebGPU => -near,
                _ => throw new ArgumentOutOfRangeException(nameof(coordinateSystem))
            };
        }
        else if (reversedDepth)
        {
            c = near / (far - near);
            d = far * near / (far - near);
        }
        else if (coordinateSystem == CoordinateSystem.WebGL)
        {
            c = -(far + near) / (far - near);
            d = -2 * far * near / (far - near);
        }
        else if (coordinateSystem == CoordinateSystem.WebGPU)
        {
            c = -far / (far - near);
            d = -far * near / (far - near);
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(coordinateSystem), coordinateSystem, "THREE.Matrix4.makePerspective(): Invalid coordinate system.");
        }

        te[0] = x; te[4] = 0; te[8] = a; te[12] = 0;
        te[1] = 0; te[5] = y; te[9] = b; te[13] = 0;
        te[2] = 0; te[6] = 0; te[10] = c; te[14] = d;
        te[3] = 0; te[7] = 0; te[11] = -1; te[15] = 0;
        return ref this;
    }

    /// <summary>
    /// Creates an orthographic projection matrix. <paramref name="coordinateSystem"/> selects the clip-space depth
    /// range; <paramref name="reversedDepth"/> maps near to 1 and far to 0.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The coordinate system is invalid.</exception>
    [UnscopedRef]
    public ref Matrix4 MakeOrthographic(float left, float right, float top, float bottom, float near, float far, CoordinateSystem coordinateSystem = CoordinateSystem.WebGL, bool reversedDepth = false)
    {
        ref FloatBuffer16 te = ref Elements;

        float x = 2 / (right - left);
        float y = 2 / (top - bottom);

        float a = -(right + left) / (right - left);
        float b = -(top + bottom) / (top - bottom);

        float c, d;

        if (reversedDepth)
        {
            c = 1 / (far - near);
            d = far / (far - near);
        }
        else if (coordinateSystem == CoordinateSystem.WebGL)
        {
            c = -2 / (far - near);
            d = -(far + near) / (far - near);
        }
        else if (coordinateSystem == CoordinateSystem.WebGPU)
        {
            c = -1 / (far - near);
            d = -near / (far - near);
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(coordinateSystem), coordinateSystem, "THREE.Matrix4.makeOrthographic(): Invalid coordinate system.");
        }

        te[0] = x; te[4] = 0; te[8] = 0; te[12] = a;
        te[1] = 0; te[5] = y; te[9] = 0; te[13] = b;
        te[2] = 0; te[6] = 0; te[10] = c; te[14] = d;
        te[3] = 0; te[7] = 0; te[11] = 0; te[15] = 1;
        return ref this;
    }
}
