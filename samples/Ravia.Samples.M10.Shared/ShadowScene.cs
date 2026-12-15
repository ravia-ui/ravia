// Adapted from three.js r186 examples webgl_shadowmap and webgl_lights_spotlight, MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
using Ravia.Three;

namespace Ravia.Samples.M10.Shared;

/// <summary>Generated geometry replaces the loader-dependent meshes in both examples.</summary>
internal sealed class ShadowScene : IDisposable
{
    internal Scene World { get; } = new();
    internal PerspectiveCamera Camera { get; }
    internal LightShadow Options { get; }
    internal List<Mesh> Objects { get; } = [];
    internal Mesh Floor { get; }
    internal List<SpotLight> Beams { get; } = [];
    internal Texture? Grid { get; }
    private readonly bool _perf;

    internal ShadowScene(bool spot, bool perf)
    {
        _perf = perf;
        if (perf)
        {
            Camera = new PerspectiveCamera(45, 1, 0.1f, 100);
            Camera.Position.Set(0, 7, 10);
            Camera.LookAt(0, 0, 0);
            Floor = Plane(12, 0, new MeshStandardMaterial { Roughness = 0.7f });
            for (int i = 0; i < 16; i++)
            {
                Add(new BoxGeometry(0.8f, 0.8f, 0.8f), new MeshStandardMaterial { Roughness = 0.7f },
                    2 * (i % 4) - 3, 0.7f, 2 * (i / 4) - 3);
            }

            for (int i = 0; i < 4; i++)
            {
                var beam = new SpotLight(0xffffff, 60, 9, MathF.PI / 5, 0.3f, 2) { CastShadow = true };
                beam.Target.Position.Set((i % 2) * 4 - 2, 0, (i / 2) * 4 - 2);
                beam.Target.UpdateMatrixWorld();
                beam.Shadow.Bias = -0.0005f;
                Beams.Add(beam);
                World.Add(beam);
            }

            Options = Beams[0].Shadow;
        }
        else if (spot)
        {
            Camera = new PerspectiveCamera(40, 1, 0.1f, 100);
            Camera.Position.Set(7, 4, 1);
            Camera.LookAt(0, 1, 0);
            Floor = Plane(10, -1, new MeshLambertMaterial { Color = new Color(0xbcbcbc) });
            Add(new TorusKnotGeometry(0.6f, 0.2f, 128, 24, 2, 3), new MeshLambertMaterial(), 0, 0.8f, 0);
            Grid = new TextureLoader().Load(ImageSource.FromEmbedded(typeof(ShadowScene).Assembly, "Assets/uv_grid.png"));
            Grid.ColorSpace = ColorSpace.SRGB;
            Grid.GenerateMipmaps = false;
            Grid.MinFilter = Grid.MagFilter = ThreeConstants.LinearFilter;
            var beam = new SpotLight(0xffffff, 100, angle: MathF.PI / 6, penumbra: 1) { CastShadow = true, Map = Grid };
            beam.Position.Set(2.5f, 5, 2.5f);
            beam.Shadow.Camera.Near = 2;
            beam.Shadow.Camera.Far = 10;
            Options = beam.Shadow;
            Options.MapSize.Set(1024, 1024);
            Options.Bias = -0.003f;
            Beams.Add(beam);
            World.Add(beam);
            World.Add(new HemisphereLight(0xffffff, 0x8d8d8d, 0.25f));
        }
        else
        {
            Camera = new PerspectiveCamera(23, 1, 10, 3000);
            Camera.Position.Set(700, 50, 1900);
            Camera.LookAt(0, -75, 25);
            World.Background = new Color(0x59472b);
            World.Fog = new Fog(0x59472b, 1000, 3000);
            Floor = Plane(4000, -250, new MeshLambertMaterial { Color = new Color(0xbcbcbc) });
            World.Add(new AmbientLight(0xffffff, 1));
            var sun = new DirectionalLight(0xffffff, 3) { CastShadow = true };
            sun.Position.Set(0, 1500, 1000);
            sun.Shadow.Camera.Copy(new OrthographicCamera(-2000, 2000, 2000, -2000, 1200, 2500));
            Options = sun.Shadow;
            Options.MapSize.Set(2048, 1024);
            Options.Bias = 0.0001f;
            World.Add(sun);
            for (int i = -2; i <= 2; i++)
            {
                Add(i % 2 == 0 ? new BoxGeometry(200, 200, 200) : new SphereGeometry(100, 32, 16),
                    new MeshLambertMaterial(), i * 240, -150, 0);
            }
        }

        Move(0);
    }

    private Mesh Plane(float size, float y, Material material)
    {
        var plane = new Mesh(new PlaneGeometry(size, size), material) { ReceiveShadow = true };
        plane.Position.Y = y;
        plane.Rotation.X = -MathF.PI / 2;
        World.Add(plane);
        return plane;
    }

    private void Add(BufferGeometry geometry, Material material, float x, float y, float z)
    {
        var mesh = new Mesh(geometry, material) { CastShadow = true, ReceiveShadow = true };
        mesh.Position.Set(x, y, z);
        Objects.Add(mesh);
        World.Add(mesh);
    }

    internal void Move(float seconds)
    {
        foreach (Mesh mesh in Objects) mesh.Rotation.Y = seconds;
        if (!_perf) return;
        for (int i = 0; i < Beams.Count; i++)
        {
            SpotLight beam = Beams[i];
            float phase = seconds + (i * MathF.PI / 2);
            Vector3 center = beam.Target.Position;
            beam.Position.Set(center.X + (0.5f * MathF.Cos(phase)), 5, center.Z + (0.5f * MathF.Sin(phase)));
        }
    }

    public void Dispose()
    {
        World.Traverse(static o =>
        {
            if (o is Mesh mesh)
            {
                mesh.Geometry.Dispose();
                mesh.Material.Dispose();
            }
            if (o is Light light) light.Dispose();
        });
        Grid?.Dispose();
    }
}
