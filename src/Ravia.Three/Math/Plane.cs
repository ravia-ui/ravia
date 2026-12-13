// Ported from three.js r186 (src/math/Plane.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Deferred: intersectLine/intersectsLine (Line3 arrives in a later wave). Not ported: isPlane, toJSON/fromJSON.
// applyMatrix4's optional normal matrix is an overload. Name clash with System.Numerics.Plane: inside
// `namespace Ravia.Three` this type wins.

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>
/// A two-dimensional surface extending infinitely in 3D space, in Hessian normal form (three.js <c>Plane</c>):
/// a unit normal and a signed distance from the origin. <c>new Plane()</c> has normal (1, 0, 0) and constant 0;
/// <c>default(Plane)</c> has a zero normal.
/// </summary>
public struct Plane : IEquatable<Plane>
{
    /// <summary>A unit length vector defining the normal of the plane.</summary>
    public Vector3 Normal;

    /// <summary>The signed distance from the origin to the plane.</summary>
    public float Constant;

    /// <summary>Constructs the plane with normal (1, 0, 0) and constant 0.</summary>
    public Plane()
    {
        Normal = new Vector3(1, 0, 0);
    }

    /// <summary>Constructs a plane from a unit normal and a constant.</summary>
    public Plane(in Vector3 normal, float constant = 0)
    {
        Normal = normal;
        Constant = constant;
    }

    /// <summary>Sets the plane components.</summary>
    [UnscopedRef]
    public ref Plane Set(in Vector3 normal, float constant)
    {
        Normal = normal;
        Constant = constant;
        return ref this;
    }

    /// <summary>Sets the plane components from the normal's x, y, z and the constant w.</summary>
    [UnscopedRef]
    public ref Plane SetComponents(float x, float y, float z, float w)
    {
        Normal.Set(x, y, z);
        Constant = w;
        return ref this;
    }

    /// <summary>Sets the plane from the given unit normal and a coplanar point.</summary>
    [UnscopedRef]
    public ref Plane SetFromNormalAndCoplanarPoint(in Vector3 normal, in Vector3 point)
    {
        Normal = normal;
        Constant = -point.Dot(Normal);
        return ref this;
    }

    /// <summary>Sets the plane from three coplanar points (winding order is counter-clockwise).</summary>
    [UnscopedRef]
    public ref Plane SetFromCoplanarPoints(in Vector3 a, in Vector3 b, in Vector3 c)
    {
        Vector3 normal = default;
        Vector3 v2 = default;
        normal.SubVectors(c, b).Cross(v2.SubVectors(a, b)).Normalize();
        SetFromNormalAndCoplanarPoint(normal, a);
        return ref this;
    }

    /// <summary>Copies the given plane into this instance.</summary>
    [UnscopedRef]
    public ref Plane Copy(in Plane plane)
    {
        Normal = plane.Normal;
        Constant = plane.Constant;
        return ref this;
    }

    /// <summary>Normalizes the normal vector and adjusts the constant accordingly.</summary>
    [UnscopedRef]
    public ref Plane Normalize()
    {
        float inverseNormalLength = 1.0f / Normal.Length();
        Normal.MultiplyScalar(inverseNormalLength);
        Constant *= inverseNormalLength;
        return ref this;
    }

    /// <summary>Negates both the normal vector and the constant.</summary>
    [UnscopedRef]
    public ref Plane Negate()
    {
        Constant *= -1;
        Normal.Negate();
        return ref this;
    }

    /// <summary>Returns the signed distance from the given point to this plane.</summary>
    public readonly float DistanceToPoint(in Vector3 point) => Normal.Dot(point) + Constant;

    /// <summary>Returns the signed distance from the given sphere to this plane.</summary>
    public readonly float DistanceToSphere(in Sphere sphere) => DistanceToPoint(sphere.Center) - sphere.Radius;

    /// <summary>Projects the given point onto the plane and writes it into <paramref name="target"/>.</summary>
    public readonly ref Vector3 ProjectPoint(in Vector3 point, ref Vector3 target)
    {
        float distance = DistanceToPoint(point);
        target.Copy(point).AddScaledVector(Normal, -distance);
        return ref target;
    }

    /// <summary>Returns true if the given bounding box intersects this plane.</summary>
    public readonly bool IntersectsBox(in Box3 box) => box.IntersectsPlane(this);

    /// <summary>Returns true if the given bounding sphere intersects this plane.</summary>
    public readonly bool IntersectsSphere(in Sphere sphere) => sphere.IntersectsPlane(this);

    /// <summary>Writes a point coplanar to the plane (the projection of the origin) into <paramref name="target"/>.</summary>
    public readonly ref Vector3 CoplanarPoint(ref Vector3 target)
    {
        target.Copy(Normal).MultiplyScalar(-Constant);
        return ref target;
    }

    /// <summary>Applies a 4x4 matrix to the plane (the normal matrix is computed from it).</summary>
    [UnscopedRef]
    public ref Plane ApplyMatrix4(in Matrix4 matrix)
    {
        Matrix3 normalMatrix = default;
        normalMatrix.GetNormalMatrix(matrix);
        ApplyMatrix4(matrix, normalMatrix);
        return ref this;
    }

    /// <summary>Applies a 4x4 matrix to the plane using a precomputed normal matrix.</summary>
    [UnscopedRef]
    public ref Plane ApplyMatrix4(in Matrix4 matrix, in Matrix3 normalMatrix)
    {
        Vector3 referencePoint = default;
        CoplanarPoint(ref referencePoint).ApplyMatrix4(matrix);
        Normal.ApplyMatrix3(normalMatrix).Normalize();
        Constant = -referencePoint.Dot(Normal);
        return ref this;
    }

    /// <summary>Translates the plane by the distance of the given offset along the normal.</summary>
    [UnscopedRef]
    public ref Plane Translate(in Vector3 offset)
    {
        Constant -= offset.Dot(Normal);
        return ref this;
    }

    /// <summary>Returns a copy of this plane.</summary>
    public readonly Plane Clone() => this;

    /// <inheritdoc />
    public readonly bool Equals(Plane other) => other.Normal.Equals(Normal) && other.Constant == Constant;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Plane other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(Normal, Constant);

    /// <inheritdoc />
    public override readonly string ToString() => $"Plane(normal: {Normal}, constant: {Constant})";
}
