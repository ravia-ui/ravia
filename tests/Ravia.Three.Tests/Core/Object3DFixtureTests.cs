// Data-driven checks of the `hierarchy` section of Fixtures/three-r186/object3d.json (plan m10a A17, must-fail #4):
// a rotated/scaled root → a → b → c chain (local and world matrices), c's world position/quaternion/scale,
// worldToLocal/localToWorld of (1, 1, 1), attach() of c under the root, and lookAt for a plain object vs a camera.
// The scene is rebuilt with the operations of tools/three-reference/dump-fixtures.mjs. Tolerance 1e-5 (absolute
// up to magnitude 10, relative above); Euler angles fall back to rotation-matrix comparison.

using System.Text.Json;
using Xunit;
using static Ravia.Three.Tests.Core.RotationSyncTests;
using static Ravia.Three.Tests.Fixtures.FixtureLoader;

namespace Ravia.Three.Tests.Core;

public sealed class Object3DFixtureTests
{
    private const float Tolerance = 1e-5f;

    private static JsonElement Hierarchy => Load("object3d").GetProperty("hierarchy");

    [Fact]
    public void HierarchyMatchesThreeJs()
    {
        (Group root, Object3D a, Object3D b, Object3D c) = Build();
        JsonElement h = Hierarchy;

        AssertObjectRecord(h.GetProperty("a"), a, "a", Tolerance);
        AssertObjectRecord(h.GetProperty("b"), b, "b", Tolerance);
        AssertObjectRecord(h.GetProperty("c"), c, "c", Tolerance);

        Vector3 worldPosition = default;
        Quaternion worldQuaternion = new();
        Vector3 worldScale = default;
        AssertNear(V3(h.GetProperty("cWorldPosition")), c.GetWorldPosition(ref worldPosition), Tolerance, "cWorldPosition");
        AssertNear(Q4(h.GetProperty("cWorldQuaternion")), c.GetWorldQuaternion(ref worldQuaternion), Tolerance, "cWorldQuaternion");
        AssertNear(V3(h.GetProperty("cWorldScale")), c.GetWorldScale(ref worldScale), Tolerance, "cWorldScale");

        Vector3 local = new(1, 1, 1);
        Vector3 world = new(1, 1, 1);
        AssertNear(V3(h.GetProperty("cWorldToLocal111")), c.WorldToLocal(ref local), Tolerance, "cWorldToLocal111");
        AssertNear(V3(h.GetProperty("cLocalToWorld111")), c.LocalToWorld(ref world), Tolerance, "cLocalToWorld111");

        root.Attach(c);
        root.UpdateMatrixWorld();
        Assert.Same(root, c.Parent);
        Assert.Equal(-1, b.Children.IndexOf(c));
        AssertObjectRecord(h.GetProperty("cAfterAttach"), c, "cAfterAttach", Tolerance);
    }

    [Fact]
    public void ObjectAndCameraLookAtFaceOppositeWays()
    {
        JsonElement h = Hierarchy;
        var looker = new Object3D();
        looker.Position.Set(1, 2, 3);
        looker.LookAt(-2, 0, 1);
        var cam = new PerspectiveCamera();
        cam.Position.Set(1, 2, 3);
        cam.LookAt(-2, 0, 1);

        AssertNear(Q4(h.GetProperty("objectLookAt")), looker.Quaternion, Tolerance, "objectLookAt");
        AssertNear(Q4(h.GetProperty("cameraLookAt")), cam.Quaternion, Tolerance, "cameraLookAt");
    }

    private static (Group Root, Object3D A, Object3D B, Object3D C) Build()
    {
        var root = new Group();
        var a = new Object3D();
        var b = new Object3D();
        var c = new Object3D();
        root.Add(a);
        a.Add(b);
        b.Add(c);
        a.Position.Set(1, 2, 3);
        a.Rotation.Set(0.3f, -0.2f, 0.1f);
        a.Scale.Set(2, 2, 2);
        b.Position.Set(-1, 0, 0.5f);
        b.Quaternion.SetFromAxisAngle(new Vector3(0, 1, 0), 0.7f);
        c.Position.Set(0, 1, 0);
        c.Rotation.Set(0.1f, 0.2f, 0.3f, EulerOrder.ZYX);
        c.Scale.Set(1, 0.5f, 2);
        root.UpdateMatrixWorld();
        return (root, a, b, c);
    }
}
