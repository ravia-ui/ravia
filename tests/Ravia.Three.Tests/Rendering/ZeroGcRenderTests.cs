using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Must-fail #7 (plan F1b B15): a 1,000-mesh scene animated by <see cref="WebGPURenderer.SetAnimationLoop{TState}"/>
/// (mutate rotations + <see cref="WebGPURenderer.Render"/>) plus the producer render through the headless harness
/// allocates 0 managed bytes per frame on a fixed scene after warm-up.
/// </summary>
public sealed class ZeroGcRenderTests
{
    private const int Meshes = 1000;
    private const int Frames = 250;

    [Fact]
    public void ThousandMeshes_LoopRenderAndProducerFrames_AllocateNothing()
    {
        var camera = new PerspectiveCamera(60, 1, 0.1f, 500);
        camera.Position.Set(0, 0, 60);
        using var rig = new ThreeTestRig(64, 64, parameters: new WebGPURendererParameters { Antialias = true }, camera: camera);
        var state = new LoopState(rig.Renderer, camera);
        var geometry = new BoxGeometry(1, 1, 1);
        var material = new MeshNormalMaterial();
        for (int i = 0; i < Meshes; i++)
        {
            var mesh = new Mesh(geometry, material);
            mesh.Position.Set(((i % 40) - 20) * 2f, ((i / 40) - 12) * 2f, -(i % 7));
            state.Scene.Add(mesh);
            state.Meshes[i] = mesh;
        }

        rig.Renderer.SetAnimationLoop(state, static (s, _) =>
        {
            Mesh[] meshes = s.Meshes;
            for (int i = 0; i < meshes.Length; i++)
            {
                meshes[i].Rotation.X += 0.01f;
                meshes[i].Rotation.Y += 0.02f;
            }

            s.Renderer.Render(s.Scene, s.Camera);
        });
        _ = rig.Harness.Controller.StepIfDirty();
        for (int i = 0; i < 30; i++)
        {
            rig.Frame();
        }

        long frameBefore = rig.Renderer.Info.Frame;
        nuint writerCapacity = rig.Renderer.Writer.CapacityBytes;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < Frames; i++)
        {
            rig.Frame();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(frameBefore + Frames, rig.Renderer.Info.Frame);
        Assert.Equal(writerCapacity, rig.Renderer.Writer.CapacityBytes);
        Assert.True(rig.Renderer.Info.Render.DrawCalls > 0);
        Assert.Equal(Meshes, rig.Renderer.Info.Render.DrawCalls + rig.Renderer.Info.Render.Culled);
    }

    private sealed class LoopState(WebGPURenderer renderer, Camera camera)
    {
        public WebGPURenderer Renderer { get; } = renderer;

        public Camera Camera { get; } = camera;

        public Scene Scene { get; } = new();

        public Mesh[] Meshes { get; } = new Mesh[ZeroGcRenderTests.Meshes];
    }
}
