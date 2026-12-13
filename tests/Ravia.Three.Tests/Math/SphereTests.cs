// Ported from three.js r186 (test/unit/src/math/Sphere.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): isSphere. "copy" reassigning a.center checks reference aliasing; with value types it is ported
// as field assignment.

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Math;

public sealed class SphereTests
{
    [Fact]
    public void Instancing()
    {
        Sphere a = new();
        Assert.Equal(Zero3, a.Center);
        Assert.Equal(-1, a.Radius);

        a = new Sphere(One3, 1);
        Assert.Equal(One3, a.Center);
        Assert.Equal(1, a.Radius);
    }

    [Fact]
    public void Set()
    {
        Sphere a = new();
        Assert.Equal(Zero3, a.Center);
        Assert.Equal(-1, a.Radius);

        a.Set(One3, 1);
        Assert.Equal(One3, a.Center);
        Assert.Equal(1, a.Radius);
    }

    [Fact]
    public void SetFromPoints()
    {
        Sphere a = new();
        Vector3 expectedCenter = new(0.9330126941204071f, 0, 0);
        float expectedRadius = 1.3676668773461689f;
        Vector3 optionalCenter = new(1, 1, 1);
        Vector3[] points =
        [
            new(1, 1, 0), new(1, 1, 0),
            new(1, 1, 0), new(1, 1, 0),
            new(1, 1, 0), new(0.8660253882408142f, 0.5f, 0),
            new(-0f, 0.5f, 0.8660253882408142f), new(1.8660253882408142f, 0.5f, 0),
            new(0, 0.5f, -0.8660253882408142f), new(0.8660253882408142f, 0.5f, -0f),
            new(0.8660253882408142f, -0.5f, 0), new(-0f, -0.5f, 0.8660253882408142f),
            new(1.8660253882408142f, -0.5f, 0), new(0, -0.5f, -0.8660253882408142f),
            new(0.8660253882408142f, -0.5f, -0f), new(-0f, -1, 0),
            new(-0f, -1, 0), new(0, -1, 0),
            new(0, -1, -0f), new(-0f, -1, -0f),
        ];

        a.SetFromPoints(points);
        Assert.True(MathF.Abs(a.Center.X - expectedCenter.X) <= Eps, "Default center: check center.x");
        Assert.True(MathF.Abs(a.Center.Y - expectedCenter.Y) <= Eps, "Default center: check center.y");
        Assert.True(MathF.Abs(a.Center.Z - expectedCenter.Z) <= Eps, "Default center: check center.z");
        Assert.True(MathF.Abs(a.Radius - expectedRadius) <= Eps, "Default center: check radius");

        expectedRadius = 2.5946195770400102f;
        a.SetFromPoints(points, optionalCenter);
        Assert.True(MathF.Abs(a.Center.X - optionalCenter.X) <= Eps, "Optional center: check center.x");
        Assert.True(MathF.Abs(a.Center.Y - optionalCenter.Y) <= Eps, "Optional center: check center.y");
        Assert.True(MathF.Abs(a.Center.Z - optionalCenter.Z) <= Eps, "Optional center: check center.z");
        Assert.True(MathF.Abs(a.Radius - expectedRadius) <= Eps, "Optional center: check radius");
    }

    [Fact]
    public void Copy()
    {
        Sphere a = new(One3, 1);
        Sphere b = new();
        b.Copy(a);

        Assert.Equal(One3, b.Center);
        Assert.Equal(1, b.Radius);

        // ensure that it is a true copy
        a.Center = Zero3;
        a.Radius = 0;
        Assert.Equal(One3, b.Center);
        Assert.Equal(1, b.Radius);
    }

    [Fact]
    public void IsEmpty()
    {
        Sphere a = new();
        Assert.True(a.IsEmpty());

        a.Set(One3, 1);
        Assert.False(a.IsEmpty());

        // Negative radius contains no points
        a.Set(One3, -1);
        Assert.True(a.IsEmpty());

        // Zero radius contains only the center point
        a.Set(One3, 0);
        Assert.False(a.IsEmpty());
    }

    [Fact]
    public void MakeEmpty()
    {
        Sphere a = new(One3, 1);
        Assert.False(a.IsEmpty());

        a.MakeEmpty();
        Assert.True(a.IsEmpty());
        Assert.Equal(Zero3, a.Center);
    }

    [Fact]
    public void ContainsPoint()
    {
        Sphere a = new(One3, 1);
        Assert.False(a.ContainsPoint(Zero3));
        Assert.True(a.ContainsPoint(One3));

        a.Set(Zero3, 0);
        Assert.True(a.ContainsPoint(a.Center));
    }

    [Fact]
    public void DistanceToPoint()
    {
        Sphere a = new(One3, 1);
        Assert.True(a.DistanceToPoint(Zero3) - 0.7320f < 0.001f);
        Assert.Equal(-1, a.DistanceToPoint(One3));
    }

    [Fact]
    public void IntersectsSphere()
    {
        Sphere a = new(One3, 1);
        Sphere b = new(Zero3, 1);
        Sphere c = new(Zero3, 0.25f);

        Assert.True(a.IntersectsSphere(b));
        Assert.False(a.IntersectsSphere(c));
    }

    [Fact]
    public void IntersectsBox()
    {
        Sphere a = new(Zero3, 1);
        Sphere b = new(new Vector3(-5, -5, -5), 1);
        Box3 box = new(Zero3, One3);

        Assert.True(a.IntersectsBox(box), "Check unit sphere");
        Assert.False(b.IntersectsBox(box), "Check shifted sphere");
    }

    [Fact]
    public void IntersectsPlane()
    {
        Sphere a = new(Zero3, 1);
        Plane b = new(new Vector3(0, 1, 0), 1);
        Plane c = new(new Vector3(0, 1, 0), 1.25f);
        Plane d = new(new Vector3(0, -1, 0), 1.25f);

        Assert.True(a.IntersectsPlane(b));
        Assert.False(a.IntersectsPlane(c));
        Assert.False(a.IntersectsPlane(d));
    }

    [Fact]
    public void ClampPoint()
    {
        Sphere a = new(One3, 1);
        Vector3 point = default;

        a.ClampPoint(new Vector3(1, 1, 3), ref point);
        Assert.Equal(new Vector3(1, 1, 2), point);
        a.ClampPoint(new Vector3(1, 1, -3), ref point);
        Assert.Equal(new Vector3(1, 1, 0), point);
    }

    [Fact]
    public void GetBoundingBox()
    {
        Sphere a = new(One3, 1);
        Box3 aabb = new();

        a.GetBoundingBox(ref aabb);
        Assert.Equal(new Box3(Zero3, Two3), aabb);

        a.Set(Zero3, 0);
        a.GetBoundingBox(ref aabb);
        Assert.Equal(new Box3(Zero3, Zero3), aabb);

        // Empty sphere produces empty bounding box
        a.MakeEmpty();
        a.GetBoundingBox(ref aabb);
        Assert.True(aabb.IsEmpty());
    }

    [Fact]
    public void ApplyMatrix4()
    {
        Sphere a = new(One3, 1);
        Matrix4 m = new();
        m.MakeTranslation(1, -2, 1);
        Box3 aabb1 = new();
        Box3 aabb2 = new();

        a.Clone().ApplyMatrix4(m).GetBoundingBox(ref aabb1);
        a.GetBoundingBox(ref aabb2);

        Assert.Equal(aabb2.ApplyMatrix4(m), aabb1);

        // radius scales with the largest axis scale
        Matrix4 s = new();
        s.MakeScale(1, 3, 2);
        Assert.Equal(3, a.Clone().ApplyMatrix4(s).Radius);
    }

    [Fact]
    public void Translate()
    {
        Sphere a = new(One3, 1);
        a.Translate(new Vector3(-1, -1, -1));
        Assert.Equal(Zero3, a.Center);
    }

    [Fact]
    public void ExpandByPoint()
    {
        Sphere a = new(Zero3, 1);
        Vector3 p = new(2, 0, 0);

        Assert.False(a.ContainsPoint(p), "a does not contain p");

        a.ExpandByPoint(p);

        Assert.True(a.ContainsPoint(p), "a does contain p");
        Assert.Equal(new Vector3(0.5f, 0, 0), a.Center);
        Assert.Equal(1.5f, a.Radius);

        // an empty sphere collapses onto the point
        Sphere empty = new();
        empty.ExpandByPoint(p);
        Assert.Equal(new Sphere(p, 0), empty);
    }

    [Fact]
    public void Union()
    {
        Sphere a = new(Zero3, 1);
        Sphere b = new(new Vector3(2, 0, 0), 1);

        a.Union(b);

        Assert.Equal(new Vector3(1, 0, 0), a.Center);
        Assert.Equal(2, a.Radius);

        // d contains c (demonstrates why it is necessary to process two points in union)
        Sphere c = new(new Vector3(), 1);
        Sphere d = new(new Vector3(1, 0, 0), 4);

        c.Union(d);

        Assert.Equal(new Vector3(1, 0, 0), c.Center);
        Assert.Equal(4, c.Radius);

        // edge case: both spheres have the same center point
        Sphere e = new(new Vector3(), 1);
        Sphere f = new(new Vector3(), 4);

        e.Union(f);

        Assert.Equal(new Vector3(0, 0, 0), e.Center);
        Assert.Equal(4, e.Radius);

        // empty spheres
        Sphere g = new();
        g.Union(a);
        Assert.Equal(a, g);
        g.Union(new Sphere());
        Assert.Equal(a, g);
    }

    [Fact]
    public void EqualsTest()
    {
        Sphere a = new();
        Sphere b = new(new Vector3(1, 0, 0));
        Sphere c = new(new Vector3(1, 0, 0), 1.0f);

        Assert.False(a.Equals(b), "a does not equal b");
        Assert.False(a.Equals(c), "a does not equal c");
        Assert.False(b.Equals(c), "b does not equal c");

        a.Copy(b);
        Assert.True(a.Equals(b), "a equals b after copy()");
        Assert.True(a.Equals((object)b));
    }
}
