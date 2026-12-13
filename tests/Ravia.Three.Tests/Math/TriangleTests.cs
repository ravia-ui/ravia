// Ported from three.js r186 (test/unit/src/math/Triangle.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// three.js getBarycoord returns `null` for degenerate triangles; the C# method returns false. "copy" reassigning
// a.a checks reference aliasing; with value types it is ported as field assignment.

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Math;

public sealed class TriangleTests
{
    private static Vector3 NegOne3 => new(-1, -1, -1);

    [Fact]
    public void Instancing()
    {
        Triangle a = new();
        Assert.Equal(Zero3, a.A);
        Assert.Equal(Zero3, a.B);
        Assert.Equal(Zero3, a.C);

        a = new Triangle(NegOne3, One3, Two3);
        Assert.Equal(NegOne3, a.A);
        Assert.Equal(One3, a.B);
        Assert.Equal(Two3, a.C);
    }

    [Fact]
    public void Set()
    {
        Triangle a = new();
        a.Set(NegOne3, One3, Two3);
        Assert.Equal(NegOne3, a.A);
        Assert.Equal(One3, a.B);
        Assert.Equal(Two3, a.C);
    }

    [Fact]
    public void SetFromPointsAndIndices()
    {
        Triangle a = new();
        Vector3[] points = [One3, NegOne3, Two3];
        a.SetFromPointsAndIndices(points, 1, 0, 2);
        Assert.Equal(NegOne3, a.A);
        Assert.Equal(One3, a.B);
        Assert.Equal(Two3, a.C);
    }

    [Fact]
    public void Copy()
    {
        Triangle a = new(NegOne3, One3, Two3);
        Triangle b = new();
        b.Copy(a);
        Assert.Equal(NegOne3, b.A);
        Assert.Equal(One3, b.B);
        Assert.Equal(Two3, b.C);

        // ensure that it is a true copy
        a.A = One3;
        a.B = Zero3;
        a.C = Zero3;
        Assert.Equal(NegOne3, b.A);
        Assert.Equal(One3, b.B);
        Assert.Equal(Two3, b.C);
        Assert.Equal(b, b.Clone());
    }

    [Fact]
    public void GetArea()
    {
        Triangle a = new();
        Assert.Equal(0, a.GetArea());

        a = new Triangle(new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0));
        Assert.Equal(0.5f, a.GetArea());

        a = new Triangle(new Vector3(2, 0, 0), new Vector3(0, 0, 0), new Vector3(0, 0, 2));
        Assert.Equal(2, a.GetArea());

        // colinear triangle.
        a = new Triangle(new Vector3(2, 0, 0), new Vector3(0, 0, 0), new Vector3(3, 0, 0));
        Assert.Equal(0, a.GetArea());
    }

    [Fact]
    public void GetMidpoint()
    {
        Triangle a = new();
        Vector3 midpoint = default;

        Assert.Equal(new Vector3(0, 0, 0), a.GetMidpoint(ref midpoint));

        a = new Triangle(new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0));
        Assert.Equal(new Vector3(1 / 3f, 1 / 3f, 0), a.GetMidpoint(ref midpoint));

        a = new Triangle(new Vector3(2, 0, 0), new Vector3(0, 0, 0), new Vector3(0, 0, 2));
        Assert.Equal(new Vector3(2 / 3f, 0, 2 / 3f), a.GetMidpoint(ref midpoint));
    }

    [Fact]
    public void GetNormal()
    {
        Triangle a = new();
        Vector3 normal = default;

        Assert.Equal(new Vector3(0, 0, 0), a.GetNormal(ref normal));

        a = new Triangle(new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0));
        Assert.Equal(new Vector3(0, 0, 1), a.GetNormal(ref normal));

        a = new Triangle(new Vector3(2, 0, 0), new Vector3(0, 0, 0), new Vector3(0, 0, 2));
        Assert.Equal(new Vector3(0, 1, 0), a.GetNormal(ref normal));
    }

    [Fact]
    public void GetPlane()
    {
        Triangle a = new();
        Plane plane = new();
        Vector3 normal = default;

        a.GetPlane(ref plane);
        Assert.False(float.IsNaN(plane.DistanceToPoint(a.A)));
        Assert.False(float.IsNaN(plane.DistanceToPoint(a.B)));
        Assert.False(float.IsNaN(plane.DistanceToPoint(a.C)));
        Assert.False(float.IsNaN(plane.Normal.X) && float.IsNaN(plane.Normal.Y) && float.IsNaN(plane.Normal.Z));

        a = new Triangle(new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0));
        a.GetPlane(ref plane);
        a.GetNormal(ref normal);
        Assert.Equal(0, plane.DistanceToPoint(a.A));
        Assert.Equal(0, plane.DistanceToPoint(a.B));
        Assert.Equal(0, plane.DistanceToPoint(a.C));
        Assert.Equal(normal, plane.Normal);

        a = new Triangle(new Vector3(2, 0, 0), new Vector3(0, 0, 0), new Vector3(0, 0, 2));
        a.GetPlane(ref plane);
        a.GetNormal(ref normal);
        Assert.Equal(0, plane.DistanceToPoint(a.A));
        Assert.Equal(0, plane.DistanceToPoint(a.B));
        Assert.Equal(0, plane.DistanceToPoint(a.C));
        Assert.Equal(normal, plane.Normal.Clone().Normalize());
    }

    [Fact]
    public void GetBarycoord()
    {
        Triangle a = new();
        Vector3 barycoord = default;
        Vector3 midpoint = default;

        Assert.False(a.GetBarycoord(a.A, ref barycoord));
        Assert.False(a.GetBarycoord(a.B, ref barycoord));
        Assert.False(a.GetBarycoord(a.C, ref barycoord));
        Assert.Equal(Zero3, barycoord);

        a = new Triangle(new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0));
        a.GetMidpoint(ref midpoint);

        a.GetBarycoord(a.A, ref barycoord);
        Assert.Equal(new Vector3(1, 0, 0), barycoord);
        a.GetBarycoord(a.B, ref barycoord);
        Assert.Equal(new Vector3(0, 1, 0), barycoord);
        a.GetBarycoord(a.C, ref barycoord);
        Assert.Equal(new Vector3(0, 0, 1), barycoord);
        a.GetBarycoord(midpoint, ref barycoord);
        Assert.True(barycoord.DistanceTo(new Vector3(1 / 3f, 1 / 3f, 1 / 3f)) < 0.0001f);

        a = new Triangle(new Vector3(2, 0, 0), new Vector3(0, 0, 0), new Vector3(0, 0, 2));
        a.GetMidpoint(ref midpoint);

        a.GetBarycoord(a.A, ref barycoord);
        Assert.Equal(new Vector3(1, 0, 0), barycoord);
        a.GetBarycoord(a.B, ref barycoord);
        Assert.Equal(new Vector3(0, 1, 0), barycoord);
        a.GetBarycoord(a.C, ref barycoord);
        Assert.Equal(new Vector3(0, 0, 1), barycoord);
        a.GetBarycoord(midpoint, ref barycoord);
        Assert.True(barycoord.DistanceTo(new Vector3(1 / 3f, 1 / 3f, 1 / 3f)) < 0.0001f);
    }

    [Fact]
    public void GetInterpolation()
    {
        // Not in three.js's suite: behaviour from the three.js source (Vector2/3/4 targets).
        Triangle a = new(new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0));
        Vector3 p = new(0.25f, 0.5f, 0);

        Vector2 uv = default;
        Assert.True(a.GetInterpolation(p, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), ref uv));
        Assert.Equal(new Vector2(0.25f, 0.5f), uv);

        Vector3 v3 = default;
        Assert.True(a.GetInterpolation(p, new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(0, 2, 0), ref v3));
        Assert.Equal(new Vector3(0.5f, 1, 0), v3);

        Vector4 v4 = default;
        Assert.True(a.GetInterpolation(p, new Vector4(1, 1, 1, 1), new Vector4(1, 1, 1, 1), new Vector4(1, 1, 1, 1), ref v4));
        Assert.Equal(new Vector4(1, 1, 1, 1), v4);

        Triangle degenerate = new();
        uv.Set(5, 5);
        v3.Set(5, 5, 5);
        v4.Set(5, 5, 5, 5);
        Assert.False(degenerate.GetInterpolation(p, new Vector2(1, 1), new Vector2(1, 1), new Vector2(1, 1), ref uv));
        Assert.False(degenerate.GetInterpolation(p, One3, One3, One3, ref v3));
        Assert.False(degenerate.GetInterpolation(p, new Vector4(1, 1, 1, 1), new Vector4(1, 1, 1, 1), new Vector4(1, 1, 1, 1), ref v4));
        Assert.Equal(new Vector2(0, 0), uv);
        Assert.Equal(Zero3, v3);
        Assert.Equal(new Vector4(0, 0, 0, 0), v4);
    }

    [Fact]
    public void ContainsPoint()
    {
        Triangle a = new();
        Vector3 midpoint = default;

        Assert.False(a.ContainsPoint(a.A), "Degenerate triangle does not contain vertex A");
        Assert.False(a.ContainsPoint(a.B), "Degenerate triangle does not contain vertex B");
        Assert.False(a.ContainsPoint(a.C), "Degenerate triangle does not contain vertex C");

        a = new Triangle(new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0));
        a.GetMidpoint(ref midpoint);

        Assert.True(a.ContainsPoint(a.A));
        Assert.True(a.ContainsPoint(a.B));
        Assert.True(a.ContainsPoint(a.C));
        Assert.True(a.ContainsPoint(midpoint));
        Assert.False(a.ContainsPoint(new Vector3(-1, -1, -1)));

        a = new Triangle(new Vector3(2, 0, 0), new Vector3(0, 0, 0), new Vector3(0, 0, 2));
        a.GetMidpoint(ref midpoint);

        Assert.True(a.ContainsPoint(a.A));
        Assert.True(a.ContainsPoint(a.B));
        Assert.True(a.ContainsPoint(a.C));
        Assert.True(a.ContainsPoint(midpoint));
        Assert.False(a.ContainsPoint(new Vector3(-1, -1, -1)));
    }

    [Fact]
    public void IntersectsBox()
    {
        Box3 a = new(One3, Two3);
        Triangle b = new(new Vector3(1.5f, 1.5f, 2.5f), new Vector3(2.5f, 1.5f, 1.5f), new Vector3(1.5f, 2.5f, 1.5f));
        Triangle c = new(new Vector3(1.5f, 1.5f, 3.5f), new Vector3(3.5f, 1.5f, 1.5f), new Vector3(1.5f, 1.5f, 1.5f));
        Triangle d = new(new Vector3(1.5f, 1.75f, 3), new Vector3(3, 1.75f, 1.5f), new Vector3(1.5f, 2.5f, 1.5f));
        Triangle e = new(new Vector3(1.5f, 1.8f, 3), new Vector3(3, 1.8f, 1.5f), new Vector3(1.5f, 2.5f, 1.5f));
        Triangle f = new(new Vector3(1.5f, 2.5f, 3), new Vector3(3, 2.5f, 1.5f), new Vector3(1.5f, 2.5f, 1.5f));

        Assert.True(b.IntersectsBox(a));
        Assert.True(c.IntersectsBox(a));
        Assert.True(d.IntersectsBox(a));
        Assert.False(e.IntersectsBox(a));
        Assert.False(f.IntersectsBox(a));
    }

    [Fact]
    public void ClosestPointToPoint()
    {
        Triangle a = new(new Vector3(-1, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0));
        Vector3 point = default;

        // point lies inside the triangle
        a.ClosestPointToPoint(new Vector3(0, 0.5f, 0), ref point);
        Assert.Equal(new Vector3(0, 0.5f, 0), point);

        // point lies on a vertex
        a.ClosestPointToPoint(a.A, ref point);
        Assert.Equal(a.A, point);

        a.ClosestPointToPoint(a.B, ref point);
        Assert.Equal(a.B, point);

        a.ClosestPointToPoint(a.C, ref point);
        Assert.Equal(a.C, point);

        // point lies on an edge
        a.ClosestPointToPoint(Zero3, ref point);
        Assert.Equal(Zero3, point);

        // point lies outside the triangle
        a.ClosestPointToPoint(new Vector3(-2, 0, 0), ref point);
        Assert.Equal(new Vector3(-1, 0, 0), point);

        a.ClosestPointToPoint(new Vector3(2, 0, 0), ref point);
        Assert.Equal(new Vector3(1, 0, 0), point);

        a.ClosestPointToPoint(new Vector3(0, 2, 0), ref point);
        Assert.Equal(new Vector3(0, 1, 0), point);

        a.ClosestPointToPoint(new Vector3(0, -2, 0), ref point);
        Assert.Equal(new Vector3(0, 0, 0), point);
    }

    [Fact]
    public void IsFrontFacing()
    {
        Triangle a = new();
        Vector3 dir = default;
        Assert.False(a.IsFrontFacing(dir), "Triangle not front-facing");

        a = new Triangle(new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0));
        dir = new Vector3(0, 0, -1);
        Assert.True(a.IsFrontFacing(dir), "Triangle front-facing");

        a = new Triangle(new Vector3(0, 0, 0), new Vector3(0, 1, 0), new Vector3(1, 0, 0));
        Assert.False(a.IsFrontFacing(dir), "Triangle not front-facing");
    }

    [Fact]
    public void EqualsTest()
    {
        Triangle a = new(new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1));
        Triangle b = new(new Vector3(0, 0, 1), new Vector3(0, 1, 0), new Vector3(1, 0, 0));
        Triangle c = new(new Vector3(-1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1));

        Assert.True(a.Equals(a), "a equals a");
        Assert.False(a.Equals(b), "a does not equal b");
        Assert.False(a.Equals(c), "a does not equal c");
        Assert.False(b.Equals(c), "b does not equal c");

        a.Copy(b);
        Assert.True(a.Equals(b), "a equals b after copy()");
        Assert.True(a.Equals((object)b));
    }

    [Fact]
    public void SetFromAttributeAndIndices()
    {
        Triangle a = new();
        var attribute = new Float32BufferAttribute([1, 1, 1, -1, -1, -1, 2, 2, 2], 3);

        a.SetFromAttributeAndIndices(attribute, 1, 0, 2);
        Assert.Equal(NegOne3, a.A);
        Assert.Equal(One3, a.B);
        Assert.Equal(Two3, a.C);
    }

    // Not in the three.js suite: getInterpolatedAttribute weights the three items by the barycentric coordinates.
    [Fact]
    public void GetInterpolatedAttribute()
    {
        var attribute = new Float32BufferAttribute([0, 0, 0, 0, 10, 0, 0, 0, 0, 20, 0, 0, 0, 0, 30, 1], 4);
        Vector3 barycoord = new(0.5f, 0.25f, 0.25f);

        Vector2 v2 = default;
        Triangle.GetInterpolatedAttribute(attribute, 1, 2, 3, barycoord, ref v2);
        Assert.Equal(new Vector2(5, 5), v2);

        Vector3 v3 = default;
        Triangle.GetInterpolatedAttribute(attribute, 1, 2, 3, barycoord, ref v3);
        Assert.Equal(new Vector3(5, 5, 7.5f), v3);

        Vector4 v4 = default;
        Triangle.GetInterpolatedAttribute(attribute, 1, 2, 3, barycoord, ref v4);
        Assert.Equal(new Vector4(5, 5, 7.5f, 0.25f), v4);
    }
}
