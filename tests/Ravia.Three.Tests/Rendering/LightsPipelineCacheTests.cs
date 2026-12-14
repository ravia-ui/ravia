using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Must-fail #6 (plan m10b, C# half): the 1 → 8 → 0 → 3 light sequence with fog and tone-mapping changes renders the
/// same pixels in one long-lived renderer as in a fresh renderer per step (the native half checks the pipeline cache).
/// </summary>
public sealed class LightsPipelineCacheTests
{
    private static readonly int[] LightCounts = [1, 8, 0, 3];

    private static (Scene Scene, PerspectiveCamera Camera) Build(int step)
    {
        var camera = new PerspectiveCamera(50, 1, 0.1f, 100);
        camera.Position.Set(0, 0, 4);
        var scene = new Scene();
        var sphere = new Mesh(new SphereGeometry(1, 24, 12), new MeshStandardMaterial { Color = 0xffaa33, Roughness = 0.4f });
        sphere.Position.X = -0.8f;
        var box = new Mesh(new BoxGeometry(1, 1, 1), new MeshPhongMaterial { Color = 0x3366ff });
        box.Position.X = 1;
        scene.Add(sphere);
        scene.Add(box);
        for (int i = 0; i < LightCounts[step]; i++)
        {
            Light light = (i % 4) switch
            {
                0 => new DirectionalLight(0xffffff, 1.5f),
                1 => new PointLight(0xff8888, 8),
                2 => new SpotLight(0x88ff88, 12, 0, 0.6f, 0.3f),
                _ => new HemisphereLight(0x8888ff, 0x222222, 1),
            };
            light.Position.Set(i - 2, 2, 3);
            scene.Add(light);
        }

        scene.Fog = step % 2 == 0 ? new Fog(0x000000, 2, 8) : null;
        return (scene, camera);
    }

    private static ToneMapping ToneMappingOf(int step) => step switch
    {
        0 => ToneMapping.None,
        1 => ToneMapping.ACESFilmic,
        2 => ToneMapping.AgX,
        _ => ToneMapping.Neutral,
    };

    [Fact]
    public void LightSequence_RendersLikeFreshRenderers()
    {
        var reference = new byte[LightCounts.Length][];
        for (int step = 0; step < LightCounts.Length; step++)
        {
            (Scene scene, PerspectiveCamera camera) = Build(step);
            using var fresh = new ThreeTestRig(24, 24, camera: camera);
            fresh.Renderer.ToneMapping = ToneMappingOf(step);
            fresh.RenderWarm(scene, camera);
            reference[step] = (byte[])fresh.Harness.Pixels.Clone();
        }

        Assert.NotEqual(reference[0], reference[1]);
        Assert.NotEqual(reference[1], reference[2]);
        using var rig = new ThreeTestRig(24, 24);
        for (int round = 0; round < 2; round++)
        {
            for (int step = 0; step < LightCounts.Length; step++)
            {
                (Scene scene, PerspectiveCamera camera) = Build(step);
                rig.View.Camera = camera;
                rig.Renderer.ToneMapping = ToneMappingOf(step);
                rig.RenderWarm(scene, camera);
                Assert.Equal(0, rig.Renderer.Info.Render.Errors);
                Assert.Equal(reference[step], rig.Harness.Pixels);
            }
        }
    }
}
