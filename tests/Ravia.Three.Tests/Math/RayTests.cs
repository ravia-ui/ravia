// Ported from three.js r186 (test/unit/src/math/Ray.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// three.js returns `null` (and leaves the target untouched) when there is no intersection; the C# methods return
// false and leave the target untouched, so both the bool and the untouched target are asserted. "copy/equals"
// reassigning a.origin checks reference aliasing; with value types it is ported as field assignment.

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Math;

public sealed class RayTests
{
    [Fact]
    public void Instancing()
    {
        Ray a = new();
        Assert.Equal(Zero3, a.Origin);
        Assert.Equal(new Vector3(0, 0, -1), a.Direction);

        a = new Ray(Two3, One3);
        Assert.Equal(Two3, a.Origin);
        Assert.Equal(One3, a.Direction);
    }

    [Fact]
    public void Set()
    {
        Ray a = new();
        a.Set(One3, One3);
        Assert.Equal(One3, a.Origin);
        Assert.Equal(One3, a.Direction);
    }

    [Fact]
    public void RecastClone()
    {
        Ray a = new(One3, new Vector3(0, 0, 1));

        Assert.True(a.Clone().Recast(0).Equals(a));

        Ray b = a.Clone();
        Assert.True(b.Recast(-1).Equals(new Ray(new Vector3(1, 1, 0), new Vector3(0, 0, 1))));

        Ray c = a.Clone();
        Assert.True(c.Recast(1).Equals(new Ray(new Vector3(1, 1, 2), new Vector3(0, 0, 1))));

        Ray d = a.Clone();
        Ray e = d.Clone();
        e.Recast(1);
        Assert.True(d.Equals(a));
        Assert.False(e.Equals(d));
        Assert.True(e.Equals(c));
    }

    [Fact]
    public void CopyEquals()
    {
        Ray a = new(Zero3, One3);
        Ray b = new();
        b.Copy(a);
        Assert.Equal(Zero3, b.Origin);
        Assert.Equal(One3, b.Direction);

        // ensure that it is a true copy
        a.Origin = One3;
        a.Direction = Zero3;
        Assert.Equal(Zero3, b.Origin);
        Assert.Equal(One3, b.Direction);
        Assert.False(a.Equals((object)b));
    }

    [Fact]
    public void At()
    {
        Ray a = new(One3, new Vector3(0, 0, 1));
        Vector3 point = default;

        a.At(0, ref point);
        Assert.Equal(One3, point);
        a.At(-1, ref point);
        Assert.Equal(new Vector3(1, 1, 0), point);
        a.At(1, ref point);
        Assert.Equal(new Vector3(1, 1, 2), point);
    }

    [Fact]
    public void LookAt()
    {
        Ray a = new(Two3, One3);
        Vector3 target = One3;
        Vector3 expected = target;
        expected.Sub(Two3).Normalize();

        a.LookAt(target);
        Assert.True(a.Direction.Equals(expected), "Check if we're looking in the right direction");
    }

    [Fact]
    public void ClosestPointToPoint()
    {
        Ray a = new(One3, new Vector3(0, 0, 1));
        Vector3 point = default;

        // behind the ray
        a.ClosestPointToPoint(Zero3, ref point);
        Assert.Equal(One3, point);

        // front of the ray
        a.ClosestPointToPoint(new Vector3(0, 0, 50), ref point);
        Assert.Equal(new Vector3(1, 1, 50), point);

        // exactly on the ray
        a.ClosestPointToPoint(One3, ref point);
        Assert.Equal(One3, point);
    }

    [Fact]
    public void DistanceToPoint()
    {
        Ray a = new(One3, new Vector3(0, 0, 1));

        // behind the ray
        Assert.Equal(MathF.Sqrt(3), a.DistanceToPoint(Zero3));

        // front of the ray
        Assert.Equal(MathF.Sqrt(2), a.DistanceToPoint(new Vector3(0, 0, 50)));

        // exactly on the ray
        Assert.Equal(0, a.DistanceToPoint(One3));
    }

    [Fact]
    public void DistanceSqToPoint()
    {
        Ray a = new(One3, new Vector3(0, 0, 1));

        Assert.Equal(3, a.DistanceSqToPoint(Zero3));
        Assert.Equal(2, a.DistanceSqToPoint(new Vector3(0, 0, 50)));
        Assert.Equal(0, a.DistanceSqToPoint(One3));
    }

    [Fact]
    public void DistanceSqToSegment()
    {
        Ray a = new(One3, new Vector3(0, 0, 1));
        Vector3 ptOnLine = default;
        Vector3 ptOnSegment = default;

        // segment in front of the ray
        Vector3 v0 = new(3, 5, 50);
        Vector3 v1 = new(50, 50, 50); // just a far away point
        float distSqr = a.DistanceSqToSegment(v0, v1, ref ptOnLine, ref ptOnSegment);

        Assert.True(ptOnSegment.DistanceTo(v0) < 0.0001f);
        Assert.True(ptOnLine.DistanceTo(new Vector3(1, 1, 50)) < 0.0001f);

        // ((3-1) * (3-1) + (5-1) * (5-1) = 4 + 16 = 20
        Assert.True(MathF.Abs(distSqr - 20) < 0.0001f);

        // segment behind the ray
        v0 = new Vector3(-50, -50, -50); // just a far away point
        v1 = new Vector3(-3, -5, -4);
        distSqr = a.DistanceSqToSegment(v0, v1, ref ptOnLine, ref ptOnSegment);

        Assert.True(ptOnSegment.DistanceTo(v1) < 0.0001f);
        Assert.True(ptOnLine.DistanceTo(One3) < 0.0001f);

        // ((-3-1) * (-3-1) + (-5-1) * (-5-1) + (-4-1) + (-4-1) = 16 + 36 + 25 = 77
        Assert.True(MathF.Abs(distSqr - 77) < 0.0001f);

        // exact intersection between the ray and the segment
        v0 = new Vector3(-50, -50, -50);
        v1 = new Vector3(50, 50, 50);
        distSqr = a.DistanceSqToSegment(v0, v1, ref ptOnLine, ref ptOnSegment);

        Assert.True(ptOnSegment.DistanceTo(One3) < 0.0001f);
        Assert.True(ptOnLine.DistanceTo(One3) < 0.0001f);
        Assert.True(distSqr < 0.0001f);

        // overload without outputs
        Assert.Equal(distSqr, a.DistanceSqToSegment(v0, v1));
    }

    [Fact]
    public void IntersectSphere()
    {
        const float tol = 0.0001f;
        Vector3 point;

        // ray a0 origin located at ( 0, 0, 0 ) and points outward in negative-z direction
        Ray a0 = new(Zero3, new Vector3(0, 0, -1));

        // ray a1 origin located at ( 1, 1, 1 ) and points left in negative-x direction
        Ray a1 = new(One3, new Vector3(-1, 0, 0));

        // sphere (radius of 2) located behind ray a0, should result in null
        Sphere b = new(new Vector3(0, 0, 3), 2);
        point = PosInf3;
        Assert.False(a0.IntersectSphere(b, ref point));
        Assert.Equal(PosInf3, point);

        // sphere (radius of 2) located in front of, but too far right of ray a0, should result in null
        b = new Sphere(new Vector3(3, 0, -1), 2);
        point = PosInf3;
        Assert.False(a0.IntersectSphere(b, ref point));
        Assert.Equal(PosInf3, point);

        // sphere (radius of 2) located below ray a1, should result in null
        b = new Sphere(new Vector3(1, -2, 1), 2);
        point = PosInf3;
        Assert.False(a1.IntersectSphere(b, ref point));
        Assert.Equal(PosInf3, point);

        // sphere (radius of 1) located to the left of ray a1, should result in intersection at 0, 1, 1
        b = new Sphere(new Vector3(-1, 1, 1), 1);
        Assert.True(a1.IntersectSphere(b, ref point));
        Assert.True(point.DistanceTo(new Vector3(0, 1, 1)) < tol);

        // sphere (radius of 1) located in front of ray a0, should result in intersection at 0, 0, -1
        b = new Sphere(new Vector3(0, 0, -2), 1);
        Assert.True(a0.IntersectSphere(b, ref point));
        Assert.True(point.DistanceTo(new Vector3(0, 0, -1)) < tol);

        // sphere (radius of 2) located in front & right of ray a0, should result in intersection at 0, 0, -1, or left-most edge of sphere
        b = new Sphere(new Vector3(2, 0, -1), 2);
        Assert.True(a0.IntersectSphere(b, ref point));
        Assert.True(point.DistanceTo(new Vector3(0, 0, -1)) < tol);

        // same situation as above, but move the sphere a fraction more to the right, and ray a0 should now just miss
        b = new Sphere(new Vector3(2.01f, 0, -1), 2);
        point = PosInf3;
        Assert.False(a0.IntersectSphere(b, ref point));
        Assert.Equal(PosInf3, point);

        // following QUnit.tests are for situations where the ray origin is inside the sphere

        // sphere (radius of 1) center located at ray a0 origin / sphere surrounds the ray origin, so the first intersect point 0, 0, 1,
        // is behind ray a0.  Therefore, second exit point on back of sphere will be returned: 0, 0, -1
        // thus keeping the intersection point always in front of the ray.
        b = new Sphere(Zero3, 1);
        Assert.True(a0.IntersectSphere(b, ref point));
        Assert.True(point.DistanceTo(new Vector3(0, 0, -1)) < tol);

        // sphere (radius of 4) center located behind ray a0 origin / sphere surrounds the ray origin, so the first intersect point 0, 0, 5,
        // is behind ray a0.  Therefore, second exit point on back of sphere will be returned: 0, 0, -3
        // thus keeping the intersection point always in front of the ray.
        b = new Sphere(new Vector3(0, 0, 1), 4);
        Assert.True(a0.IntersectSphere(b, ref point));
        Assert.True(point.DistanceTo(new Vector3(0, 0, -3)) < tol);

        // sphere (radius of 4) center located in front of ray a0 origin / sphere surrounds the ray origin, so the first intersect point 0, 0, 3,
        // is behind ray a0.  Therefore, second exit point on back of sphere will be returned: 0, 0, -5
        // thus keeping the intersection point always in front of the ray.
        b = new Sphere(new Vector3(0, 0, -1), 4);
        Assert.True(a0.IntersectSphere(b, ref point));
        Assert.True(point.DistanceTo(new Vector3(0, 0, -5)) < tol);

        // empty sphere should return null
        b = new Sphere(new Vector3(0, 0, -1), -1);
        point = PosInf3;
        Assert.False(a0.IntersectSphere(b, ref point));
        Assert.Equal(PosInf3, point);
    }

    [Fact]
    public void IntersectsSphere()
    {
        Ray a = new(One3, new Vector3(0, 0, 1));
        Sphere b = new(Zero3, 0.5f);
        Sphere c = new(Zero3, 1.5f);
        Sphere d = new(One3, 0.1f);
        Sphere e = new(Two3, 0.1f);
        Sphere f = new(Two3, 1);

        Assert.False(a.IntersectsSphere(b));
        Assert.False(a.IntersectsSphere(c));
        Assert.True(a.IntersectsSphere(d));
        Assert.False(a.IntersectsSphere(e));
        Assert.False(a.IntersectsSphere(f));

        // empty sphere never intersects
        Assert.False(a.IntersectsSphere(new Sphere(One3, -1)));
    }

    [Fact]
    public void IntersectPlane()
    {
        Ray a = new(One3, new Vector3(0, 0, 1));
        Vector3 point;

        // parallel plane behind
        Plane b = new();
        b.SetFromNormalAndCoplanarPoint(new Vector3(0, 0, 1), new Vector3(1, 1, -1));
        point = PosInf3;
        Assert.False(a.IntersectPlane(b, ref point));
        Assert.Equal(PosInf3, point);

        // parallel plane coincident with origin
        Plane c = new();
        c.SetFromNormalAndCoplanarPoint(new Vector3(0, 0, 1), new Vector3(1, 1, 0));
        point = PosInf3;
        Assert.False(a.IntersectPlane(c, ref point));
        Assert.Equal(PosInf3, point);

        // parallel plane infront
        Plane d = new();
        d.SetFromNormalAndCoplanarPoint(new Vector3(0, 0, 1), new Vector3(1, 1, 1));
        point = PosInf3;
        Assert.True(a.IntersectPlane(d, ref point));
        Assert.Equal(a.Origin, point);

        // perpendical ray that overlaps exactly
        Plane e = new();
        e.SetFromNormalAndCoplanarPoint(new Vector3(1, 0, 0), One3);
        point = PosInf3;
        Assert.True(a.IntersectPlane(e, ref point));
        Assert.Equal(a.Origin, point);

        // perpendical ray that doesn't overlap
        Plane f = new();
        f.SetFromNormalAndCoplanarPoint(new Vector3(1, 0, 0), Zero3);
        point = PosInf3;
        Assert.False(a.IntersectPlane(f, ref point));
        Assert.Equal(PosInf3, point);

        // DistanceToPlane mirrors the null results
        Assert.Null(a.DistanceToPlane(f));
        Assert.Equal(0f, a.DistanceToPlane(e));
    }

    [Fact]
    public void IntersectsPlane()
    {
        Ray a = new(One3, new Vector3(0, 0, 1));

        // parallel plane in front of the ray
        Plane b = new();
        b.SetFromNormalAndCoplanarPoint(new Vector3(0, 0, 1), One3.Sub(new Vector3(0, 0, -1)));
        Assert.True(a.IntersectsPlane(b));

        // parallel plane coincident with origin
        Plane c = new();
        c.SetFromNormalAndCoplanarPoint(new Vector3(0, 0, 1), One3.Sub(new Vector3(0, 0, 0)));
        Assert.True(a.IntersectsPlane(c));

        // parallel plane behind the ray
        Plane d = new();
        d.SetFromNormalAndCoplanarPoint(new Vector3(0, 0, 1), One3.Sub(new Vector3(0, 0, 1)));
        Assert.False(a.IntersectsPlane(d));

        // perpendical ray that overlaps exactly
        Plane e = new();
        e.SetFromNormalAndCoplanarPoint(new Vector3(1, 0, 0), One3);
        Assert.True(a.IntersectsPlane(e));

        // perpendical ray that doesn't overlap
        Plane f = new();
        f.SetFromNormalAndCoplanarPoint(new Vector3(1, 0, 0), Zero3);
        Assert.False(a.IntersectsPlane(f));
    }

    [Fact]
    public void IntersectBox()
    {
        const float tol = 0.0001f;
        Box3 box = new(new Vector3(-1, -1, -1), new Vector3(1, 1, 1));
        Vector3 point = default;

        Ray a = new(new Vector3(-2, 0, 0), new Vector3(1, 0, 0));

        // ray should intersect box at -1,0,0
        Assert.True(a.IntersectsBox(box));
        a.IntersectBox(box, ref point);
        Assert.True(point.DistanceTo(new Vector3(-1, 0, 0)) < tol);

        Ray b = new(new Vector3(-2, 0, 0), new Vector3(-1, 0, 0));

        // ray is point away from box, it should not intersect
        Assert.False(b.IntersectsBox(box));
        point = PosInf3;
        Assert.False(b.IntersectBox(box, ref point));
        Assert.Equal(PosInf3, point);

        Ray c = new(new Vector3(0, 0, 0), new Vector3(1, 0, 0));

        // ray is inside box, should return exit point
        Assert.True(c.IntersectsBox(box));
        c.IntersectBox(box, ref point);
        Assert.True(point.DistanceTo(new Vector3(1, 0, 0)) < tol);

        Ray d = new(new Vector3(0, 2, 1), new Vector3(0, -1, -1).Normalize());

        // tilted ray should intersect box at 0,1,0
        Assert.True(d.IntersectsBox(box));
        d.IntersectBox(box, ref point);
        Assert.True(point.DistanceTo(new Vector3(0, 1, 0)) < tol);

        Ray e = new(new Vector3(1, -2, 1), new Vector3(0, 1, 0).Normalize());

        // handle case where ray is coplanar with one of the boxes side - box in front of ray
        Assert.True(e.IntersectsBox(box));
        e.IntersectBox(box, ref point);
        Assert.True(point.DistanceTo(new Vector3(1, -1, 1)) < tol);

        Ray f = new(new Vector3(1, -2, 0), new Vector3(0, -1, 0).Normalize());

        // handle case where ray is coplanar with one of the boxes side - box behind ray
        Assert.False(f.IntersectsBox(box));
        point = PosInf3;
        Assert.False(f.IntersectBox(box, ref point));
        Assert.Equal(PosInf3, point);
    }

    [Fact]
    public void IntersectTriangle()
    {
        Ray ray = new();
        Vector3 a = new(1, 1, 0);
        Vector3 b = new(0, 1, 1);
        Vector3 c = new(1, 0, 1);
        Vector3 point;

        // DdN == 0
        ray.Set(ray.Origin, Zero3);
        point = PosInf3;
        Assert.False(ray.IntersectTriangle(a, b, c, false, ref point));
        Assert.True(point.Equals(PosInf3), "No intersection if direction == zero");

        // DdN > 0, backfaceCulling = true
        ray.Set(ray.Origin, One3);
        point = PosInf3;
        Assert.False(ray.IntersectTriangle(a, b, c, true, ref point));
        Assert.True(point.Equals(PosInf3), "No intersection with backside faces if backfaceCulling is true");

        // DdN > 0
        ray.Set(ray.Origin, One3);
        Assert.True(ray.IntersectTriangle(a, b, c, false, ref point));
        Assert.True(MathF.Abs(point.X - (2 / 3f)) <= Eps, "Successful intersection: check x");
        Assert.True(MathF.Abs(point.Y - (2 / 3f)) <= Eps, "Successful intersection: check y");
        Assert.True(MathF.Abs(point.Z - (2 / 3f)) <= Eps, "Successful intersection: check z");

        // DdN > 0, DdQxE2 < 0
        b.MultiplyScalar(-1);
        point = PosInf3;
        Assert.False(ray.IntersectTriangle(a, b, c, false, ref point));
        Assert.True(point.Equals(PosInf3), "No intersection");

        // DdN > 0, DdE1xQ < 0
        a.MultiplyScalar(-1);
        point = PosInf3;
        Assert.False(ray.IntersectTriangle(a, b, c, false, ref point));
        Assert.True(point.Equals(PosInf3), "No intersection");

        // DdN > 0, DdQxE2 + DdE1xQ > DdN
        b.MultiplyScalar(-1);
        point = PosInf3;
        Assert.False(ray.IntersectTriangle(a, b, c, false, ref point));
        Assert.True(point.Equals(PosInf3), "No intersection");

        // DdN < 0, QdN < 0
        a.MultiplyScalar(-1);
        b.MultiplyScalar(-1);
        ray.Direction.MultiplyScalar(-1);
        point = PosInf3;
        Assert.False(ray.IntersectTriangle(a, b, c, false, ref point));
        Assert.True(point.Equals(PosInf3), "No intersection when looking in the wrong direction");
    }

    [Fact]
    public void IntersectTriangleWatertightAtSharedEdges()
    {
        // Two triangles sharing the edge ( -2, -2, -2 ) -> ( 2, -2, 2 ) on the y = -2 plane.
        Vector3 t1a = new(-2, -2, 2);
        Vector3 t1b = new(-2, -2, -2);
        Vector3 t1c = new(2, -2, 2);

        Vector3 t2a = new(-2, -2, -2);
        Vector3 t2b = new(2, -2, -2);
        Vector3 t2c = new(2, -2, 2);

        Vector3 seam = new(0, -2, 0); // midpoint of the shared edge
        Vector3 origin = new(-4, -9, 0.4f);
        Vector3 direction = default;
        direction.SubVectors(seam, origin).Normalize();
        Ray ray = new(origin, direction);

        Vector3 p1 = default;
        Vector3 p2 = default;
        bool hit1 = ray.IntersectTriangle(t1a, t1b, t1c, false, ref p1);
        bool hit2 = ray.IntersectTriangle(t2a, t2b, t2c, false, ref p2);

        Assert.True(hit1 || hit2, "Ray hitting the shared edge is not dropped");

        Vector3 hit = hit1 ? p1 : p2;
        Assert.True(hit.DistanceTo(seam) <= Eps, "Intersection lies on the shared edge");
    }

    [Fact]
    public void ApplyMatrix4()
    {
        Ray a = new(One3, new Vector3(0, 0, 1));
        Matrix4 m = new();

        Assert.True(a.Clone().ApplyMatrix4(m).Equals(a));

        a = new Ray(Zero3, new Vector3(0, 0, 1));
        m.MakeRotationZ(MathF.PI);
        Assert.True(a.Clone().ApplyMatrix4(m).Equals(a));

        m.MakeRotationX(MathF.PI);
        Ray b = a.Clone();
        b.Direction.Negate();
        Ray a2 = a.Clone();
        a2.ApplyMatrix4(m);
        Assert.True(a2.Origin.DistanceTo(b.Origin) < 0.0001f);
        Assert.True(a2.Direction.DistanceTo(b.Direction) < 0.0001f);

        a.Origin = new Vector3(0, 0, 1);
        b.Origin = new Vector3(0, 0, -1);
        a2 = a.Clone();
        a2.ApplyMatrix4(m);
        Assert.True(a2.Origin.DistanceTo(b.Origin) < 0.0001f);
        Assert.True(a2.Direction.DistanceTo(b.Direction) < 0.0001f);
    }
}
