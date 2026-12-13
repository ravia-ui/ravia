// Ported from three.js r186 (src/math/Euler.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Not ported (plan A5): _onChange / _onChangeCallback and the `update` arguments that only gate the callback.
// fromArray/toArray store the order as its EulerOrder numeric value (three.js stores the order string).

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>
/// Euler angles in radians with a rotation order (three.js <c>Euler</c>). <c>new Euler()</c> is (0, 0, 0,
/// <see cref="DefaultOrder"/>).
/// </summary>
public struct Euler : IEquatable<Euler>
{
    /// <summary>The angle of the x axis in radians.</summary>
    public float X;

    /// <summary>The angle of the y axis in radians.</summary>
    public float Y;

    /// <summary>The angle of the z axis in radians.</summary>
    public float Z;

    /// <summary>The order in which the rotations are applied.</summary>
    public EulerOrder Order;

    /// <summary>Constructs zero angles with the <see cref="DefaultOrder"/>.</summary>
    public Euler()
    {
        Order = DefaultOrder;
    }

    /// <summary>Constructs Euler angles with the <see cref="DefaultOrder"/>.</summary>
    public Euler(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
        Order = DefaultOrder;
    }

    /// <summary>Constructs Euler angles with the given order.</summary>
    public Euler(float x, float y, float z, EulerOrder order)
    {
        X = x;
        Y = y;
        Z = z;
        Order = order;
    }

    /// <summary>The default Euler angle order (three.js <c>Euler.DEFAULT_ORDER</c>, <see cref="EulerOrder.XYZ"/>).</summary>
    public static EulerOrder DefaultOrder { get; set; } = EulerOrder.XYZ;

    /// <summary>Sets the Euler components, keeping the current order.</summary>
    [UnscopedRef]
    public ref Euler Set(float x, float y, float z) => ref Set(x, y, z, Order);

    /// <summary>Sets the Euler components and order.</summary>
    [UnscopedRef]
    public ref Euler Set(float x, float y, float z, EulerOrder order)
    {
        X = x;
        Y = y;
        Z = z;
        Order = order;
        return ref this;
    }

    /// <summary>Returns new Euler angles with copied values from this instance.</summary>
    public readonly Euler Clone() => this;

    /// <summary>Copies the values of the given Euler angles to this instance.</summary>
    [UnscopedRef]
    public ref Euler Copy(in Euler euler)
    {
        X = euler.X;
        Y = euler.Y;
        Z = euler.Z;
        Order = euler.Order;
        return ref this;
    }

    /// <summary>Sets the angles from a pure rotation matrix (unscaled upper 3x3), keeping the current order.</summary>
    [UnscopedRef]
    public ref Euler SetFromRotationMatrix(in Matrix4 m) => ref SetFromRotationMatrix(m, Order);

    /// <summary>Sets the angles from a pure rotation matrix (unscaled upper 3x3) using the given order.</summary>
    [UnscopedRef]
    public ref Euler SetFromRotationMatrix(in Matrix4 m, EulerOrder order)
    {
        ref readonly FloatBuffer16 te = ref m.Elements;
        float m11 = te[0], m12 = te[4], m13 = te[8];
        float m21 = te[1], m22 = te[5], m23 = te[9];
        float m31 = te[2], m32 = te[6], m33 = te[10];

        switch (order)
        {
            case EulerOrder.XYZ:
                Y = MathF.Asin(MathUtils.Clamp(m13, -1, 1));
                if (MathF.Abs(m13) < 0.9999999f)
                {
                    X = MathF.Atan2(-m23, m33);
                    Z = MathF.Atan2(-m12, m11);
                }
                else
                {
                    X = MathF.Atan2(m32, m22);
                    Z = 0;
                }

                break;

            case EulerOrder.YXZ:
                X = MathF.Asin(-MathUtils.Clamp(m23, -1, 1));
                if (MathF.Abs(m23) < 0.9999999f)
                {
                    Y = MathF.Atan2(m13, m33);
                    Z = MathF.Atan2(m21, m22);
                }
                else
                {
                    Y = MathF.Atan2(-m31, m11);
                    Z = 0;
                }

                break;

            case EulerOrder.ZXY:
                X = MathF.Asin(MathUtils.Clamp(m32, -1, 1));
                if (MathF.Abs(m32) < 0.9999999f)
                {
                    Y = MathF.Atan2(-m31, m33);
                    Z = MathF.Atan2(-m12, m22);
                }
                else
                {
                    Y = 0;
                    Z = MathF.Atan2(m21, m11);
                }

                break;

            case EulerOrder.ZYX:
                Y = MathF.Asin(-MathUtils.Clamp(m31, -1, 1));
                if (MathF.Abs(m31) < 0.9999999f)
                {
                    X = MathF.Atan2(m32, m33);
                    Z = MathF.Atan2(m21, m11);
                }
                else
                {
                    X = 0;
                    Z = MathF.Atan2(-m12, m22);
                }

                break;

            case EulerOrder.YZX:
                Z = MathF.Asin(MathUtils.Clamp(m21, -1, 1));
                if (MathF.Abs(m21) < 0.9999999f)
                {
                    X = MathF.Atan2(-m23, m22);
                    Y = MathF.Atan2(-m31, m11);
                }
                else
                {
                    X = 0;
                    Y = MathF.Atan2(m13, m33);
                }

                break;

            case EulerOrder.XZY:
                Z = MathF.Asin(-MathUtils.Clamp(m12, -1, 1));
                if (MathF.Abs(m12) < 0.9999999f)
                {
                    X = MathF.Atan2(m32, m22);
                    Y = MathF.Atan2(m13, m11);
                }
                else
                {
                    X = MathF.Atan2(-m23, m33);
                    Y = 0;
                }

                break;

            default:
                System.Diagnostics.Debug.WriteLine("THREE.Euler: .setFromRotationMatrix() encountered an unknown order.");
                break;
        }

        Order = order;
        return ref this;
    }

    /// <summary>Sets the angles from the given (normalized) quaternion, keeping the current order.</summary>
    [UnscopedRef]
    public ref Euler SetFromQuaternion(in Quaternion q) => ref SetFromQuaternion(q, Order);

    /// <summary>Sets the angles from the given (normalized) quaternion using the given order.</summary>
    [UnscopedRef]
    public ref Euler SetFromQuaternion(in Quaternion q, EulerOrder order)
    {
        Matrix4 matrix = new();
        matrix.MakeRotationFromQuaternion(q);
        SetFromRotationMatrix(matrix, order);
        return ref this;
    }

    /// <summary>Sets the angles from the given vector, keeping the current order.</summary>
    [UnscopedRef]
    public ref Euler SetFromVector3(in Vector3 v) => ref Set(v.X, v.Y, v.Z, Order);

    /// <summary>Sets the angles from the given vector using the given order.</summary>
    [UnscopedRef]
    public ref Euler SetFromVector3(in Vector3 v, EulerOrder order) => ref Set(v.X, v.Y, v.Z, order);

    /// <summary>
    /// Resets the angles to represent the same rotation in <paramref name="newOrder"/>. Revolution information is lost.
    /// </summary>
    [UnscopedRef]
    public ref Euler Reorder(EulerOrder newOrder)
    {
        Quaternion quaternion = new();
        quaternion.SetFromEuler(this);
        SetFromQuaternion(quaternion, newOrder);
        return ref this;
    }

    /// <summary>Returns <see langword="true"/> if these Euler angles are equal to the given ones (angles and order).</summary>
    public readonly bool Equals(Euler other) => other.X == X && other.Y == Y && other.Z == Z && other.Order == Order;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Euler other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(X, Y, Z, Order);

    /// <summary>
    /// Sets the angles from the given array <c>[x, y, z, order?]</c>; the optional fourth element is the numeric
    /// <see cref="EulerOrder"/> value.
    /// </summary>
    [UnscopedRef]
    public ref Euler FromArray(ReadOnlySpan<float> array)
    {
        X = array[0];
        Y = array[1];
        Z = array[2];
        if (array.Length > 3)
        {
            int order = (int)array[3];
            if (order is >= (int)EulerOrder.XYZ and <= (int)EulerOrder.XZY)
            {
                Order = (EulerOrder)order;
            }
            else
            {
                System.Diagnostics.Debug.WriteLine($"THREE.Euler.FromArray: invalid order {order}; keeping {Order}.");
            }
        }

        return ref this;
    }

    /// <summary>Writes <c>[x, y, z, order]</c> (order as its numeric <see cref="EulerOrder"/> value) to the given array.</summary>
    public readonly Span<float> ToArray(Span<float> array, int offset = 0)
    {
        array[offset] = X;
        array[offset + 1] = Y;
        array[offset + 2] = Z;
        array[offset + 3] = (float)Order;
        return array;
    }

    /// <summary>Returns <c>[x, y, z, order]</c> as a new array. Allocates; setup-time only.</summary>
    public readonly float[] ToArray() => [X, Y, Z, (float)Order];

    /// <summary>Deconstructs the angles and order (three.js iterator).</summary>
    public readonly void Deconstruct(out float x, out float y, out float z, out EulerOrder order)
    {
        x = X;
        y = Y;
        z = Z;
        order = Order;
    }

    /// <inheritdoc />
    public override readonly string ToString() => $"({X}, {Y}, {Z}, {Order})";

    /// <summary>
    /// Converts a tuple to Euler angles with the <see cref="DefaultOrder"/>. Note: <c>obj.Rotation = (x, y, z)</c> therefore
    /// resets a non-default order; use <c>obj.Rotation.Set(x, y, z)</c> to keep it (three.js <c>rotation.set</c>).
    /// </summary>
    public static implicit operator Euler((float X, float Y, float Z) e) => new(e.X, e.Y, e.Z);

    /// <summary>Converts a tuple to Euler angles with the given order.</summary>
    public static implicit operator Euler((float X, float Y, float Z, EulerOrder Order) e) => new(e.X, e.Y, e.Z, e.Order);
}
