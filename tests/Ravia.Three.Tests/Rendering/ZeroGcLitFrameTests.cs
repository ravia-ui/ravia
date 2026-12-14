using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Must-fail #7 (plan m10b): 100 lit meshes of all six kinds, 8 moving lights, fog and per-frame
/// <c>Color</c>/<c>Roughness</c> changes on 10 materials allocate 0 managed bytes per frame; the draw-list buffers
/// stop growing after warm-up.
/// </summary>
public sealed class ZeroGcLitFrameTests
{
    private const int Meshes = 100;
    private const int Frames = 120;

    [Fact]
    public void LitScene_WithMovingLightsAndParameterChanges_AllocatesNothing()
    {
        var camera = new PerspectiveCamera(60, 1, 0.1f, 200);
        camera.Position.Set(0, 0, 30);
        using var rig = new ThreeTestRig(64, 64, parameters: new WebGPURendererParameters { Antialias = true }, camera: camera);
        var state = new LoopState(rig.Renderer, camera);
        state.Scene.Fog = new FogExp2(0x101020, 0.01f);
        var geometry = new SphereGeometry(0.8f, 16, 8);
        for (int i = 0; i < Meshes; i++)
        {
            Material material = (i % 6) switch
            {
                0 => new MeshLambertMaterial(),
                1 => new MeshPhongMaterial(),
                2 => new MeshStandardMaterial(),
                3 => new MeshPhysicalMaterial { Clearcoat = 1, Sheen = 0.5f },
                4 => new MeshToonMaterial(),
                _ => new MeshMatcapMaterial(),
            };
            if (i < 10)
            {
                state.Animated[i] = new MeshStandardMaterial();
                material = state.Animated[i];
            }

            var mesh = new Mesh(geometry, material);
            mesh.Position.Set(((i % 10) - 5) * 2.5f, ((i / 10) - 5) * 2.5f, 0);
            state.Scene.Add(mesh);
        }

        state.Scene.Add(new AmbientLight(0xffffff, 0.2f));
        for (int i = 0; i < state.Lights.Length; i++)
        {
            Light light = (i % 4) switch
            {
                0 => new DirectionalLight(0xffffff, 1),
                1 => new PointLight(0xffaa88, 20),
                2 => new SpotLight(0x88aaff, 30, 0, 0.8f, 0.2f),
                _ => new HemisphereLight(0xffffff, 0x333333, 0.5f),
            };
            state.Lights[i] = light;
            state.Scene.Add(light);
        }

        rig.Renderer.SetAnimationLoop(state, static (s, _) =>
        {
            s.Tick++;
            float t = s.Tick * 0.05f;
            Light[] lights = s.Lights;
            for (int i = 0; i < lights.Length; i++)
            {
                lights[i].Position.Set(MathF.Cos(t + i) * 10, MathF.Sin(t + i) * 10, 8);
            }

            MeshStandardMaterial[] animated = s.Animated;
            for (int i = 0; i < animated.Length; i++)
            {
                animated[i].Color = new Color(0.5f + 0.5f * MathF.Sin(t + i), 0.4f, 0.3f);
                animated[i].Roughness = 0.5f + 0.4f * MathF.Cos(t + i);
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
        Assert.Equal(9, rig.Renderer.Writer.LightCount);
        Assert.Equal(0, rig.Renderer.Info.Render.Errors);
        Assert.True(rig.Renderer.Info.Render.DrawCalls > 0);
    }

    private sealed class LoopState(WebGPURenderer renderer, Camera camera)
    {
        public WebGPURenderer Renderer { get; } = renderer;

        public Camera Camera { get; } = camera;

        public Scene Scene { get; } = new();

        public Light[] Lights { get; } = new Light[8];

        public MeshStandardMaterial[] Animated { get; } = new MeshStandardMaterial[10];

        public int Tick { get; set; }
    }
}
