// Ported from three.js r186 (test/unit/src/math/Box3.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): isBox3. "copy" reassigning a.min/a.max checks reference aliasing; with value types it is
// ported as field assignment.

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Math;

public sealed class Box3Tests
{
    private static bool CompareBox(in Box3 a, in Box3 b, float threshold = 0.0001f) =>
        a.Min.DistanceTo(b.Min) < threshold && a.Max.DistanceTo(b.Max) < threshold;

    private static Vector3 NegOne3 => new(-1, -1, -1);

    [Fact]
    public void Instancing()
    {
        Box3 a = new();
        Assert.Equal(PosInf3, a.Min);
        Assert.Equal(NegInf3, a.Max);

        a = new Box3(Zero3, Zero3);
        Assert.Equal(Zero3, a.Min);
        Assert.Equal(Zero3, a.Max);

        a = new Box3(Zero3, One3);
        Assert.Equal(Zero3, a.Min);
        Assert.Equal(One3, a.Max);
    }

    [Fact]
    public void Set()
    {
        Box3 a = new();
        a.Set(Zero3, One3);
        Assert.Equal(Zero3, a.Min);
        Assert.Equal(One3, a.Max);
    }

    [Fact]
    public void SetFromArray()
    {
        Box3 a = new();
        a.SetFromArray([0, 0, 0, 1, 1, 1, 2, 2, 2]);
        Assert.Equal(Zero3, a.Min);
        Assert.Equal(Two3, a.Max);
    }

    [Fact]
    public void SetFromPoints()
    {
        Box3 a = new();
        a.SetFromPoints([Zero3, One3, Two3]);
        Assert.Equal(Zero3, a.Min);
        Assert.Equal(Two3, a.Max);

        a.SetFromPoints([One3]);
        Assert.Equal(One3, a.Min);
        Assert.Equal(One3, a.Max);

        a.SetFromPoints([]);
        Assert.True(a.IsEmpty());
    }

    [Fact]
    public void SetFromCenterAndSize()
    {
        Box3 a = new(Zero3, One3);
        Box3 b = a.Clone();
        Vector3 centerA = default;
        Vector3 sizeA = default;
        Vector3 sizeB = default;
        Vector3 newCenter = One3;
        Vector3 newSize = Two3;

        a.GetCenter(ref centerA);
        a.GetSize(ref sizeA);
        a.SetFromCenterAndSize(centerA, sizeA);
        Assert.True(a.Equals(b), "Same values: no changes");

        a.SetFromCenterAndSize(newCenter, sizeA);
        a.GetCenter(ref centerA);
        a.GetSize(ref sizeA);
        b.GetSize(ref sizeB);

        Assert.True(centerA.Equals(newCenter), "Move center: correct new center");
        Assert.True(sizeA.Equals(sizeB), "Move center: no change in size");
        Assert.False(a.Equals(b), "Move center: no longer equal to old values");

        a.SetFromCenterAndSize(centerA, newSize);
        a.GetCenter(ref centerA);
        a.GetSize(ref sizeA);

        Assert.True(centerA.Equals(newCenter), "Resize: no change to center");
        Assert.True(sizeA.Equals(newSize), "Resize: correct new size");
        Assert.False(a.Equals(b), "Resize: no longer equal to old values");
    }

    [Fact]
    public void Clone()
    {
        Box3 a = new(Zero3, One3);
        Box3 b = a.Clone();
        Assert.Equal(Zero3, b.Min);
        Assert.Equal(One3, b.Max);

        a = new Box3();
        b = a.Clone();
        Assert.Equal(PosInf3, b.Min);
        Assert.Equal(NegInf3, b.Max);
    }

    [Fact]
    public void Copy()
    {
        Box3 a = new(Zero3, One3);
        Box3 b = new();
        b.Copy(a);
        Assert.Equal(Zero3, b.Min);
        Assert.Equal(One3, b.Max);

        // ensure that it is a true copy
        a.Min = Two3;
        a.Max = Two3;
        Assert.Equal(Zero3, b.Min);
        Assert.Equal(One3, b.Max);
    }

    [Fact]
    public void EmptyMakeEmpty()
    {
        Box3 a = new();
        Assert.True(a.IsEmpty());

        a = new Box3(Zero3, One3);
        Assert.False(a.IsEmpty());

        a.MakeEmpty();
        Assert.True(a.IsEmpty());
    }

    [Fact]
    public void IsEmpty()
    {
        Box3 a = new(Zero3, Zero3);
        Assert.False(a.IsEmpty());

        a = new Box3(Zero3, One3);
        Assert.False(a.IsEmpty());

        a = new Box3(Two3, One3);
        Assert.True(a.IsEmpty());

        a = new Box3(PosInf3, NegInf3);
        Assert.True(a.IsEmpty());
    }

    [Fact]
    public void GetCenter()
    {
        Box3 a = new(Zero3, Zero3);
        Vector3 center = default;
        Assert.Equal(Zero3, a.GetCenter(ref center));

        a = new Box3(Zero3, One3);
        Vector3 midpoint = One3;
        midpoint.MultiplyScalar(0.5f);
        Assert.Equal(midpoint, a.GetCenter(ref center));

        // empty box -> zero center
        center.Set(5, 5, 5);
        Assert.Equal(Zero3, new Box3().GetCenter(ref center));
    }

    [Fact]
    public void GetSize()
    {
        Box3 a = new(Zero3, Zero3);
        Vector3 size = default;
        Assert.Equal(Zero3, a.GetSize(ref size));

        a = new Box3(Zero3, One3);
        Assert.Equal(One3, a.GetSize(ref size));

        // empty box -> zero size
        Assert.Equal(Zero3, new Box3().GetSize(ref size));
    }

    [Fact]
    public void ExpandByPoint()
    {
        Box3 a = new(Zero3, Zero3);
        Vector3 center = default;
        Vector3 size = default;

        a.ExpandByPoint(Zero3);
        Assert.Equal(Zero3, a.GetSize(ref size));

        a.ExpandByPoint(One3);
        Assert.Equal(One3, a.GetSize(ref size));

        a.ExpandByPoint(NegOne3);
        Assert.Equal(Two3, a.GetSize(ref size));
        Assert.Equal(Zero3, a.GetCenter(ref center));
    }

    [Fact]
    public void ExpandByVector()
    {
        Box3 a = new(Zero3, Zero3);
        Vector3 center = default;
        Vector3 size = default;

        a.ExpandByVector(Zero3);
        Assert.Equal(Zero3, a.GetSize(ref size));

        a.ExpandByVector(One3);
        Assert.Equal(Two3, a.GetSize(ref size));
        Assert.Equal(Zero3, a.GetCenter(ref center));
    }

    [Fact]
    public void ExpandByScalar()
    {
        Box3 a = new(Zero3, Zero3);
        Vector3 center = default;
        Vector3 size = default;

        a.ExpandByScalar(0);
        Assert.Equal(Zero3, a.GetSize(ref size));

        a.ExpandByScalar(1);
        Assert.Equal(Two3, a.GetSize(ref size));
        Assert.Equal(Zero3, a.GetCenter(ref center));
    }

    [Fact]
    public void ContainsPoint()
    {
        Box3 a = new(Zero3, Zero3);

        Assert.True(a.ContainsPoint(Zero3));
        Assert.False(a.ContainsPoint(One3));

        a.ExpandByScalar(1);
        Assert.True(a.ContainsPoint(Zero3));
        Assert.True(a.ContainsPoint(One3));
        Assert.True(a.ContainsPoint(NegOne3));
    }

    [Fact]
    public void ContainsBox()
    {
        Box3 a = new(Zero3, Zero3);
        Box3 b = new(Zero3, One3);
        Box3 c = new(NegOne3, One3);

        Assert.True(a.ContainsBox(a));
        Assert.False(a.ContainsBox(b));
        Assert.False(a.ContainsBox(c));

        Assert.True(b.ContainsBox(a));
        Assert.True(c.ContainsBox(a));
        Assert.False(b.ContainsBox(c));
    }

    [Fact]
    public void GetParameter()
    {
        Box3 a = new(Zero3, One3);
        Box3 b = new(NegOne3, One3);
        Vector3 parameter = default;

        a.GetParameter(Zero3, ref parameter);
        Assert.Equal(Zero3, parameter);
        a.GetParameter(One3, ref parameter);
        Assert.Equal(One3, parameter);

        b.GetParameter(NegOne3, ref parameter);
        Assert.Equal(Zero3, parameter);
        b.GetParameter(Zero3, ref parameter);
        Assert.Equal(new Vector3(0.5f, 0.5f, 0.5f), parameter);
        b.GetParameter(One3, ref parameter);
        Assert.Equal(One3, parameter);
    }

    [Fact]
    public void IntersectsBox()
    {
        Box3 a = new(Zero3, Zero3);
        Box3 b = new(Zero3, One3);
        Box3 c = new(NegOne3, One3);

        Assert.True(a.IntersectsBox(a));
        Assert.True(a.IntersectsBox(b));
        Assert.True(a.IntersectsBox(c));

        Assert.True(b.IntersectsBox(a));
        Assert.True(c.IntersectsBox(a));
        Assert.True(b.IntersectsBox(c));

        b.Translate(new Vector3(2, 2, 2));
        Assert.False(a.IntersectsBox(b));
        Assert.False(b.IntersectsBox(a));
        Assert.False(b.IntersectsBox(c));
    }

    [Fact]
    public void IntersectsSphere()
    {
        Box3 a = new(Zero3, One3);
        Sphere b = new(Zero3, 1);

        Assert.True(a.IntersectsSphere(b));

        b.Translate(new Vector3(2, 2, 2));
        Assert.False(a.IntersectsSphere(b));
    }

    [Fact]
    public void IntersectsPlane()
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

        Assert.False(a.IntersectsPlane(b));
        Assert.False(a.IntersectsPlane(c));
        Assert.False(a.IntersectsPlane(d));
        Assert.False(a.IntersectsPlane(e));
        Assert.True(a.IntersectsPlane(f));
        Assert.True(a.IntersectsPlane(g));
        Assert.True(a.IntersectsPlane(h));
        Assert.True(a.IntersectsPlane(i));
        Assert.False(a.IntersectsPlane(j));
    }

    [Fact]
    public void IntersectsTriangle()
    {
        Box3 a = new(One3, Two3);
        Triangle b = new(new Vector3(1.5f, 1.5f, 2.5f), new Vector3(2.5f, 1.5f, 1.5f), new Vector3(1.5f, 2.5f, 1.5f));
        Triangle c = new(new Vector3(1.5f, 1.5f, 3.5f), new Vector3(3.5f, 1.5f, 1.5f), new Vector3(1.5f, 1.5f, 1.5f));
        Triangle d = new(new Vector3(1.5f, 1.75f, 3), new Vector3(3, 1.75f, 1.5f), new Vector3(1.5f, 2.5f, 1.5f));
        Triangle e = new(new Vector3(1.5f, 1.8f, 3), new Vector3(3, 1.8f, 1.5f), new Vector3(1.5f, 2.5f, 1.5f));
        Triangle f = new(new Vector3(1.5f, 2.5f, 3), new Vector3(3, 2.5f, 1.5f), new Vector3(1.5f, 2.5f, 1.5f));

        Assert.True(a.IntersectsTriangle(b));
        Assert.True(a.IntersectsTriangle(c));
        Assert.True(a.IntersectsTriangle(d));
        Assert.False(a.IntersectsTriangle(e));
        Assert.False(a.IntersectsTriangle(f));

        // an empty box never intersects
        Assert.False(new Box3().IntersectsTriangle(b));
    }

    [Fact]
    public void ClampPoint()
    {
        Box3 a = new(Zero3, Zero3);
        Box3 b = new(NegOne3, One3);
        Vector3 point = default;

        a.ClampPoint(Zero3, ref point);
        Assert.Equal(Zero3, point);
        a.ClampPoint(One3, ref point);
        Assert.Equal(Zero3, point);
        a.ClampPoint(NegOne3, ref point);
        Assert.Equal(Zero3, point);

        b.ClampPoint(new Vector3(2, 2, 2), ref point);
        Assert.Equal(One3, point);
        b.ClampPoint(One3, ref point);
        Assert.Equal(One3, point);
        b.ClampPoint(Zero3, ref point);
        Assert.Equal(Zero3, point);
        b.ClampPoint(NegOne3, ref point);
        Assert.Equal(NegOne3, point);
        b.ClampPoint(new Vector3(-2, -2, -2), ref point);
        Assert.Equal(NegOne3, point);
    }

    [Fact]
    public void DistanceToPoint()
    {
        Box3 a = new(Zero3, Zero3);
        Box3 b = new(NegOne3, One3);

        Assert.Equal(0, a.DistanceToPoint(new Vector3(0, 0, 0)));
        Assert.Equal(MathF.Sqrt(3), a.DistanceToPoint(new Vector3(1, 1, 1)));
        Assert.Equal(MathF.Sqrt(3), a.DistanceToPoint(new Vector3(-1, -1, -1)));

        Assert.Equal(MathF.Sqrt(3), b.DistanceToPoint(new Vector3(2, 2, 2)));
        Assert.Equal(0, b.DistanceToPoint(new Vector3(1, 1, 1)));
        Assert.Equal(0, b.DistanceToPoint(new Vector3(0, 0, 0)));
        Assert.Equal(0, b.DistanceToPoint(new Vector3(-1, -1, -1)));
        Assert.Equal(MathF.Sqrt(3), b.DistanceToPoint(new Vector3(-2, -2, -2)));
    }

    [Fact]
    public void GetBoundingSphere()
    {
        Box3 a = new(Zero3, Zero3);
        Box3 b = new(Zero3, One3);
        Box3 c = new(NegOne3, One3);
        Sphere sphere = new();

        Assert.Equal(new Sphere(Zero3, 0), a.GetBoundingSphere(ref sphere));
        Assert.Equal(new Sphere(new Vector3(0.5f, 0.5f, 0.5f), MathF.Sqrt(3) * 0.5f), b.GetBoundingSphere(ref sphere));
        Assert.Equal(new Sphere(Zero3, MathF.Sqrt(12) * 0.5f), c.GetBoundingSphere(ref sphere));

        Box3 d = new();
        d.MakeEmpty();
        Assert.True(d.GetBoundingSphere(ref sphere).IsEmpty(), "Empty box's bounding sphere is empty");
    }

    [Fact]
    public void Intersect()
    {
        Box3 a = new(Zero3, Zero3);
        Box3 b = new(Zero3, One3);
        Box3 c = new(NegOne3, One3);

        Assert.Equal(a, a.Clone().Intersect(a));
        Assert.Equal(a, a.Clone().Intersect(b));
        Assert.Equal(b, b.Clone().Intersect(b));
        Assert.Equal(a, a.Clone().Intersect(c));
        Assert.Equal(b, b.Clone().Intersect(c));
        Assert.Equal(c, c.Clone().Intersect(c));

        // disjoint boxes produce a fully empty box
        Box3 far = new(Two3, new Vector3(3, 3, 3));
        Assert.Equal(new Box3(), a.Clone().Intersect(far));
    }

    [Fact]
    public void Union()
    {
        Box3 a = new(Zero3, Zero3);
        Box3 b = new(Zero3, One3);
        Box3 c = new(NegOne3, One3);

        Assert.Equal(a, a.Clone().Union(a));
        Assert.Equal(b, a.Clone().Union(b));
        Assert.Equal(c, a.Clone().Union(c));
        Assert.Equal(c, b.Clone().Union(c));
    }

    [Fact]
    public void ApplyMatrix4()
    {
        Box3 a = new(Zero3, Zero3);
        Box3 b = new(Zero3, One3);
        Box3 c = new(NegOne3, One3);
        Box3 d = new(NegOne3, Zero3);

        Matrix4 m = new();
        m.MakeTranslation(1, -2, 1);
        Vector3 t1 = new(1, -2, 1);

        Assert.True(CompareBox(a.Clone().ApplyMatrix4(m), a.Clone().Translate(t1)));
        Assert.True(CompareBox(b.Clone().ApplyMatrix4(m), b.Clone().Translate(t1)));
        Assert.True(CompareBox(c.Clone().ApplyMatrix4(m), c.Clone().Translate(t1)));
        Assert.True(CompareBox(d.Clone().ApplyMatrix4(m), d.Clone().Translate(t1)));

        // transform of empty box is an empty box
        Assert.Equal(new Box3(), new Box3().ApplyMatrix4(m));
    }

    [Fact]
    public void Translate()
    {
        Box3 a = new(Zero3, Zero3);
        Box3 b = new(Zero3, One3);
        Box3 c = new(NegOne3, Zero3);

        Assert.Equal(new Box3(One3, One3), a.Clone().Translate(One3));
        Assert.Equal(a, a.Clone().Translate(One3).Translate(NegOne3));
        Assert.Equal(b, c.Clone().Translate(One3));
        Assert.Equal(c, b.Clone().Translate(NegOne3));
    }

    [Fact]
    public void EqualsTest()
    {
        Box3 a = new();
        Box3 b = new();
        Assert.True(b.Equals(a));
        Assert.True(a.Equals(b));

        a = new Box3(One3, Two3);
        b = new Box3(One3, Two3);
        Assert.True(b.Equals(a));
        Assert.True(a.Equals(b));

        a = new Box3(One3, Two3);
        b = a.Clone();
        Assert.True(b.Equals(a));
        Assert.True(a.Equals(b));

        a = new Box3(One3, Two3);
        b = new Box3(One3, One3);
        Assert.False(b.Equals(a));
        Assert.False(a.Equals(b));

        a = new Box3();
        b = new Box3(One3, One3);
        Assert.False(b.Equals(a));
        Assert.False(a.Equals(b));
        Assert.True(a.Equals((object)new Box3()));
    }

    [Fact]
    public void SetFromBufferAttribute()
    {
        Box3 a = new(Zero3, One3);
        var bigger = new Float32BufferAttribute([-2, -2, -2, 2, 2, 2, 1.5f, 1.5f, 1.5f, 0, 0, 0], 3);
        var smaller = new Float32BufferAttribute([-0.5f, -0.5f, -0.5f, 0.5f, 0.5f, 0.5f, 0, 0, 0], 3);
        Vector3 newMin = new(-2, -2, -2);
        Vector3 newMax = new(2, 2, 2);

        a.SetFromBufferAttribute(bigger);
        Assert.Equal(newMin, a.Min);
        Assert.Equal(newMax, a.Max);

        newMin.Set(-0.5f, -0.5f, -0.5f);
        newMax.Set(0.5f, 0.5f, 0.5f);

        a.SetFromBufferAttribute(smaller);
        Assert.Equal(newMin, a.Min);
        Assert.Equal(newMax, a.Max);
    }

    [Fact]
    public void SetFromObjectBufferGeometry()
    {
        var a = new Box3(Zero3, One3);
        var obj = new Mesh(new BoxGeometry(2, 2, 2));
        var child = new Mesh(new BoxGeometry(1, 1, 1));
        obj.Add(child);

        a.SetFromObject(obj);
        Assert.Equal(new Vector3(-1, -1, -1), a.Min);
        Assert.Equal(new Vector3(1, 1, 1), a.Max);
    }

    [Fact]
    public void SetFromObjectPrecise()
    {
        var a = new Box3(Zero3, One3);
        var obj = new Mesh(new SphereGeometry(1, 32, 32));
        var child = new Mesh(new SphereGeometry(2, 32, 32));
        obj.Add(child);

        obj.Rotation.SetFromVector3(new Vector3(0, 0, MathF.PI / 4.0f));

        a.SetFromObject(obj);
        var rotatedBox = new Box3(
            new Vector3(-2 * MathF.Sqrt(2), -2 * MathF.Sqrt(2), -2),
            new Vector3(2 * MathF.Sqrt(2), 2 * MathF.Sqrt(2), 2));
        Assert.True(CompareBox(a, rotatedBox));

        a.SetFromObject(obj, true);
        var rotatedMinBox = new Box3(new Vector3(-2, -2, -2), new Vector3(2, 2, 2));
        Assert.True(CompareBox(a, rotatedMinBox));
    }

    [Fact]
    public void ExpandByObject()
    {
        var a = new Box3(Zero3, One3);
        Box3 b = a.Clone();
        var bigger = new Mesh(new BoxGeometry(2, 2, 2));
        var smaller = new Mesh(new BoxGeometry(0.5f, 0.5f, 0.5f));
        var child = new Mesh(new BoxGeometry(1, 1, 1));

        // just a bigger box to begin with
        a.ExpandByObject(bigger);
        Assert.Equal(new Vector3(-1, -1, -1), a.Min);
        Assert.Equal(new Vector3(1, 1, 1), a.Max);

        // a translated, bigger box
        a.Copy(b);
        bigger.TranslateX(2);
        a.ExpandByObject(bigger);
        Assert.Equal(new Vector3(0, -1, -1), a.Min);
        Assert.Equal(new Vector3(3, 1, 1), a.Max);

        // a translated, bigger box with child
        a.Copy(b);
        bigger.Add(child);
        a.ExpandByObject(bigger);
        Assert.Equal(new Vector3(0, -1, -1), a.Min);
        Assert.Equal(new Vector3(3, 1, 1), a.Max);

        // a translated, bigger box with a translated child
        a.Copy(b);
        child.TranslateX(2);
        a.ExpandByObject(bigger);
        Assert.Equal(new Vector3(0, -1, -1), a.Min);
        Assert.Equal(new Vector3(4.5f, 1, 1), a.Max);

        // a smaller box
        a.Copy(b);
        a.ExpandByObject(smaller);
        Assert.Equal(new Vector3(-0.25f, -0.25f, -0.25f), a.Min);
        Assert.Equal(new Vector3(1, 1, 1), a.Max);

        Assert.True(new Box3().ExpandByObject(new Mesh()).IsEmpty(), "The AABB of a mesh with initial geometry is empty.");

        // Ravia: objects without geometry contribute only their descendants.
        var group = new Group();
        group.Add(new Mesh(new BoxGeometry(2, 2, 2)));
        Box3 fromGroup = new Box3().SetFromObject(group);
        Assert.Equal(new Vector3(1, 1, 1), fromGroup.Max);
    }
}
