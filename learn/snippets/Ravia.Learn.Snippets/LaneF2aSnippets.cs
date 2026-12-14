using Ravia.Three;

namespace Ravia.Learn.Snippets;

public static class LaneF2aSnippets
{
    public static WebGPURenderer ImperativeLights()
    {
        #region ImperativeLights
        var scene = new Scene { Fog = new Fog(0x202020, 10, 40) };
        var camera = new PerspectiveCamera(50, 1, 0.1f, 100);
        camera.Position.Set(0, 2, 8);

        scene.Add(new AmbientLight(0xffffff, 0.3f));
        scene.Add(new HemisphereLight(0x87ceeb, 0x404020, 0.6f));
        var sun = new DirectionalLight(0xffffff, 2);
        sun.Position.Set(5, 10, 7);                    // shines towards sun.Target (the origin)
        scene.Add(sun);
        var lamp = new PointLight(0xff8040, 40, distance: 0, decay: 2);
        lamp.Position.Set(-2, 1, 2);
        scene.Add(lamp);

        var ball = new Mesh(new SphereGeometry(1, 64, 32),
            new MeshStandardMaterial { Color = 0x2194ce, Roughness = 0.35f, Metalness = 0.6f });
        scene.Add(ball);

        var renderer = new WebGPURenderer(new() { Antialias = true })
        {
            ToneMapping = ToneMapping.ACESFilmic,
            ToneMappingExposure = 1.2f,
        };
        renderer.SetAnimationLoop(lamp, static (light, timeMs) =>
            light.Position.X = MathF.Sin((float)timeMs / 1000) * 3);   // 0 B per frame
        #endregion
        _ = camera;
        return renderer;
    }

    public static void MovingTarget(SpotLight spot, Mesh ball)
    {
        #region MovingTarget
        // A light's Target only needs an up-to-date MatrixWorld. Add it to the scene, or update it yourself:
        spot.Target.Position.Copy(ball.Position);
        spot.Target.UpdateMatrixWorld();
        #endregion
    }

    public static MeshPhysicalMaterial Physical()
    {
        #region Physical
        var paint = new MeshPhysicalMaterial
        {
            Color = 0x8b0000,
            Roughness = 0.5f,
            Metalness = 0.9f,
            Clearcoat = 1,              // a glossy lacquer layer on top
            ClearcoatRoughness = 0.05f,
        };
        #endregion
        return paint;
    }
}
