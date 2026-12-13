// Ported from three.js r186 (test/unit/src/math/Frustum.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Deferred: intersectsSprite (Sprite arrives in a later milestone). Frustum
// classifications against real camera matrices are additionally covered by cameras.json in the camera wave.

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Math;

public sealed class FrustumTests
{
    private static readonly Vector3 Unit3 = new(1, 0, 0);

    private static Frustum Perspective()
    {
        Matrix4 m = new();
        m.MakePerspective(-1, 1, 1, -1, 1, 100);
        Frustum a = new();
        a.SetFromProjectionMatrix(m);
        return a;
    }

    [Fact]
    public void Instancing()
    {
        Frustum a = new();

        Assert.Equal(6, FrustumPlanes.Length);
        Plane pDefault = new();
        for (int i = 0; i < 6; i++)
        {
            Assert.True(a.Planes[i].Equals(pDefault));
        }

        Plane p0 = new(Unit3, -1);
        Plane p1 = new(Unit3, 1);
        Plane p2 = new(Unit3, 2);
        Plane p3 = new(Unit3, 3);
        Plane p4 = new(Unit3, 4);
        Plane p5 = new(Unit3, 5);

        a = new Frustum(p0, p1, p2, p3, p4, p5);
        Assert.True(a.Planes[0].Equals(p0));
        Assert.True(a.Planes[1].Equals(p1));
        Assert.True(a.Planes[2].Equals(p2));
        Assert.True(a.Planes[3].Equals(p3));
        Assert.True(a.Planes[4].Equals(p4));
        Assert.True(a.Planes[5].Equals(p5));
    }

    [Fact]
    public void Set()
    {
        Frustum a = new();
        Plane p0 = new(Unit3, -1);
        Plane p1 = new(Unit3, 1);
        Plane p2 = new(Unit3, 2);
        Plane p3 = new(Unit3, 3);
        Plane p4 = new(Unit3, 4);
        Plane p5 = new(Unit3, 5);

        a.Set(p0, p1, p2, p3, p4, p5);

        Assert.True(a.Planes[0].Equals(p0), "Check plane #0");
        Assert.True(a.Planes[1].Equals(p1), "Check plane #1");
        Assert.True(a.Planes[2].Equals(p2), "Check plane #2");
        Assert.True(a.Planes[3].Equals(p3), "Check plane #3");
        Assert.True(a.Planes[4].Equals(p4), "Check plane #4");
        Assert.True(a.Planes[5].Equals(p5), "Check plane #5");
    }

    [Fact]
    public void Clone()
    {
        Plane p0 = new(Unit3, -1);
        Plane p1 = new(Unit3, 1);
        Plane p2 = new(Unit3, 2);
        Plane p3 = new(Unit3, 3);
        Plane p4 = new(Unit3, 4);
        Plane p5 = new(Unit3, 5);

        Frustum b = new(p0, p1, p2, p3, p4, p5);
        Frustum a = b.Clone();
        Assert.True(a.Planes[0].Equals(p0));
        Assert.True(a.Planes[1].Equals(p1));
        Assert.True(a.Planes[2].Equals(p2));
        Assert.True(a.Planes[3].Equals(p3));
        Assert.True(a.Planes[4].Equals(p4));
        Assert.True(a.Planes[5].Equals(p5));

        // ensure it is a true copy by modifying a's planes
        a.Planes[0].Copy(p1);
        Assert.True(b.Planes[0].Equals(p0));
    }

    [Fact]
    public void Copy()
    {
        Plane p0 = new(Unit3, -1);
        Plane p1 = new(Unit3, 1);
        Plane p2 = new(Unit3, 2);
        Plane p3 = new(Unit3, 3);
        Plane p4 = new(Unit3, 4);
        Plane p5 = new(Unit3, 5);

        Frustum b = new(p0, p1, p2, p3, p4, p5);
        Frustum a = new();
        a.Copy(b);
        Assert.True(a.Planes[0].Equals(p0));
        Assert.True(a.Planes[1].Equals(p1));
        Assert.True(a.Planes[2].Equals(p2));
        Assert.True(a.Planes[3].Equals(p3));
        Assert.True(a.Planes[4].Equals(p4));
        Assert.True(a.Planes[5].Equals(p5));

        // ensure it is a true copy by modifying b's planes
        b.Planes[0] = p1;
        Assert.True(a.Planes[0].Equals(p0));
    }

    [Fact]
    public void SetFromProjectionMatrixMakeOrthographicContainsPoint()
    {
        Matrix4 m = new();
        m.MakeOrthographic(-1, 1, 1, -1, 1, 100);
        Frustum a = new();
        a.SetFromProjectionMatrix(m);

        Assert.False(a.ContainsPoint(new Vector3(0, 0, 0)));
        Assert.True(a.ContainsPoint(new Vector3(0, 0, -50)));
        Assert.True(a.ContainsPoint(new Vector3(0, 0, -1.001f)));
        Assert.True(a.ContainsPoint(new Vector3(-1, -1, -1.001f)));
        Assert.False(a.ContainsPoint(new Vector3(-1.1f, -1.1f, -1.001f)));
        Assert.True(a.ContainsPoint(new Vector3(1, 1, -1.001f)));
        Assert.False(a.ContainsPoint(new Vector3(1.1f, 1.1f, -1.001f)));
        Assert.True(a.ContainsPoint(new Vector3(0, 0, -99.999f)));
        Assert.True(a.ContainsPoint(new Vector3(-0.999f, -0.999f, -99.999f)));
        Assert.False(a.ContainsPoint(new Vector3(-1.1f, -1.1f, -100.1f)));
        Assert.True(a.ContainsPoint(new Vector3(0.999f, 0.999f, -99.999f)));
        Assert.False(a.ContainsPoint(new Vector3(1.1f, 1.1f, -100.1f)));
        Assert.False(a.ContainsPoint(new Vector3(0, 0, -101)));
    }

    [Fact]
    public void SetFromProjectionMatrixMakePerspectiveContainsPoint()
    {
        Frustum a = Perspective();

        Assert.False(a.ContainsPoint(new Vector3(0, 0, 0)));
        Assert.True(a.ContainsPoint(new Vector3(0, 0, -50)));
        Assert.True(a.ContainsPoint(new Vector3(0, 0, -1.001f)));
        Assert.True(a.ContainsPoint(new Vector3(-1, -1, -1.001f)));
        Assert.False(a.ContainsPoint(new Vector3(-1.1f, -1.1f, -1.001f)));
        Assert.True(a.ContainsPoint(new Vector3(1, 1, -1.001f)));
        Assert.False(a.ContainsPoint(new Vector3(1.1f, 1.1f, -1.001f)));
        Assert.True(a.ContainsPoint(new Vector3(0, 0, -99.999f)));
        Assert.True(a.ContainsPoint(new Vector3(-99.999f, -99.999f, -99.999f)));
        Assert.False(a.ContainsPoint(new Vector3(-100.1f, -100.1f, -100.1f)));
        Assert.True(a.ContainsPoint(new Vector3(99.999f, 99.999f, -99.999f)));
        Assert.False(a.ContainsPoint(new Vector3(100.1f, 100.1f, -100.1f)));
        Assert.False(a.ContainsPoint(new Vector3(0, 0, -101)));
    }

    [Fact]
    public void SetFromProjectionMatrixMakePerspectiveIntersectsSphere()
    {
        Frustum a = Perspective();

        Assert.False(a.IntersectsSphere(new Sphere(new Vector3(0, 0, 0), 0)));
        Assert.False(a.IntersectsSphere(new Sphere(new Vector3(0, 0, 0), 0.9f)));
        Assert.True(a.IntersectsSphere(new Sphere(new Vector3(0, 0, 0), 1.1f)));
        Assert.True(a.IntersectsSphere(new Sphere(new Vector3(0, 0, -50), 0)));
        Assert.True(a.IntersectsSphere(new Sphere(new Vector3(0, 0, -1.001f), 0)));
        Assert.True(a.IntersectsSphere(new Sphere(new Vector3(-1, -1, -1.001f), 0)));
        Assert.False(a.IntersectsSphere(new Sphere(new Vector3(-1.1f, -1.1f, -1.001f), 0)));
        Assert.True(a.IntersectsSphere(new Sphere(new Vector3(-1.1f, -1.1f, -1.001f), 0.5f)));
        Assert.True(a.IntersectsSphere(new Sphere(new Vector3(1, 1, -1.001f), 0)));
        Assert.False(a.IntersectsSphere(new Sphere(new Vector3(1.1f, 1.1f, -1.001f), 0)));
        Assert.True(a.IntersectsSphere(new Sphere(new Vector3(1.1f, 1.1f, -1.001f), 0.5f)));
        Assert.True(a.IntersectsSphere(new Sphere(new Vector3(0, 0, -99.999f), 0)));
        Assert.True(a.IntersectsSphere(new Sphere(new Vector3(-99.999f, -99.999f, -99.999f), 0)));
        Assert.False(a.IntersectsSphere(new Sphere(new Vector3(-100.1f, -100.1f, -100.1f), 0)));
        Assert.True(a.IntersectsSphere(new Sphere(new Vector3(-100.1f, -100.1f, -100.1f), 0.5f)));
        Assert.True(a.IntersectsSphere(new Sphere(new Vector3(99.999f, 99.999f, -99.999f), 0)));
        Assert.False(a.IntersectsSphere(new Sphere(new Vector3(100.1f, 100.1f, -100.1f), 0)));
        Assert.True(a.IntersectsSphere(new Sphere(new Vector3(100.1f, 100.1f, -100.1f), 0.2f)));
        Assert.False(a.IntersectsSphere(new Sphere(new Vector3(0, 0, -101), 0)));
        Assert.True(a.IntersectsSphere(new Sphere(new Vector3(0, 0, -101), 1.1f)));
    }

    [Fact]
    public void SetFromProjectionMatrixCoordinateSystems()
    {
        // Not in three.js's suite: WebGPU near plane, reversed depth and invalid coordinate systems (from the source).
        Matrix4 m = new();
        m.MakePerspective(-1, 1, 1, -1, 1, 100, CoordinateSystem.WebGPU);
        Frustum a = new();
        a.SetFromProjectionMatrix(m, CoordinateSystem.WebGPU);
        Assert.True(a.ContainsPoint(new Vector3(0, 0, -1.001f)));
        Assert.False(a.ContainsPoint(new Vector3(0, 0, -0.999f)));
        Assert.True(a.ContainsPoint(new Vector3(0, 0, -99.999f)));
        Assert.False(a.ContainsPoint(new Vector3(0, 0, -100.1f)));

        m.MakePerspective(-1, 1, 1, -1, 1, 100, CoordinateSystem.WebGPU, reversedDepth: true);
        a.SetFromProjectionMatrix(m, CoordinateSystem.WebGPU, reversedDepth: true);
        Assert.True(a.ContainsPoint(new Vector3(0, 0, -1.001f)));
        Assert.False(a.ContainsPoint(new Vector3(0, 0, -0.999f)));
        Assert.True(a.ContainsPoint(new Vector3(0, 0, -99.999f)));
        Assert.False(a.ContainsPoint(new Vector3(0, 0, -100.1f)));

        Assert.Throws<ArgumentOutOfRangeException>(() => new Frustum().SetFromProjectionMatrix(m, (CoordinateSystem)7).Planes[0].Constant);
    }

    [Fact]
    public void IntersectsBox()
    {
        Frustum a = Perspective();
        Box3 box = new(Zero3, One3);

        Assert.False(a.IntersectsBox(box), "No intersection");

        // add eps so that we prevent box touching the frustum, which might intersect depending on floating point numerics
        box.Translate(new Vector3(-1 - Eps, -1 - Eps, -1 - Eps));

        Assert.True(a.IntersectsBox(box), "Successful intersection");
    }

    [Fact]
    public void IntersectsObject()
    {
        Matrix4 m = new Matrix4().MakePerspective(-1, 1, 1, -1, 1, 100);
        Frustum a = new Frustum().SetFromProjectionMatrix(m);
        var obj = new Mesh(new BoxGeometry(1, 1, 1));

        Assert.False(a.IntersectsObject(obj), "No intersection");

        obj.Position.Set(-1, -1, -1);
        obj.UpdateMatrixWorld();
        Assert.True(a.IntersectsObject(obj), "Successful intersection");

        obj.Position.Set(1, 1, 1);
        obj.UpdateMatrixWorld();
        Assert.False(a.IntersectsObject(obj), "No intersection");

        // Ravia: objects without geometry never intersect (three.js throws).
        Assert.False(a.IntersectsObject(new Group()));
    }
}
