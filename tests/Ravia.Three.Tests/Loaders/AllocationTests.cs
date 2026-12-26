using Ravia.Host;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

public sealed class AllocationTests
{
    [MacOsGoldenFact]
    public void ImportedPopulationRendersWithPointerInputThenDrainsToIdle()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "scene.glb");
        var camera = new PerspectiveCamera(60, 1, 0.1f, 200);
        camera.Position.Z = 60;
        using var rig = new ThreeTestRig(camera: camera);
        var scene = new Scene();
        try
        {
            for (int i = 0; i < 500; i++)
            {
                var copy = asset.Scene.Clone();
                scene.Add(copy);
                copy.Position.Set((i % 25 - 12) * 2.2f, (i / 25 - 10) * 2.2f, 0);
            }

            asset.Dispose();
            rig.RenderWarm(scene, camera);
            for (int i = 0; i < 30; i++) Step(i);
            long prior = rig.Renderer.Info.Frame;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 120; i++) Step(i);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, allocated);
            Assert.Equal(prior + 120, rig.Renderer.Info.Frame);
            Assert.Equal(1000, rig.Renderer.Info.Render.DrawCalls + rig.Renderer.Info.Render.Culled);
            Assert.Equal(0, rig.Renderer.Info.Render.Errors);
            Assert.Equal(2, rig.Renderer.Info.Memory.Geometries);
            rig.Renderer.SetAnimationLoop(null);
            rig.Renderer.Render(scene, camera);
            for (int i = 0; i < 4; i++) _ = rig.Harness.Controller.StepIfDirty();
            Assert.Equal(FrameStepKind.Idle, rig.Harness.Controller.StepIfDirty().Kind);
            GltfScene.DisposeRoots(scene);
            Assert.Equal(0, scene.Children.Count);
            Assert.NotEqual(FrameStepKind.Idle, rig.Harness.Controller.StepIfDirty().Kind);
            for (int i = 0; i < 4; i++) _ = rig.Harness.Controller.StepIfDirty();
            Assert.Equal(0, rig.Renderer.Info.Memory.Geometries);
            Assert.Equal(0, rig.Renderer.Info.Memory.Materials);
            for (int i = 0; i < 4; i++) _ = rig.Harness.Controller.StepIfDirty();
            Assert.Equal(FrameStepKind.Idle, rig.Harness.Controller.StepIfDirty().Kind);
        }
        finally
        {
            GltfScene.DisposeRoots(scene);
        }

        void Step(int i)
        {
            _ = rig.Harness.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, i % 64, 32));
            scene.Rotation.Z = i * 0.001f;
            rig.Frame();
        }
    }

    [MacOsGoldenFact]
    public void AShownModelCostsNothingPerFrameAndNothingPerRender()
    {
        using var files = new GltfFiles();
        var page = new GltfPage { Src = GltfFiles.Scene, Open = files.Open, Cast = true, Loop = FrameLoop.Always };
        using var rig = new GltfRig<GltfPage>(page);
        rig.Until(() => page.Model!.Asset is not null);
        for (int i = 0; i < 60; i++) _ = rig.Canvas.Frame();
        long frames = page.Canvas!.State!.FrameCount;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 300; i++) _ = rig.Canvas.Frame();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(frames + 300, page.Canvas.State.FrameCount);

        // The page renders again with the same parameters.
        for (int i = 0; i < 20; i++) Render();
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) Render();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(1, files.Opens);
        rig.AssertClean();

        void Render()
        {
            page.Refresh();
            _ = rig.Canvas.Frame();
        }
    }

    [Fact]
    public void RepeatedRecoveryRequestsReuseRendererWaiters()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "bindings.glb");
        var renderers = Enumerable.Range(0, 7).Select(_ => new WebGPURenderer()).ToArray();
        try
        {
            var source = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map!.Source;
            for (int pass = 0; pass < 64; pass++)
            {
                renderers[0].Dispose();
                renderers[0] = new WebGPURenderer();
                DecodeScheduler.FreeDecoded(source, true);
                long start = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 16; i++)
                    foreach (var renderer in renderers) DecodeScheduler.Request(source, renderer);
                long delta = GC.GetAllocatedBytesForCurrentThread() - start;
                loop.Wait(() => source.LoadState == TextureLoadState.Ready);
                if (pass > 0) Assert.Equal(0, delta);
            }
        }
        finally
        {
            foreach (var renderer in renderers) renderer.Dispose();
        }
    }

    [Fact]
    public void WarmedImportedHierarchyAndFaceLookupAllocateNothing()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "scene.glb");
        var parent = new Group();
        try
        {
            for (int i = 0; i < 500; i++) parent.Add(asset.Scene.Clone());
            var mesh = Assert.IsType<GltfMesh>(parent.Children[0].Children[0].Children[0]);
            parent.UpdateMatrixWorld(true);
            Assert.True(mesh.TryGetSourceFace(3, out _));
            int sum = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 120; i++)
            {
                parent.UpdateMatrixWorld(true);
                if (mesh.TryGetSourceFace(3, out var face)) sum += face.C;
            }

            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(360, sum);
            Assert.Equal(0, delta);
        }
        finally
        {
            GltfScene.DisposeRoots(parent);
        }
    }
}
