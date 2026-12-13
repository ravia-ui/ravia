using System.Runtime.CompilerServices;
using Ravia.Host;
using Ravia.Three.Interop;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Must-fail #8 (plan B7/B9/B10): deferred uploads before the first producer render, releases on <c>Dispose()</c>,
/// re-uploads on version/identity changes, out-of-range records counted in <c>Errors</c> (F1b-1), plus device resync
/// re-rendering the same pixels, reclaim of collected-undisposed resources, Demand re-render on resize, no producer
/// work without changes, and remount retry (F1b-2).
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

    /// <summary>A rig in Demand mode (no loop) that rendered the green quad once from outside a loop.</summary>
    private static (ThreeTestRig Rig, Scene Scene, PerspectiveCamera Camera) DemandRig()
    {
        (Scene scene, PerspectiveCamera camera, _) = GreenQuad();
        var rig = new ThreeTestRig(camera: camera);
        _ = rig.Harness.Controller.StepIfDirty();
        rig.Renderer.Render(scene, camera);
        for (int i = 0; i < 4 && rig.Harness.Controller.StepIfDirty().Kind != FrameStepKind.Idle; i++)
        {
        }

        Assert.Equal(Green, rig.Centre);
        return (rig, scene, camera);
    }

    [Fact]
    public void DeviceReset_BumpsTheEpoch_ResendsUploads_AndRerendersTheSamePixels()
    {
        (ThreeTestRig rig, _, _) = DemandRig();
        using (rig)
        {
            uint epoch = rig.Renderer.ResyncEpoch;
            long submits = rig.Renderer.SubmitCount;
            rig.Renderer.ResetGpuState();
            rig.Harness.Pixels.AsSpan().Clear();

            // A host redraw (no scene change, no Render call) must find the resync and re-render the last scene.
            rig.View.RequestFrame();
            for (int i = 0; i < 4 && rig.Harness.Controller.StepIfDirty().Kind != FrameStepKind.Idle; i++)
            {
            }

            Assert.NotEqual(epoch, rig.Renderer.ResyncEpoch);
            Assert.True(rig.Renderer.SubmitCount > submits);
            Assert.Equal(1, rig.Renderer.Info.Memory.Geometries);
            Assert.False(rig.Renderer.UploadsPending);
            Assert.Equal(Green, rig.Centre);
        }
    }

    [Fact]
    public void DeviceLost_ResetsNativeState_AndTheViewRecovers()
    {
        (ThreeTestRig rig, _, _) = DemandRig();
        using (rig)
        {
            uint epoch = rig.Renderer.ResyncEpoch;
            rig.Viewport.OnGpuDeviceLost();
            rig.View.RequestFrame();
            for (int i = 0; i < 6 && rig.Harness.Controller.StepIfDirty().Kind != FrameStepKind.Idle; i++)
            {
            }

            Assert.NotEqual(epoch, rig.Renderer.ResyncEpoch);
            Assert.Equal(Green, rig.Centre);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddAndForget(Scene scene, ThreeTestRig rig)
    {
        var mesh = new Mesh(new BoxGeometry(0.1f, 0.1f, 0.1f), new MeshNormalMaterial());
        mesh.Position.Set(0.8f, 0.8f, 0);
        scene.Add(mesh);
        rig.Frame();
        scene.Remove(mesh);
    }

    [Fact]
    public void CollectedWithoutDispose_IsReleasedWithin120Renders_AndTheSlotIdIsReused()
    {
        (Scene scene, PerspectiveCamera camera, _) = GreenQuad();
        using var rig = new ThreeTestRig();
        rig.RenderWarm(scene, camera);
        AddAndForget(scene, rig);
        Assert.Equal(2, rig.Renderer.Info.Memory.Geometries);
        Assert.Equal(2, rig.Renderer.Info.Memory.Materials);
        int live = rig.Renderer.Tracker.LiveSlots;

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        int renders = 0;
        while (renders < ResourceTracker.SweepFrames && rig.Renderer.Info.Memory.Geometries > 1)
        {
            rig.Frame();
            renders++;
        }

        // The submit after the one carrying the releases reports them applied natively.
        rig.Frame();
        Assert.True(renders <= ResourceTracker.SweepFrames, $"released after {renders} renders");
        Assert.Equal(1, rig.Renderer.Info.Memory.Geometries);
        Assert.Equal(1, rig.Renderer.Info.Memory.Materials);
        Assert.Equal(live - 2, rig.Renderer.Tracker.LiveSlots);
        Assert.Equal(1, rig.Renderer.Tracker.LiveGeometrySlots);
        Assert.Equal(Green, rig.Centre);

        // The recycled ids serve new meshes.
        AddAndForget(scene, rig);
        Assert.Equal(2, rig.Renderer.Info.Memory.Geometries);
    }

    [Fact]
    public void DemandResize_RerendersTheLastScene_NoBlankSlot()
    {
        (ThreeTestRig rig, _, PerspectiveCamera camera) = DemandRig();
        using (rig)
        {
            long submits = rig.Renderer.SubmitCount;
            long producers = rig.View.ProducerRenders;
            float aspect = camera.Aspect;

            // Same physical size, new logical size (32×32 at dpi 2): a resize with no Render call.
            _ = rig.Harness.Controller.HandleResize(ViewportMetrics.FromLogical(32, 32, 2));
            for (int i = 0; i < 4 && rig.Harness.Controller.StepIfDirty().Kind != FrameStepKind.Idle; i++)
            {
            }

            Assert.True(rig.Renderer.SubmitCount > submits, "resize re-renders the last scene");
            Assert.True(rig.View.ProducerRenders > producers);
            Assert.Equal(aspect, camera.Aspect);
            Assert.Equal(Green, rig.Centre);
        }
    }

    [Fact]
    public void DemandWithoutChanges_IssuesNoProducerRender_AndInvalidateRerenders()
    {
        (ThreeTestRig rig, _, _) = DemandRig();
        using (rig)
        {
            long submits = rig.Renderer.SubmitCount;
            long producers = rig.View.ProducerRenders;
            for (int i = 0; i < 3; i++)
            {
                // A host redraw with nothing changed (what a tick would do): no submit, no producer render.
                rig.Viewport.Tick(1f / 60);
                _ = rig.Harness.Controller.StepIfDirty();
            }

            Assert.Equal(submits, rig.Renderer.SubmitCount);
            Assert.Equal(producers, rig.View.ProducerRenders);
            Assert.False(rig.Viewport.WantsAnimationTick);

            rig.View.Invalidate();
            _ = rig.Harness.Controller.StepIfDirty();
            Assert.Equal(submits + 1, rig.Renderer.SubmitCount);
            Assert.Equal(producers + 1, rig.View.ProducerRenders);
            Assert.Equal(Green, rig.Centre);
        }
    }

    [Fact]
    public void Remount_RetriesTheAttach_UntilThePreviousViewDetaches()
    {
        (Scene scene, PerspectiveCamera camera, _) = GreenQuad();
        using var renderer = new WebGPURenderer();
        var first = new ThreeView { Renderer = renderer, Camera = camera };
        var oldHarness = new HeadlessHarness((RaviaComponent)first, 64, 64);
        _ = oldHarness.Controller.StepIfDirty();
        renderer.Render(scene, camera);
        _ = oldHarness.Controller.StepIfDirty();

        var second = new ThreeView { Renderer = renderer, Camera = camera };
        using var harness = new HeadlessHarness((RaviaComponent)second, 64, 64);
        for (int i = 0; i < 3; i++)
        {
            // The renderer is still held by the old slot: the new view retries on the next frames.
            Assert.NotEqual(FrameStepKind.Idle, harness.Controller.StepIfDirty().Kind);
            Assert.Equal([0, 0, 0, 0], harness.Pixel(32, 32));
        }

        oldHarness.Dispose();
        for (int i = 0; i < 6 && harness.Controller.StepIfDirty().Kind != FrameStepKind.Idle; i++)
        {
        }

        Assert.Equal(Green, harness.Pixel(32, 32));
    }

    [Fact]
    public void Remount_GivesUpAfterTenRetries()
    {
        (Scene scene, PerspectiveCamera camera, _) = GreenQuad();
        using var rig = new ThreeTestRig(camera: camera);
        rig.RenderWarm(scene, camera);
        var second = new ThreeView { Renderer = rig.Renderer };
        using var other = new HeadlessHarness((RaviaComponent)second, 32, 32);
        int steps = 0;
        while (steps < 20 && other.Controller.StepIfDirty().Kind != FrameStepKind.Idle)
        {
            steps++;
        }

        Assert.Equal(ThreeView.MaxAttachRetries + 1, steps);
    }

    [Fact]
    public void ReleasingAnAlreadyReleasedSlot_DoesNotQueueTheIdTwice()
    {
        (Scene scene, PerspectiveCamera camera, Mesh mesh) = GreenQuad();
        using var rig = new ThreeTestRig();
        rig.RenderWarm(scene, camera);
        ResourceTracker tracker = rig.Renderer.Tracker;
        GeometrySlot slot = tracker.GetGeometrySlot(mesh.Geometry);

        // The sweep (or Dispose) released the slot; a late finalizer-driven Dispose releases it again.
        tracker.EnqueueRelease(ThreeAbi.ReleaseGeometry, slot);
        tracker.EnqueueRelease(ThreeAbi.ReleaseGeometry, slot);
        scene.Remove(mesh);
        rig.Frame();
        Assert.Equal(1, rig.Renderer.Writer.ReleaseCount);

        // The id is recycled once: two new geometries get two distinct slots.
        var a = new Mesh(new PlaneGeometry(1, 1), mesh.Material);
        var b = new Mesh(new PlaneGeometry(1, 1), mesh.Material);
        scene.Add(a);
        scene.Add(b);
        rig.Frame();
        Assert.NotEqual(tracker.GetGeometrySlot(a.Geometry).Id, tracker.GetGeometrySlot(b.Geometry).Id);
        Assert.Equal(2, rig.Renderer.Info.Memory.Geometries);
    }

    [Fact]
    public void ThrowingRerender_WithPendingUploads_DoesNotRedrawForever()
    {
        (ThreeTestRig rig, Scene scene, PerspectiveCamera camera) = DemandRig();
        using (rig)
        {
            // Deferred uploads (no cached device after the reset) leave UploadsPending set...
            rig.Renderer.ResetGpuState();
            rig.Renderer.Render(scene, camera);
            Assert.True(rig.Renderer.UploadsPending);

            // ...and every re-render of the last scene throws.
            rig.Renderer.TestBeforeSubmit = static _ => throw new InvalidOperationException("boom");
            int steps = 0;
            while (steps < 10 && rig.Harness.Controller.StepIfDirty().Kind != FrameStepKind.Idle)
            {
                steps++;
            }

            Assert.True(steps < 10, $"still redrawing after {steps} frames");
            Assert.True(steps >= ThreeView.MaxRerenderRetries, $"gave up after {steps} frames, before the bounded retries");

            // An external change grants a fresh, still bounded, set of retries.
            rig.View.Invalidate();
            int again = 0;
            while (again < 10 && rig.Harness.Controller.StepIfDirty().Kind != FrameStepKind.Idle)
            {
                again++;
            }

            Assert.InRange(again, ThreeView.MaxRerenderRetries, 9);
            rig.Renderer.TestBeforeSubmit = null;
        }
    }
}
