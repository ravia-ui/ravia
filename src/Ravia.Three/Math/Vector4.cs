// Ported from three.js r186 (src/math/Vector4.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>
/// A 4D vector (three.js <c>Vector4</c>): a mutable struct whose in-place methods return <c>ref this</c> for chaining.
/// <c>new Vector4()</c> is (0, 0, 0, 1) like three.js; <c>default(Vector4)</c> is all zero.
/// </summary>
public struct Vector4 : IEquatable<Vector4>
{
    /// <summary>The x value of this vector.</summary>
    public float X;

    /// <summary>The y value of this vector.</summary>
    public float Y;

    /// <summary>The z value of this vector.</summary>
    public float Z;

    /// <summary>The w value of this vector.</summary>
    public float W;

    /// <summary>Constructs (0, 0, 0, 1), the three.js default.</summary>
    public Vector4()
    {
        W = 1;
    }

    /// <summary>Constructs a new vector.</summary>
    public Vector4(float x, float y, float z, float w)
    {
        X = x;
        Y = y;
        Z = z;
        W = w;
    }

    /// <summary>Alias for <see cref="Z"/>.</summary>
    public float Width
    {
        readonly get => Z;
        set => Z = value;
    }

    /// <summary>Alias for <see cref="W"/>.</summary>
    public float Height
    {
        readonly get => W;
        set => W = value;
    }

    /// <summary>Sets the vector components.</summary>
    [UnscopedRef]
    public ref Vector4 Set(float x, float y, float z, float w)
    {
        X = x;
        Y = y;
        Z = z;
        W = w;
        return ref this;
    }

    /// <summary>Sets the vector components to the same value.</summary>
    [UnscopedRef]
    public ref Vector4 SetScalar(float scalar)
    {
        X = scalar;
        Y = scalar;
        Z = scalar;
        W = scalar;
        return ref this;
    }

    /// <summary>Sets the vector's x component.</summary>
    [UnscopedRef]
    public ref Vector4 SetX(float x)
    {
        X = x;
        return ref this;
    }

    /// <summary>Sets the vector's y component.</summary>
    [UnscopedRef]
    public ref Vector4 SetY(float y)
    {
        Y = y;
        return ref this;
    }

    /// <summary>Sets the vector's z component.</summary>
    [UnscopedRef]
    public ref Vector4 SetZ(float z)
    {
        Z = z;
        return ref this;
    }

    /// <summary>Sets the vector's w component.</summary>
    [UnscopedRef]
    public ref Vector4 SetW(float w)
    {
        W = w;
        return ref this;
    }

    /// <summary>Allows to set a vector component with an index (0 = x, 1 = y, ...).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The index is out of range.</exception>
    [UnscopedRef]
    public ref Vector4 SetComponent(int index, float value)
    {
        switch (index)
        {
            case 0: X = value; break;
            case 1: Y = value; break;
            case 2: Z = value; break;
            case 3: W = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(index), index, "THREE.Vector4: index is out of range.");
        }

        return ref this;
    }

    /// <summary>Returns the value of the vector component which matches the given index.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The index is out of range.</exception>
    public readonly float GetComponent(int index) => index switch
    {
        0 => X,
        1 => Y,
        2 => Z,
        3 => W,
        _ => throw new ArgumentOutOfRangeException(nameof(index), index, "THREE.Vector4: index is out of range."),
    };

    /// <summary>Returns a new vector with copied values from this instance.</summary>
    public readonly Vector4 Clone() => this;

    /// <summary>Copies the values of the given vector to this instance.</summary>
    [UnscopedRef]
    public ref Vector4 Copy(in Vector4 v)
    {
        X = v.X;
        Y = v.Y;
        Z = v.Z;
        W = v.W;
        return ref this;
    }

    /// <summary>Adds the given vector to this instance.</summary>
    [UnscopedRef]
    public ref Vector4 Add(in Vector4 v)
    {
        X += v.X;
        Y += v.Y;
        Z += v.Z;
        W += v.W;
        return ref this;
    }

    /// <summary>Adds the given scalar value to all components of this instance.</summary>
    [UnscopedRef]
    public ref Vector4 AddScalar(float s)
    {
        X += s;
        Y += s;
        Z += s;
        W += s;
        return ref this;
    }

    /// <summary>Adds the given vectors and stores the result in this instance.</summary>
    [UnscopedRef]
    public ref Vector4 AddVectors(in Vector4 a, in Vector4 b)
    {
        X = a.X + b.X;
        Y = a.Y + b.Y;
        Z = a.Z + b.Z;
        W = a.W + b.W;
        return ref this;
    }

    /// <summary>Adds the given vector scaled by the given factor to this instance.</summary>
    [UnscopedRef]
    public ref Vector4 AddScaledVector(in Vector4 v, float s)
    {
        X += v.X * s;
        Y += v.Y * s;
        Z += v.Z * s;
        W += v.W * s;
        return ref this;
    }

    /// <summary>Subtracts the given vector from this instance.</summary>
    [UnscopedRef]
    public ref Vector4 Sub(in Vector4 v)
    {
        X -= v.X;
        Y -= v.Y;
        Z -= v.Z;
        W -= v.W;
        return ref this;
    }

    /// <summary>Subtracts the given scalar value from all components of this instance.</summary>
    [UnscopedRef]
    public ref Vector4 SubScalar(float s)
    {
        X -= s;
        Y -= s;
        Z -= s;
        W -= s;
        return ref this;
    }

    /// <summary>Subtracts the given vectors (<c>a - b</c>) and stores the result in this instance.</summary>
    [UnscopedRef]
    public ref Vector4 SubVectors(in Vector4 a, in Vector4 b)
    {
        X = a.X - b.X;
        Y = a.Y - b.Y;
        Z = a.Z - b.Z;
        W = a.W - b.W;
        return ref this;
    }

    /// <summary>Multiplies the given vector with this instance component-wise.</summary>
    [UnscopedRef]
    public ref Vector4 Multiply(in Vector4 v)
    {
        X *= v.X;
        Y *= v.Y;
        Z *= v.Z;
        W *= v.W;
        return ref this;
    }

    /// <summary>Multiplies the given scalar value with all components of this instance.</summary>
    [UnscopedRef]
    public ref Vector4 MultiplyScalar(float scalar)
    {
        X *= scalar;
        Y *= scalar;
        Z *= scalar;
        W *= scalar;
        return ref this;
    }

    /// <summary>Multiplies this vector with the given 4x4 matrix.</summary>
    [UnscopedRef]
    public ref Vector4 ApplyMatrix4(in Matrix4 m)
    {
        float x = X, y = Y, z = Z, w = W;
        ref readonly FloatBuffer16 e = ref m.Elements;

        X = (e[0] * x) + (e[4] * y) + (e[8] * z) + (e[12] * w);
        Y = (e[1] * x) + (e[5] * y) + (e[9] * z) + (e[13] * w);
        Z = (e[2] * x) + (e[6] * y) + (e[10] * z) + (e[14] * w);
        W = (e[3] * x) + (e[7] * y) + (e[11] * z) + (e[15] * w);
        return ref this;
    }


    /// <summary>Divides this instance by the given vector component-wise.</summary>
    [UnscopedRef]
    public ref Vector4 Divide(in Vector4 v)
    {
        X /= v.X;
        Y /= v.Y;
        Z /= v.Z;
        W /= v.W;
        return ref this;
    }

    /// <summary>Divides this vector by the given scalar.</summary>
    [UnscopedRef]
    public ref Vector4 DivideScalar(float scalar) => ref MultiplyScalar(1 / scalar);

    /// <summary>Sets x, y and z to the rotation axis and w to the angle of the given (normalized) quaternion.</summary>
    [UnscopedRef]
    public ref Vector4 SetAxisAngleFromQuaternion(in Quaternion q)
    {
        // q is assumed to be normalized
        W = 2 * MathF.Acos(q.W);

        float s = MathF.Sqrt(1 - (q.W * q.W));

        if (s < 0.0001f)
        {
            X = 1;
            Y = 0;
            Z = 0;
        }
        else
        {
            X = q.X / s;
            Y = q.Y / s;
            Z = q.Z / s;
        }

        return ref this;
    }

    /// <summary>Sets x, y and z to the axis of rotation and w to the angle of the given pure rotation matrix (unscaled upper 3x3).</summary>
    [UnscopedRef]
    public ref Vector4 SetAxisAngleFromRotationMatrix(in Matrix4 m)
    {
        float angle, x, y, z; // variables for result
        const float epsilon = 0.01f, // margin to allow for rounding errors
            epsilon2 = 0.1f; // margin to distinguish between 0 and 180 degrees

        ref readonly FloatBuffer16 te = ref m.Elements;
        float m11 = te[0], m12 = te[4], m13 = te[8],
            m21 = te[1], m22 = te[5], m23 = te[9],
            m31 = te[2], m32 = te[6], m33 = te[10];

        if ((MathF.Abs(m12 - m21) < epsilon) &&
            (MathF.Abs(m13 - m31) < epsilon) &&
            (MathF.Abs(m23 - m32) < epsilon))
        {
            // singularity found
            // first check for identity matrix which must have +1 for all terms
            // in leading diagonal and zero in other terms
            if ((MathF.Abs(m12 + m21) < epsilon2) &&
                (MathF.Abs(m13 + m31) < epsilon2) &&
                (MathF.Abs(m23 + m32) < epsilon2) &&
                (MathF.Abs(m11 + m22 + m33 - 3) < epsilon2))
            {
                // this singularity is identity matrix so angle = 0
                Set(1, 0, 0, 0);
                return ref this; // zero angle, arbitrary axis
            }

            // otherwise this singularity is angle = 180
            angle = MathF.PI;

            float xx = (m11 + 1) / 2;
            float yy = (m22 + 1) / 2;
            float zz = (m33 + 1) / 2;
            float xy = (m12 + m21) / 4;
            float xz = (m13 + m31) / 4;
            float yz = (m23 + m32) / 4;

            if ((xx > yy) && (xx > zz))
            {
                // m11 is the largest diagonal term
                if (xx < epsilon)
                {
                    x = 0;
                    y = 0.707106781f;
                    z = 0.707106781f;
                }
                else
                {
                    x = MathF.Sqrt(xx);
                    y = xy / x;
                    z = xz / x;
                }
            }
            else if (yy > zz)
            {
                // m22 is the largest diagonal term
                if (yy < epsilon)
                {
                    x = 0.707106781f;
                    y = 0;
                    z = 0.707106781f;
                }
                else
                {
                    y = MathF.Sqrt(yy);
                    x = xy / y;
                    z = yz / y;
                }
            }
            else
            {
                // m33 is the largest diagonal term so base result on this
                if (zz < epsilon)
                {
                    x = 0.707106781f;
                    y = 0.707106781f;
                    z = 0;
                }
                else
                {
                    z = MathF.Sqrt(zz);
                    x = xz / z;
                    y = yz / z;
                }
            }

            Set(x, y, z, angle);
            return ref this; // return 180 deg rotation
        }

        // as we have reached here there are no singularities so we can handle normally
        float s = MathF.Sqrt(((m32 - m23) * (m32 - m23)) +
            ((m13 - m31) * (m13 - m31)) +
            ((m21 - m12) * (m21 - m12))); // used to normalize

        if (MathF.Abs(s) < 0.001f)
        {
            s = 1;
        }

        // prevent divide by zero, should not happen if matrix is orthogonal and should be
        // caught by singularity test above, but I've left it in just in case
        X = (m32 - m23) / s;
        Y = (m13 - m31) / s;
        Z = (m21 - m12) / s;
        W = MathF.Acos((m11 + m22 + m33 - 1) / 2);
        return ref this;
    }

    /// <summary>Sets the vector components to the position elements (4th column) of the given transformation matrix.</summary>
    [UnscopedRef]
    public ref Vector4 SetFromMatrixPosition(in Matrix4 m)
    {
        ref readonly FloatBuffer16 e = ref m.Elements;
        X = e[12];
        Y = e[13];
        Z = e[14];
        W = e[15];
        return ref this;
    }


    /// <summary>If this vector's component is greater than the given vector's, replaces it with the smaller value.</summary>
    [UnscopedRef]
    public ref Vector4 Min(in Vector4 v)
    {
        X = MathF.Min(X, v.X);
        Y = MathF.Min(Y, v.Y);
        Z = MathF.Min(Z, v.Z);
        W = MathF.Min(W, v.W);
        return ref this;
    }

    /// <summary>If this vector's component is less than the given vector's, replaces it with the greater value.</summary>
    [UnscopedRef]
    public ref Vector4 Max(in Vector4 v)
    {
        X = MathF.Max(X, v.X);
        Y = MathF.Max(Y, v.Y);
        Z = MathF.Max(Z, v.Z);
        W = MathF.Max(W, v.W);
        return ref this;
    }

    /// <summary>Clamps each component between the matching components of <paramref name="min"/> and <paramref name="max"/>.</summary>
    [UnscopedRef]
    public ref Vector4 Clamp(in Vector4 min, in Vector4 max)
    {
        X = MathUtils.Clamp(X, min.X, max.X);
        Y = MathUtils.Clamp(Y, min.Y, max.Y);
        Z = MathUtils.Clamp(Z, min.Z, max.Z);
        W = MathUtils.Clamp(W, min.W, max.W);
        return ref this;
    }

    /// <summary>Clamps each component between <paramref name="minVal"/> and <paramref name="maxVal"/>.</summary>
    [UnscopedRef]
    public ref Vector4 ClampScalar(float minVal, float maxVal)
    {
        X = MathUtils.Clamp(X, minVal, maxVal);
        Y = MathUtils.Clamp(Y, minVal, maxVal);
        Z = MathUtils.Clamp(Z, minVal, maxVal);
        W = MathUtils.Clamp(W, minVal, maxVal);
        return ref this;
    }

    /// <summary>Clamps the length of this vector between <paramref name="min"/> and <paramref name="max"/>.</summary>
    [UnscopedRef]
    public ref Vector4 ClampLength(float min, float max)
    {
        float length = Length();
        return ref DivideScalar(length == 0 || float.IsNaN(length) ? 1 : length).MultiplyScalar(MathUtils.Clamp(length, min, max));
    }

    /// <summary>Rounds the components of this vector down to the nearest integer value.</summary>
    [UnscopedRef]
    public ref Vector4 Floor()
    {
        X = MathF.Floor(X);
        Y = MathF.Floor(Y);
        Z = MathF.Floor(Z);
        W = MathF.Floor(W);
        return ref this;
    }

    /// <summary>Rounds the components of this vector up to the nearest integer value.</summary>
    [UnscopedRef]
    public ref Vector4 Ceil()
    {
        X = MathF.Ceiling(X);
        Y = MathF.Ceiling(Y);
        Z = MathF.Ceiling(Z);
        W = MathF.Ceiling(W);
        return ref this;
    }

    /// <summary>Rounds the components of this vector to the nearest integer value (halves towards +∞, like JavaScript).</summary>
    [UnscopedRef]
    public ref Vector4 Round()
    {
        X = MathUtils.JsRound(X);
        Y = MathUtils.JsRound(Y);
        Z = MathUtils.JsRound(Z);
        W = MathUtils.JsRound(W);
        return ref this;
    }

    /// <summary>Truncates the components of this vector towards zero.</summary>
    [UnscopedRef]
    public ref Vector4 RoundToZero()
    {
        X = MathF.Truncate(X);
        Y = MathF.Truncate(Y);
        Z = MathF.Truncate(Z);
        W = MathF.Truncate(W);
        return ref this;
    }

    /// <summary>Inverts this vector (negates all components).</summary>
    [UnscopedRef]
    public ref Vector4 Negate()
    {
        X = -X;
        Y = -Y;
        Z = -Z;
        W = -W;
        return ref this;
    }

    /// <summary>Calculates the dot product of the given vector with this instance.</summary>
    public readonly float Dot(in Vector4 v) => (X * v.X) + (Y * v.Y) + (Z * v.Z) + (W * v.W);

    /// <summary>Computes the square of the Euclidean length of this vector.</summary>
    public readonly float LengthSq() => (X * X) + (Y * Y) + (Z * Z) + (W * W);

    /// <summary>Computes the Euclidean length of this vector.</summary>
    public readonly float Length() => MathF.Sqrt((X * X) + (Y * Y) + (Z * Z) + (W * W));

    /// <summary>Computes the Manhattan length of this vector.</summary>
    public readonly float ManhattanLength() => MathF.Abs(X) + MathF.Abs(Y) + MathF.Abs(Z) + MathF.Abs(W);

    /// <summary>Converts this vector to a unit vector (same direction, length 1).</summary>
    [UnscopedRef]
    public ref Vector4 Normalize()
    {
        float length = Length();
        return ref DivideScalar(length == 0 || float.IsNaN(length) ? 1 : length);
    }

    /// <summary>Sets this vector to a vector with the same direction and the given length.</summary>
    [UnscopedRef]
    public ref Vector4 SetLength(float length) => ref Normalize().MultiplyScalar(length);

    /// <summary>Linearly interpolates between the given vector and this instance by <paramref name="alpha"/>.</summary>
    [UnscopedRef]
    public ref Vector4 Lerp(in Vector4 v, float alpha)
    {
        X += (v.X - X) * alpha;
        Y += (v.Y - Y) * alpha;
        Z += (v.Z - Z) * alpha;
        W += (v.W - W) * alpha;
        return ref this;
    }

    /// <summary>Linearly interpolates between <paramref name="v1"/> and <paramref name="v2"/> and stores the result.</summary>
    [UnscopedRef]
    public ref Vector4 LerpVectors(in Vector4 v1, in Vector4 v2, float alpha)
    {
        X = v1.X + ((v2.X - v1.X) * alpha);
        Y = v1.Y + ((v2.Y - v1.Y) * alpha);
        Z = v1.Z + ((v2.Z - v1.Z) * alpha);
        W = v1.W + ((v2.W - v1.W) * alpha);
        return ref this;
    }


    /// <summary>Returns <see langword="true"/> if this vector is equal to the given one (strict component equality).</summary>
    public readonly bool Equals(Vector4 other) => other.X == X && other.Y == Y && other.Z == Z && other.W == W;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Vector4 other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(X, Y, Z, W);

    /// <summary>Sets this vector's x, y, z and w from item <paramref name="index"/> of <paramref name="attribute"/>.</summary>
    [UnscopedRef]
    public ref Vector4 FromBufferAttribute(BufferAttribute attribute, int index)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        X = attribute.GetX(index);
        Y = attribute.GetY(index);
        Z = attribute.GetZ(index);
        W = attribute.GetW(index);
        return ref this;
    }

    /// <summary>Sets this vector's components from the given array, starting at <paramref name="offset"/>.</summary>
    [UnscopedRef]
    public ref Vector4 FromArray(ReadOnlySpan<float> array, int offset = 0)
    {
        X = array[offset];
        Y = array[offset + 1];
        Z = array[offset + 2];
        W = array[offset + 3];
        return ref this;
    }

    /// <summary>Writes the components of this vector to the given array, starting at <paramref name="offset"/>.</summary>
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

    /// <summary>Sets each component of this vector to a pseudo-random value in [0, 1).</summary>
    [UnscopedRef]
    public ref Vector4 Random()
    {
        X = System.Random.Shared.NextSingle();
        Y = System.Random.Shared.NextSingle();
        Z = System.Random.Shared.NextSingle();
        W = System.Random.Shared.NextSingle();
        return ref this;
    }


    /// <summary>Deconstructs the vector (three.js iterator).</summary>
    public readonly void Deconstruct(out float x, out float y, out float z, out float w)
    {
        x = X;
        y = Y;
        z = Z;
        w = W;
    }

    /// <inheritdoc />
    public override readonly string ToString() => $"({X}, {Y}, {Z}, {W})";

    /// <summary>Converts a tuple to a vector.</summary>
    public static implicit operator Vector4((float X, float Y, float Z, float W) v) => new(v.X, v.Y, v.Z, v.W);

    /// <summary>Converts to <see cref="System.Numerics.Vector4"/>.</summary>
    public static explicit operator System.Numerics.Vector4(Vector4 v) => new(v.X, v.Y, v.Z, v.W);

    /// <summary>Converts from <see cref="System.Numerics.Vector4"/>.</summary>
    public static explicit operator Vector4(System.Numerics.Vector4 v) => new(v.X, v.Y, v.Z, v.W);
}
