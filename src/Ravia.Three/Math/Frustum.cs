// Ported from three.js r186 (src/math/Frustum.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Deferred: intersectsSprite (Sprite arrives in a later milestone).
// `planes` is an inline array of six Plane structs.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Ravia.Three;

/// <summary>
/// Fixed six-plane inline buffer backing <see cref="Frustum.Planes"/>. Indexable (<c>f.Planes[0]</c>) and implicitly
/// convertible to <see cref="Span{T}"/>.
/// </summary>
[InlineArray(Length)]
public struct FrustumPlanes
{
    /// <summary>Number of planes (6).</summary>
    public const int Length = 6;

    private Plane _element0;
}

/// <summary>
/// A frustum bounded by six planes (three.js <c>Frustum</c>), used for camera culling. <c>new Frustum()</c> holds six
/// <c>new Plane()</c>; <c>default(Frustum)</c> holds six zero planes.
/// </summary>
public struct Frustum
{
    /// <summary>The six planes: right, left, bottom, top, far, near (three.js order).</summary>
    public FrustumPlanes Planes;

    /// <summary>Constructs a frustum of six default planes (normal (1, 0, 0), constant 0).</summary>
    public Frustum()
    {
        for (int i = 0; i < FrustumPlanes.Length; i++)
        {
            Planes[i] = new Plane();
        }
    }

    /// <summary>Constructs a frustum from the given planes.</summary>
    public Frustum(in Plane p0, in Plane p1, in Plane p2, in Plane p3, in Plane p4, in Plane p5)
    {
        Set(p0, p1, p2, p3, p4, p5);
    }

    /// <summary>Sets the frustum planes by copying the given planes.</summary>
    [UnscopedRef]
    public ref Frustum Set(in Plane p0, in Plane p1, in Plane p2, in Plane p3, in Plane p4, in Plane p5)
    {
        Planes[0] = p0;
        Planes[1] = p1;
        Planes[2] = p2;
        Planes[3] = p3;
        Planes[4] = p4;
        Planes[5] = p5;
        return ref this;
    }

    /// <summary>Copies the planes of the given frustum into this instance.</summary>
    [UnscopedRef]
    public ref Frustum Copy(in Frustum frustum)
    {
        Planes = frustum.Planes;
        return ref this;
    }

    /// <summary>
    /// Sets the frustum planes from the given projection (or view-projection) matrix. <paramref name="reversedDepth"/>
    /// swaps the near/far plane equations for reversed-depth projections.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The coordinate system is invalid.</exception>
    [UnscopedRef]
    public ref Frustum SetFromProjectionMatrix(in Matrix4 m, CoordinateSystem coordinateSystem = CoordinateSystem.WebGL, bool reversedDepth = false)
    {
        ReadOnlySpan<float> me = m.Elements;
        float me0 = me[0], me1 = me[1], me2 = me[2], me3 = me[3];
        float me4 = me[4], me5 = me[5], me6 = me[6], me7 = me[7];
        float me8 = me[8], me9 = me[9], me10 = me[10], me11 = me[11];
        float me12 = me[12], me13 = me[13], me14 = me[14], me15 = me[15];

        Planes[0].SetComponents(me3 - me0, me7 - me4, me11 - me8, me15 - me12).Normalize();
        Planes[1].SetComponents(me3 + me0, me7 + me4, me11 + me8, me15 + me12).Normalize();
        Planes[2].SetComponents(me3 + me1, me7 + me5, me11 + me9, me15 + me13).Normalize();
        Planes[3].SetComponents(me3 - me1, me7 - me5, me11 - me9, me15 - me13).Normalize();

        if (reversedDepth)
        {
            Planes[4].SetComponents(me2, me6, me10, me14); // far
            Planes[5].SetComponents(me3 - me2, me7 - me6, me11 - me10, me15 - me14).Normalize(); // near
        }
        else
        {
            Planes[4].SetComponents(me3 - me2, me7 - me6, me11 - me10, me15 - me14); // far

            if (coordinateSystem == CoordinateSystem.WebGL)
            {
                Planes[5].SetComponents(me3 + me2, me7 + me6, me11 + me10, me15 + me14).Normalize(); // near
            }
            else if (coordinateSystem == CoordinateSystem.WebGPU)
            {
                Planes[5].SetComponents(me2, me6, me10, me14).Normalize(); // near
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(coordinateSystem), coordinateSystem, "THREE.Frustum.SetFromProjectionMatrix(): Invalid coordinate system.");
            }
        }

        // A perspective camera without a far cutoff has an always-positive half-space.
        ref Plane far = ref Planes[4];
        if (far.Normal.X != 0 || far.Normal.Y != 0 || far.Normal.Z != 0 || !(far.Constant > 0))
            far.Normalize();

        return ref this;
    }

    /// <summary>
    /// Returns true if the object's geometry bounding sphere (computed when missing), transformed by the object's
    /// <see cref="Object3D.MatrixWorld"/>, intersects the frustum. Objects without a geometry return false (three.js
    /// throws).
    /// </summary>
    public readonly bool IntersectsObject(Object3D @object)
    {
        ArgumentNullException.ThrowIfNull(@object);
        BufferGeometry? geometry = @object.BoundsGeometry;
        if (geometry is null)
        {
            return false;
        }

        if (geometry.BoundingSphere is null)
        {
            geometry.ComputeBoundingSphere();
        }

        Sphere sphere = geometry.BoundingSphere.GetValueOrDefault();
        sphere.ApplyMatrix4(@object.MatrixWorld);
        return IntersectsSphere(sphere);
    }

    /// <summary>Returns true if the given bounding sphere intersects the frustum.</summary>
    public readonly bool IntersectsSphere(in Sphere sphere)
    {
        float negRadius = -sphere.Radius;
        for (int i = 0; i < FrustumPlanes.Length; i++)
        {
            float distance = Planes[i].DistanceToPoint(sphere.Center);
            if (distance < negRadius)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns true if the given bounding box intersects the frustum.</summary>
    public readonly bool IntersectsBox(in Box3 box)
    {
        Vector3 v = default;
        for (int i = 0; i < FrustumPlanes.Length; i++)
        {
            ref readonly Plane plane = ref Planes[i];

            // corner at max distance
            v.X = plane.Normal.X > 0 ? box.Max.X : box.Min.X;
            v.Y = plane.Normal.Y > 0 ? box.Max.Y : box.Min.Y;
            v.Z = plane.Normal.Z > 0 ? box.Max.Z : box.Min.Z;

            if (plane.DistanceToPoint(v) < 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns true if the given point lies within the frustum.</summary>
    public readonly bool ContainsPoint(in Vector3 point)
    {
        for (int i = 0; i < FrustumPlanes.Length; i++)
        {
            if (Planes[i].DistanceToPoint(point) < 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns a copy of this frustum.</summary>
    public readonly Frustum Clone() => this;
}
