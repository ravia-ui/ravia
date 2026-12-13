// Ported from three.js r186 (test/unit/src/core/Object3D.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// updateMatrixWorld / updateWorldMatrix (three.js `updateWorldMatrix()` with no arguments is (false, false)) and the
// shared helpers of Object3DTests.

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Core;

public sealed partial class Object3DTests
{
    private static readonly float[] IdentityElements = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];

    [Fact]
    public void UpdateMatrixWorld()
    {
        var parent = new Object3D();
        var child = new Object3D();

        // -- Standard usage test
        parent.Position.Set(1, 2, 3);
        child.Position.Set(4, 5, 6);
        parent.Add(child);

        parent.UpdateMatrixWorld();

        AssertElements([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 1, 2, 3, 1], parent.Matrix);
        AssertElements([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 1, 2, 3, 1], parent.MatrixWorld);
        AssertElements([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 4, 5, 6, 1], child.Matrix);
        AssertElements([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 5, 7, 9, 1], child.MatrixWorld);
        Assert.False(parent.MatrixWorldNeedsUpdate || child.MatrixWorldNeedsUpdate);

        // -- No sync between local position/quaternion/scale/matrix and world matrix test
        parent.Position.Set(0, 0, 0);
        parent.UpdateMatrix();
        AssertElements([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 1, 2, 3, 1], parent.MatrixWorld);

        // -- matrixAutoUpdate = false test
        child.Position.Set(0, 0, 0);
        parent.UpdateMatrixWorld();

        parent.Position.Set(1, 2, 3);
        parent.MatrixAutoUpdate = false;
        child.MatrixAutoUpdate = false;
        parent.UpdateMatrixWorld();

        AssertElements(IdentityElements, parent.Matrix);
        AssertElements(IdentityElements, parent.MatrixWorld);
        AssertElements(IdentityElements, child.MatrixWorld);

        // -- matrixWorldAutoUpdate = false test
        parent.Position.Set(3, 2, 1);
        parent.UpdateMatrix();

        parent.MatrixAutoUpdate = true;
        child.MatrixAutoUpdate = true;
        parent.MatrixWorldNeedsUpdate = true;
        child.MatrixWorldAutoUpdate = false;
        parent.UpdateMatrixWorld();

        AssertElements(IdentityElements, child.MatrixWorld);

        // -- Propagation to children world matrices test
        child.Position.Set(0, 0, 0);
        parent.Position.Set(1, 2, 3);
        child.MatrixWorldAutoUpdate = true;
        parent.UpdateMatrixWorld();

        AssertElements([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 1, 2, 3, 1], child.MatrixWorld);

        // -- force argument test
        child.Position.Set(0, 0, 0);
        child.MatrixAutoUpdate = true;
        parent.UpdateMatrixWorld();

        parent.Position.Set(1, 2, 3);
        parent.UpdateMatrix();
        parent.MatrixAutoUpdate = false;
        parent.MatrixWorldNeedsUpdate = false;

        parent.UpdateMatrixWorld(true);

        AssertElements([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 1, 2, 3, 1], parent.MatrixWorld);

        // -- Restriction test: No effect to parent matrices
        parent.Position.Set(0, 0, 0);
        child.Position.Set(0, 0, 0);
        parent.MatrixAutoUpdate = true;
        child.MatrixAutoUpdate = true;
        parent.UpdateMatrixWorld();

        parent.Position.Set(1, 2, 3);
        child.Position.Set(4, 5, 6);

        child.UpdateMatrixWorld();

        AssertElements(IdentityElements, parent.Matrix);
        AssertElements(IdentityElements, parent.MatrixWorld);
        AssertElements([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 4, 5, 6, 1], child.MatrixWorld);
    }

    [Fact]
    public void UpdateWorldMatrix()
    {
        var obj = new Object3D();
        var parent = new Object3D();
        var child = new Object3D();
        var m = new Matrix4();
        var v = new Vector3();

        parent.Add(obj);
        obj.Add(child);

        parent.Position.Set(1, 2, 3);
        obj.Position.Set(4, 5, 6);
        child.Position.Set(7, 8, 9);

        // Update the world matrix of an object
        obj.UpdateWorldMatrix(false, false);

        Assert.Equal(m, parent.Matrix);
        Assert.Equal(m, parent.MatrixWorld);
        Assert.Equal(m.SetPosition(obj.Position), obj.Matrix);
        Assert.Equal(m.SetPosition(obj.Position), obj.MatrixWorld);
        Assert.Equal(m.MakeIdentity(), child.Matrix);
        Assert.Equal(m, child.MatrixWorld);

        // Update the world matrices of an object and its parents
        obj.Matrix.MakeIdentity();
        obj.MatrixWorld.MakeIdentity();

        obj.UpdateWorldMatrix(true, false);

        Assert.Equal(m.SetPosition(parent.Position), parent.Matrix);
        Assert.Equal(m.SetPosition(parent.Position), parent.MatrixWorld);
        Assert.Equal(m.SetPosition(obj.Position), obj.Matrix);
        Assert.Equal(m.SetPosition(v.Copy(parent.Position).Add(obj.Position)), obj.MatrixWorld);
        Assert.Equal(m.MakeIdentity(), child.Matrix);
        Assert.Equal(m.MakeIdentity(), child.MatrixWorld);

        // Update the world matrices of an object and its children
        parent.Matrix.MakeIdentity();
        parent.MatrixWorld.MakeIdentity();
        obj.Matrix.MakeIdentity();
        obj.MatrixWorld.MakeIdentity();

        obj.UpdateWorldMatrix(false, true);

        Assert.Equal(m, parent.Matrix);
        Assert.Equal(m, parent.MatrixWorld);
        Assert.Equal(m.SetPosition(obj.Position), obj.Matrix);
        Assert.Equal(m.SetPosition(obj.Position), obj.MatrixWorld);
        Assert.Equal(m.SetPosition(child.Position), child.Matrix);
        Assert.Equal(m.SetPosition(v.Copy(obj.Position).Add(child.Position)), child.MatrixWorld);

        // Update the world matrices of an object and its parents and children
        obj.Matrix.MakeIdentity();
        obj.MatrixWorld.MakeIdentity();
        child.Matrix.MakeIdentity();
        child.MatrixWorld.MakeIdentity();

        obj.UpdateWorldMatrix(true, true);

        Assert.Equal(m.SetPosition(parent.Position), parent.Matrix);
        Assert.Equal(m.SetPosition(parent.Position), parent.MatrixWorld);
        Assert.Equal(m.SetPosition(obj.Position), obj.Matrix);
        Assert.Equal(m.SetPosition(v.Copy(parent.Position).Add(obj.Position)), obj.MatrixWorld);
        Assert.Equal(m.SetPosition(child.Position), child.Matrix);
        Assert.Equal(m.SetPosition(v.Copy(parent.Position).Add(obj.Position).Add(child.Position)), child.MatrixWorld);

        // object.matrixAutoUpdate = false test
        obj.Matrix.MakeIdentity();
        obj.MatrixWorld.MakeIdentity();

        obj.MatrixAutoUpdate = false;
        obj.MatrixWorldNeedsUpdate = true;
        obj.UpdateWorldMatrix(true, false);

        Assert.Equal(m.MakeIdentity(), obj.Matrix);
        Assert.Equal(m.SetPosition(parent.Position), obj.MatrixWorld);

        // object.matrixWorldAutoUpdate = false test
        parent.MatrixWorldAutoUpdate = false;
        child.MatrixWorldAutoUpdate = false;

        child.MatrixWorld.MakeIdentity();
        parent.MatrixWorld.MakeIdentity();

        child.UpdateWorldMatrix(true, true);

        Assert.Equal(m.MakeIdentity(), child.MatrixWorld);
        Assert.Equal(m.MakeIdentity(), parent.MatrixWorld);
    }

    private static (Object3D Parent, Object3D Child) MakeScaledPair()
    {
        var parent = new Object3D();
        var child = new Object3D();

        parent.Position.Set(1, 0, 0);
        parent.Rotation.Set(0, MathF.PI / 2, 0);
        parent.Scale.Set(2, 1, 1);

        child.Position.Set(0, 1, 0);
        child.Rotation.Set(MathF.PI / 2, 0, 0);
        child.Scale.Set(1, 2, 1);

        parent.Add(child);
        parent.UpdateMatrixWorld();
        return (parent, child);
    }

    /// <summary>
    /// three.js eulerEquals. Widened to float precision: at x or z = ±π, float32 rounding may return the equivalent
    /// (∓π) angle, so when the angles differ the rotations they describe are compared instead.
    /// </summary>
    private static bool EulerEquals(in Euler a, in Euler b, float tolerance = 0.0001f)
    {
        if (a.Order != b.Order)
        {
            return false;
        }

        if (MathF.Abs(a.X - b.X) <= tolerance && MathF.Abs(a.Y - b.Y) <= tolerance && MathF.Abs(a.Z - b.Z) <= tolerance)
        {
            return true;
        }

        return MatrixEquals4(new Matrix4().MakeRotationFromEuler(a), new Matrix4().MakeRotationFromEuler(b));
    }

    private static bool MatrixEquals4(in Matrix4 a, in Matrix4 b)
    {
        for (int i = 0; i < 16; i++)
        {
            if (MathF.Abs(a.Elements[i] - b.Elements[i]) >= Eps)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>three.js <c>assert.numEqual</c>: absolute difference below 0.1.</summary>
    private static void NumEqual(float actual, float expected) =>
        Assert.True(MathF.Abs(actual - expected) < 0.1f, $"{actual} should be equal to {expected}");

    private static void AssertNear(in Vector3 expected, in Vector3 actual, float tolerance) =>
        Assert.True(
            MathF.Abs(actual.X - expected.X) <= tolerance &&
            MathF.Abs(actual.Y - expected.Y) <= tolerance &&
            MathF.Abs(actual.Z - expected.Z) <= tolerance,
            $"expected {expected}, got {actual}");

    private static void AssertElements(float[] expected, in Matrix4 actual)
    {
        for (int i = 0; i < 16; i++)
        {
            Assert.True(expected[i] == actual.Elements[i], $"element {i}: expected {expected[i]}, got {actual.Elements[i]}");
        }
    }

    /// <summary>Recursive field comparison standing in for QUnit deepEqual on two objects (uuid and id excluded).</summary>
    private static void AssertSameState(Object3D expected, Object3D actual)
    {
        Assert.Equal(expected.Type, actual.Type);
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Up, actual.Up);
        Assert.Equal(expected.Position, actual.Position);
        Assert.Equal(expected.Quaternion, actual.Quaternion);
        Assert.Equal(expected.Rotation, actual.Rotation);
        Assert.Equal(expected.Scale, actual.Scale);
        Assert.Equal(expected.Pivot, actual.Pivot);
        Assert.Equal(expected.Matrix, actual.Matrix);
        Assert.Equal(expected.MatrixWorld, actual.MatrixWorld);
        Assert.Equal(expected.MatrixAutoUpdate, actual.MatrixAutoUpdate);
        Assert.Equal(expected.MatrixWorldAutoUpdate, actual.MatrixWorldAutoUpdate);
        Assert.Equal(expected.MatrixWorldNeedsUpdate, actual.MatrixWorldNeedsUpdate);
        Assert.Equal(expected.Layers, actual.Layers);
        Assert.Equal(expected.Visible, actual.Visible);
        Assert.Equal(expected.CastShadow, actual.CastShadow);
        Assert.Equal(expected.ReceiveShadow, actual.ReceiveShadow);
        Assert.Equal(expected.FrustumCulled, actual.FrustumCulled);
        Assert.Equal(expected.RenderOrder, actual.RenderOrder);
        Assert.Equal(expected.Static, actual.Static);
        Assert.Same(expected.UserData, actual.UserData);
        Assert.Equal(expected.Children.Count, actual.Children.Count);
        for (int i = 0; i < expected.Children.Count; i++)
        {
            Assert.Same(actual, actual.Children[i].Parent);
            AssertSameState(expected.Children[i], actual.Children[i]);
        }
    }
}
