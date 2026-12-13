// Ported from three.js r186 (src/math/Vector2.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>
/// A 2D vector (three.js <c>Vector2</c>): a mutable struct whose in-place methods return <c>ref this</c> for chaining.
/// </summary>
public struct Vector2 : IEquatable<Vector2>
{
    /// <summary>The x value of this vector.</summary>
    public float X;

    /// <summary>The y value of this vector.</summary>
    public float Y;

    /// <summary>Constructs a new 2D vector.</summary>
    public Vector2(float x, float y)
    {
        X = x;
        Y = y;
    }

    /// <summary>Alias for <see cref="X"/>.</summary>
    public float Width
    {
        readonly get => X;
        set => X = value;
    }

    /// <summary>Alias for <see cref="Y"/>.</summary>
    public float Height
    {
        readonly get => Y;
        set => Y = value;
    }

    /// <summary>Sets the vector components.</summary>
    [UnscopedRef]
    public ref Vector2 Set(float x, float y)
    {
        X = x;
        Y = y;
        return ref this;
    }

    /// <summary>Sets the vector components to the same value.</summary>
    [UnscopedRef]
    public ref Vector2 SetScalar(float scalar)
    {
        X = scalar;
        Y = scalar;
        return ref this;
    }

    /// <summary>Sets the vector's x component.</summary>
    [UnscopedRef]
    public ref Vector2 SetX(float x)
    {
        X = x;
        return ref this;
    }

    /// <summary>Sets the vector's y component.</summary>
    [UnscopedRef]
    public ref Vector2 SetY(float y)
    {
        Y = y;
        return ref this;
    }

    /// <summary>Allows to set a vector component with an index (0 = x, 1 = y).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The index is out of range.</exception>
    [UnscopedRef]
    public ref Vector2 SetComponent(int index, float value)
    {
        switch (index)
        {
            case 0: X = value; break;
            case 1: Y = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(index), index, "THREE.Vector2: index is out of range.");
        }

        return ref this;
    }

    /// <summary>Returns the value of the vector component which matches the given index.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The index is out of range.</exception>
    public readonly float GetComponent(int index) => index switch
    {
        0 => X,
        1 => Y,
        _ => throw new ArgumentOutOfRangeException(nameof(index), index, "THREE.Vector2: index is out of range."),
    };

    /// <summary>Returns a new vector with copied values from this instance.</summary>
    public readonly Vector2 Clone() => this;

    /// <summary>Copies the values of the given vector to this instance.</summary>
    [UnscopedRef]
    public ref Vector2 Copy(Vector2 v)
    {
        X = v.X;
        Y = v.Y;
        return ref this;
    }

    /// <summary>Adds the given vector to this instance.</summary>
    [UnscopedRef]
    public ref Vector2 Add(Vector2 v)
    {
        X += v.X;
        Y += v.Y;
        return ref this;
    }

    /// <summary>Adds the given scalar value to all components of this instance.</summary>
    [UnscopedRef]
    public ref Vector2 AddScalar(float s)
    {
        X += s;
        Y += s;
        return ref this;
    }

    /// <summary>Adds the given vectors and stores the result in this instance.</summary>
    [UnscopedRef]
    public ref Vector2 AddVectors(Vector2 a, Vector2 b)
    {
        X = a.X + b.X;
        Y = a.Y + b.Y;
        return ref this;
    }

    /// <summary>Adds the given vector scaled by the given factor to this instance.</summary>
    [UnscopedRef]
    public ref Vector2 AddScaledVector(Vector2 v, float s)
    {
        X += v.X * s;
        Y += v.Y * s;
        return ref this;
    }

    /// <summary>Subtracts the given vector from this instance.</summary>
    [UnscopedRef]
    public ref Vector2 Sub(Vector2 v)
    {
        X -= v.X;
        Y -= v.Y;
        return ref this;
    }

    /// <summary>Subtracts the given scalar value from all components of this instance.</summary>
    [UnscopedRef]
    public ref Vector2 SubScalar(float s)
    {
        X -= s;
        Y -= s;
        return ref this;
    }

    /// <summary>Subtracts the given vectors (<c>a - b</c>) and stores the result in this instance.</summary>
    [UnscopedRef]
    public ref Vector2 SubVectors(Vector2 a, Vector2 b)
    {
        X = a.X - b.X;
        Y = a.Y - b.Y;
        return ref this;
    }

    /// <summary>Multiplies the given vector with this instance component-wise.</summary>
    [UnscopedRef]
    public ref Vector2 Multiply(Vector2 v)
    {
        X *= v.X;
        Y *= v.Y;
        return ref this;
    }

    /// <summary>Multiplies the given scalar value with all components of this instance.</summary>
    [UnscopedRef]
    public ref Vector2 MultiplyScalar(float scalar)
    {
        X *= scalar;
        Y *= scalar;
        return ref this;
    }

    /// <summary>Divides this instance by the given vector component-wise.</summary>
    [UnscopedRef]
    public ref Vector2 Divide(Vector2 v)
    {
        X /= v.X;
        Y /= v.Y;
        return ref this;
    }

    /// <summary>Divides this vector by the given scalar.</summary>
    [UnscopedRef]
    public ref Vector2 DivideScalar(float scalar) => ref MultiplyScalar(1 / scalar);

    /// <summary>Multiplies this vector (with an implicit 1 as the 3rd component) by the given 3x3 matrix.</summary>
    [UnscopedRef]
    public ref Vector2 ApplyMatrix3(in Matrix3 m)
    {
        float x = X, y = Y;
        ref readonly FloatBuffer9 e = ref m.Elements;
        X = (e[0] * x) + (e[3] * y) + e[6];
        Y = (e[1] * x) + (e[4] * y) + e[7];
        return ref this;
    }

    /// <summary>If this vector's x or y value is greater than the given vector's, replaces it with the smaller value.</summary>
    [UnscopedRef]
    public ref Vector2 Min(Vector2 v)
    {
        X = MathF.Min(X, v.X);
        Y = MathF.Min(Y, v.Y);
        return ref this;
    }

    /// <summary>If this vector's x or y value is less than the given vector's, replaces it with the greater value.</summary>
    [UnscopedRef]
    public ref Vector2 Max(Vector2 v)
    {
        X = MathF.Max(X, v.X);
        Y = MathF.Max(Y, v.Y);
        return ref this;
    }

    /// <summary>Clamps each component between the matching components of <paramref name="min"/> and <paramref name="max"/>.</summary>
    [UnscopedRef]
    public ref Vector2 Clamp(Vector2 min, Vector2 max)
    {
        X = MathUtils.Clamp(X, min.X, max.X);
        Y = MathUtils.Clamp(Y, min.Y, max.Y);
        return ref this;
    }

    /// <summary>Clamps each component between <paramref name="minVal"/> and <paramref name="maxVal"/>.</summary>
    [UnscopedRef]
    public ref Vector2 ClampScalar(float minVal, float maxVal)
    {
        X = MathUtils.Clamp(X, minVal, maxVal);
        Y = MathUtils.Clamp(Y, minVal, maxVal);
        return ref this;
    }

    /// <summary>Clamps the length of this vector between <paramref name="min"/> and <paramref name="max"/>.</summary>
    [UnscopedRef]
    public ref Vector2 ClampLength(float min, float max)
    {
        float length = Length();
        return ref DivideScalar(length == 0 || float.IsNaN(length) ? 1 : length).MultiplyScalar(MathUtils.Clamp(length, min, max));
    }

    /// <summary>Rounds the components of this vector down to the nearest integer value.</summary>
    [UnscopedRef]
    public ref Vector2 Floor()
    {
        X = MathF.Floor(X);
        Y = MathF.Floor(Y);
        return ref this;
    }

    /// <summary>Rounds the components of this vector up to the nearest integer value.</summary>
    [UnscopedRef]
    public ref Vector2 Ceil()
    {
        X = MathF.Ceiling(X);
        Y = MathF.Ceiling(Y);
        return ref this;
    }

    /// <summary>Rounds the components of this vector to the nearest integer value (halves towards +∞, like JavaScript).</summary>
    [UnscopedRef]
    public ref Vector2 Round()
    {
        X = MathUtils.JsRound(X);
        Y = MathUtils.JsRound(Y);
        return ref this;
    }

    /// <summary>Truncates the components of this vector towards zero.</summary>
    [UnscopedRef]
    public ref Vector2 RoundToZero()
    {
        X = MathF.Truncate(X);
        Y = MathF.Truncate(Y);
        return ref this;
    }

    /// <summary>Inverts this vector (negates all components).</summary>
    [UnscopedRef]
    public ref Vector2 Negate()
    {
        X = -X;
        Y = -Y;
        return ref this;
    }

    /// <summary>Calculates the dot product of the given vector with this instance.</summary>
    public readonly float Dot(Vector2 v) => (X * v.X) + (Y * v.Y);

    /// <summary>Calculates the cross product of the given vector with this instance.</summary>
    public readonly float Cross(Vector2 v) => (X * v.Y) - (Y * v.X);

    /// <summary>Computes the square of the Euclidean length of this vector.</summary>
    public readonly float LengthSq() => (X * X) + (Y * Y);

    /// <summary>Computes the Euclidean length of this vector.</summary>
    public readonly float Length() => MathF.Sqrt((X * X) + (Y * Y));

    /// <summary>Computes the Manhattan length of this vector.</summary>
    public readonly float ManhattanLength() => MathF.Abs(X) + MathF.Abs(Y);

    /// <summary>Converts this vector to a unit vector (same direction, length 1).</summary>
    [UnscopedRef]
    public ref Vector2 Normalize()
    {
        float length = Length();
        return ref DivideScalar(length == 0 || float.IsNaN(length) ? 1 : length);
    }

    /// <summary>Computes the angle in radians of this vector with respect to the positive x-axis.</summary>
    public readonly float Angle() => MathF.Atan2(-Y, -X) + MathF.PI;

    /// <summary>Returns the angle between the given vector and this instance in radians.</summary>
    public readonly float AngleTo(Vector2 v)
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
    public readonly float DistanceTo(Vector2 v) => MathF.Sqrt(DistanceToSquared(v));

    /// <summary>Computes the squared distance from the given vector to this instance.</summary>
    public readonly float DistanceToSquared(Vector2 v)
    {
        float dx = X - v.X, dy = Y - v.Y;
        return (dx * dx) + (dy * dy);
    }

    /// <summary>Computes the Manhattan distance from the given vector to this instance.</summary>
    public readonly float ManhattanDistanceTo(Vector2 v) => MathF.Abs(X - v.X) + MathF.Abs(Y - v.Y);

    /// <summary>Sets this vector to a vector with the same direction and the given length.</summary>
    [UnscopedRef]
    public ref Vector2 SetLength(float length) => ref Normalize().MultiplyScalar(length);

    /// <summary>Linearly interpolates between the given vector and this instance by <paramref name="alpha"/>.</summary>
    [UnscopedRef]
    public ref Vector2 Lerp(Vector2 v, float alpha)
    {
        X += (v.X - X) * alpha;
        Y += (v.Y - Y) * alpha;
        return ref this;
    }

    /// <summary>Linearly interpolates between <paramref name="v1"/> and <paramref name="v2"/> and stores the result.</summary>
    [UnscopedRef]
    public ref Vector2 LerpVectors(Vector2 v1, Vector2 v2, float alpha)
    {
        X = v1.X + ((v2.X - v1.X) * alpha);
        Y = v1.Y + ((v2.Y - v1.Y) * alpha);
        return ref this;
    }

    /// <summary>Returns <see langword="true"/> if this vector is equal to the given one (strict component equality).</summary>
    public readonly bool Equals(Vector2 other) => other.X == X && other.Y == Y;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Vector2 other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(X, Y);

    /// <summary>Sets this vector's x and y from item <paramref name="index"/> of <paramref name="attribute"/>.</summary>
    [UnscopedRef]
    public ref Vector2 FromBufferAttribute(BufferAttribute attribute, int index)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        X = attribute.GetX(index);
        Y = attribute.GetY(index);
        return ref this;
    }

    /// <summary>Sets this vector's components from the given array, starting at <paramref name="offset"/>.</summary>
    [UnscopedRef]
    public ref Vector2 FromArray(ReadOnlySpan<float> array, int offset = 0)
    {
        X = array[offset];
        Y = array[offset + 1];
        return ref this;
    }

    /// <summary>Writes the components of this vector to the given array, starting at <paramref name="offset"/>.</summary>
    public readonly Span<float> ToArray(Span<float> array, int offset = 0)
    {
        array[offset] = X;
        array[offset + 1] = Y;
        return array;
    }

    /// <summary>Returns the components as a new array. Allocates; setup-time only.</summary>
    public readonly float[] ToArray() => [X, Y];

    /// <summary>Rotates this vector around the given center by the given angle (radians).</summary>
    [UnscopedRef]
    public ref Vector2 RotateAround(Vector2 center, float angle)
    {
        float c = MathF.Cos(angle), s = MathF.Sin(angle);
        float x = X - center.X;
        float y = Y - center.Y;
        X = (x * c) - (y * s) + center.X;
        Y = (x * s) + (y * c) + center.Y;
        return ref this;
    }

    /// <summary>Sets each component of this vector to a pseudo-random value in [0, 1).</summary>
    [UnscopedRef]
    public ref Vector2 Random()
    {
        X = System.Random.Shared.NextSingle();
        Y = System.Random.Shared.NextSingle();
        return ref this;
    }

    /// <summary>Deconstructs the vector (three.js iterator).</summary>
    public readonly void Deconstruct(out float x, out float y)
    {
        x = X;
        y = Y;
    }

    /// <inheritdoc />
    public override readonly string ToString() => $"({X}, {Y})";

    /// <summary>Converts a tuple to a vector.</summary>
    public static implicit operator Vector2((float X, float Y) v) => new(v.X, v.Y);

    /// <summary>Converts to <see cref="System.Numerics.Vector2"/>.</summary>
    public static explicit operator System.Numerics.Vector2(Vector2 v) => new(v.X, v.Y);

    /// <summary>Converts from <see cref="System.Numerics.Vector2"/>.</summary>
    public static explicit operator Vector2(System.Numerics.Vector2 v) => new(v.X, v.Y);
}
