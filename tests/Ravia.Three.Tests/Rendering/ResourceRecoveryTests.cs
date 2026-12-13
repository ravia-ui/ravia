using System.Runtime.CompilerServices;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Review findings on plan B7: a failed native submit must not lose material records, releases or attribute-removal
/// releases, and a disposed renderer must unlink its slots from shared geometry/material chains.
/// </summary>
public sealed class ResourceRecoveryTests
{
    private static readonly byte[] Green = [0, 255, 0, 255];
    private static readonly byte[] Red = [255, 0, 0, 255];

    private static (Scene Scene, PerspectiveCamera Camera, Mesh Mesh) GreenQuad()
    {
        var scene = new Scene();
        var mesh = new Mesh(new PlaneGeometry(2, 2), new MeshBasicMaterial { Color = new Color(0x00ff00) });
        scene.Add(mesh);
        var camera = new PerspectiveCamera(90, 1, 0.1f, 10);
        camera.Position.Z = 1;
        return (scene, camera, mesh);
    }

    /// <summary>Runs one frame whose native submit fails (non-finite exposure is rejected by the ABI validation).</summary>
    private static void FailedFrame(ThreeTestRig rig)
    {
        long submits = rig.Renderer.SubmitCount;
        rig.Renderer.ToneMappingExposure = float.NaN;
        rig.Frame();
        rig.Renderer.ToneMappingExposure = 1;
        Assert.Equal(submits, rig.Renderer.SubmitCount);
        Assert.True(rig.Renderer.Info.Render.Errors > 0);
    }

    [Fact]
    public void FailedSubmit_KeepsAMaterialChange_ForTheNextGoodFrame()
    {
        (Scene scene, PerspectiveCamera camera, Mesh mesh) = GreenQuad();
        using var rig = new ThreeTestRig();
        rig.RenderWarm(scene, camera);
        Assert.Equal(Green, rig.Centre);

        ((MeshBasicMaterial)mesh.Material).Color.SetHex(0xff0000);
        FailedFrame(rig);
        rig.Frame();
        Assert.Equal(Red, rig.Centre);
    }

    [Fact]
    public void FailedSubmit_KeepsADisposeRelease_SoANewGeometryDoesNotInheritTheOldIndex()
    {
        (Scene scene, PerspectiveCamera camera, Mesh mesh) = GreenQuad();
        using var rig = new ThreeTestRig();
        rig.RenderWarm(scene, camera);
        Assert.Equal(2, rig.Renderer.Info.Render.Triangles);

        scene.Remove(mesh);
        mesh.Geometry.Dispose();
        FailedFrame(rig);

        // A new non-indexed triangle created after the failed frame must not land on the native slot that still
        // holds the old six-entry index.
        var triangle = new BufferGeometry();
        triangle.SetAttribute("position", new Float32BufferAttribute([-2f, -2f, 0, 2, -2, 0, 0, 2, 0], 3));
        scene.Add(new Mesh(triangle, mesh.Material));
        rig.Frame();
        Assert.Equal(1, rig.Renderer.Info.Render.Triangles);
        Assert.Equal(1, rig.Renderer.Info.Memory.Geometries);
        Assert.Equal(Green, rig.Centre);
    }

    [Fact]
    public void FailedSubmit_KeepsAnAttributeRemovalRelease()
    {
        (Scene scene, PerspectiveCamera camera, Mesh mesh) = GreenQuad();
        using var rig = new ThreeTestRig();
        rig.RenderWarm(scene, camera);
        Assert.Equal(2, rig.Renderer.Info.Render.Triangles);

        mesh.Geometry.SetIndex((BufferAttribute?)null);
        FailedFrame(rig);
        rig.Frame();

        // Non-indexed 4 vertices → 1 triangle; a lost release would keep drawing the old index (2 triangles).
        Assert.Equal(1, rig.Renderer.Info.Render.Triangles);
        Assert.Equal(1, rig.Renderer.Info.Memory.Geometries);
        rig.Frame();
        Assert.Equal(1, rig.Renderer.Info.Render.Triangles);
        Assert.Equal(0, rig.Renderer.Writer.ReleaseCount);
    }

    [Fact]
    public void DisposedRenderers_UnlinkFromSharedChains_AndAreCollectable()
    {
        (Scene scene, PerspectiveCamera camera, Mesh mesh) = GreenQuad();
        using var keeper = new WebGPURenderer();
        keeper.Render(scene, camera);
        Assert.Equal(1, ChainLength(mesh.Geometry.RendererSlots));

        for (int i = 0; i < 8; i++)
        {
            var renderer = new WebGPURenderer();
            renderer.Render(scene, camera);
            Assert.Equal(2, ChainLength(mesh.Geometry.RendererSlots));
            Assert.Equal(2, ChainLength(mesh.Material.RendererSlots));
            renderer.Dispose();
            Assert.Equal(0, renderer.Tracker.LiveSlots);
            Assert.Equal(1, ChainLength(mesh.Geometry.RendererSlots));
            Assert.Equal(1, ChainLength(mesh.Material.RendererSlots));
            Assert.Same(keeper.Tracker, mesh.Geometry.RendererSlots!.Owner);
        }

        WeakReference tracker = RenderAndDispose(scene, camera);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(tracker.IsAlive);

        // The surviving renderer still renders and releases normally.
        keeper.Render(scene, camera);
        mesh.Geometry.Dispose();
        Assert.Null(mesh.Geometry.RendererSlots);
    }

    [Fact]
    public void FailedSubmit_ResendsAnAbandonedMaterial_EvenWhenItReverts()
    {
        // A → B (failed submit the native side may have partly applied) → A must re-send A.
        (Scene scene, PerspectiveCamera camera, Mesh mesh) = GreenQuad();
        using var rig = new ThreeTestRig();
        rig.RenderWarm(scene, camera);
        var material = (MeshBasicMaterial)mesh.Material;
        material.Color.SetHex(0xff0000);
        FailedFrame(rig);
        material.Color.SetHex(0x00ff00);
        rig.Frame();
        Assert.Equal(1, rig.Renderer.Writer.MaterialCount);
        Assert.Equal(Green, rig.Centre);
        rig.Frame();
        Assert.Equal(0, rig.Renderer.Writer.MaterialCount);
    }

    [Fact]
    public void DroppedUndisposedGeometryAndMaterial_AreCollectable_WhileTheRendererLives()
    {
        (Scene scene, PerspectiveCamera camera, _) = GreenQuad();
        using var rig = new ThreeTestRig();
        rig.RenderWarm(scene, camera);
        (WeakReference geometry, WeakReference material) = AddRenderAndDrop(rig, scene);
        rig.Frame();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(geometry.IsAlive);
        Assert.False(material.IsAlive);

        // The renderer keeps working, and its Dispose() tolerates slots whose objects were collected.
        rig.Frame();
        Assert.Equal(Green, rig.Centre);
        rig.Renderer.Dispose();
        Assert.Equal(0, rig.Renderer.Tracker.LiveSlots);
    }

    [Fact]
    public void DisposingMiddleAndTailRenderers_UnlinksOnlyTheirSlots()
    {
        (Scene scene, PerspectiveCamera camera, Mesh mesh) = GreenQuad();
        using var first = new WebGPURenderer();
        using var middle = new WebGPURenderer();
        using var last = new WebGPURenderer();
        first.Render(scene, camera);
        middle.Render(scene, camera);
        last.Render(scene, camera);

        // Chains are newest-first: last → middle → first.
        Assert.Equal(3, ChainLength(mesh.Geometry.RendererSlots));
        RendererSlot middleSlot = mesh.Geometry.RendererSlots!.Next!;
        middle.Dispose();

        // The unlinked node keeps its `Next`, so a concurrent ReleaseChain walk standing on it still reaches `first`.
        Assert.Same(first.Tracker, middleSlot.Next!.Owner);
        Assert.Same(last.Tracker, mesh.Geometry.RendererSlots!.Owner);
        Assert.Same(first.Tracker, mesh.Geometry.RendererSlots.Next!.Owner);
        Assert.Null(mesh.Geometry.RendererSlots.Next.Next);
        Assert.Equal(2, ChainLength(mesh.Material.RendererSlots));

        first.Dispose();
        Assert.Same(last.Tracker, mesh.Geometry.RendererSlots!.Owner);
        Assert.Null(mesh.Geometry.RendererSlots.Next);
        Assert.Same(last.Tracker, mesh.Material.RendererSlots!.Owner);
        Assert.Null(mesh.Material.RendererSlots.Next);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Geometry, WeakReference Material) AddRenderAndDrop(ThreeTestRig rig, Scene scene)
    {
        var mesh = new Mesh(new BoxGeometry(0.1f, 0.1f, 0.1f), new MeshNormalMaterial());
        mesh.Position.Set(0.5f, 0.5f, 0);
        scene.Add(mesh);
        rig.Frame();
        Assert.Equal(2, rig.Renderer.Info.Memory.Geometries);
        scene.Remove(mesh);
        return (new WeakReference(mesh.Geometry), new WeakReference(mesh.Material));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RenderAndDispose(Scene scene, Camera camera)
    {
        var renderer = new WebGPURenderer();
        renderer.Render(scene, camera);
        var weak = new WeakReference(renderer.Tracker);
        renderer.Dispose();
        return weak;
    }

    private static int ChainLength(RendererSlot? head)
    {
        int n = 0;
        for (RendererSlot? s = head; s is not null; s = s.Next)
        {
            n++;
        }

        return n;
    }
}
