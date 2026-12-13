// Ported from three.js r186 (src/math/Box3.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Not ported:
// isBox3, toJSON/fromJSON. setFromPoints takes a span of points.

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>
/// An axis-aligned bounding box (three.js <c>Box3</c>). <c>new Box3()</c> is empty (min = +∞, max = −∞);
/// <c>default(Box3)</c> is the zero-size box at the origin.
/// </summary>
public struct Box3 : IEquatable<Box3>
{
    /// <summary>The lower boundary of the box.</summary>
    public Vector3 Min;

    /// <summary>The upper boundary of the box.</summary>
    public Vector3 Max;

    /// <summary>Constructs an empty box (min = +∞, max = −∞).</summary>
    public Box3()
    {
        Min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
    }

    /// <summary>Constructs a box from the given boundaries.</summary>
    public Box3(in Vector3 min, in Vector3 max)
    {
        Min = min;
        Max = max;
    }

    /// <summary>Sets the lower and upper boundaries of this box.</summary>
    [UnscopedRef]
    public ref Box3 Set(in Vector3 min, in Vector3 max)
    {
        Min = min;
        Max = max;
        return ref this;
    }

    /// <summary>Sets this box to contain all the points in the given flat <c>[x, y, z, ...]</c> array.</summary>
    [UnscopedRef]
    public ref Box3 SetFromArray(ReadOnlySpan<float> array)
    {
        MakeEmpty();
        Vector3 v = default;
        for (int i = 0; i + 2 < array.Length; i += 3)
        {
            ExpandByPoint(v.FromArray(array, i));
        }

        return ref this;
    }

    /// <summary>Sets this box to contain all the (3D) items of the given attribute.</summary>
    [UnscopedRef]
    public ref Box3 SetFromBufferAttribute(BufferAttribute attribute)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        MakeEmpty();
        Vector3 v = default;
        for (int i = 0, il = attribute.Count; i < il; i++)
        {
            ExpandByPoint(v.FromBufferAttribute(attribute, i));
        }

        return ref this;
    }

    /// <summary>
    /// Sets this box to the world-axis-aligned bounds of the object and its descendants (see <see cref="ExpandByObject"/>).
    /// </summary>
    [UnscopedRef]
    public ref Box3 SetFromObject(Object3D @object, bool precise = false)
    {
        MakeEmpty();
        return ref ExpandByObject(@object, precise);
    }

    /// <summary>Sets this box to contain all the given points.</summary>
    [UnscopedRef]
    public ref Box3 SetFromPoints(ReadOnlySpan<Vector3> points)
    {
        MakeEmpty();
        for (int i = 0; i < points.Length; i++)
        {
            ExpandByPoint(points[i]);
        }

        return ref this;
    }

    /// <summary>Centers this box on the given point with the given size.</summary>
    [UnscopedRef]
    public ref Box3 SetFromCenterAndSize(in Vector3 center, in Vector3 size)
    {
        Vector3 halfSize = size;
        halfSize.MultiplyScalar(0.5f);
        Min = center;
        Min.Sub(halfSize);
        Max = center;
        Max.Add(halfSize);
        return ref this;
    }

    /// <summary>Returns a copy of this box.</summary>
    public readonly Box3 Clone() => this;

    /// <summary>Copies the given box into this instance.</summary>
    [UnscopedRef]
    public ref Box3 Copy(in Box3 box)
    {
        Min = box.Min;
        Max = box.Max;
        return ref this;
    }

    /// <summary>Makes this box empty (min = +∞, max = −∞).</summary>
    [UnscopedRef]
    public ref Box3 MakeEmpty()
    {
        Min.X = Min.Y = Min.Z = float.PositiveInfinity;
        Max.X = Max.Y = Max.Z = float.NegativeInfinity;
        return ref this;
    }

    /// <summary>Returns true if this box includes zero points within its bounds.</summary>
    public readonly bool IsEmpty() => Max.X < Min.X || Max.Y < Min.Y || Max.Z < Min.Z;

    /// <summary>Writes the center of this box into <paramref name="target"/> (zero if empty).</summary>
    public readonly ref Vector3 GetCenter(ref Vector3 target)
    {
        if (IsEmpty())
        {
            target.Set(0, 0, 0);
        }
        else
        {
            target.AddVectors(Min, Max).MultiplyScalar(0.5f);
        }

        return ref target;
    }

    /// <summary>Writes the dimensions of this box into <paramref name="target"/> (zero if empty).</summary>
    public readonly ref Vector3 GetSize(ref Vector3 target)
    {
        if (IsEmpty())
        {
            target.Set(0, 0, 0);
        }
        else
        {
            target.SubVectors(Max, Min);
        }

        return ref target;
    }

    /// <summary>Expands the boundaries of this box to include the given point.</summary>
    [UnscopedRef]
    public ref Box3 ExpandByPoint(in Vector3 point)
    {
        Min.Min(point);
        Max.Max(point);
        return ref this;
    }

    /// <summary>
    /// Expands this box to include the object and its descendants in world space (world matrices are updated without
    /// parents). Uses each geometry's bounding box (computed when missing) transformed by the world matrix, or every
    /// vertex when <paramref name="precise"/> is set (tighter, slower).
    /// </summary>
    [UnscopedRef]
    public ref Box3 ExpandByObject(Object3D @object, bool precise = false)
    {
        ArgumentNullException.ThrowIfNull(@object);
        @object.UpdateWorldMatrix(false, false);
        BufferGeometry? geometry = @object.BoundsGeometry;
        if (geometry is not null)
        {
            BufferAttribute? positionAttribute = geometry.GetAttribute("position");
            if (precise && positionAttribute is not null)
            {
                Vector3 vector = default;
                for (int i = 0, l = positionAttribute.Count; i < l; i++)
                {
                    if (@object is Mesh mesh)
                    {
                        mesh.GetVertexPosition(i, ref vector);
                    }
                    else
                    {
                        vector.FromBufferAttribute(positionAttribute, i);
                    }

                    vector.ApplyMatrix4(@object.MatrixWorld);
                    ExpandByPoint(vector);
                }
            }
            else
            {
                if (geometry.BoundingBox is null)
                {
                    geometry.ComputeBoundingBox();
                }

                Box3 box = geometry.BoundingBox.GetValueOrDefault();
                box.ApplyMatrix4(@object.MatrixWorld);
                Union(box);
            }
        }

        ChildCollection children = @object.Children;
        for (int i = 0, l = children.Count; i < l; i++)
        {
            ExpandByObject(children[i], precise);
        }

        return ref this;
    }

    /// <summary>Expands this box equilaterally by the given vector (width by x, height by y, depth by z).</summary>
    [UnscopedRef]
    public ref Box3 ExpandByVector(in Vector3 vector)
    {
        Min.Sub(vector);
        Max.Add(vector);
        return ref this;
    }

    /// <summary>Expands each dimension of this box by the given scalar (negative values contract it).</summary>
    [UnscopedRef]
    public ref Box3 ExpandByScalar(float scalar)
    {
        Min.AddScalar(-scalar);
        Max.AddScalar(scalar);
        return ref this;
    }

    /// <summary>Returns true if the given point lies within or on the boundaries of this box.</summary>
    public readonly bool ContainsPoint(in Vector3 point) =>
        point.X >= Min.X && point.X <= Max.X &&
        point.Y >= Min.Y && point.Y <= Max.Y &&
        point.Z >= Min.Z && point.Z <= Max.Z;

    /// <summary>Returns true if this box includes the entirety of the given box.</summary>
    public readonly bool ContainsBox(in Box3 box) =>
        Min.X <= box.Min.X && box.Max.X <= Max.X &&
        Min.Y <= box.Min.Y && box.Max.Y <= Max.Y &&
        Min.Z <= box.Min.Z && box.Max.Z <= Max.Z;

    /// <summary>
    /// Writes the point as a proportion of this box's width, height and depth into <paramref name="target"/>
    /// (may divide by zero for a zero-size dimension).
    /// </summary>
    public readonly ref Vector3 GetParameter(in Vector3 point, ref Vector3 target) => ref target.Set(
        (point.X - Min.X) / (Max.X - Min.X),
        (point.Y - Min.Y) / (Max.Y - Min.Y),
        (point.Z - Min.Z) / (Max.Z - Min.Z));

    /// <summary>Returns true if the given box intersects this box.</summary>
    public readonly bool IntersectsBox(in Box3 box) =>
        box.Max.X >= Min.X && box.Min.X <= Max.X &&
        box.Max.Y >= Min.Y && box.Min.Y <= Max.Y &&
        box.Max.Z >= Min.Z && box.Min.Z <= Max.Z;

    /// <summary>Returns true if the given sphere intersects this box.</summary>
    public readonly bool IntersectsSphere(in Sphere sphere)
    {
        // Find the point on the AABB closest to the sphere center.
        Vector3 v = default;
        ClampPoint(sphere.Center, ref v);

        // If that point is inside the sphere, the AABB and sphere intersect.
        return v.DistanceToSquared(sphere.Center) <= sphere.Radius * sphere.Radius;
    }

    /// <summary>Returns true if the given plane intersects this box.</summary>
    public readonly bool IntersectsPlane(in Plane plane)
    {
        // Compute the minimum and maximum dot product values. If those values are on the same side (back or
        // front) of the plane, there is no intersection.
        float min, max;

        if (plane.Normal.X > 0)
        {
            min = plane.Normal.X * Min.X;
            max = plane.Normal.X * Max.X;
        }
        else
        {
            min = plane.Normal.X * Max.X;
            max = plane.Normal.X * Min.X;
        }

        if (plane.Normal.Y > 0)
        {
            min += plane.Normal.Y * Min.Y;
            max += plane.Normal.Y * Max.Y;
        }
        else
        {
            min += plane.Normal.Y * Max.Y;
            max += plane.Normal.Y * Min.Y;
        }

        if (plane.Normal.Z > 0)
        {
            min += plane.Normal.Z * Min.Z;
            max += plane.Normal.Z * Max.Z;
        }
        else
        {
            min += plane.Normal.Z * Max.Z;
            max += plane.Normal.Z * Min.Z;
        }

        return min <= -plane.Constant && max >= -plane.Constant;
    }

    /// <summary>Returns true if the given triangle intersects this box (separating axis test).</summary>
    public readonly bool IntersectsTriangle(in Triangle triangle)
    {
        if (IsEmpty())
        {
            return false;
        }

        // compute box center and extents
        Vector3 center = default;
        GetCenter(ref center);
        Vector3 extents = default;
        extents.SubVectors(Max, center);

        // translate triangle to aabb origin
        Vector3 v0 = default, v1 = default, v2 = default;
        v0.SubVectors(triangle.A, center);
        v1.SubVectors(triangle.B, center);
        v2.SubVectors(triangle.C, center);

        // compute edge vectors for triangle
        Vector3 f0 = default, f1 = default, f2 = default;
        f0.SubVectors(v1, v0);
        f1.SubVectors(v2, v1);
        f2.SubVectors(v0, v2);

        // test against axes that are given by cross product combinations of the edges of the triangle and the
        // edges of the aabb (9 axes of separation)
        Span<float> axes =
        [
            0, -f0.Z, f0.Y, 0, -f1.Z, f1.Y, 0, -f2.Z, f2.Y,
            f0.Z, 0, -f0.X, f1.Z, 0, -f1.X, f2.Z, 0, -f2.X,
            -f0.Y, f0.X, 0, -f1.Y, f1.X, 0, -f2.Y, f2.X, 0,
        ];
        if (!SatForAxes(axes, v0, v1, v2, extents))
        {
            return false;
        }

        // test 3 face normals from the aabb
        Span<float> faceAxes = [1, 0, 0, 0, 1, 0, 0, 0, 1];
        if (!SatForAxes(faceAxes, v0, v1, v2, extents))
        {
            return false;
        }

        // finally testing the face normal of the triangle
        Vector3 triangleNormal = default;
        triangleNormal.CrossVectors(f0, f1);
        Span<float> normalAxis = [triangleNormal.X, triangleNormal.Y, triangleNormal.Z];
        return SatForAxes(normalAxis, v0, v1, v2, extents);
    }

    /// <summary>Clamps the given point within the bounds of this box and writes it into <paramref name="target"/>.</summary>
    public readonly ref Vector3 ClampPoint(in Vector3 point, ref Vector3 target)
    {
        target.Copy(point).Clamp(Min, Max);
        return ref target;
    }

    /// <summary>Returns the Euclidean distance from any edge of this box to the given point.</summary>
    public readonly float DistanceToPoint(in Vector3 point)
    {
        Vector3 v = default;
        return ClampPoint(point, ref v).DistanceTo(point);
    }

    /// <summary>Writes a bounding sphere that encloses this box into <paramref name="target"/>.</summary>
    public readonly ref Sphere GetBoundingSphere(ref Sphere target)
    {
        if (IsEmpty())
        {
            target.MakeEmpty();
        }
        else
        {
            GetCenter(ref target.Center);
            Vector3 size = default;
            target.Radius = GetSize(ref size).Length() * 0.5f;
        }

        return ref target;
    }

    /// <summary>Computes the intersection of this box and the given box (empty if they do not overlap).</summary>
    [UnscopedRef]
    public ref Box3 Intersect(in Box3 box)
    {
        Min.Max(box.Min);
        Max.Min(box.Max);

        // ensure that if there is no overlap, the result is fully empty
        if (IsEmpty())
        {
            MakeEmpty();
        }

        return ref this;
    }

    /// <summary>Computes the union of this box and the given box.</summary>
    [UnscopedRef]
    public ref Box3 Union(in Box3 box)
    {
        Min.Min(box.Min);
        Max.Max(box.Max);
        return ref this;
    }

    /// <summary>Transforms this box with the given matrix (the result is the AABB of the 8 transformed corners).</summary>
    [UnscopedRef]
    public ref Box3 ApplyMatrix4(in Matrix4 matrix)
    {
        // transform of empty box is an empty box.
        if (IsEmpty())
        {
            return ref this;
        }

        Vector3 min = Min, max = Max;
        MakeEmpty();
        Vector3 p = default;
        ExpandByPoint(p.Set(min.X, min.Y, min.Z).ApplyMatrix4(matrix)); // 000
        ExpandByPoint(p.Set(min.X, min.Y, max.Z).ApplyMatrix4(matrix)); // 001
        ExpandByPoint(p.Set(min.X, max.Y, min.Z).ApplyMatrix4(matrix)); // 010
        ExpandByPoint(p.Set(min.X, max.Y, max.Z).ApplyMatrix4(matrix)); // 011
        ExpandByPoint(p.Set(max.X, min.Y, min.Z).ApplyMatrix4(matrix)); // 100
        ExpandByPoint(p.Set(max.X, min.Y, max.Z).ApplyMatrix4(matrix)); // 101
        ExpandByPoint(p.Set(max.X, max.Y, min.Z).ApplyMatrix4(matrix)); // 110
        ExpandByPoint(p.Set(max.X, max.Y, max.Z).ApplyMatrix4(matrix)); // 111
        return ref this;
    }

    /// <summary>Adds the given offset to both boundaries of this box.</summary>
    [UnscopedRef]
    public ref Box3 Translate(in Vector3 offset)
    {
        Min.Add(offset);
        Max.Add(offset);
        return ref this;
    }

    /// <inheritdoc />
    public readonly bool Equals(Box3 other) => other.Min.Equals(Min) && other.Max.Equals(Max);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Box3 other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(Min, Max);

    /// <inheritdoc />
    public override readonly string ToString() => $"Box3(min: {Min}, max: {Max})";

    private static bool SatForAxes(ReadOnlySpan<float> axes, in Vector3 v0, in Vector3 v1, in Vector3 v2, in Vector3 extents)
    {
        Vector3 testAxis = default;
        for (int i = 0, j = axes.Length - 3; i <= j; i += 3)
        {
            testAxis.FromArray(axes, i);

            // project the aabb onto the separating axis
            float r = (extents.X * MathF.Abs(testAxis.X)) + (extents.Y * MathF.Abs(testAxis.Y)) + (extents.Z * MathF.Abs(testAxis.Z));

            // project all 3 vertices of the triangle onto the separating axis
            float p0 = v0.Dot(testAxis);
            float p1 = v1.Dot(testAxis);
            float p2 = v2.Dot(testAxis);

            // see if either of the most extreme of the triangle points intersects r
            if (MathF.Max(-MathF.Max(p0, MathF.Max(p1, p2)), MathF.Min(p0, MathF.Min(p1, p2))) > r)
            {
                // the axis is separating and we can exit
                return false;
            }
        }

        return true;
    }
}
