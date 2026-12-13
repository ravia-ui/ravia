using Ravia.Three.Interop;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Must-fail #8, F1b-1 core (plan B7): deferred uploads before the first producer render, releases on
/// <c>Dispose()</c>, re-uploads on version/identity changes, and out-of-range records counted in <c>Errors</c>.
/// </summary>
public sealed class ResourceLifetimeTests
{
    private static readonly byte[] Green = [0, 255, 0, 255];

    private static (Scene Scene, PerspectiveCamera Camera, Mesh Mesh) GreenQuad()
    {
        var scene = new Scene();
        var mesh = new Mesh(new PlaneGeometry(2, 2), new MeshBasicMaterial { Color = new Color(0x00ff00) });
        scene.Add(mesh);
        var camera = new PerspectiveCamera(90, 1, 0.1f, 10);
        camera.Position.Z = 1;
        return (scene, camera, mesh);
    }

    [Fact]
    public void SubmitBeforeAttach_DefersUploads_ThenTheNextFrameDraws()
    {
        (Scene scene, PerspectiveCamera camera, _) = GreenQuad();
        using var rig = new ThreeTestRig();

        // No producer rendered yet: no device is cached, so the uploads stay dirty.
        rig.Renderer.Render(scene, camera);
        Assert.Equal(0, rig.Renderer.Info.Memory.Geometries);
        Assert.Equal(1, rig.Renderer.Info.Memory.Materials);
        Assert.Equal(0, rig.Renderer.Info.Render.DrawCalls);

        _ = rig.Harness.Controller.StepIfDirty();
        rig.Renderer.Render(scene, camera);
        Assert.Equal(1, rig.Renderer.Info.Memory.Geometries);
        _ = rig.Harness.Controller.StepIfDirty();
        Assert.Equal(Green, rig.Centre);
    }

    [Fact]
    public void Dispose_ReleasesGeometryAndMaterial_AndReuseReuploads()
    {
        (Scene scene, PerspectiveCamera camera, Mesh mesh) = GreenQuad();
        var second = new Mesh(new BoxGeometry(0.1f, 0.1f, 0.1f), new MeshNormalMaterial());
        second.Position.Set(0.8f, 0.8f, 0);
        scene.Add(second);
        using var rig = new ThreeTestRig();
        rig.RenderWarm(scene, camera);
        Assert.Equal(2, rig.Renderer.Info.Memory.Geometries);
        Assert.Equal(2, rig.Renderer.Info.Memory.Materials);
        Assert.Equal(2, rig.Renderer.Tracker.LiveGeometrySlots);

        scene.Remove(second);
        second.Geometry.Dispose();
        second.Material.Dispose();
        Assert.True(second.Geometry.IsDisposed);
        Assert.Null(second.Geometry.RendererSlots);
        Assert.Equal(1, rig.Renderer.Tracker.LiveGeometrySlots);
        rig.Frame();
        Assert.Equal(1, rig.Renderer.Info.Memory.Geometries);
        Assert.Equal(1, rig.Renderer.Info.Memory.Materials);

        // A disposed geometry rendered again is uploaded again (three.js semantics), reusing the freed slot id.
        mesh.Geometry.Dispose();
        rig.Frame();
        Assert.Equal(1, rig.Renderer.Info.Memory.Geometries);
        Assert.Equal(Green, rig.Centre);
    }

    [Fact]
    public void AttributeVersion_AndIdentityChanges_Reupload()
    {
        (Scene scene, PerspectiveCamera camera, Mesh mesh) = GreenQuad();
        using var rig = new ThreeTestRig();
        rig.RenderWarm(scene, camera);
        Assert.Equal(Green, rig.Centre);

        // Shrink the quad to a corner through the existing attribute (version bump).
        var position = (Float32BufferAttribute)mesh.Geometry.GetAttribute("position")!;
        for (int i = 0; i < position.Count; i++)
        {
            position.SetXY(i, (position.GetX(i) * 0.1f) + 0.5f, (position.GetY(i) * 0.1f) + 0.5f);
        }

        position.NeedsUpdate = true;
        mesh.Geometry.ComputeBoundingSphere();
        rig.Frame();
        Assert.Equal([0, 0, 0, 0], rig.Centre);

        // Replace the attribute (new identity, version 0): back to full size.
        mesh.Geometry.SetAttribute("position", new PlaneGeometry(2, 2).GetAttribute("position")!);
        mesh.Geometry.ComputeBoundingSphere();
        rig.Frame();
        Assert.Equal(Green, rig.Centre);

        // Delete the index: the slot is released and re-sent non-indexed (no index → 4 vertices → 1 triangle).
        mesh.Geometry.SetIndex((BufferAttribute?)null);
        rig.Frame();
        Assert.Equal(1, rig.Renderer.Info.Render.Triangles);
        Assert.Equal(1, rig.Renderer.Info.Memory.Geometries);
    }

    [Fact]
    public void MaterialColourAndOpacity_ResendTheRecord_WithoutVersionBump()
    {
        (Scene scene, PerspectiveCamera camera, Mesh mesh) = GreenQuad();
        using var rig = new ThreeTestRig();
        rig.RenderWarm(scene, camera);
        var material = (MeshBasicMaterial)mesh.Material;
        int version = material.Version;
        material.Color.SetHex(0xff0000);
        rig.Frame();
        Assert.Equal(version, material.Version);
        Assert.Equal([255, 0, 0, 255], rig.Centre);
        Assert.Equal(1, rig.Renderer.Writer.MaterialCount);
        rig.Frame();
        Assert.Equal(0, rig.Renderer.Writer.MaterialCount);
    }

    [Fact]
    public void InterleavedAndIntegerAttributes_AreConverted()
    {
        var interleaved = new InterleavedBuffer(
            [-1, -1, 0, 1, 0, 0, 1, -1, 0, 1, 0, 0, 1, 1, 0, 1, 0, 0, -1, 1, 0, 1, 0, 0],
            6);
        var geometry = new BufferGeometry();
        geometry.SetAttribute("position", new InterleavedBufferAttribute(interleaved, 3, 0));
        geometry.SetAttribute("color", new InterleavedBufferAttribute(interleaved, 3, 3));
        geometry.SetIndex(new Uint32BufferAttribute([0u, 1, 2, 0, 2, 3], 1));
        var scene = new Scene();
        scene.Add(new Mesh(geometry, new MeshBasicMaterial { VertexColors = true }));
        var camera = new PerspectiveCamera(90, 1, 0.1f, 10);
        camera.Position.Z = 1;
        using var rig = new ThreeTestRig();
        rig.RenderWarm(scene, camera);
        Assert.Equal([255, 0, 0, 255], rig.Centre);
        Assert.Equal(2, rig.Renderer.Info.Render.Triangles);
    }

    [Fact]
    public unsafe void OutOfRangeSlots_AreSkipped_AndCountedInErrors()
    {
        (Scene scene, PerspectiveCamera camera, _) = GreenQuad();
        using var rig = new ThreeTestRig();
        rig.RenderWarm(scene, camera);
        Assert.Equal(0, rig.Renderer.Info.Render.Errors);
        rig.Renderer.TestBeforeSubmit = static writer =>
        {
            RaviaThreeDrawItem* item = writer.AddItem();
            item->World[0] = 1;
            item->World[5] = 1;
            item->World[10] = 1;
            item->World[15] = 1;
            item->Geometry = 1u << 21;
            item->Material = 1;
            item->DrawCount = ThreeAbi.DrawCountAll;
            writer.AddRelease(ThreeAbi.ReleaseGeometry, 1u << 22);
        };
        rig.Frame();
        Assert.Equal(2, rig.Renderer.Info.Render.Errors);
        Assert.Equal(Green, rig.Centre);
    }
}
