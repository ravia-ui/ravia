// Ported from three.js r186 (src/math/Sphere.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Not ported: isSphere, toJSON/fromJSON. setFromPoints takes a span of points; the optional center is an overload.

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>
/// A bounding sphere (three.js <c>Sphere</c>). <c>new Sphere()</c> is empty (center 0, radius −1);
/// <c>default(Sphere)</c> is the zero-radius sphere at the origin.
/// </summary>
public struct Sphere : IEquatable<Sphere>
{
    /// <summary>The center of the sphere.</summary>
    public Vector3 Center;

    /// <summary>The radius of the sphere (negative means empty).</summary>
    public float Radius;

    /// <summary>Constructs an empty sphere (center 0, radius −1).</summary>
    public Sphere()
    {
        Radius = -1;
    }

    /// <summary>Constructs a sphere with the given center and radius (three.js default radius −1).</summary>
    public Sphere(in Vector3 center, float radius = -1)
    {
        Center = center;
        Radius = radius;
    }

    /// <summary>Sets the sphere's components.</summary>
    [UnscopedRef]
    public ref Sphere Set(in Vector3 center, float radius)
    {
        Center = center;
        Radius = radius;
        return ref this;
    }

    /// <summary>Computes the minimum bounding sphere for the given points, centered on their bounding box center.</summary>
    [UnscopedRef]
    public ref Sphere SetFromPoints(ReadOnlySpan<Vector3> points)
    {
        Box3 box = new();
        box.SetFromPoints(points).GetCenter(ref Center);
        return ref SetRadiusFromPoints(points);
    }

    /// <summary>Computes the minimum bounding sphere for the given points around the given center.</summary>
    [UnscopedRef]
    public ref Sphere SetFromPoints(ReadOnlySpan<Vector3> points, in Vector3 optionalCenter)
    {
        Center = optionalCenter;
        return ref SetRadiusFromPoints(points);
    }

    /// <summary>Copies the given sphere into this instance.</summary>
    [UnscopedRef]
    public ref Sphere Copy(in Sphere sphere)
    {
        Center = sphere.Center;
        Radius = sphere.Radius;
        return ref this;
    }

    /// <summary>Returns true if the sphere is empty (radius below zero; a zero radius is not empty).</summary>
    public readonly bool IsEmpty() => Radius < 0;

    /// <summary>Makes this sphere empty (center 0, radius −1).</summary>
    [UnscopedRef]
    public ref Sphere MakeEmpty()
    {
        Center.Set(0, 0, 0);
        Radius = -1;
        return ref this;
    }

    /// <summary>Returns true if this sphere contains the given point (inclusive of the surface).</summary>
    public readonly bool ContainsPoint(in Vector3 point) => point.DistanceToSquared(Center) <= Radius * Radius;

    /// <summary>Returns the closest distance from the boundary of the sphere to the given point (negative inside).</summary>
    public readonly float DistanceToPoint(in Vector3 point) => point.DistanceTo(Center) - Radius;

    /// <summary>Returns true if this sphere intersects the given sphere.</summary>
    public readonly bool IntersectsSphere(in Sphere sphere)
    {
        float radiusSum = Radius + sphere.Radius;
        return sphere.Center.DistanceToSquared(Center) <= radiusSum * radiusSum;
    }

    /// <summary>Returns true if this sphere intersects the given box.</summary>
    public readonly bool IntersectsBox(in Box3 box) => box.IntersectsSphere(this);

    /// <summary>Returns true if this sphere intersects the given plane.</summary>
    public readonly bool IntersectsPlane(in Plane plane) => MathF.Abs(plane.DistanceToPoint(Center)) <= Radius;

    /// <summary>Clamps the given point within this sphere and writes it into <paramref name="target"/>.</summary>
    public readonly ref Vector3 ClampPoint(in Vector3 point, ref Vector3 target)
    {
        float deltaLengthSq = Center.DistanceToSquared(point);
        target.Copy(point);

        if (deltaLengthSq > Radius * Radius)
        {
            target.Sub(Center).Normalize();
            target.MultiplyScalar(Radius).Add(Center);
        }

        return ref target;
    }

    /// <summary>Writes a bounding box that encloses this sphere into <paramref name="target"/> (empty if the sphere is empty).</summary>
    public readonly ref Box3 GetBoundingBox(ref Box3 target)
    {
        if (IsEmpty())
        {
            // Empty sphere produces empty bounding box
            target.MakeEmpty();
            return ref target;
        }

        target.Set(Center, Center);
        target.ExpandByScalar(Radius);
        return ref target;
    }

    /// <summary>Transforms this sphere with the given matrix (radius scaled by the largest axis scale).</summary>
    [UnscopedRef]
    public ref Sphere ApplyMatrix4(in Matrix4 matrix)
    {
        Center.ApplyMatrix4(matrix);
        Radius *= matrix.GetMaxScaleOnAxis();
        return ref this;
    }

    /// <summary>Translates the sphere's center by the given offset.</summary>
    [UnscopedRef]
    public ref Sphere Translate(in Vector3 offset)
    {
        Center.Add(offset);
        return ref this;
    }

    /// <summary>Expands the boundaries of this sphere to include the given point.</summary>
    [UnscopedRef]
    public ref Sphere ExpandByPoint(in Vector3 point)
    {
        if (IsEmpty())
        {
            Center = point;
            Radius = 0;
            return ref this;
        }

        Vector3 v = default;
        v.SubVectors(point, Center);
        float lengthSq = v.LengthSq();

        if (lengthSq > Radius * Radius)
        {
            // calculate the minimal sphere
            float length = MathF.Sqrt(lengthSq);
            float delta = (length - Radius) * 0.5f;
            Center.AddScaledVector(v, delta / length);
            Radius += delta;
        }

        return ref this;
    }

    /// <summary>Expands this sphere to enclose both the original sphere and the given sphere.</summary>
    [UnscopedRef]
    public ref Sphere Union(in Sphere sphere)
    {
        if (sphere.IsEmpty())
        {
            return ref this;
        }

        if (IsEmpty())
        {
            return ref Copy(sphere);
        }

        if (Center.Equals(sphere.Center))
        {
            Radius = MathF.Max(Radius, sphere.Radius);
        }
        else
        {
            Vector3 v2 = default;
            v2.SubVectors(sphere.Center, Center).SetLength(sphere.Radius);
            Vector3 v1 = sphere.Center;
            ExpandByPoint(v1.Add(v2));
            v1 = sphere.Center;
            ExpandByPoint(v1.Sub(v2));
        }

        return ref this;
    }

    /// <summary>Returns a copy of this sphere.</summary>
    public readonly Sphere Clone() => this;

    /// <inheritdoc />
    public readonly bool Equals(Sphere other) => other.Center.Equals(Center) && other.Radius == Radius;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Sphere other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(Center, Radius);

    /// <inheritdoc />
    public override readonly string ToString() => $"Sphere(center: {Center}, radius: {Radius})";

    [UnscopedRef]
    private ref Sphere SetRadiusFromPoints(ReadOnlySpan<Vector3> points)
    {
        float maxRadiusSq = 0;
        for (int i = 0; i < points.Length; i++)
        {
            maxRadiusSq = MathF.Max(maxRadiusSq, Center.DistanceToSquared(points[i]));
        }

        Radius = MathF.Sqrt(maxRadiusSq);
        return ref this;
    }
}
