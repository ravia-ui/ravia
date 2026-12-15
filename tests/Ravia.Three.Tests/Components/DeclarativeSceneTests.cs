using Xunit;
using E = global::Ravia.Three.Components;

namespace Ravia.Three.Tests.Components;

/// <summary>
/// F1c must-fail #1 (declarative compile), #2 (T13 attach/detach), #3 (auto-dispose), #7 (diffing) and #8 (cameras,
/// <c>OnCreated</c>) over the <see cref="SpikeScene"/> / <see cref="TwoCanvasScene"/> fixtures.
/// </summary>
public sealed class DeclarativeSceneTests
{
    private static CanvasTestRig<SpikeScene> Mount(Action<SpikeScene>? setup = null)
    {
        var page = new SpikeScene();
        setup?.Invoke(page);
        var rig = new CanvasTestRig<SpikeScene>(page);
        _ = rig.RunUntilIdle();
        return rig;
    }

    private static E.ThreeState StateOf(SpikeScene page) => page.Canvas!.State!;

    [Fact]
    public void DeclarativePage_Compiles_AndBindsElementTypes()
    {
        using CanvasTestRig<SpikeScene> rig = Mount();
        SpikeScene page = rig.Page;
        _ = Assert.IsType<E.ThreeCanvas>(page.Canvas);
        _ = Assert.IsType<E.Mesh>(page.MeshElement);
        _ = Assert.IsType<Mesh>(page.MeshElement!.Object);
        Assert.Equal(new BoxGeometryParameters(1, 2, 3, 1, 1, 1), Assert.IsType<BoxGeometry>(page.MeshElement.Object.Geometry).Parameters);
        Assert.Equal(new Color("orange"), Assert.IsType<MeshBasicMaterial>(page.MeshElement.Object.Material).Color);
        Assert.Equal(new Vector3(1, 2, 3), page.MeshElement.Object.Position);
        Assert.Equal(new Color(0x101010), StateOf(page).Scene.Background?.Color);
    }

    [Fact]
    public void Elements_AttachToTheirCascadedParents()
    {
        using CanvasTestRig<SpikeScene> rig = Mount();
        SpikeScene page = rig.Page;
        Scene scene = StateOf(page).Scene;
        Assert.Same(scene, page.MeshElement!.Object.Parent);
        Assert.Same(scene, page.GroupElement!.Object.Parent);
        Assert.Equal(1, page.GroupElement.Object.Children.Count);
        Object3D box = page.GroupElement.Object.Children[0];
        Assert.Equal("spike-box", box.Name);
        _ = Assert.IsType<MeshNormalMaterial>(((Mesh)box).Material);
    }

    [Fact]
    public void Elements_AddNoLayoutNodes()
    {
        using CanvasTestRig<SpikeScene> withElements = Mount(p => p.ShowPrimitive = true);
        uint nodesWith = withElements.Harness.Arena.NodeCount;
        using CanvasTestRig<SpikeScene> without = Mount(p =>
        {
            p.ShowBox = false;
            p.ShowPrimitive = false;
        });
        Assert.True(nodesWith > 0);
        Assert.Equal(without.Harness.Arena.NodeCount, nodesWith);
    }

    [Fact]
    public void RemovingAnElement_DetachesItsObject()
    {
        using CanvasTestRig<SpikeScene> rig = Mount(p => p.ShowPrimitive = true);
        SpikeScene page = rig.Page;
        Scene scene = StateOf(page).Scene;
        Assert.Same(scene, page.Loaded.Parent);
        page.Set(p => p.ShowPrimitive = false);
        _ = rig.RunUntilIdle();
        Assert.Null(page.Loaded.Parent);
        Assert.False(scene.Children.Contains(page.Loaded));
    }

    [Fact]
    public void CanvasRemovedBeforeItsElements_DisposesRendererWithoutThrowing()
    {
        using CanvasTestRig<SpikeScene> rig = Mount();
        SpikeScene page = rig.Page;
        E.ThreeState state = StateOf(page);
        BufferGeometry geometry = page.MeshElement!.Object.Geometry;
        page.Set(p => p.ShowCanvas = false);
        _ = rig.RunUntilIdle();
        Assert.True(state.IsDisposed);
        Assert.True(state.Renderer.IsDisposed);
        Assert.True(geometry.IsDisposed);
    }

    [Fact]
    public void FullHostTeardown_DisposesRenderer()
    {
        using CanvasTestRig<SpikeScene> rig = Mount();
        E.ThreeState state = StateOf(rig.Page);
        rig.Harness.Scene.UnmountScene();
        Assert.True(state.IsDisposed);
        Assert.True(state.Renderer.IsDisposed);
    }

    [Fact]
    public void TwoCanvases_KeepTheirOwnElements()
    {
        var page = new TwoCanvasScene();
        using var rig = new CanvasTestRig<TwoCanvasScene>(page, 96, 48);
        _ = rig.RunUntilIdle();
        Assert.Same(page.Left!.State!.Scene, page.LeftMesh!.Object.Parent);
        Assert.Same(page.Right!.State!.Scene, page.RightMesh!.Object.Parent);
        Assert.NotSame(page.Left.State.Renderer, page.Right.State.Renderer);
    }

    [Fact]
    public void ElementOutsideACanvas_AttachesNothingAndDoesNotThrow()
    {
        var page = new TwoCanvasScene();
        using var rig = new CanvasTestRig<TwoCanvasScene>(page, 96, 48);
        _ = rig.RunUntilIdle();
        Assert.Null(page.Orphan!.Object.Parent);
    }

    [Fact]
    public void Unmount_DisposesWhatElementsCreated()
    {
        using CanvasTestRig<SpikeScene> rig = Mount();
        SpikeScene page = rig.Page;
        Mesh mesh = page.MeshElement!.Object;
        BufferGeometry geometry = mesh.Geometry;
        Material material = mesh.Material;
        page.Set(p => p.ShowBox = false);
        _ = rig.RunUntilIdle();
        Assert.True(geometry.IsDisposed);
        Assert.True(material.IsDisposed);
        Assert.Null(mesh.Parent);
    }

    [Fact]
    public void Unmount_NeverDisposesCallerOwnedObjects()
    {
        using CanvasTestRig<SpikeScene> rig = Mount(p =>
        {
            p.ShowShared = true;
            p.ShowPrimitive = true;
        });
        SpikeScene page = rig.Page;
        Assert.Same(page.SharedGeometry, page.SharedElement!.Object.Geometry);
        Assert.Same(page.SharedMaterial, page.SharedElement.Object.Material);
        page.Set(p =>
        {
            p.ShowShared = false;
            p.ShowPrimitive = false;
        });
        _ = rig.RunUntilIdle();
        Assert.False(page.SharedGeometry.IsDisposed);
        Assert.False(page.SharedMaterial.IsDisposed);
        Assert.Null(page.Loaded.Parent);
    }

    [Fact]
    public void UnchangedParameters_KeepOnFrameChanges()
    {
        using CanvasTestRig<SpikeScene> rig = Mount(p => p.Tilt = new Euler(0.1f, 0, 0));
        SpikeScene page = rig.Page;
        Mesh mesh = page.MeshElement!.Object;
        mesh.Position.X = 42;
        mesh.Rotation.Y = 1.25f;
        page.Rerender();
        _ = rig.RunUntilIdle();
        Assert.Equal(42, mesh.Position.X);
        Assert.Equal(1.25f, mesh.Rotation.Y);
        Assert.Equal(0.1f, mesh.Rotation.X, 5);

        page.Set(p => p.BoxPosition = (5, 6, 7));
        _ = rig.RunUntilIdle();
        Assert.Equal(new Vector3(5, 6, 7), mesh.Position);
    }

    [Fact]
    public void ChangedArgs_RebuildTheGeometryAndDisposeTheOldOne()
    {
        using CanvasTestRig<SpikeScene> rig = Mount();
        SpikeScene page = rig.Page;
        BufferGeometry old = page.MeshElement!.Object.Geometry;
        page.Set(p => p.BoxArgs = (2, 2, 2));
        _ = rig.RunUntilIdle();
        BufferGeometry rebuilt = page.MeshElement.Object.Geometry;
        Assert.NotSame(old, rebuilt);
        Assert.True(old.IsDisposed);
        Assert.Equal(2, Assert.IsType<BoxGeometry>(rebuilt).Parameters.Width);
    }

    [Fact]
    public void ChangedMaterialParameters_MutateTheSameMaterial()
    {
        using CanvasTestRig<SpikeScene> rig = Mount();
        SpikeScene page = rig.Page;
        var material = (MeshBasicMaterial)page.MeshElement!.Object.Material;
        page.Set(p => p.Hot = true);
        _ = rig.RunUntilIdle();
        Assert.Same(material, page.MeshElement.Object.Material);
        Assert.Equal(new Color("hotpink"), material.Color);
    }

    [Fact]
    public void UnsetParameters_KeepTheR186Defaults()
    {
        using CanvasTestRig<SpikeScene> rig = Mount();
        var box = (Mesh)rig.Page.GroupElement!.Object.Children[0];
        var reference = new MeshNormalMaterial();
        var material = (MeshNormalMaterial)box.Material;
        Assert.Equal(reference.Opacity, material.Opacity);
        Assert.Equal(reference.Side, material.Side);
        Assert.Equal(reference.FlatShading, material.FlatShading);
        Assert.Equal(reference.DepthWrite, material.DepthWrite);
        Assert.True(box.Visible);
        Assert.Equal(new Vector3(1, 1, 1), box.Scale);
    }

    [Fact]
    public void SwappingAPrimitiveObject_MovesItsLeafChildren()
    {
        using CanvasTestRig<SpikeScene> rig = Mount(p => p.ShowPrimitive = true);
        SpikeScene page = rig.Page;
        Object3D first = page.Loaded;
        Assert.Same(first, page.LeafElement!.Object.Parent);
        var second = new Group();
        page.Set(p => p.Loaded = second);
        _ = rig.RunUntilIdle();
        Assert.Same(second, page.LeafElement.Object.Parent);
        Assert.Equal(0, first.Children.Count);
        Assert.Null(first.Parent);
    }

    [Fact]
    public void DefaultCamera_UsesTheR3FDefaults()
    {
        using CanvasTestRig<SpikeScene> rig = Mount();
        var camera = Assert.IsType<PerspectiveCamera>(StateOf(rig.Page).Camera);
        Assert.Equal(75, camera.Fov);
        Assert.Equal(0.1f, camera.Near);
        Assert.Equal(1000, camera.Far);
        Assert.Equal(new Vector3(0, 0, 5), camera.Position);
        Assert.Equal(64f / 48f, camera.Aspect, 4);
    }

    [Fact]
    public void MakeDefaultCamera_SwitchesWithTheCanvasAspect_AndRestoresOnUnmount()
    {
        using CanvasTestRig<SpikeScene> rig = Mount();
        SpikeScene page = rig.Page;
        E.ThreeState state = StateOf(page);
        Camera original = state.Camera;
        page.Set(p => p.UseCamera = true);
        _ = rig.RunUntilIdle();
        PerspectiveCamera active = page.CameraElement!.Object;
        Assert.Same(active, state.Camera);
        Assert.Equal(40, active.Fov);
        Assert.Equal(64f / 48f, active.Aspect, 4);

        page.Set(p => p.UseCamera = false);
        _ = rig.RunUntilIdle();
        Assert.Same(original, state.Camera);
    }

    [Fact]
    public void OnCreated_RunsOnceAfterChildrenAttached_BeforeTheFirstFrame()
    {
        using CanvasTestRig<SpikeScene> rig = Mount();
        SpikeScene page = rig.Page;
        Assert.Equal(1, page.CreatedCount);
        Assert.Equal(2, page.ChildrenAtCreation);
        Assert.Equal(0, page.FramesAtCreation);
        page.Set(p => p.Hot = true);
        _ = rig.RunUntilIdle();
        Assert.Equal(1, page.CreatedCount);
    }

    [Fact]
    public void ChildGeometryAndMaterial_WinOverParameters_AndRestoreOnUnmount()
    {
        using CanvasTestRig<SpikeScene> rig = Mount(p => p.ShowShared = true);
        SpikeScene page = rig.Page;
        Mesh mesh = page.SharedElement!.Object;
        page.Set(p => p.SharedChild = true);
        _ = rig.RunUntilIdle();
        BufferGeometry child = mesh.Geometry;
        _ = Assert.IsType<SphereGeometry>(child);
        _ = Assert.IsType<MeshNormalMaterial>(mesh.Material);

        page.Set(p => p.SharedChild = false);
        _ = rig.RunUntilIdle();
        Assert.Same(page.SharedGeometry, mesh.Geometry);
        Assert.Same(page.SharedMaterial, mesh.Material);
        Assert.True(child.IsDisposed);
        Assert.False(page.SharedGeometry.IsDisposed);
    }

    [Fact]
    public void PrimitiveWithoutAnObject_KeepsItsChildrenUnmounted_UntilTheObjectArrives()
    {
        using CanvasTestRig<SpikeScene> rig = Mount(p =>
        {
            p.ShowPrimitive = true;
            p.Loading = true;
        });
        SpikeScene page = rig.Page;
        Scene scene = StateOf(page).Scene;
        foreach (Object3D child in scene.Children)
        {
            Assert.NotEqual("leaf", child.Name);
        }

        page.Set(p => p.Loading = false);
        _ = rig.RunUntilIdle();
        Assert.Same(page.Loaded, page.LeafElement!.Object.Parent);
        Assert.Same(scene, page.Loaded.Parent);
    }

    [Fact]
    public void PolyhedronArgs_CompareByContent()
    {
        PolyhedronGeometryParameters a = (new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, new[] { 0, 1, 2 }, 1f, 0);
        PolyhedronGeometryParameters b = (new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, new[] { 0, 1, 2 }, 1f, 0);
        PolyhedronGeometryParameters c = (new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 2 }, new[] { 0, 1, 2 }, 1f, 0);
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, c);
    }
}
