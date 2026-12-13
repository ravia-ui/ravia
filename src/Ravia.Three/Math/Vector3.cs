// Ported from three.js r186 (src/math/Vector3.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Deferred to later waves: SetFromCylindrical (Cylindrical). SetFromSphericalCoords/SetFromCylindricalCoords are ported; SetFromSpherical/SetFromColor added in wave 2.

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>
/// A 3D vector (three.js <c>Vector3</c>): a mutable struct whose in-place methods return <c>ref this</c> for chaining.
/// </summary>
public struct Vector3 : IEquatable<Vector3>
{
    /// <summary>The x value of this vector.</summary>
    public float X;

    /// <summary>The y value of this vector.</summary>
    public float Y;

    /// <summary>The z value of this vector.</summary>
    public float Z;

    /// <summary>Constructs a new vector.</summary>
    public Vector3(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    /// <summary>Sets the vector components.</summary>
    [UnscopedRef]
    public ref Vector3 Set(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
        return ref this;
    }

    /// <summary>Sets the x and y components, keeping z (three.js <c>set(x, y)</c> with <c>z</c> undefined).</summary>
    [UnscopedRef]
    public ref Vector3 Set(float x, float y) => ref Set(x, y, Z);

    /// <summary>Sets the vector components to the same value.</summary>
    [UnscopedRef]
    public ref Vector3 SetScalar(float scalar)
    {
        X = scalar;
        Y = scalar;
        Z = scalar;
        return ref this;
    }

    /// <summary>Sets the vector's x component.</summary>
    [UnscopedRef]
    public ref Vector3 SetX(float x)
    {
        X = x;
        return ref this;
    }

    /// <summary>Sets the vector's y component.</summary>
    [UnscopedRef]
    public ref Vector3 SetY(float y)
    {
        Y = y;
        return ref this;
    }

    /// <summary>Sets the vector's z component.</summary>
    [UnscopedRef]
    public ref Vector3 SetZ(float z)
    {
        Z = z;
        return ref this;
    }

    /// <summary>Allows to set a vector component with an index (0 = x, 1 = y, ...).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The index is out of range.</exception>
    [UnscopedRef]
    public ref Vector3 SetComponent(int index, float value)
    {
        switch (index)
        {
            case 0: X = value; break;
            case 1: Y = value; break;
            case 2: Z = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(index), index, "THREE.Vector3: index is out of range.");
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
        _ => throw new ArgumentOutOfRangeException(nameof(index), index, "THREE.Vector3: index is out of range."),
    };

    /// <summary>Returns a new vector with copied values from this instance.</summary>
    public readonly Vector3 Clone() => this;

    /// <summary>Copies the values of the given vector to this instance.</summary>
    [UnscopedRef]
    public ref Vector3 Copy(in Vector3 v)
    {
        X = v.X;
        Y = v.Y;
        Z = v.Z;
        return ref this;
    }

    /// <summary>Adds the given vector to this instance.</summary>
    [UnscopedRef]
    public ref Vector3 Add(in Vector3 v)
    {
        X += v.X;
        Y += v.Y;
        Z += v.Z;
        return ref this;
    }

    /// <summary>Adds the given scalar value to all components of this instance.</summary>
    [UnscopedRef]
    public ref Vector3 AddScalar(float s)
    {
        X += s;
        Y += s;
        Z += s;
        return ref this;
    }

    /// <summary>Adds the given vectors and stores the result in this instance.</summary>
    [UnscopedRef]
    public ref Vector3 AddVectors(in Vector3 a, in Vector3 b)
    {
        X = a.X + b.X;
        Y = a.Y + b.Y;
        Z = a.Z + b.Z;
        return ref this;
    }

    /// <summary>Adds the given vector scaled by the given factor to this instance.</summary>
    [UnscopedRef]
    public ref Vector3 AddScaledVector(in Vector3 v, float s)
    {
        X += v.X * s;
        Y += v.Y * s;
        Z += v.Z * s;
        return ref this;
    }

    /// <summary>Subtracts the given vector from this instance.</summary>
    [UnscopedRef]
    public ref Vector3 Sub(in Vector3 v)
    {
        X -= v.X;
        Y -= v.Y;
        Z -= v.Z;
        return ref this;
    }

    /// <summary>Subtracts the given scalar value from all components of this instance.</summary>
    [UnscopedRef]
    public ref Vector3 SubScalar(float s)
    {
        X -= s;
        Y -= s;
        Z -= s;
        return ref this;
    }

    /// <summary>Subtracts the given vectors (<c>a - b</c>) and stores the result in this instance.</summary>
    [UnscopedRef]
    public ref Vector3 SubVectors(in Vector3 a, in Vector3 b)
    {
        X = a.X - b.X;
        Y = a.Y - b.Y;
        Z = a.Z - b.Z;
        return ref this;
    }

    /// <summary>Multiplies the given vector with this instance component-wise.</summary>
    [UnscopedRef]
    public ref Vector3 Multiply(in Vector3 v)
    {
        X *= v.X;
        Y *= v.Y;
        Z *= v.Z;
        return ref this;
    }

    /// <summary>Multiplies the given scalar value with all components of this instance.</summary>
    [UnscopedRef]
    public ref Vector3 MultiplyScalar(float scalar)
    {
        X *= scalar;
        Y *= scalar;
        Z *= scalar;
        return ref this;
    }

    /// <summary>Multiplies the given vectors component-wise and stores the result in this instance.</summary>
    [UnscopedRef]
    public ref Vector3 MultiplyVectors(in Vector3 a, in Vector3 b)
    {
        X = a.X * b.X;
        Y = a.Y * b.Y;
        Z = a.Z * b.Z;
        return ref this;
    }

    /// <summary>Applies the given Euler rotation to this vector.</summary>
    [UnscopedRef]
    public ref Vector3 ApplyEuler(in Euler euler)
    {
        Quaternion quaternion = new();
        quaternion.SetFromEuler(euler);
        ApplyQuaternion(quaternion);
        return ref this;
    }

    /// <summary>Applies a rotation specified by an axis (assumed normalized) and an angle (radians) to this vector.</summary>
    [UnscopedRef]
    public ref Vector3 ApplyAxisAngle(in Vector3 axis, float angle)
    {
        Quaternion quaternion = new();
        quaternion.SetFromAxisAngle(axis, angle);
        ApplyQuaternion(quaternion);
        return ref this;
    }

    /// <summary>Multiplies this vector with the given 3x3 matrix.</summary>
    [UnscopedRef]
    public ref Vector3 ApplyMatrix3(in Matrix3 m)
    {
        float x = X, y = Y, z = Z;
        ref readonly FloatBuffer9 e = ref m.Elements;
        X = (e[0] * x) + (e[3] * y) + (e[6] * z);
        Y = (e[1] * x) + (e[4] * y) + (e[7] * z);
        Z = (e[2] * x) + (e[5] * y) + (e[8] * z);
        return ref this;
    }

    /// <summary>Multiplies this vector by the given normal matrix and normalizes the result.</summary>
    [UnscopedRef]
    public ref Vector3 ApplyNormalMatrix(in Matrix3 m) => ref ApplyMatrix3(m).Normalize();

    /// <summary>Multiplies this vector (with an implicit 1 in the 4th dimension) by the given 4x4 matrix and divides by perspective.</summary>
    [UnscopedRef]
    public ref Vector3 ApplyMatrix4(in Matrix4 m)
    {
        float x = X, y = Y, z = Z;
        ref readonly FloatBuffer16 e = ref m.Elements;

        float w = 1 / ((e[3] * x) + (e[7] * y) + (e[11] * z) + e[15]);

        X = ((e[0] * x) + (e[4] * y) + (e[8] * z) + e[12]) * w;
        Y = ((e[1] * x) + (e[5] * y) + (e[9] * z) + e[13]) * w;
        Z = ((e[2] * x) + (e[6] * y) + (e[10] * z) + e[14]) * w;
        return ref this;
    }

    /// <summary>Projects this vector from world space into the camera's normalized device coordinate (NDC) space.</summary>
    [UnscopedRef]
    public ref Vector3 Project(Camera camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        return ref ApplyMatrix4(camera.MatrixWorldInverse).ApplyMatrix4(camera.ProjectionMatrix);
    }

    /// <summary>Unprojects this vector from the camera's normalized device coordinate (NDC) space into world space.</summary>
    [UnscopedRef]
    public ref Vector3 Unproject(Camera camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        return ref ApplyMatrix4(camera.ProjectionMatrixInverse).ApplyMatrix4(camera.MatrixWorld);
    }

    /// <summary>Applies the given (unit) quaternion to this vector.</summary>
    [UnscopedRef]
    public ref Vector3 ApplyQuaternion(in Quaternion q)
    {
        float vx = X, vy = Y, vz = Z;
        float qx = q.X, qy = q.Y, qz = q.Z, qw = q.W;

        // t = 2 * cross( q.xyz, v );
        float tx = 2 * ((qy * vz) - (qz * vy));
        float ty = 2 * ((qz * vx) - (qx * vz));
        float tz = 2 * ((qx * vy) - (qy * vx));

        // v + q.w * t + cross( q.xyz, t );
        X = vx + (qw * tx) + (qy * tz) - (qz * ty);
        Y = vy + (qw * ty) + (qz * tx) - (qx * tz);
        Z = vz + (qw * tz) + (qx * ty) - (qy * tx);
        return ref this;
    }

    /// <summary>Transforms the direction of this vector by an affine matrix (upper 3x3) and normalizes the result.</summary>
    [UnscopedRef]
    public ref Vector3 TransformDirection(in Matrix4 m)
    {
        float x = X, y = Y, z = Z;
        ref readonly FloatBuffer16 e = ref m.Elements;

        X = (e[0] * x) + (e[4] * y) + (e[8] * z);
        Y = (e[1] * x) + (e[5] * y) + (e[9] * z);
        Z = (e[2] * x) + (e[6] * y) + (e[10] * z);
        return ref Normalize();
    }


    /// <summary>Divides this instance by the given vector component-wise.</summary>
    [UnscopedRef]
    public ref Vector3 Divide(in Vector3 v)
    {
        X /= v.X;
        Y /= v.Y;
        Z /= v.Z;
        return ref this;
    }

    /// <summary>Divides this vector by the given scalar.</summary>
    [UnscopedRef]
    public ref Vector3 DivideScalar(float scalar) => ref MultiplyScalar(1 / scalar);


    /// <summary>If this vector's component is greater than the given vector's, replaces it with the smaller value.</summary>
    [UnscopedRef]
    public ref Vector3 Min(in Vector3 v)
    {
        X = MathF.Min(X, v.X);
        Y = MathF.Min(Y, v.Y);
        Z = MathF.Min(Z, v.Z);
        return ref this;
    }

    /// <summary>If this vector's component is less than the given vector's, replaces it with the greater value.</summary>
    [UnscopedRef]
    public ref Vector3 Max(in Vector3 v)
    {
        X = MathF.Max(X, v.X);
        Y = MathF.Max(Y, v.Y);
        Z = MathF.Max(Z, v.Z);
        return ref this;
    }

    /// <summary>Clamps each component between the matching components of <paramref name="min"/> and <paramref name="max"/>.</summary>
    [UnscopedRef]
    public ref Vector3 Clamp(in Vector3 min, in Vector3 max)
    {
        X = MathUtils.Clamp(X, min.X, max.X);
        Y = MathUtils.Clamp(Y, min.Y, max.Y);
        Z = MathUtils.Clamp(Z, min.Z, max.Z);
        return ref this;
    }

    /// <summary>Clamps each component between <paramref name="minVal"/> and <paramref name="maxVal"/>.</summary>
    [UnscopedRef]
    public ref Vector3 ClampScalar(float minVal, float maxVal)
    {
        X = MathUtils.Clamp(X, minVal, maxVal);
        Y = MathUtils.Clamp(Y, minVal, maxVal);
        Z = MathUtils.Clamp(Z, minVal, maxVal);
        return ref this;
    }

    /// <summary>Clamps the length of this vector between <paramref name="min"/> and <paramref name="max"/>.</summary>
    [UnscopedRef]
    public ref Vector3 ClampLength(float min, float max)
    {
        float length = Length();
        return ref DivideScalar(length == 0 || float.IsNaN(length) ? 1 : length).MultiplyScalar(MathUtils.Clamp(length, min, max));
    }

    /// <summary>Rounds the components of this vector down to the nearest integer value.</summary>
    [UnscopedRef]
    public ref Vector3 Floor()
    {
        X = MathF.Floor(X);
        Y = MathF.Floor(Y);
        Z = MathF.Floor(Z);
        return ref this;
    }

    /// <summary>Rounds the components of this vector up to the nearest integer value.</summary>
    [UnscopedRef]
    public ref Vector3 Ceil()
    {
        X = MathF.Ceiling(X);
        Y = MathF.Ceiling(Y);
        Z = MathF.Ceiling(Z);
        return ref this;
    }

    /// <summary>Rounds the components of this vector to the nearest integer value (halves towards +∞, like JavaScript).</summary>
    [UnscopedRef]
    public ref Vector3 Round()
    {
        X = MathUtils.JsRound(X);
        Y = MathUtils.JsRound(Y);
        Z = MathUtils.JsRound(Z);
        return ref this;
    }

    /// <summary>Truncates the components of this vector towards zero.</summary>
    [UnscopedRef]
    public ref Vector3 RoundToZero()
    {
        X = MathF.Truncate(X);
        Y = MathF.Truncate(Y);
        Z = MathF.Truncate(Z);
        return ref this;
    }

    /// <summary>Inverts this vector (negates all components).</summary>
    [UnscopedRef]
    public ref Vector3 Negate()
    {
        X = -X;
        Y = -Y;
        Z = -Z;
        return ref this;
    }

    /// <summary>Calculates the dot product of the given vector with this instance.</summary>
    public readonly float Dot(in Vector3 v) => (X * v.X) + (Y * v.Y) + (Z * v.Z);

    /// <summary>Computes the square of the Euclidean length of this vector.</summary>
    public readonly float LengthSq() => (X * X) + (Y * Y) + (Z * Z);

    /// <summary>Computes the Euclidean length of this vector.</summary>
    public readonly float Length() => MathF.Sqrt((X * X) + (Y * Y) + (Z * Z));

    /// <summary>Computes the Manhattan length of this vector.</summary>
    public readonly float ManhattanLength() => MathF.Abs(X) + MathF.Abs(Y) + MathF.Abs(Z);

    /// <summary>Converts this vector to a unit vector (same direction, length 1).</summary>
    [UnscopedRef]
    public ref Vector3 Normalize()
    {
        float length = Length();
        return ref DivideScalar(length == 0 || float.IsNaN(length) ? 1 : length);
    }

    /// <summary>Sets this vector to a vector with the same direction and the given length.</summary>
    [UnscopedRef]
    public ref Vector3 SetLength(float length) => ref Normalize().MultiplyScalar(length);

    /// <summary>Linearly interpolates between the given vector and this instance by <paramref name="alpha"/>.</summary>
    [UnscopedRef]
    public ref Vector3 Lerp(in Vector3 v, float alpha)
    {
        X += (v.X - X) * alpha;
        Y += (v.Y - Y) * alpha;
        Z += (v.Z - Z) * alpha;
        return ref this;
    }

    /// <summary>Linearly interpolates between <paramref name="v1"/> and <paramref name="v2"/> and stores the result.</summary>
    [UnscopedRef]
    public ref Vector3 LerpVectors(in Vector3 v1, in Vector3 v2, float alpha)
    {
        X = v1.X + ((v2.X - v1.X) * alpha);
        Y = v1.Y + ((v2.Y - v1.Y) * alpha);
        Z = v1.Z + ((v2.Z - v1.Z) * alpha);
        return ref this;
    }

    /// <summary>Calculates the cross product of the given vector with this instance.</summary>
    [UnscopedRef]
    public ref Vector3 Cross(in Vector3 v) => ref CrossVectors(this, v);

    /// <summary>Calculates the cross product of the given vectors and stores the result in this instance.</summary>
    [UnscopedRef]
    public ref Vector3 CrossVectors(in Vector3 a, in Vector3 b)
    {
        float ax = a.X, ay = a.Y, az = a.Z;
        float bx = b.X, by = b.Y, bz = b.Z;

        X = (ay * bz) - (az * by);
        Y = (az * bx) - (ax * bz);
        Z = (ax * by) - (ay * bx);
        return ref this;
    }

    /// <summary>Projects this vector onto the given one.</summary>
    [UnscopedRef]
    public ref Vector3 ProjectOnVector(in Vector3 v)
    {
        float denominator = v.LengthSq();
        if (denominator == 0)
        {
            return ref Set(0, 0, 0);
        }

        float scalar = v.Dot(this) / denominator;
        return ref Copy(v).MultiplyScalar(scalar);
    }

    /// <summary>Projects this vector onto a plane by subtracting this vector projected onto the plane's normal.</summary>
    [UnscopedRef]
    public ref Vector3 ProjectOnPlane(in Vector3 planeNormal)
    {
        Vector3 vector = this;
        vector.ProjectOnVector(planeNormal);
        Sub(vector);
        return ref this;
    }

    /// <summary>Reflects this vector off a plane orthogonal to the given (normalized) normal vector.</summary>
    [UnscopedRef]
    public ref Vector3 Reflect(in Vector3 normal)
    {
        Vector3 vector = normal;
        vector.MultiplyScalar(2 * Dot(normal));
        Sub(vector);
        return ref this;
    }

    /// <summary>Returns the angle between the given vector and this instance in radians.</summary>
    public readonly float AngleTo(in Vector3 v)
    {
        float denominator = MathF.Sqrt(LengthSq() * v.LengthSq());
        if (denominator == 0)
        {
            return MathF.PI / 2;
        }

        float theta = Dot(v) / denominator;
        return MathF.Acos(MathUtils.Clamp(theta, -1, 1));
    }

    /// <summary>Computes the distance from the given vector to this instance.</summary>
    public readonly float DistanceTo(in Vector3 v) => MathF.Sqrt(DistanceToSquared(v));

    /// <summary>Computes the squared distance from the given vector to this instance.</summary>
    public readonly float DistanceToSquared(in Vector3 v)
    {
        float dx = X - v.X, dy = Y - v.Y, dz = Z - v.Z;
        return (dx * dx) + (dy * dy) + (dz * dz);
    }

    /// <summary>Computes the Manhattan distance from the given vector to this instance.</summary>
    public readonly float ManhattanDistanceTo(in Vector3 v) => MathF.Abs(X - v.X) + MathF.Abs(Y - v.Y) + MathF.Abs(Z - v.Z);

    /// <summary>Sets the vector components from the given spherical coordinates.</summary>
    [UnscopedRef]
    public ref Vector3 SetFromSphericalCoords(float radius, float phi, float theta)
    {
        float sinPhiRadius = MathF.Sin(phi) * radius;
        X = sinPhiRadius * MathF.Sin(theta);
        Y = MathF.Cos(phi) * radius;
        Z = sinPhiRadius * MathF.Cos(theta);
        return ref this;
    }

    /// <summary>Sets the vector components from the given spherical coordinates.</summary>
    [UnscopedRef]
    public ref Vector3 SetFromSpherical(in Spherical s) => ref SetFromSphericalCoords(s.Radius, s.Phi, s.Theta);

    /// <summary>Sets the vector components from the RGB components of the given color.</summary>
    [UnscopedRef]
    public ref Vector3 SetFromColor(in Color c)
    {
        X = c.R;
        Y = c.G;
        Z = c.B;
        return ref this;
    }

    /// <summary>Sets the vector components from the given cylindrical coordinates.</summary>
    [UnscopedRef]
    public ref Vector3 SetFromCylindricalCoords(float radius, float theta, float y)
    {
        X = radius * MathF.Sin(theta);
        Y = y;
        Z = radius * MathF.Cos(theta);
        return ref this;
    }

    /// <summary>Sets the vector components to the position elements of the given transformation matrix.</summary>
    [UnscopedRef]
    public ref Vector3 SetFromMatrixPosition(in Matrix4 m)
    {
        ref readonly FloatBuffer16 e = ref m.Elements;
        X = e[12];
        Y = e[13];
        Z = e[14];
        return ref this;
    }

    /// <summary>Sets the vector components to the scale elements of the given transformation matrix.</summary>
    [UnscopedRef]
    public ref Vector3 SetFromMatrixScale(in Matrix4 m)
    {
        float sx = SetFromMatrixColumn(m, 0).Length();
        float sy = SetFromMatrixColumn(m, 1).Length();
        float sz = SetFromMatrixColumn(m, 2).Length();
        X = sx;
        Y = sy;
        Z = sz;
        return ref this;
    }

    /// <summary>Sets the vector components from the specified column (0..3) of the given 4x4 matrix.</summary>
    [UnscopedRef]
    public ref Vector3 SetFromMatrixColumn(in Matrix4 m, int index) => ref FromArray(m.Elements, index * 4);

    /// <summary>Sets the vector components from the specified column (0..2) of the given 3x3 matrix.</summary>
    [UnscopedRef]
    public ref Vector3 SetFromMatrix3Column(in Matrix3 m, int index) => ref FromArray(m.Elements, index * 3);

    /// <summary>Sets the vector components from the given Euler angles.</summary>
    [UnscopedRef]
    public ref Vector3 SetFromEuler(in Euler e)
    {
        X = e.X;
        Y = e.Y;
        Z = e.Z;
        return ref this;
    }


    /// <summary>Returns <see langword="true"/> if this vector is equal to the given one (strict component equality).</summary>
    public readonly bool Equals(Vector3 other) => other.X == X && other.Y == Y && other.Z == Z;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Vector3 other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(X, Y, Z);

    /// <summary>Sets this vector's x, y and z from item <paramref name="index"/> of <paramref name="attribute"/>.</summary>
    [UnscopedRef]
    public ref Vector3 FromBufferAttribute(BufferAttribute attribute, int index)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        X = attribute.GetX(index);
        Y = attribute.GetY(index);
        Z = attribute.GetZ(index);
        return ref this;
    }

    /// <summary>Sets this vector's components from the given array, starting at <paramref name="offset"/>.</summary>
    [UnscopedRef]
    public ref Vector3 FromArray(ReadOnlySpan<float> array, int offset = 0)
    {
        X = array[offset];
        Y = array[offset + 1];
        Z = array[offset + 2];
        return ref this;
    }

    /// <summary>Writes the components of this vector to the given array, starting at <paramref name="offset"/>.</summary>
    public readonly Span<float> ToArray(Span<float> array, int offset = 0)
    {
        array[offset] = X;
        array[offset + 1] = Y;
        array[offset + 2] = Z;
        return array;
    }

    /// <summary>Returns the components as a new array. Allocates; setup-time only.</summary>
    public readonly float[] ToArray() => [X, Y, Z];

    /// <summary>Sets each component of this vector to a pseudo-random value in [0, 1).</summary>
    [UnscopedRef]
    public ref Vector3 Random()
    {
        X = System.Random.Shared.NextSingle();
        Y = System.Random.Shared.NextSingle();
        Z = System.Random.Shared.NextSingle();
        return ref this;
    }

    /// <summary>Sets this vector to a uniformly random point on a unit sphere.</summary>
    [UnscopedRef]
    public ref Vector3 RandomDirection()
    {
        // https://mathworld.wolfram.com/SpherePointPicking.html
        float theta = System.Random.Shared.NextSingle() * MathF.PI * 2;
        float u = (System.Random.Shared.NextSingle() * 2) - 1;
        float c = MathF.Sqrt(1 - (u * u));

        X = c * MathF.Cos(theta);
        Y = u;
        Z = c * MathF.Sin(theta);
        return ref this;
    }


    /// <summary>Deconstructs the vector (three.js iterator).</summary>
    public readonly void Deconstruct(out float x, out float y, out float z)
    {
        x = X;
        y = Y;
        z = Z;
    }

    /// <inheritdoc />
    public override readonly string ToString() => $"({X}, {Y}, {Z})";

    /// <summary>Converts a tuple to a vector.</summary>
    public static implicit operator Vector3((float X, float Y, float Z) v) => new(v.X, v.Y, v.Z);

    /// <summary>Converts to <see cref="System.Numerics.Vector3"/>.</summary>
    public static explicit operator System.Numerics.Vector3(Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>Converts from <see cref="System.Numerics.Vector3"/>.</summary>
    public static explicit operator Vector3(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
}
