// Ported from three.js r186 (test/unit/src/math/Plane.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): isPlane. Deferred to a later F1a wave: intersectLine (Line3 is not ported yet).

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Math;

public sealed class PlaneTests
{
    private static bool ComparePlane(in Plane a, in Plane b, float threshold = 0.0001f) =>
        a.Normal.DistanceTo(b.Normal) < threshold && MathF.Abs(a.Constant - b.Constant) < threshold;

    [Fact]
    public void Instancing()
    {
        Plane a = new();
        Assert.Equal(1, a.Normal.X);
        Assert.Equal(0, a.Normal.Y);
        Assert.Equal(0, a.Normal.Z);
        Assert.Equal(0, a.Constant);

        a = new Plane(One3, 0);
        Assert.Equal(1, a.Normal.X);
        Assert.Equal(1, a.Normal.Y);
        Assert.Equal(1, a.Normal.Z);
        Assert.Equal(0, a.Constant);

        a = new Plane(One3, 1);
        Assert.Equal(1, a.Normal.X);
        Assert.Equal(1, a.Normal.Y);
        Assert.Equal(1, a.Normal.Z);
        Assert.Equal(1, a.Constant);
    }

    [Fact]
    public void Set()
    {
        Plane a = new();
        Assert.Equal(new Vector3(1, 0, 0), a.Normal);
        Assert.Equal(0, a.Constant);

        Plane b = a.Clone();
        b.Set(new Vector3(X, Y, Z), W);
        Assert.Equal(new Vector3(X, Y, Z), b.Normal);
        Assert.Equal(W, b.Constant);
    }

    [Fact]
    public void SetComponents()
    {
        Plane a = new();
        Assert.Equal(new Vector3(1, 0, 0), a.Normal);
        Assert.Equal(0, a.Constant);

        Plane b = a.Clone();
        b.SetComponents(X, Y, Z, W);
        Assert.Equal(new Vector3(X, Y, Z), b.Normal);
        Assert.Equal(W, b.Constant);
    }

    [Fact]
    public void SetFromNormalAndCoplanarPoint()
    {
        Vector3 normal = One3;
        normal.Normalize();
        Plane a = new();
        a.SetFromNormalAndCoplanarPoint(normal, Zero3);

        Assert.Equal(normal, a.Normal);
        Assert.Equal(0, a.Constant);
    }

    [Fact]
    public void SetFromCoplanarPoints()
    {
        Plane a = new();
        Vector3 v1 = new(2.0f, 0.5f, 0.25f);
        Vector3 v2 = new(2.0f, -0.5f, 1.25f);
        Vector3 v3 = new(2.0f, -3.5f, 2.2f);
        Vector3 normal = new(1, 0, 0);
        const float constant = -2;

        a.SetFromCoplanarPoints(v1, v2, v3);

        Assert.True(a.Normal.Equals(normal), "Check normal");
        Assert.Equal(constant, a.Constant);
    }

    [Fact]
    public void Clone()
    {
        Plane a = new(new Vector3(2.0f, 0.5f, 0.25f));
        Plane b = a.Clone();

        Assert.True(a.Equals(b), "clones are equal");
    }

    [Fact]
    public void Copy()
    {
        Plane a = new(new Vector3(X, Y, Z), W);
        Plane b = new();
        b.Copy(a);
        Assert.Equal(new Vector3(X, Y, Z), b.Normal);
        Assert.Equal(W, b.Constant);

        // ensure that it is a true copy
        a.Normal.X = 0;
        a.Normal.Y = -1;
        a.Normal.Z = -2;
        a.Constant = -3;
        Assert.Equal(new Vector3(X, Y, Z), b.Normal);
        Assert.Equal(W, b.Constant);
    }

    [Fact]
    public void Normalize()
    {
        Plane a = new(new Vector3(2, 0, 0), 2);

        a.Normalize();
        Assert.Equal(1, a.Normal.Length());
        Assert.Equal(new Vector3(1, 0, 0), a.Normal);
        Assert.Equal(1, a.Constant);
    }

    [Fact]
    public void NegateDistanceToPoint()
    {
        Plane a = new(new Vector3(2, 0, 0), -2);

        a.Normalize();
        Assert.Equal(3, a.DistanceToPoint(new Vector3(4, 0, 0)));
        Assert.Equal(0, a.DistanceToPoint(new Vector3(1, 0, 0)));

        a.Negate();
        Assert.Equal(-3, a.DistanceToPoint(new Vector3(4, 0, 0)));
        Assert.Equal(0, a.DistanceToPoint(new Vector3(1, 0, 0)));
    }

    [Fact]
    public void DistanceToPoint()
    {
        Plane a = new(new Vector3(2, 0, 0), -2);
        Vector3 point = default;

        a.Normalize().ProjectPoint(Zero3, ref point);
        Assert.Equal(0, a.DistanceToPoint(point));
        Assert.Equal(3, a.DistanceToPoint(new Vector3(4, 0, 0)));
    }

    [Fact]
    public void DistanceToSphere()
    {
        Plane a = new(new Vector3(1, 0, 0), 0);
        Sphere b = new(new Vector3(2, 0, 0), 1);

        Assert.Equal(1, a.DistanceToSphere(b));

        a.Set(new Vector3(1, 0, 0), 2);
        Assert.Equal(3, a.DistanceToSphere(b));
        a.Set(new Vector3(1, 0, 0), -2);
        Assert.Equal(-1, a.DistanceToSphere(b));
    }

    [Fact]
    public void ProjectPoint()
    {
        Plane a = new(new Vector3(1, 0, 0), 0);
        Vector3 point = default;

        a.ProjectPoint(new Vector3(10, 0, 0), ref point);
        Assert.Equal(Zero3, point);
        a.ProjectPoint(new Vector3(-10, 0, 0), ref point);
        Assert.Equal(Zero3, point);

        a = new Plane(new Vector3(0, 1, 0), -1);
        a.ProjectPoint(new Vector3(0, 0, 0), ref point);
        Assert.Equal(new Vector3(0, 1, 0), point);
        a.ProjectPoint(new Vector3(0, 1, 0), ref point);
        Assert.Equal(new Vector3(0, 1, 0), point);
    }

    [Fact]
    public void IntersectsBox()
    {
        Box3 a = new(Zero3, One3);
        Plane b = new(new Vector3(0, 1, 0), 1);
        Plane c = new(new Vector3(0, 1, 0), 1.25f);
        Plane d = new(new Vector3(0, -1, 0), 1.25f);
        Plane e = new(new Vector3(0, 1, 0), 0.25f);
        Plane f = new(new Vector3(0, 1, 0), -0.25f);
        Plane g = new(new Vector3(0, 1, 0), -0.75f);
        Plane h = new(new Vector3(0, 1, 0), -1);
        Plane i = new(new Vector3(1, 1, 1).Normalize(), -1.732f);
        Plane j = new(new Vector3(1, 1, 1).Normalize(), -1.733f);

        Assert.False(b.IntersectsBox(a));
        Assert.False(c.IntersectsBox(a));
        Assert.False(d.IntersectsBox(a));
        Assert.False(e.IntersectsBox(a));
        Assert.True(f.IntersectsBox(a));
        Assert.True(g.IntersectsBox(a));
        Assert.True(h.IntersectsBox(a));
        Assert.True(i.IntersectsBox(a));
        Assert.False(j.IntersectsBox(a));
    }

    [Fact]
    public void IntersectsSphere()
    {
        Sphere a = new(Zero3, 1);
        Plane b = new(new Vector3(0, 1, 0), 1);
        Plane c = new(new Vector3(0, 1, 0), 1.25f);
        Plane d = new(new Vector3(0, -1, 0), 1.25f);

        Assert.True(b.IntersectsSphere(a));
        Assert.False(c.IntersectsSphere(a));
        Assert.False(d.IntersectsSphere(a));
    }

    [Fact]
    public void CoplanarPoint()
    {
        Vector3 point = default;

        Plane a = new(new Vector3(1, 0, 0), 0);
        a.CoplanarPoint(ref point);
        Assert.Equal(0, a.DistanceToPoint(point));

        a = new Plane(new Vector3(0, 1, 0), -1);
        a.CoplanarPoint(ref point);
        Assert.Equal(0, a.DistanceToPoint(point));
    }

    [Fact]
    public void ApplyMatrix4Translate()
    {
        Plane a = new(new Vector3(1, 0, 0), 0);

        Matrix4 m = new();
        m.MakeRotationZ(MathF.PI * 0.5f);

        Assert.True(ComparePlane(a.Clone().ApplyMatrix4(m), new Plane(new Vector3(0, 1, 0), 0)));

        a = new Plane(new Vector3(0, 1, 0), -1);
        Assert.True(ComparePlane(a.Clone().ApplyMatrix4(m), new Plane(new Vector3(-1, 0, 0), -1)));

        m.MakeTranslation(1, 1, 1);
        Assert.True(ComparePlane(a.Clone().ApplyMatrix4(m), a.Clone().Translate(new Vector3(1, 1, 1))));

        // precomputed normal matrix overload
        Matrix3 normalMatrix = new();
        normalMatrix.GetNormalMatrix(m);
        Assert.True(ComparePlane(a.Clone().ApplyMatrix4(m, normalMatrix), a.Clone().ApplyMatrix4(m)));
    }

    [Fact]
    public void EqualsTest()
    {
        Plane a = new(new Vector3(1, 0, 0), 0);
        Plane b = new(new Vector3(1, 0, 0), 1);
        Plane c = new(new Vector3(0, 1, 0), 0);

        Assert.True(a.Normal.Equals(b.Normal), "Normals: equal");
        Assert.False(a.Normal.Equals(c.Normal), "Normals: not equal");

        Assert.NotEqual(a.Constant, b.Constant);
        Assert.Equal(a.Constant, c.Constant);

        Assert.False(a.Equals(b), "Planes: not equal");
        Assert.False(a.Equals(c), "Planes: not equal");

        a.Copy(b);
        Assert.True(a.Normal.Equals(b.Normal), "Normals after copy(): equal");
        Assert.Equal(a.Constant, b.Constant);
        Assert.True(a.Equals(b), "Planes after copy(): equal");
        Assert.True(a.Equals((object)b));
    }
}
