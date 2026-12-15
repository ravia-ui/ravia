using Xunit;

namespace Ravia.Three.Tests.Rendering;

public sealed class ZeroGcEnvironmentTests
{
    [Fact]
    public void RotatingLightingAndSkyReuseOneBakeWithoutAllocations()
    {
        using var rig = new ThreeTestRig();
        var input = EnvironmentFlowTests.Panorama();
        var scene = new Scene { Background = input, Environment = input, BackgroundBlurriness = .4f };
        var camera = new PerspectiveCamera();
        camera.Position.Z = 3;
        var mesh = new Mesh(new BoxGeometry(), new MeshStandardMaterial());
        scene.Add(mesh);
        rig.RenderWarm(scene, camera);
        for (int i = 0; i < 32; i++) rig.Renderer.Render(scene, camera);
        long bytes = rig.Renderer.Info.Memory.TextureBytes;
        long attempts = rig.Renderer.Tracker.BakeAttempts;
        Assert.Equal(1, attempts);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            scene.BackgroundRotation.X = i * .02f;
            scene.EnvironmentRotation.Y = i * .01f;
            rig.Renderer.Render(scene, camera);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(attempts, rig.Renderer.Tracker.BakeAttempts);
        Assert.Equal(64 * 32 * 4 + 336 * 64 * 8, bytes);
        Assert.Equal(bytes, rig.Renderer.Info.Memory.TextureBytes);
        input.Dispose();
        Assert.Equal(0, rig.Renderer.Info.Render.Errors);
    }
}
