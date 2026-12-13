// Ported from three.js r186 (src/math/Quaternion.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Not ported (plan A5): _onChange / _onChangeCallback; toJSON.

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>
/// A quaternion (three.js <c>Quaternion</c>), used to represent rotations. <c>new Quaternion()</c> is the
/// identity (0, 0, 0, 1); <c>default(Quaternion)</c> is all zero.
/// </summary>
public struct Quaternion : IEquatable<Quaternion>
{
    /// <summary>The x value of this quaternion.</summary>
    public float X;

    /// <summary>The y value of this quaternion.</summary>
    public float Y;

    /// <summary>The z value of this quaternion.</summary>
    public float Z;

    /// <summary>The w value of this quaternion.</summary>
    public float W;

    /// <summary>Constructs the identity quaternion (0, 0, 0, 1), the three.js default.</summary>
    public Quaternion()
    {
        W = 1;
    }

    /// <summary>Constructs a new quaternion.</summary>
    public Quaternion(float x, float y, float z, float w = 1)
    {
        X = x;
        Y = y;
        Z = z;
        W = w;
    }

    /// <summary>The identity quaternion (0, 0, 0, 1).</summary>
    public static Quaternion Identity => new();

    /// <summary>
    /// Interpolates between two quaternions stored in flat arrays (x, y, z, w) by <paramref name="t"/> and writes the
    /// result to <paramref name="dst"/>. Like three.js, it does not normalize the result in the slerp branch.
    /// </summary>
    public static void SlerpFlat(Span<float> dst, int dstOffset, ReadOnlySpan<float> src0, int srcOffset0, ReadOnlySpan<float> src1, int srcOffset1, float t)
    {
        float x0 = src0[srcOffset0 + 0],
            y0 = src0[srcOffset0 + 1],
            z0 = src0[srcOffset0 + 2],
            w0 = src0[srcOffset0 + 3];

        float x1 = src1[srcOffset1 + 0],
            y1 = src1[srcOffset1 + 1],
            z1 = src1[srcOffset1 + 2],
            w1 = src1[srcOffset1 + 3];

        if (w0 != w1 || x0 != x1 || y0 != y1 || z0 != z1)
        {
            float dot = (x0 * x1) + (y0 * y1) + (z0 * z1) + (w0 * w1);

            if (dot < 0)
            {
                x1 = -x1;
                y1 = -y1;
                z1 = -z1;
                w1 = -w1;
                dot = -dot;
            }

            float s = 1 - t;

            if (dot < 0.9995f)
            {
                // slerp
                float theta = MathF.Acos(dot);
                float sin = MathF.Sin(theta);
                s = MathF.Sin(s * theta) / sin;
                t = MathF.Sin(t * theta) / sin;

                x0 = (x0 * s) + (x1 * t);
                y0 = (y0 * s) + (y1 * t);
                z0 = (z0 * s) + (z1 * t);
                w0 = (w0 * s) + (w1 * t);
            }
            else
            {
                // for small angles, lerp then normalize
                x0 = (x0 * s) + (x1 * t);
                y0 = (y0 * s) + (y1 * t);
                z0 = (z0 * s) + (z1 * t);
                w0 = (w0 * s) + (w1 * t);

                float f = 1 / MathF.Sqrt((x0 * x0) + (y0 * y0) + (z0 * z0) + (w0 * w0));
                x0 *= f;
                y0 *= f;
                z0 *= f;
                w0 *= f;
            }
        }

        dst[dstOffset] = x0;
        dst[dstOffset + 1] = y0;
        dst[dstOffset + 2] = z0;
        dst[dstOffset + 3] = w0;
    }

    /// <summary>Multiplies two quaternions stored in flat arrays (x, y, z, w) and writes the result to <paramref name="dst"/>.</summary>
    public static Span<float> MultiplyQuaternionsFlat(Span<float> dst, int dstOffset, ReadOnlySpan<float> src0, int srcOffset0, ReadOnlySpan<float> src1, int srcOffset1)
    {
        float x0 = src0[srcOffset0];
        float y0 = src0[srcOffset0 + 1];
        float z0 = src0[srcOffset0 + 2];
        float w0 = src0[srcOffset0 + 3];

        float x1 = src1[srcOffset1];
        float y1 = src1[srcOffset1 + 1];
        float z1 = src1[srcOffset1 + 2];
        float w1 = src1[srcOffset1 + 3];

        dst[dstOffset] = (x0 * w1) + (w0 * x1) + (y0 * z1) - (z0 * y1);
        dst[dstOffset + 1] = (y0 * w1) + (w0 * y1) + (z0 * x1) - (x0 * z1);
        dst[dstOffset + 2] = (z0 * w1) + (w0 * z1) + (x0 * y1) - (y0 * x1);
        dst[dstOffset + 3] = (w0 * w1) - (x0 * x1) - (y0 * y1) - (z0 * z1);
        return dst;
    }

    /// <summary>Sets the quaternion components.</summary>
    [UnscopedRef]
    public ref Quaternion Set(float x, float y, float z, float w)
    {
        X = x;
        Y = y;
        Z = z;
        W = w;
        return ref this;
    }

    /// <summary>Returns a new quaternion with copied values from this instance.</summary>
    public readonly Quaternion Clone() => this;

    /// <summary>Copies the values of the given quaternion to this instance.</summary>
    [UnscopedRef]
    public ref Quaternion Copy(in Quaternion quaternion)
    {
        X = quaternion.X;
        Y = quaternion.Y;
        Z = quaternion.Z;
        W = quaternion.W;
        return ref this;
    }

    /// <summary>Sets this quaternion from the rotation specified by the given Euler angles.</summary>
    [UnscopedRef]
    public ref Quaternion SetFromEuler(in Euler euler)
    {
        float x = euler.X, y = euler.Y, z = euler.Z;
        EulerOrder order = euler.Order;

        float c1 = MathF.Cos(x / 2);
        float c2 = MathF.Cos(y / 2);
        float c3 = MathF.Cos(z / 2);

        float s1 = MathF.Sin(x / 2);
        float s2 = MathF.Sin(y / 2);
        float s3 = MathF.Sin(z / 2);

        switch (order)
        {
            case EulerOrder.XYZ:
                X = (s1 * c2 * c3) + (c1 * s2 * s3);
                Y = (c1 * s2 * c3) - (s1 * c2 * s3);
                Z = (c1 * c2 * s3) + (s1 * s2 * c3);
                W = (c1 * c2 * c3) - (s1 * s2 * s3);
                break;

            case EulerOrder.YXZ:
                X = (s1 * c2 * c3) + (c1 * s2 * s3);
                Y = (c1 * s2 * c3) - (s1 * c2 * s3);
                Z = (c1 * c2 * s3) - (s1 * s2 * c3);
                W = (c1 * c2 * c3) + (s1 * s2 * s3);
                break;

            case EulerOrder.ZXY:
                X = (s1 * c2 * c3) - (c1 * s2 * s3);
                Y = (c1 * s2 * c3) + (s1 * c2 * s3);
                Z = (c1 * c2 * s3) + (s1 * s2 * c3);
                W = (c1 * c2 * c3) - (s1 * s2 * s3);
                break;

            case EulerOrder.ZYX:
                X = (s1 * c2 * c3) - (c1 * s2 * s3);
                Y = (c1 * s2 * c3) + (s1 * c2 * s3);
                Z = (c1 * c2 * s3) - (s1 * s2 * c3);
                W = (c1 * c2 * c3) + (s1 * s2 * s3);
                break;

            case EulerOrder.YZX:
                X = (s1 * c2 * c3) + (c1 * s2 * s3);
                Y = (c1 * s2 * c3) + (s1 * c2 * s3);
                Z = (c1 * c2 * s3) - (s1 * s2 * c3);
                W = (c1 * c2 * c3) - (s1 * s2 * s3);
                break;

            case EulerOrder.XZY:
                X = (s1 * c2 * c3) - (c1 * s2 * s3);
                Y = (c1 * s2 * c3) - (s1 * c2 * s3);
                Z = (c1 * c2 * s3) + (s1 * s2 * c3);
                W = (c1 * c2 * c3) + (s1 * s2 * s3);
                break;

            default:
                System.Diagnostics.Debug.WriteLine("THREE.Quaternion: .setFromEuler() encountered an unknown order.");
                break;
        }

        return ref this;
    }

    /// <summary>Sets this quaternion from the given axis (assumed normalized) and angle (radians).</summary>
    [UnscopedRef]
    public ref Quaternion SetFromAxisAngle(in Vector3 axis, float angle)
    {
        float halfAngle = angle / 2, s = MathF.Sin(halfAngle);
        X = axis.X * s;
        Y = axis.Y * s;
        Z = axis.Z * s;
        W = MathF.Cos(halfAngle);
        return ref this;
    }

    /// <summary>Sets this quaternion from the given rotation matrix (upper 3x3 assumed to be a pure rotation).</summary>
    [UnscopedRef]
    public ref Quaternion SetFromRotationMatrix(in Matrix4 m)
    {
        ref readonly FloatBuffer16 te = ref m.Elements;
        float m11 = te[0], m12 = te[4], m13 = te[8],
            m21 = te[1], m22 = te[5], m23 = te[9],
            m31 = te[2], m32 = te[6], m33 = te[10],
            trace = m11 + m22 + m33;

        if (trace > 0)
        {
            float s = 0.5f / MathF.Sqrt(trace + 1.0f);
            W = 0.25f / s;
            X = (m32 - m23) * s;
            Y = (m13 - m31) * s;
            Z = (m21 - m12) * s;
        }
        else if (m11 > m22 && m11 > m33)
        {
            float s = 2.0f * MathF.Sqrt(1.0f + m11 - m22 - m33);
            W = (m32 - m23) / s;
            X = 0.25f * s;
            Y = (m12 + m21) / s;
            Z = (m13 + m31) / s;
        }
        else if (m22 > m33)
        {
            float s = 2.0f * MathF.Sqrt(1.0f + m22 - m11 - m33);
            W = (m13 - m31) / s;
            X = (m12 + m21) / s;
            Y = 0.25f * s;
            Z = (m23 + m32) / s;
        }
        else
        {
            float s = 2.0f * MathF.Sqrt(1.0f + m33 - m11 - m22);
            W = (m21 - m12) / s;
            X = (m13 + m31) / s;
            Y = (m23 + m32) / s;
            Z = 0.25f * s;
        }

        return ref this;
    }

    /// <summary>Sets this quaternion to the rotation required to rotate <paramref name="vFrom"/> to <paramref name="vTo"/> (both normalized).</summary>
    [UnscopedRef]
    public ref Quaternion SetFromUnitVectors(in Vector3 vFrom, in Vector3 vTo)
    {
        float r = vFrom.Dot(vTo) + 1;

        if (r < 1e-8f)
        {
            // vFrom and vTo point in opposite directions
            r = 0;

            if (MathF.Abs(vFrom.X) > MathF.Abs(vFrom.Z))
            {
                X = -vFrom.Y;
                Y = vFrom.X;
                Z = 0;
                W = r;
            }
            else
            {
                X = 0;
                Y = -vFrom.Z;
                Z = vFrom.Y;
                W = r;
            }
        }
        else
        {
            float fx = vFrom.X, fy = vFrom.Y, fz = vFrom.Z;
            float tx = vTo.X, ty = vTo.Y, tz = vTo.Z;
            X = (fy * tz) - (fz * ty);
            Y = (fz * tx) - (fx * tz);
            Z = (fx * ty) - (fy * tx);
            W = r;
        }

        return ref Normalize();
    }

    /// <summary>Returns the angle between this quaternion and the given one in radians.</summary>
    public readonly float AngleTo(in Quaternion q) => 2 * MathF.Acos(MathF.Abs(MathUtils.Clamp(Dot(q), -1, 1)));

    /// <summary>Rotates this quaternion by a given angular <paramref name="step"/> towards <paramref name="q"/>.</summary>
    [UnscopedRef]
    public ref Quaternion RotateTowards(in Quaternion q, float step)
    {
        float angle = AngleTo(q);
        if (angle == 0)
        {
            return ref this;
        }

        float t = MathF.Min(1, step / angle);
        Slerp(q, t);
        return ref this;
    }

    /// <summary>
    /// Sets this quaternion to the identity (three.js <c>identity()</c>; renamed because the static
    /// <see cref="Identity"/> property owns the name).
    /// </summary>
    [UnscopedRef]
    public ref Quaternion MakeIdentity() => ref Set(0, 0, 0, 1);

    /// <summary>Inverts this quaternion via <see cref="Conjugate"/> (the quaternion is assumed to have unit length).</summary>
    [UnscopedRef]
    public ref Quaternion Invert() => ref Conjugate();

    /// <summary>Returns the rotational conjugate of this quaternion.</summary>
    [UnscopedRef]
    public ref Quaternion Conjugate()
    {
        X *= -1;
        Y *= -1;
        Z *= -1;
        return ref this;
    }

    /// <summary>Calculates the dot product of this quaternion and the given one.</summary>
    public readonly float Dot(in Quaternion v) => (X * v.X) + (Y * v.Y) + (Z * v.Z) + (W * v.W);

    /// <summary>Computes the squared Euclidean length of this quaternion.</summary>
    public readonly float LengthSq() => (X * X) + (Y * Y) + (Z * Z) + (W * W);

    /// <summary>Computes the Euclidean length of this quaternion.</summary>
    public readonly float Length() => MathF.Sqrt((X * X) + (Y * Y) + (Z * Z) + (W * W));

    /// <summary>Normalizes this quaternion; a zero quaternion becomes the identity.</summary>
    [UnscopedRef]
    public ref Quaternion Normalize()
    {
        float l = Length();

        if (l == 0)
        {
            X = 0;
            Y = 0;
            Z = 0;
            W = 1;
        }
        else
        {
            l = 1 / l;
            X *= l;
            Y *= l;
            Z *= l;
            W *= l;
        }

        return ref this;
    }

    /// <summary>Multiplies this quaternion by the given one.</summary>
    [UnscopedRef]
    public ref Quaternion Multiply(in Quaternion q) => ref MultiplyQuaternions(this, q);

    /// <summary>Pre-multiplies this quaternion by the given one.</summary>
    [UnscopedRef]
    public ref Quaternion Premultiply(in Quaternion q) => ref MultiplyQuaternions(q, this);

    /// <summary>Multiplies the given quaternions (<c>a * b</c>) and stores the result in this instance.</summary>
    [UnscopedRef]
    public ref Quaternion MultiplyQuaternions(in Quaternion a, in Quaternion b)
    {
        float qax = a.X, qay = a.Y, qaz = a.Z, qaw = a.W;
        float qbx = b.X, qby = b.Y, qbz = b.Z, qbw = b.W;

        X = (qax * qbw) + (qaw * qbx) + (qay * qbz) - (qaz * qby);
        Y = (qay * qbw) + (qaw * qby) + (qaz * qbx) - (qax * qbz);
        Z = (qaz * qbw) + (qaw * qbz) + (qax * qby) - (qay * qbx);
        W = (qaw * qbw) - (qax * qbx) - (qay * qby) - (qaz * qbz);
        return ref this;
    }

    /// <summary>Performs a spherical linear interpolation between this quaternion and <paramref name="qb"/>.</summary>
    [UnscopedRef]
    public ref Quaternion Slerp(in Quaternion qb, float t)
    {
        float x = qb.X, y = qb.Y, z = qb.Z, w = qb.W;
        float dot = Dot(qb);

        if (dot < 0)
        {
            x = -x;
            y = -y;
            z = -z;
            w = -w;
            dot = -dot;
        }

        float s = 1 - t;

        if (dot < 0.9995f)
        {
            // slerp
            float theta = MathF.Acos(dot);
            float sin = MathF.Sin(theta);
            s = MathF.Sin(s * theta) / sin;
            t = MathF.Sin(t * theta) / sin;

            X = (X * s) + (x * t);
            Y = (Y * s) + (y * t);
            Z = (Z * s) + (z * t);
            W = (W * s) + (w * t);
        }
        else
        {
            // for small angles, lerp then normalize
            X = (X * s) + (x * t);
            Y = (Y * s) + (y * t);
            Z = (Z * s) + (z * t);
            W = (W * s) + (w * t);
            Normalize();
        }

        return ref this;
    }

    /// <summary>Performs a spherical linear interpolation between <paramref name="qa"/> and <paramref name="qb"/> and stores the result.</summary>
    [UnscopedRef]
    public ref Quaternion SlerpQuaternions(in Quaternion qa, in Quaternion qb, float t)
    {
        Quaternion b = qb;
        Copy(qa).Slerp(b, t);
        return ref this;
    }

    /// <summary>Sets this quaternion to a uniformly random, normalized quaternion (Ken Shoemake's method).</summary>
    [UnscopedRef]
    public ref Quaternion Random()
    {
        float theta1 = 2 * MathF.PI * System.Random.Shared.NextSingle();
        float theta2 = 2 * MathF.PI * System.Random.Shared.NextSingle();

        float x0 = System.Random.Shared.NextSingle();
        float r1 = MathF.Sqrt(1 - x0);
        float r2 = MathF.Sqrt(x0);

        return ref Set(
            r1 * MathF.Sin(theta1),
            r1 * MathF.Cos(theta1),
            r2 * MathF.Sin(theta2),
            r2 * MathF.Cos(theta2));
    }

    /// <summary>Returns <see langword="true"/> if this quaternion is equal to the given one (strict component equality).</summary>
    public readonly bool Equals(Quaternion other) => other.X == X && other.Y == Y && other.Z == Z && other.W == W;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Quaternion other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(X, Y, Z, W);

    /// <summary>Sets this quaternion's components from item <paramref name="index"/> of <paramref name="attribute"/>.</summary>
    [UnscopedRef]
    public ref Quaternion FromBufferAttribute(BufferAttribute attribute, int index)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        X = attribute.GetX(index);
        Y = attribute.GetY(index);
        Z = attribute.GetZ(index);
        W = attribute.GetW(index);
        return ref this;
    }

    /// <summary>Sets this quaternion's components from the given array (x, y, z, w), starting at <paramref name="offset"/>.</summary>
    [UnscopedRef]
    public ref Quaternion FromArray(ReadOnlySpan<float> array, int offset = 0)
    {
        X = array[offset];
        Y = array[offset + 1];
        Z = array[offset + 2];
        W = array[offset + 3];
        return ref this;
    }

    /// <summary>Writes the components of this quaternion to the given array, starting at <paramref name="offset"/>.</summary>
    public readonly Span<float> ToArray(Span<float> array, int offset = 0)
    {
        array[offset] = X;
        array[offset + 1] = Y;
        array[offset + 2] = Z;
        array[offset + 3] = W;
        return array;
    }

    /// <summary>Returns the components as a new array. Allocates; setup-time only.</summary>
    public readonly float[] ToArray() => [X, Y, Z, W];

    /// <summary>Deconstructs the quaternion (three.js iterator).</summary>
    public readonly void Deconstruct(out float x, out float y, out float z, out float w)
    {
        x = X;
        y = Y;
        z = Z;
        w = W;
    }

    /// <inheritdoc />
    public override readonly string ToString() => $"({X}, {Y}, {Z}, {W})";

    /// <summary>Converts a tuple to a quaternion.</summary>
    public static implicit operator Quaternion((float X, float Y, float Z, float W) q) => new(q.X, q.Y, q.Z, q.W);

    /// <summary>Converts to <see cref="System.Numerics.Quaternion"/>.</summary>
    public static explicit operator System.Numerics.Quaternion(Quaternion q) => new(q.X, q.Y, q.Z, q.W);

    /// <summary>Converts from <see cref="System.Numerics.Quaternion"/>.</summary>
    public static explicit operator Quaternion(System.Numerics.Quaternion q) => new(q.X, q.Y, q.Z, q.W);
}
