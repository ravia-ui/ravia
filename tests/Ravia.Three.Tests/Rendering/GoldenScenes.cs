using System.Text.Json;
using System.Text.Json.Serialization;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>One scene of <c>Goldens/three-r186/scenes.json</c> (shared with <c>tools/three-reference/golden-page</c>).</summary>
internal sealed record GoldenScene(
    string Name,
    int[] Size,
    GoldenCamera Camera,
    List<GoldenObject> Objects,
    int? Background = null,
    GoldenClear? Clear = null,
    List<GoldenLight>? Lights = null,
    GoldenFog? Fog = null,
    int? ToneMapping = null,
    float? Exposure = null);

/// <summary>A light (plan m10b A14): <c>type</c> Ambient/Hemisphere/Directional/Point/Spot and its constructor values.</summary>
internal sealed record GoldenLight(
    string Type,
    int? Color = null,
    float? Intensity = null,
    int? GroundColor = null,
    float? Distance = null,
    float? Decay = null,
    float? Angle = null,
    float? Penumbra = null,
    float[]? Position = null,
    float[]? Target = null);

/// <summary><c>scene.fog</c>: <c>linear</c> (near/far) or <c>exp2</c> (density).</summary>
internal sealed record GoldenFog(string Type, int Color, float? Near = null, float? Far = null, float? Density = null);

/// <summary>The scene camera (<c>Perspective</c> params fov/aspect/near/far, <c>Orthographic</c> left/right/top/bottom/near/far).</summary>
internal sealed record GoldenCamera(string Type, float[]? Params = null, float[]? Position = null, float[]? LookAt = null);

/// <summary>An object: a mesh (geometry + material) or, with <c>kind = "Group"</c>, a group; <c>parent</c> names a group.</summary>
internal sealed record GoldenObject(
    string? Kind = null,
    string? Name = null,
    string? Parent = null,
    GoldenGeometry? Geometry = null,
    GoldenMaterial? Material = null,
    float[]? Position = null,
    float[]? Rotation = null,
    float[]? Scale = null,
    int? RenderOrder = null);

/// <summary>
/// A geometry type and its positional constructor parameters (Polyhedron takes arrays); <c>vertexColors: "normal"</c>
/// adds a colour attribute equal to <c>normal × 0.5 + 0.5</c>.
/// </summary>
internal sealed record GoldenGeometry(string Type, JsonElement[]? Params = null, string? VertexColors = null);

/// <summary>Material type and the properties the golden page passes to the three.js constructor.</summary>
internal sealed record GoldenMaterial(
    string Type,
    int? Color = null,
    bool? Transparent = null,
    float? Opacity = null,
    string? Side = null,
    bool? Wireframe = null,
    bool? FlatShading = null,
    bool? VertexColors = null,
    int? Emissive = null,
    float? EmissiveIntensity = null,
    int? Specular = null,
    float? Shininess = null,
    float? Roughness = null,
    float? Metalness = null,
    float? Clearcoat = null,
    float? ClearcoatRoughness = null,
    float? Sheen = null,
    float? SheenRoughness = null,
    int? SheenColor = null,
    float? SpecularIntensity = null,
    int? SpecularColor = null,
    float? Ior = null);

/// <summary><c>renderer.setClearColor(color, alpha)</c>.</summary>
internal sealed record GoldenClear(int Color, float Alpha);

/// <summary>Root of <c>scenes.json</c>.</summary>
internal sealed record GoldenFile(int Schema, List<GoldenScene> Scenes);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(GoldenFile))]
internal sealed partial class GoldenJsonContext : JsonSerializerContext;

/// <summary>Builds the golden scenes with Ravia.Three exactly as <c>golden.js</c> builds them with three.js r186.</summary>
internal static class GoldenScenes
{
    private static readonly Lazy<GoldenFile> File = new(() =>
        JsonSerializer.Deserialize(System.IO.File.ReadAllBytes(Path.Combine(Directory, "scenes.json")), GoldenJsonContext.Default.GoldenFile)!);

    /// <summary>Folder holding <c>scenes.json</c>, <c>manifest.json</c> and the golden PNGs (copied next to the tests).</summary>
    public static string Directory => Path.Combine(AppContext.BaseDirectory, "Goldens", "three-r186");

    /// <summary>All scenes.</summary>
    public static IReadOnlyList<GoldenScene> All => File.Value.Scenes;

    /// <summary>Returns the scene named <paramref name="name"/>.</summary>
    public static GoldenScene Get(string name) => All.First(s => s.Name == name);

    /// <summary>Scene names as xUnit theory data.</summary>
    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (GoldenScene s in All)
        {
            data.Add(s.Name);
        }

        return data;
    }

    /// <summary>Builds the scene graph and camera of <paramref name="desc"/>.</summary>
    public static (Scene Scene, Camera Camera) Build(GoldenScene desc)
    {
        var scene = new Scene();
        if (desc.Background is { } bg)
        {
            scene.Background = new Color(bg);
        }

        if (desc.Fog is { } fog)
        {
            scene.Fog = fog.Type == "exp2"
                ? new FogExp2(new Color(fog.Color), fog.Density ?? 0.00025f)
                : new Fog(new Color(fog.Color), fog.Near ?? 1, fog.Far ?? 1000);
        }

        foreach (GoldenLight l in desc.Lights ?? [])
        {
            Light light = LightOf(l);
            scene.Add(light);
            Object3D? target = light switch
            {
                DirectionalLight d => d.Target,
                SpotLight sp => sp.Target,
                _ => null,
            };
            if (l.Target is { } t && target is not null)
            {
                // Targets join the scene so their matrixWorld follows the position (as golden.js does).
                target.Position.Set(t[0], t[1], t[2]);
                scene.Add(target);
            }
        }

        var byName = new Dictionary<string, Object3D>(StringComparer.Ordinal);
        foreach (GoldenObject o in desc.Objects)
        {
            Object3D obj = o.Kind == "Group"
                ? new Group()
                : new Mesh(GeometryOf(o.Geometry!), MaterialOf(o.Material!));
            if (o.Name is not null)
            {
                byName[o.Name] = obj;
            }

            if (o.Position is { } p)
            {
                obj.Position.Set(p[0], p[1], p[2]);
            }

            if (o.Rotation is { } r)
            {
                obj.Rotation.Set(r[0], r[1], r[2]);
            }

            if (o.Scale is { } s)
            {
                obj.Scale.Set(s[0], s[1], s[2]);
            }

            if (o.RenderOrder is { } order)
            {
                obj.RenderOrder = order;
            }

            (o.Parent is null ? scene : byName[o.Parent]).Add(obj);
        }

        return (scene, CameraOf(desc.Camera, (float)desc.Size[0] / desc.Size[1]));
    }

    private static Camera CameraOf(GoldenCamera c, float aspect)
    {
        float[] p = c.Params ?? [];
        Camera camera = c.Type == "Orthographic"
            ? new OrthographicCamera(p[0], p[1], p[2], p[3], p[4], p[5])
            : new PerspectiveCamera(p.Length > 0 ? p[0] : 50, aspect, p.Length > 2 ? p[2] : 0.1f, p.Length > 3 ? p[3] : 2000);
        if (c.Position is { } pos)
        {
            camera.Position.Set(pos[0], pos[1], pos[2]);
        }

        if (c.LookAt is { } at)
        {
            camera.LookAt(at[0], at[1], at[2]);
        }

        switch (camera)
        {
            case PerspectiveCamera perspective:
                perspective.UpdateProjectionMatrix();
                break;
            case OrthographicCamera orthographic:
                orthographic.UpdateProjectionMatrix();
                break;
        }

        return camera;
    }

    private static Light LightOf(GoldenLight l)
    {
        var color = new Color(l.Color ?? 0xffffff);
        float intensity = l.Intensity ?? 1;
        Light light = l.Type switch
        {
            "Ambient" => new AmbientLight(color, intensity),
            "Hemisphere" => new HemisphereLight(color, new Color(l.GroundColor ?? 0xffffff), intensity),
            "Directional" => new DirectionalLight(color, intensity),
            "Point" => new PointLight(color, intensity, l.Distance ?? 0, l.Decay ?? 2),
            "Spot" => new SpotLight(color, intensity, l.Distance ?? 0, l.Angle ?? MathF.PI / 3, l.Penumbra ?? 0, l.Decay ?? 2),
            _ => throw new NotSupportedException($"golden light {l.Type}"),
        };
        if (l.Position is { } p)
        {
            light.Position.Set(p[0], p[1], p[2]);
        }

        return light;
    }

    private static BufferGeometry GeometryOf(GoldenGeometry g)
    {
        BufferGeometry geometry = BaseGeometryOf(g);
        if (g.VertexColors == "normal")
        {
            // Shared with golden.js: colour = normal × 0.5 + 0.5.
            BufferAttribute n = geometry.GetAttribute("normal")!;
            float[] c = new float[n.Count * 3];
            for (int i = 0; i < n.Count; i++)
            {
                c[i * 3] = n.GetX(i) * 0.5f + 0.5f;
                c[i * 3 + 1] = n.GetY(i) * 0.5f + 0.5f;
                c[i * 3 + 2] = n.GetZ(i) * 0.5f + 0.5f;
            }

            geometry.SetAttribute("color", new Float32BufferAttribute(c, 3));
        }

        return geometry;
    }

    private static BufferGeometry BaseGeometryOf(GoldenGeometry g)
    {
        JsonElement[] p = g.Params ?? [];
        float F(int i, float d) => i < p.Length ? p[i].GetSingle() : d;
        int I(int i, int d) => i < p.Length ? p[i].GetInt32() : d;
        return g.Type switch
        {
            "Box" => new BoxGeometry(F(0, 1), F(1, 1), F(2, 1), I(3, 1), I(4, 1), I(5, 1)),
            "Plane" => new PlaneGeometry(F(0, 1), F(1, 1), I(2, 1), I(3, 1)),
            "Sphere" => new SphereGeometry(F(0, 1), I(1, 32), I(2, 16)),
            "Cylinder" => new CylinderGeometry(F(0, 1), F(1, 1), F(2, 1), I(3, 32), I(4, 1)),
            "Cone" => new ConeGeometry(F(0, 1), F(1, 1), I(2, 32), I(3, 1)),
            "Circle" => new CircleGeometry(F(0, 1), I(1, 32)),
            "Ring" => new RingGeometry(F(0, 0.5f), F(1, 1), I(2, 32), I(3, 1)),
            "Torus" => new TorusGeometry(F(0, 1), F(1, 0.4f), I(2, 12), I(3, 48)),
            "TorusKnot" => new TorusKnotGeometry(F(0, 1), F(1, 0.4f), I(2, 64), I(3, 8)),
            "Capsule" => new CapsuleGeometry(F(0, 1), F(1, 1), I(2, 4), I(3, 8), I(4, 1)),
            "Icosahedron" => new IcosahedronGeometry(F(0, 1), I(1, 0)),
            "Octahedron" => new OctahedronGeometry(F(0, 1), I(1, 0)),
            "Tetrahedron" => new TetrahedronGeometry(F(0, 1), I(1, 0)),
            "Dodecahedron" => new DodecahedronGeometry(F(0, 1), I(1, 0)),
            "Polyhedron" => new PolyhedronGeometry(
                p[0].EnumerateArray().Select(e => e.GetSingle()).ToArray(),
                p[1].EnumerateArray().Select(e => e.GetInt32()).ToArray(),
                F(2, 1),
                I(3, 0)),
            _ => throw new NotSupportedException($"golden geometry {g.Type}"),
        };
    }

    private static Material MaterialOf(GoldenMaterial m)
    {
        Material material;
        switch (m.Type)
        {
            case "MeshBasic":
                var basic = new MeshBasicMaterial { Wireframe = m.Wireframe ?? false };
                if (m.Color is { } color)
                {
                    basic.Color = new Color(color);
                }

                material = basic;
                break;
            case "MeshNormal":
                material = new MeshNormalMaterial { Wireframe = m.Wireframe ?? false, FlatShading = m.FlatShading ?? false };
                break;
            case "MeshDepth":
                // Plan delta Q3: the golden comes from r186 WebGLRenderer (scene "renderer": "webgl").
                material = new MeshDepthMaterial { Wireframe = m.Wireframe ?? false };
                break;
            case "MeshLambert":
                var lambert = new MeshLambertMaterial { Wireframe = m.Wireframe ?? false, FlatShading = m.FlatShading ?? false };
                SetColor(ref lambert.Color, m.Color);
                SetColor(ref lambert.Emissive, m.Emissive);
                lambert.EmissiveIntensity = m.EmissiveIntensity ?? 1;
                material = lambert;
                break;
            case "MeshPhong":
                var phong = new MeshPhongMaterial { Wireframe = m.Wireframe ?? false, FlatShading = m.FlatShading ?? false };
                SetColor(ref phong.Color, m.Color);
                SetColor(ref phong.Emissive, m.Emissive);
                SetColor(ref phong.Specular, m.Specular);
                phong.EmissiveIntensity = m.EmissiveIntensity ?? 1;
                phong.Shininess = m.Shininess ?? 30;
                material = phong;
                break;
            case "MeshStandard":
                material = Standard(new MeshStandardMaterial(), m);
                break;
            case "MeshPhysical":
                var physical = Standard(new MeshPhysicalMaterial(), m);
                physical.Clearcoat = m.Clearcoat ?? 0;
                physical.ClearcoatRoughness = m.ClearcoatRoughness ?? 0;
                physical.Sheen = m.Sheen ?? 0;
                physical.SheenRoughness = m.SheenRoughness ?? 1;
                SetColor(ref physical.SheenColor, m.SheenColor);
                physical.SpecularIntensity = m.SpecularIntensity ?? 1;
                SetColor(ref physical.SpecularColor, m.SpecularColor);
                physical.Ior = m.Ior ?? 1.5f;
                material = physical;
                break;
            case "MeshToon":
                var toon = new MeshToonMaterial { Wireframe = m.Wireframe ?? false };
                SetColor(ref toon.Color, m.Color);
                SetColor(ref toon.Emissive, m.Emissive);
                toon.EmissiveIntensity = m.EmissiveIntensity ?? 1;
                material = toon;
                break;
            case "MeshMatcap":
                var matcap = new MeshMatcapMaterial { Wireframe = m.Wireframe ?? false, FlatShading = m.FlatShading ?? false };
                SetColor(ref matcap.Color, m.Color);
                material = matcap;
                break;
            default:
                throw new NotSupportedException($"golden material {m.Type}");
        }

        material.VertexColors = m.VertexColors ?? false;
        material.Transparent = m.Transparent ?? false;
        material.Opacity = m.Opacity ?? 1;
        material.Side = m.Side switch
        {
            "back" => Side.Back,
            "double" => Side.Double,
            _ => Side.Front,
        };
        return material;
    }

    private static T Standard<T>(T s, GoldenMaterial m)
        where T : MeshStandardMaterial
    {
        s.Wireframe = m.Wireframe ?? false;
        s.FlatShading = m.FlatShading ?? false;
        SetColor(ref s.Color, m.Color);
        SetColor(ref s.Emissive, m.Emissive);
        s.EmissiveIntensity = m.EmissiveIntensity ?? 1;
        s.Roughness = m.Roughness ?? 1;
        s.Metalness = m.Metalness ?? 0;
        return s;
    }

    private static void SetColor(ref Color target, int? hex)
    {
        if (hex is { } h)
        {
            target = new Color(h);
        }
    }
}
