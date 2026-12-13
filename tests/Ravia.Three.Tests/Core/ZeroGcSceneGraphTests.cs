// Plan m10a must-fail #8 (AGENTS.md invariant 1): a 1,000-object scene graph (Scene → 10 Groups → 99 Meshes each
// sharing one geometry/material, plus a PerspectiveCamera) is mutated and updated every iteration without a single
// managed allocation: Position/Rotation/Quaternion writes, Scene.UpdateMatrixWorld, camera LookAt +
// UpdateProjectionMatrix + UpdateMatrixWorld, Frustum.SetFromProjectionMatrix, Frustum.IntersectsObject over all
// meshes via Traverse with a static lambda + class state, foreach over Children, GetWorldPosition on a deep node, and
// colour writes (hex, hsl() style, CSS name).

using Ravia.Testing;
using Xunit;

namespace Ravia.Three.Tests.Core;

public sealed class ZeroGcSceneGraphTests
{
    private const int GroupCount = 10;
    private const int MeshesPerGroup = 99;

    [Fact]
    public void SceneGraphUpdateAllocatesNothing()
    {
        // Setup (may allocate).
        var scene = new Scene();
        var geometry = new BoxGeometry(1, 1, 1);
        geometry.ComputeBoundingSphere();
        var material = new MeshBasicMaterial();
        var groups = new Group[GroupCount];
        for (int g = 0; g < GroupCount; g++)
        {
            var group = new Group();
            group.Position.Set((g - 5) * 4, 0, -20);
            for (int m = 0; m < MeshesPerGroup; m++)
            {
                var mesh = new Mesh(geometry, material);
                mesh.Position.Set(m % 10, m / 10, 0);
                group.Add(mesh);
            }

            groups[g] = group;
            scene.Add(group);
        }

        var camera = new PerspectiveCamera(60, 16f / 9, 0.1f, 500);
        camera.Position.Set(0, 5, 10);
        scene.Add(camera);
        Assert.Equal(1 + GroupCount + (GroupCount * MeshesPerGroup) + 1, CountObjects(scene));

        var state = new CullState();
        Object3D deep = groups[GroupCount - 1].Children[MeshesPerGroup - 1];
        Vector3 worldPosition = default;
        Color style = new();
        float phase = 0;

        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                phase += 0.01f;
                foreach (Object3D group in scene.Children)
                {
                    group.Rotation.Y = phase;
                    foreach (Object3D child in group.Children)
                    {
                        child.Position.Z = MathF.Sin(phase + child.Position.X);
                        child.Rotation.X += 0.01f;
                        child.Quaternion.Multiply(new Quaternion(0, 0.0049999f, 0, 0.9999875f));
                    }
                }

                scene.UpdateMatrixWorld();

                camera.Position.X = MathF.Cos(phase) * 10;
                camera.LookAt(0, 0, -20);
                camera.Aspect = 1.5f + (phase % 1);
                camera.UpdateProjectionMatrix();
                camera.UpdateMatrixWorld();

                state.ViewProjection.MultiplyMatrices(camera.ProjectionMatrix, camera.MatrixWorldInverse);
                state.Frustum.SetFromProjectionMatrix(state.ViewProjection, camera.CoordinateSystem);
                state.Visible = 0;
                scene.Traverse(state, static (s, o) =>
                {
                    if (o is Mesh && s.Frustum.IntersectsObject(o))
                    {
                        s.Visible++;
                    }
                });

                deep.GetWorldPosition(ref worldPosition);
                state.Sink += worldPosition.X + state.Visible;

                material.Color = 0xff8800;
                style.SetStyle("hsl(30, 100%, 50%)");
                Color c = "hotpink";
                state.Sink += c.R + style.G + material.Color.B;
            },
            label: "Ravia.Three scene graph update (1,000 objects)");

        Assert.True(state.Visible > 0 && state.Visible < GroupCount * MeshesPerGroup, $"visible meshes: {state.Visible}");
        Assert.True(float.IsFinite(state.Sink));
    }

    private static int CountObjects(Object3D root)
    {
        var counter = new int[1];
        root.Traverse(counter, static (c, _) => c[0]++);
        return counter[0];
    }

    private sealed class CullState
    {
        public Matrix4 ViewProjection = new();
        public Frustum Frustum = new();
        public int Visible;
        public float Sink;
    }
}
