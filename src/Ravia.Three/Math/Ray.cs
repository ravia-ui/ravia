// Ported from three.js r186 (src/math/Ray.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Methods that return `target` or `null` in three.js return bool here (target is left untouched on false);
// distanceToPlane returns float? (null = no intersection). distanceSqToSegment's optional outputs are an overload.

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>
/// A ray that emits from an origin in a certain direction (three.js <c>Ray</c>). <c>new Ray()</c> has origin 0 and
/// direction (0, 0, −1); <c>default(Ray)</c> has a zero direction.
/// </summary>
public struct Ray : IEquatable<Ray>
{
    /// <summary>The origin of the ray.</summary>
    public Vector3 Origin;

    /// <summary>The (normalized) direction of the ray.</summary>
    public Vector3 Direction;

    /// <summary>Constructs a ray at the origin pointing down the negative z-axis.</summary>
    public Ray()
    {
        Direction = new Vector3(0, 0, -1);
    }

    /// <summary>Constructs a ray from an origin and a (normalized) direction.</summary>
    public Ray(in Vector3 origin, in Vector3 direction)
    {
        Origin = origin;
        Direction = direction;
    }

    /// <summary>Sets the ray's components.</summary>
    [UnscopedRef]
    public ref Ray Set(in Vector3 origin, in Vector3 direction)
    {
        Origin = origin;
        Direction = direction;
        return ref this;
    }

    /// <summary>Copies the given ray into this instance.</summary>
    [UnscopedRef]
    public ref Ray Copy(in Ray ray)
    {
        Origin = ray.Origin;
        Direction = ray.Direction;
        return ref this;
    }

    /// <summary>Writes the position along the ray at distance <paramref name="t"/> into <paramref name="target"/>.</summary>
    public readonly ref Vector3 At(float t, ref Vector3 target)
    {
        target.Copy(Origin).AddScaledVector(Direction, t);
        return ref target;
    }

    /// <summary>Points the ray at the given world-space point.</summary>
    [UnscopedRef]
    public ref Ray LookAt(in Vector3 v)
    {
        Direction.Copy(v).Sub(Origin).Normalize();
        return ref this;
    }

    /// <summary>Shifts the origin of this ray along its direction by <paramref name="t"/>.</summary>
    [UnscopedRef]
    public ref Ray Recast(float t)
    {
        Vector3 v = default;
        Origin = At(t, ref v);
        return ref this;
    }

    /// <summary>Writes the point along this ray closest to the given point into <paramref name="target"/>.</summary>
    public readonly ref Vector3 ClosestPointToPoint(in Vector3 point, ref Vector3 target)
    {
        target.SubVectors(point, Origin);
        float directionDistance = target.Dot(Direction);
        if (directionDistance < 0)
        {
            target.Copy(Origin);
        }
        else
        {
            target.Copy(Origin).AddScaledVector(Direction, directionDistance);
        }

        return ref target;
    }

    /// <summary>Returns the distance of the closest approach between this ray and the given point.</summary>
    public readonly float DistanceToPoint(in Vector3 point) => MathF.Sqrt(DistanceSqToPoint(point));

    /// <summary>Returns the squared distance of the closest approach between this ray and the given point.</summary>
    public readonly float DistanceSqToPoint(in Vector3 point)
    {
        Vector3 v = default;
        float directionDistance = v.SubVectors(point, Origin).Dot(Direction);

        // point behind the ray
        if (directionDistance < 0)
        {
            return Origin.DistanceToSquared(point);
        }

        v.Copy(Origin).AddScaledVector(Direction, directionDistance);
        return v.DistanceToSquared(point);
    }

    /// <summary>Returns the squared distance between this ray and the line segment <paramref name="v0"/>–<paramref name="v1"/>.</summary>
    public readonly float DistanceSqToSegment(in Vector3 v0, in Vector3 v1)
    {
        Vector3 pointOnRay = default, pointOnSegment = default;
        return DistanceSqToSegment(v0, v1, ref pointOnRay, ref pointOnSegment);
    }

    /// <summary>
    /// Returns the squared distance between this ray and the line segment <paramref name="v0"/>–<paramref name="v1"/>,
    /// writing the closest points on the ray and on the segment.
    /// </summary>
    public readonly float DistanceSqToSegment(in Vector3 v0, in Vector3 v1, ref Vector3 optionalPointOnRay, ref Vector3 optionalPointOnSegment)
    {
        // from https://github.com/pmjoniak/GeometricTools/blob/master/GTEngine/Include/Mathematics/GteDistRaySegment.h
        // It returns the min distance between the ray and the segment defined by v0 and v1.
        Vector3 segCenter = v0;
        segCenter.Add(v1).MultiplyScalar(0.5f);
        Vector3 segDir = v1;
        segDir.Sub(v0).Normalize();
        Vector3 diff = Origin;
        diff.Sub(segCenter);

        float segExtent = v0.DistanceTo(v1) * 0.5f;
        float a01 = -Direction.Dot(segDir);
        float b0 = diff.Dot(Direction);
        float b1 = -diff.Dot(segDir);
        float c = diff.LengthSq();
        float det = MathF.Abs(1 - (a01 * a01));
        float s0, s1, sqrDist, extDet;

        if (det > 0)
        {
            // The ray and segment are not parallel.
            s0 = (a01 * b1) - b0;
            s1 = (a01 * b0) - b1;
            extDet = segExtent * det;

            if (s0 >= 0)
            {
                if (s1 >= -extDet)
                {
                    if (s1 <= extDet)
                    {
                        // region 0: minimum at interior points of ray and segment.
                        float invDet = 1 / det;
                        s0 *= invDet;
                        s1 *= invDet;
                        sqrDist = (s0 * (s0 + (a01 * s1) + (2 * b0))) + (s1 * ((a01 * s0) + s1 + (2 * b1))) + c;
                    }
                    else
                    {
                        // region 1
                        s1 = segExtent;
                        s0 = MathF.Max(0, -((a01 * s1) + b0));
                        sqrDist = (-s0 * s0) + (s1 * (s1 + (2 * b1))) + c;
                    }
                }
                else
                {
                    // region 5
                    s1 = -segExtent;
                    s0 = MathF.Max(0, -((a01 * s1) + b0));
                    sqrDist = (-s0 * s0) + (s1 * (s1 + (2 * b1))) + c;
                }
            }
            else
            {
                if (s1 <= -extDet)
                {
                    // region 4
                    s0 = MathF.Max(0, -((-a01 * segExtent) + b0));
                    s1 = s0 > 0 ? -segExtent : MathF.Min(MathF.Max(-segExtent, -b1), segExtent);
                    sqrDist = (-s0 * s0) + (s1 * (s1 + (2 * b1))) + c;
                }
                else if (s1 <= extDet)
                {
                    // region 3
                    s0 = 0;
                    s1 = MathF.Min(MathF.Max(-segExtent, -b1), segExtent);
                    sqrDist = (s1 * (s1 + (2 * b1))) + c;
                }
                else
                {
                    // region 2
                    s0 = MathF.Max(0, -((a01 * segExtent) + b0));
                    s1 = s0 > 0 ? segExtent : MathF.Min(MathF.Max(-segExtent, -b1), segExtent);
                    sqrDist = (-s0 * s0) + (s1 * (s1 + (2 * b1))) + c;
                }
            }
        }
        else
        {
            // Ray and segment are parallel.
            s1 = a01 > 0 ? -segExtent : segExtent;
            s0 = MathF.Max(0, -((a01 * s1) + b0));
            sqrDist = (-s0 * s0) + (s1 * (s1 + (2 * b1))) + c;
        }

        optionalPointOnRay.Copy(Origin).AddScaledVector(Direction, s0);
        optionalPointOnSegment.Copy(segCenter).AddScaledVector(segDir, s1);
        return sqrDist;
    }

    /// <summary>
    /// Intersects this ray with the given sphere, writing the intersection point into <paramref name="target"/>.
    /// Returns false (target untouched) when there is no intersection or the sphere is empty.
    /// </summary>
    public readonly bool IntersectSphere(in Sphere sphere, ref Vector3 target)
    {
        // handle empty spheres, see #31187
        if (sphere.Radius < 0)
        {
            return false;
        }

        Vector3 v = default;
        v.SubVectors(sphere.Center, Origin);
        float tca = v.Dot(Direction);
        float d2 = v.Dot(v) - (tca * tca);
        float radius2 = sphere.Radius * sphere.Radius;

        if (d2 > radius2)
        {
            return false;
        }

        float thc = MathF.Sqrt(radius2 - d2);

        // t0 = first intersect point - entrance on front of sphere
        float t0 = tca - thc;

        // t1 = second intersect point - exit point on back of sphere
        float t1 = tca + thc;

        // test to see if t1 is behind the ray - if so, return false
        if (t1 < 0)
        {
            return false;
        }

        // test to see if t0 is behind the ray: if it is, the ray is inside the sphere, so return the second exit point
        At(t0 < 0 ? t1 : t0, ref target);
        return true;
    }

    /// <summary>Returns true if this ray intersects the given sphere.</summary>
    public readonly bool IntersectsSphere(in Sphere sphere)
    {
        // handle empty spheres, see #31187
        if (sphere.Radius < 0)
        {
            return false;
        }

        return DistanceSqToPoint(sphere.Center) <= sphere.Radius * sphere.Radius;
    }

    /// <summary>Returns the distance along the ray to the given plane, or null when the ray does not hit it.</summary>
    public readonly float? DistanceToPlane(in Plane plane)
    {
        float denominator = plane.Normal.Dot(Direction);

        if (denominator == 0)
        {
            // line is coplanar, return origin
            if (plane.DistanceToPoint(Origin) == 0)
            {
                return 0;
            }

            return null;
        }

        float t = -(Origin.Dot(plane.Normal) + plane.Constant) / denominator;

        // Return if the ray never intersects the plane
        return t >= 0 ? t : null;
    }

    /// <summary>
    /// Intersects this ray with the given plane, writing the intersection point into <paramref name="target"/>.
    /// Returns false (target untouched) when there is no intersection.
    /// </summary>
    public readonly bool IntersectPlane(in Plane plane, ref Vector3 target)
    {
        float? t = DistanceToPlane(plane);
        if (t is not float distance)
        {
            return false;
        }

        At(distance, ref target);
        return true;
    }

    /// <summary>Returns true if this ray intersects the given plane.</summary>
    public readonly bool IntersectsPlane(in Plane plane)
    {
        // check if the ray lies on the plane first
        float distToPoint = plane.DistanceToPoint(Origin);
        if (distToPoint == 0)
        {
            return true;
        }

        float denominator = plane.Normal.Dot(Direction);

        // ray origin is behind the plane (and is pointing behind it)
        return denominator * distToPoint < 0;
    }

    /// <summary>
    /// Intersects this ray with the given box, writing the intersection point into <paramref name="target"/>.
    /// Returns false (target untouched) when there is no intersection.
    /// </summary>
    public readonly bool IntersectBox(in Box3 box, ref Vector3 target)
    {
        float tmin, tmax, tymin, tymax, tzmin, tzmax;

        float invdirx = 1 / Direction.X,
            invdiry = 1 / Direction.Y,
            invdirz = 1 / Direction.Z;

        if (invdirx >= 0)
        {
            tmin = (box.Min.X - Origin.X) * invdirx;
            tmax = (box.Max.X - Origin.X) * invdirx;
        }
        else
        {
            tmin = (box.Max.X - Origin.X) * invdirx;
            tmax = (box.Min.X - Origin.X) * invdirx;
        }

        if (invdiry >= 0)
        {
            tymin = (box.Min.Y - Origin.Y) * invdiry;
            tymax = (box.Max.Y - Origin.Y) * invdiry;
        }
        else
        {
            tymin = (box.Max.Y - Origin.Y) * invdiry;
            tymax = (box.Min.Y - Origin.Y) * invdiry;
        }

        if (tmin > tymax || tymin > tmax)
        {
            return false;
        }

        if (tymin > tmin || float.IsNaN(tmin))
        {
            tmin = tymin;
        }

        if (tymax < tmax || float.IsNaN(tmax))
        {
            tmax = tymax;
        }

        if (invdirz >= 0)
        {
            tzmin = (box.Min.Z - Origin.Z) * invdirz;
            tzmax = (box.Max.Z - Origin.Z) * invdirz;
        }
        else
        {
            tzmin = (box.Max.Z - Origin.Z) * invdirz;
            tzmax = (box.Min.Z - Origin.Z) * invdirz;
        }

        if (tmin > tzmax || tzmin > tmax)
        {
            return false;
        }

        if (tzmin > tmin || float.IsNaN(tmin))
        {
            tmin = tzmin;
        }

        if (tzmax < tmax || float.IsNaN(tmax))
        {
            tmax = tzmax;
        }

        // return point closest to the ray (positive side)
        if (tmax < 0)
        {
            return false;
        }

        At(tmin >= 0 ? tmin : tmax, ref target);
        return true;
    }

    /// <summary>Returns true if this ray intersects the given box.</summary>
    public readonly bool IntersectsBox(in Box3 box)
    {
        Vector3 v = default;
        return IntersectBox(box, ref v);
    }

    /// <summary>
    /// Intersects this ray with the triangle <paramref name="a"/>, <paramref name="b"/>, <paramref name="c"/>
    /// (watertight test), writing the intersection point into <paramref name="target"/>. Returns false (target
    /// untouched) when there is no intersection or the triangle is back-facing and <paramref name="backfaceCulling"/>
    /// is set.
    /// </summary>
    public readonly bool IntersectTriangle(in Vector3 a, in Vector3 b, in Vector3 c, bool backfaceCulling, ref Vector3 target)
    {
        // Watertight ray-triangle intersection (Woop, Benthin, Wald 2013). Translate the vertices into the ray's
        // frame, permute so the dominant direction axis is z, then shear so the ray points along +z.
        float dx = Direction.X;
        float dy = Direction.Y;
        float dz = Direction.Z;

        float aox = a.X - Origin.X, aoy = a.Y - Origin.Y, aoz = a.Z - Origin.Z;
        float box = b.X - Origin.X, boy = b.Y - Origin.Y, boz = b.Z - Origin.Z;
        float cox = c.X - Origin.X, coy = c.Y - Origin.Y, coz = c.Z - Origin.Z;

        float adx = MathF.Abs(dx), ady = MathF.Abs(dy), adz = MathF.Abs(dz);

        float dkx, dky, dkz;
        float akx, aky, akz, bkx, bky, bkz, ckx, cky, ckz;

        if (adx >= ady && adx >= adz)
        {
            dkz = dx; akz = aox; bkz = box; ckz = cox;
            if (dx >= 0)
            {
                dkx = dy; dky = dz;
                akx = aoy; aky = aoz; bkx = boy; bky = boz; ckx = coy; cky = coz;
            }
            else
            {
                dkx = dz; dky = dy;
                akx = aoz; aky = aoy; bkx = boz; bky = boy; ckx = coz; cky = coy;
            }
        }
        else if (ady >= adz)
        {
            dkz = dy; akz = aoy; bkz = boy; ckz = coy;
            if (dy >= 0)
            {
                dkx = dz; dky = dx;
                akx = aoz; aky = aox; bkx = boz; bky = box; ckx = coz; cky = cox;
            }
            else
            {
                dkx = dx; dky = dz;
                akx = aox; aky = aoz; bkx = box; bky = boz; ckx = cox; cky = coz;
            }
        }
        else
        {
            dkz = dz; akz = aoz; bkz = boz; ckz = coz;
            if (dz >= 0)
            {
                dkx = dx; dky = dy;
                akx = aox; aky = aoy; bkx = box; bky = boy; ckx = cox; cky = coy;
            }
            else
            {
                dkx = dy; dky = dx;
                akx = aoy; aky = aox; bkx = boy; bky = box; ckx = coy; cky = cox;
            }
        }

        if (dkz == 0)
        {
            return false;
        }

        float sx = dkx / dkz, sy = dky / dkz, sz = 1 / dkz;

        float ax = akx - (sx * akz), ay = aky - (sy * akz);
        float bx = bkx - (sx * bkz), by = bky - (sy * bkz);
        float cx = ckx - (sx * ckz), cy = cky - (sy * ckz);

        // Scaled barycentric coordinates (edge functions).
        float u = (cx * by) - (cy * bx);
        float v = (ax * cy) - (ay * cx);
        float w = (bx * ay) - (by * ax);

        if (backfaceCulling)
        {
            if (u < 0 || v < 0 || w < 0)
            {
                return false;
            }
        }
        else if ((u < 0 || v < 0 || w < 0) && (u > 0 || v > 0 || w > 0))
        {
            return false;
        }

        float det = u + v + w;
        if (det == 0)
        {
            return false;
        }

        float tScaled = sz * ((u * akz) + (v * bkz) + (w * ckz));

        // Reject hits behind the ray origin.
        if (det > 0 ? tScaled < 0 : tScaled > 0)
        {
            return false;
        }

        At(tScaled / det, ref target);
        return true;
    }

    /// <summary>Transforms this ray by the given 4x4 matrix.</summary>
    [UnscopedRef]
    public ref Ray ApplyMatrix4(in Matrix4 matrix4)
    {
        Origin.ApplyMatrix4(matrix4);
        Direction.TransformDirection(matrix4);
        return ref this;
    }

    /// <summary>Returns a copy of this ray.</summary>
    public readonly Ray Clone() => this;

    /// <inheritdoc />
    public readonly bool Equals(Ray other) => other.Origin.Equals(Origin) && other.Direction.Equals(Direction);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Ray other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(Origin, Direction);

    /// <inheritdoc />
    public override readonly string ToString() => $"Ray(origin: {Origin}, direction: {Direction})";
}
