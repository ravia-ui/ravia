// Ported from three.js r186 (test/unit/src/core/Object3D.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending (EventDispatcher), Instancing, isObject3D, toJSON, getObjectsByProperty and the
// getObjectByProperty half of getObjectById/getObjectByName/getObjectByProperty (JS-dynamic property lookup; not
// ported). "clone"/"copy" compare objects with deepEqual; ported as a recursive field comparison (AssertSameState).
// getObjectById uses the child's own Id instead of `parent.id + 2` (tests run in parallel, so ids are not
// consecutive). DEFAULT_UP / DEFAULT_MATRIX_AUTO_UPDATE mutate process-wide statics and live in
// Object3DStaticDefaultsTests (a non-parallel collection). Ravia additions at the end (rotation sync, ChildCollection,
// tags, pivot, overloads, traversal state).

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Core;

public sealed partial class Object3DTests
{
    private const float RadToDeg = 180 / MathF.PI;

    [Fact]
    public void Type() => Assert.Equal("Object3D", new Object3D().Type);

    [Fact]
    public void ApplyMatrix4()
    {
        var a = new Object3D();
        var m = new Matrix4();
        var expectedPos = new Vector3(X, Y, Z);
        var expectedQuat = new Quaternion(0.5f * MathF.Sqrt(2), 0, 0, 0.5f * MathF.Sqrt(2));

        m.MakeRotationX(MathF.PI / 2);
        m.SetPosition(new Vector3(X, Y, Z));

        a.ApplyMatrix4(m);

        Assert.Equal(expectedPos, a.Position);
        Assert.True(
            MathF.Abs(a.Quaternion.X - expectedQuat.X) <= Eps &&
            MathF.Abs(a.Quaternion.Y - expectedQuat.Y) <= Eps &&
            MathF.Abs(a.Quaternion.Z - expectedQuat.Z) <= Eps,
            "Quaternion has the expected values");
    }

    [Fact]
    public void ApplyQuaternion()
    {
        var a = new Object3D();
        float sqrt = 0.5f * MathF.Sqrt(2);
        var quat = new Quaternion(0, sqrt, 0, sqrt);
        var expected = new Quaternion(sqrt / 2, sqrt / 2, 0, 0);

        a.Quaternion.Set(0.25f, 0.25f, 0.25f, 0.25f);
        a.ApplyQuaternion(quat);

        Assert.True(
            MathF.Abs(a.Quaternion.X - expected.X) <= Eps &&
            MathF.Abs(a.Quaternion.Y - expected.Y) <= Eps &&
            MathF.Abs(a.Quaternion.Z - expected.Z) <= Eps,
            "Quaternion has the expected values");
    }

    [Fact]
    public void SetRotationFromAxisAngle()
    {
        var a = new Object3D();
        var axis = new Vector3(0, 1, 0);
        float angle = MathF.PI;
        var expected = new Euler(-MathF.PI, 0, -MathF.PI);
        var euler = new Euler();
        Quaternion world = new();

        a.SetRotationFromAxisAngle(axis, angle);
        euler.SetFromQuaternion(a.GetWorldQuaternion(ref world));
        Assert.True(EulerEquals(euler, expected), "Correct values after rotation");

        axis.Set(1, 0, 0);
        angle = 0;
        expected.Set(0, 0, 0);

        a.SetRotationFromAxisAngle(axis, angle);
        euler.SetFromQuaternion(a.GetWorldQuaternion(ref world));
        Assert.True(EulerEquals(euler, expected), "Correct values after zeroing");
    }

    [Fact]
    public void SetRotationFromEuler()
    {
        var a = new Object3D();
        var rotation = new Euler(45 / RadToDeg, 0, MathF.PI);
        Euler expected = rotation.Clone();
        var euler = new Euler();
        Quaternion world = new();

        a.SetRotationFromEuler(rotation);
        euler.SetFromQuaternion(a.GetWorldQuaternion(ref world));
        Assert.True(EulerEquals(euler, expected), "Correct values after rotation");
    }

    [Fact]
    public void SetRotationFromMatrix()
    {
        var a = new Object3D();
        var m = new Matrix4();
        var eye = new Vector3(0, 0, 0);
        var target = new Vector3(0, 1, -1);
        var up = new Vector3(0, 1, 0);
        var euler = new Euler();
        Quaternion world = new();

        m.LookAt(eye, target, up);
        a.SetRotationFromMatrix(m);
        euler.SetFromQuaternion(a.GetWorldQuaternion(ref world));
        NumEqual(euler.X * RadToDeg, 45);
    }

    [Fact]
    public void SetRotationFromQuaternion()
    {
        var a = new Object3D();
        Quaternion rotation = new Quaternion().SetFromEuler(new Euler(MathF.PI, 0, -MathF.PI));
        var euler = new Euler();
        Quaternion world = new();

        a.SetRotationFromQuaternion(rotation);
        euler.SetFromQuaternion(a.GetWorldQuaternion(ref world));
        Assert.True(EulerEquals(euler, new Euler(MathF.PI, 0, -MathF.PI)), "Correct values after rotation");
    }

    [Fact]
    public void RotateX()
    {
        var obj = new Object3D();
        const float angleInRad = 1.562f;
        obj.RotateX(angleInRad);
        NumEqual(obj.Rotation.X, angleInRad);
    }

    [Fact]
    public void RotateY()
    {
        var obj = new Object3D();
        const float angleInRad = -0.346f;
        obj.RotateY(angleInRad);
        NumEqual(obj.Rotation.Y, angleInRad);
    }

    [Fact]
    public void RotateZ()
    {
        var obj = new Object3D();
        const float angleInRad = 1;
        obj.RotateZ(angleInRad);
        NumEqual(obj.Rotation.Z, angleInRad);
    }

    [Fact]
    public void TranslateOnAxis()
    {
        var obj = new Object3D();
        obj.TranslateOnAxis(new Vector3(1, 0, 0), 1);
        obj.TranslateOnAxis(new Vector3(0, 1, 0), 1.23f);
        obj.TranslateOnAxis(new Vector3(0, 0, 1), -4.56f);

        Assert.Equal(new Vector3(1, 1.23f, -4.56f), obj.Position);
    }

    [Fact]
    public void TranslateX()
    {
        var obj = new Object3D();
        obj.TranslateX(1.234f);
        NumEqual(obj.Position.X, 1.234f);
    }

    [Fact]
    public void TranslateY()
    {
        var obj = new Object3D();
        obj.TranslateY(1.234f);
        NumEqual(obj.Position.Y, 1.234f);
    }

    [Fact]
    public void TranslateZ()
    {
        var obj = new Object3D();
        obj.TranslateZ(1.234f);
        NumEqual(obj.Position.Z, 1.234f);
    }

    [Fact]
    public void LocalToWorld()
    {
        var v = new Vector3();
        var expectedPosition = new Vector3(5, -1, -4);
        (_, Object3D child) = MakeScaledPair();

        child.LocalToWorld(ref v.Set(2, 2, 2));

        AssertNear(expectedPosition, v, Eps);
    }

    [Fact]
    public void WorldToLocal()
    {
        var v = new Vector3();
        var expectedPosition = new Vector3(-1, 0.5f, -1);
        (_, Object3D child) = MakeScaledPair();

        child.WorldToLocal(ref v.Set(2, 2, 2));

        AssertNear(expectedPosition, v, Eps);
    }

    [Fact]
    public void LookAt()
    {
        var obj = new Object3D();
        obj.LookAt(new Vector3(0, -1, 1));
        NumEqual(obj.Rotation.X * RadToDeg, 45);
    }

    [Fact]
    public void AddRemoveRemoveFromParentClear()
    {
        var a = new Object3D();
        var child1 = new Object3D();
        var child2 = new Object3D();

        Assert.Equal(0, a.Children.Count);

        a.Add(child1);
        Assert.Equal(1, a.Children.Count);
        Assert.Same(child1, a.Children[0]);

        a.Add(child2);
        Assert.Equal(2, a.Children.Count);
        Assert.Same(child2, a.Children[1]);
        Assert.Same(child1, a.Children[0]);

        a.Remove(child1);
        Assert.Equal(1, a.Children.Count);
        Assert.Same(child2, a.Children[0]);

        a.Add(child1);
        a.Remove(child1, child2);
        Assert.Equal(0, a.Children.Count);

        child1.Add(child2);
        Assert.Equal(1, child1.Children.Count);
        a.Add(child2);
        Assert.Equal(1, a.Children.Count);
        Assert.Same(child2, a.Children[0]);
        Assert.Equal(0, child1.Children.Count);

        a.Add(child1);
        Assert.Equal(2, a.Children.Count);
        a.Clear();
        Assert.Equal(0, a.Children.Count);
        Assert.Null(child1.Parent);
        Assert.Null(child2.Parent);

        a.Add(child1);
        Assert.Equal(1, a.Children.Count);
        child1.RemoveFromParent();
        Assert.Equal(0, a.Children.Count);
        Assert.Null(child1.Parent);
    }

    [Fact]
    public void Attach()
    {
        var obj = new Object3D();
        var oldParent = new Object3D();
        var newParent = new Object3D();
        var expectedMatrixWorld = new Matrix4();

        // Attach to a parent
        obj.Position.Set(1, 2, 3);
        obj.Rotation.Set(MathF.PI / 2, MathF.PI / 3, MathF.PI / 4);
        obj.Scale.Set(2, 3, 4);
        newParent.Position.Set(4, 5, 6);
        newParent.Rotation.Set(MathF.PI / 5, MathF.PI / 6, MathF.PI / 7);
        newParent.Scale.Set(5, 5, 5);

        obj.UpdateMatrixWorld();
        newParent.UpdateMatrixWorld();
        expectedMatrixWorld.Copy(obj.MatrixWorld);

        newParent.Attach(obj);

        Assert.Same(newParent, obj.Parent);
        Assert.Equal(-1, oldParent.Children.IndexOf(obj));
        Assert.True(MatrixEquals4(expectedMatrixWorld, obj.MatrixWorld), "object's world matrix is maintained");

        // Attach to a new parent from an old parent
        obj.Position.Set(1, 2, 3);
        obj.Rotation.Set(MathF.PI / 2, MathF.PI / 3, MathF.PI / 4);
        obj.Scale.Set(2, 3, 4);
        oldParent.Position.Set(4, 5, 6);
        oldParent.Rotation.Set(MathF.PI / 5, MathF.PI / 6, MathF.PI / 7);
        oldParent.Scale.Set(5, 5, 5);
        newParent.Position.Set(7, 8, 9);
        newParent.Rotation.Set(MathF.PI / 8, MathF.PI / 9, MathF.PI / 10);
        newParent.Scale.Set(6, 6, 6);

        oldParent.Add(obj);
        oldParent.UpdateMatrixWorld();
        newParent.UpdateMatrixWorld();
        expectedMatrixWorld.Copy(obj.MatrixWorld);

        newParent.Attach(obj);

        Assert.Same(newParent, obj.Parent);
        Assert.NotEqual(-1, newParent.Children.IndexOf(obj));
        Assert.Equal(-1, oldParent.Children.IndexOf(obj));
        Assert.True(MatrixEquals4(expectedMatrixWorld, obj.MatrixWorld), "object's world matrix is maintained even it had a parent");
    }

    [Fact]
    public void GetObjectByIdGetObjectByName()
    {
        var parent = new Object3D();
        var childName = new Object3D();
        var childId = new Object3D();
        var childNothing = new Object3D();

        childName.Name = "foo";
        parent.Add(childName, childId, childNothing);

        Assert.Same(childName, parent.GetObjectByName("foo"));
        Assert.Same(childId, parent.GetObjectById(childId.Id));
        Assert.Same(parent, parent.GetObjectById(parent.Id));
        Assert.Null(parent.GetObjectByName("no-name"));
        Assert.Null(parent.GetObjectById(-1));
    }

    [Fact]
    public void GetWorldPosition()
    {
        var a = new Object3D();
        var b = new Object3D();
        var expectedSingle = new Vector3(X, Y, Z);
        var expectedParent = new Vector3(X, Y, 0);
        var expectedChild = new Vector3(X, Y, 7);
        var position = new Vector3();

        a.TranslateX(X);
        a.TranslateY(Y);
        a.TranslateZ(Z);

        Assert.Equal(expectedSingle, a.GetWorldPosition(ref position));

        // translate child and then parent
        b.TranslateZ(7);
        a.Add(b);
        a.TranslateZ(-Z);

        Assert.Equal(expectedParent, a.GetWorldPosition(ref position));
        Assert.Equal(expectedChild, b.GetWorldPosition(ref position));
    }

    [Fact]
    public void GetWorldScale()
    {
        var a = new Object3D();
        Matrix4 m = new Matrix4().MakeScale(X, Y, Z);
        var expected = new Vector3(X, Y, Z);
        Vector3 scale = default;

        a.ApplyMatrix4(m);

        Assert.Equal(expected, a.GetWorldScale(ref scale));
    }

    [Fact]
    public void GetWorldDirection()
    {
        var a = new Object3D();
        var expected = new Vector3(0, -0.5f * MathF.Sqrt(2), 0.5f * MathF.Sqrt(2));
        var direction = new Vector3();

        a.LookAt(new Vector3(0, -1, 1));
        a.GetWorldDirection(ref direction);

        AssertNear(expected, direction, Eps);
    }

    [Fact]
    public void LocalTransformVariableInstantiation()
    {
        var a = new Object3D();
        var b = new Object3D();
        var c = new Object3D();
        var d = new Object3D();
        Vector3 v = default;
        Quaternion q = new();

        a.GetWorldDirection(ref v);
        a.LookAt(new Vector3(0, -1, 1));
        b.GetWorldPosition(ref v);
        b.LookAt(new Vector3(0, -1, 1));
        c.GetWorldQuaternion(ref q);
        c.LookAt(new Vector3(0, -1, 1));
        d.GetWorldScale(ref v);
        d.LookAt(new Vector3(0, -1, 1));

        // Each LookAt still produces the same 45° pitch (three.js only checks that no error is thrown).
        foreach (Object3D o in new[] { a, b, c, d })
        {
            NumEqual(o.Rotation.X * RadToDeg, 45);
        }
    }

    [Fact]
    public void TraverseTraverseVisibleTraverseAncestors()
    {
        var a = new Object3D { Name = "parent" };
        var b = new Object3D { Name = "child" };
        var c = new Object3D { Name = "childchild 1", Visible = false };
        var d = new Object3D { Name = "childchild 2" };
        string[] expectedNormal = ["parent", "child", "childchild 1", "childchild 2"];
        string[] expectedVisible = ["parent", "child", "childchild 2"];
        string[] expectedAncestors = ["child", "parent"];

        b.Add(c);
        b.Add(d);
        a.Add(b);

        var names = new List<string>();
        a.Traverse(obj => names.Add(obj.Name));
        Assert.Equal(expectedNormal, names);

        names.Clear();
        a.TraverseVisible(obj => names.Add(obj.Name));
        Assert.Equal(expectedVisible, names);

        names.Clear();
        c.TraverseAncestors(obj => names.Add(obj.Name));
        Assert.Equal(expectedAncestors, names);

        // State-passing overloads (plan A7) visit the same objects in the same order.
        names.Clear();
        a.Traverse(names, static (list, obj) => list.Add(obj.Name));
        Assert.Equal(expectedNormal, names);

        names.Clear();
        a.TraverseVisible(names, static (list, obj) => list.Add(obj.Name));
        Assert.Equal(expectedVisible, names);

        names.Clear();
        c.TraverseAncestors(names, static (list, obj) => list.Add(obj.Name));
        Assert.Equal(expectedAncestors, names);
    }

    [Fact]
    public void UpdateMatrix()
    {
        var a = new Object3D();
        a.Position.Set(2, 3, 4);
        a.Quaternion.Set(5, 6, 7, 8);
        a.Scale.Set(9, 10, 11);

        AssertElements([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1], a.Matrix);

        a.UpdateMatrix();

        AssertElements([-1521, 1548, -234, 0, -520, -1470, 1640, 0, 1826, 44, -1331, 0, 2, 3, 4, 1], a.Matrix);
        Assert.True(a.MatrixWorldNeedsUpdate);
    }

    [Fact]
    public void Clone()
    {
        var b = new Object3D();
        b.Position.Set(1, 2, 3);
        b.Add(new Object3D { Name = "kid" });

        Object3D a = b.Clone();
        Assert.NotSame(a, b);
        AssertSameState(b, a);
        Assert.NotSame(b.Children[0], a.Children[0]);

        Object3D shallow = b.Clone(recursive: false);
        Assert.Equal(0, shallow.Children.Count);
    }

    [Fact]
    public void Copy()
    {
        var a = new Object3D { Name = "original" };
        var b = new Object3D { Name = "to-be-copied" };
        var child = new Object3D();
        var childChild = new Object3D();

        b.Position.Set(X, Y, Z);
        b.Quaternion.Set(X, Y, Z, W);
        b.Scale.Set(2, 3, 4);

        // bogus test values
        b.Matrix.Set(1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1);
        b.MatrixWorld.Set(2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2);

        b.MatrixAutoUpdate = false;
        b.MatrixWorldNeedsUpdate = true;

        b.Layers.Mask = 2;
        b.Visible = false;

        b.CastShadow = true;
        b.ReceiveShadow = true;

        b.FrustumCulled = false;
        b.RenderOrder = 1;

        b.UserData = "bar";

        child.Add(childChild);
        b.Add(child);

        Assert.NotEqual(a.Name, b.Name);
        a.Copy(b, true);

        Assert.True(
            a.Uuid != b.Uuid &&
            a.Children[0].Uuid != b.Children[0].Uuid &&
            a.Children[0].Children[0].Uuid != b.Children[0].Children[0].Uuid,
            "UUIDs are all different");

        AssertSameState(b, a);
    }
}
