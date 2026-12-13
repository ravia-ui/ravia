using Ravia.Three.Interop;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>Must-fail #4 (plan F1b B3/B4): r186 <c>_projectObject</c> rules and native frustum culling.</summary>
public sealed class ProjectionTests
{
    private static Mesh Box(Material? material = null) => new(new BoxGeometry(1, 1, 1), material ?? new MeshNormalMaterial());

    [Fact]
    public void Culling_DrawCallsEqualCpuFrustumCount_ForThousandMeshes()
    {
        var camera = new PerspectiveCamera(50, 1, 0.1f, 200);
        camera.Position.Set(0, 0, 30);
        using var rig = new ThreeTestRig(64, 64, camera: camera);
        var scene = new Scene();
        var geometry = new BoxGeometry(0.5f, 0.5f, 0.5f);
        var material = new MeshNormalMaterial();
        for (int i = 0; i < 1000; i++)
        {
            var mesh = new Mesh(geometry, material);
            mesh.Position.Set(((i % 40) - 20) * 3f, ((i / 40) - 12) * 3f, 0);
            scene.Add(mesh);
        }

        rig.RenderWarm(scene, camera);

        // CPU reference: three.js Frustum over the same WebGPU projection.
        camera.UpdateMatrixWorld();
        Matrix4 projScreen = new();
        projScreen.MultiplyMatrices(camera.ProjectionMatrix, camera.MatrixWorldInverse);
        Frustum frustum = new();
        frustum.SetFromProjectionMatrix(projScreen, CoordinateSystem.WebGPU);
        int visible = 0;
        foreach (Object3D child in scene.Children)
        {
            visible += frustum.IntersectsObject(child) ? 1 : 0;
        }

        Assert.InRange(visible, 50, 900);
        Assert.Equal(visible, rig.Renderer.Info.Render.DrawCalls);
        Assert.Equal(1000 - visible, rig.Renderer.Info.Render.Culled);
        Assert.Equal(visible * 12, rig.Renderer.Info.Render.Triangles);
        Assert.Equal(1, rig.Renderer.Info.Memory.Geometries);
        Assert.Equal(1, rig.Renderer.Info.Memory.Materials);
    }

    [Fact]
    public void FrustumCulledFalse_IsNeverCulled()
    {
        var camera = new PerspectiveCamera(50, 1, 0.1f, 100);
        camera.Position.Set(0, 0, 5);
        using var rig = new ThreeTestRig(camera: camera);
        var scene = new Scene();
        Mesh off = Box();
        off.Position.X = 50;
        off.FrustumCulled = false;
        scene.Add(off);
        rig.RenderWarm(scene, camera);
        Assert.Equal(1, rig.Renderer.Info.Render.DrawCalls);
        Assert.Equal(0, rig.Renderer.Info.Render.Culled);
    }

    [Fact]
    public void InvisibleObject_PrunesSubtree_AndInvisibleMaterial_SkipsMesh()
    {
        var scene = new Scene();
        var group = new Group { Visible = false };
        group.Add(Box());
        scene.Add(group);
        scene.Add(Box(new MeshBasicMaterial { Visible = false }));
        scene.Add(Box());
        using var renderer = new WebGPURenderer();
        renderer.Render(scene, new PerspectiveCamera());
        Assert.Equal(1, renderer.Writer.ItemCount);
    }

    [Fact]
    public void Layers_GateTheObjectOnly_ChildrenStillVisited()
    {
        var scene = new Scene();
        var parent = Box();
        parent.Layers.Set(1);
        Mesh child = Box();
        parent.Add(child);
        scene.Add(parent);
        using var renderer = new WebGPURenderer();
        var camera = new PerspectiveCamera();
        renderer.Render(scene, camera);
        Assert.Equal(1, renderer.Writer.ItemCount);
        unsafe
        {
            Assert.Equal((uint)child.Id, renderer.Writer.Items[0].ObjectId);
        }

        camera.Layers.Enable(1);
        renderer.Render(scene, camera);
        Assert.Equal(2, renderer.Writer.ItemCount);
    }

    [Fact]
    public unsafe void Group_SetsGroupOrder_AndItemsCarryOrdersFlagsAndRanges()
    {
        var scene = new Scene();
        var group = new Group { RenderOrder = 7 };
        Mesh inGroup = Box();
        inGroup.RenderOrder = 3;
        inGroup.Scale.Set(-1, 1, 1);
        inGroup.FrustumCulled = false;
        inGroup.Geometry.SetDrawRange(6, 12);
        group.Add(inGroup);
        scene.Add(group);
        Mesh outside = Box();
        scene.Add(outside);
        using var renderer = new WebGPURenderer();
        renderer.Render(scene, new PerspectiveCamera());

        Assert.Equal(2, renderer.Writer.ItemCount);
        RaviaThreeDrawItem a = renderer.Writer.Items[0];
        RaviaThreeDrawItem b = renderer.Writer.Items[1];
        Assert.Equal(7, a.GroupOrder);
        Assert.Equal(3, a.RenderOrder);
        Assert.Equal(ThreeAbi.ItemNegativeDeterminant, a.Flags);
        Assert.Equal(6u, a.DrawStart);
        Assert.Equal(12u, a.DrawCount);
        Assert.Equal(0, b.GroupOrder);
        Assert.Equal(ThreeAbi.ItemFrustumCulled, b.Flags);
        Assert.Equal(ThreeAbi.DrawCountAll, b.DrawCount);
        Assert.Equal(-1f, a.World[0]);
        Assert.True(a.Sphere[3] > 0.8f);
    }

    [Fact]
    public void Render_SwitchesCameraToWebGpu_AndUpdatesMatrices()
    {
        var scene = new Scene();
        Mesh mesh = Box();
        mesh.Position.X = 2;
        scene.Add(mesh);
        var camera = new PerspectiveCamera(60, 1, 1, 10);
        camera.Position.Z = 4;
        using var renderer = new WebGPURenderer();
        renderer.Render(scene, camera);
        Assert.Equal(CoordinateSystem.WebGPU, camera.CoordinateSystem);
        Assert.Equal(2f, mesh.MatrixWorld.Elements[12]);
        Assert.Equal(-4f, camera.MatrixWorldInverse.Elements[14]);

        // WebGPU depth: near plane maps to z = 0 (m[10] = far / (near - far)).
        Assert.Equal(10f / (1 - 10), camera.ProjectionMatrix.Elements[10], 5);

        var ortho = new OrthographicCamera();
        renderer.Render(scene, ortho);
        Assert.Equal(CoordinateSystem.WebGPU, ortho.CoordinateSystem);
    }

    [Fact]
    public void UnsupportedMaterialsAndGeometries_AreSkipped()
    {
        var scene = new Scene();
        scene.Add(new Mesh(new BoxGeometry(), new Material()));
        scene.Add(new Mesh(new BufferGeometry(), new MeshBasicMaterial()));
        scene.Add(new Mesh(new BoxGeometry(), new MeshDepthMaterial()));
        using var renderer = new WebGPURenderer();
        renderer.Render(scene, new PerspectiveCamera());

        // Depth material items are flushed (the native renderer skips them until F1b-2); the others are dropped.
        Assert.Equal(1, renderer.Writer.ItemCount);
    }

    [Fact]
    public void RenderTwiceInOneFrame_LastCallWins()
    {
        var camera = new PerspectiveCamera(75, 1, 0.1f, 100);
        camera.Position.Z = 2;
        using var rig = new ThreeTestRig(camera: camera);
        var red = new Scene();
        red.Add(Box(new MeshBasicMaterial { Color = new Color(0xff0000) }));
        var green = new Scene();
        green.Add(Box(new MeshBasicMaterial { Color = new Color(0x00ff00) }));
        rig.Renderer.SetAnimationLoop(_ =>
        {
            rig.Renderer.Render(red, camera);
            rig.Renderer.Render(green, camera);
        });
        _ = rig.Harness.Controller.StepIfDirty();
        rig.Frame();
        Assert.Equal([0, 255, 0, 255], rig.Centre);
        Assert.Equal(2, rig.Renderer.Info.Render.FrameCalls);
        Assert.Equal(2, rig.Renderer.Info.Render.DrawCalls);
    }
}
