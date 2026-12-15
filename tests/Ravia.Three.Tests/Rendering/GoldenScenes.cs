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
    float? Exposure = null,
    GoldenShadowMap? ShadowMap = null,
    GoldenEnvironment? EnvironmentSetup = null);

/// <summary>Schema 3. Special names #studio, #cube, #filtered and #room are resolved per renderer.</summary>
internal sealed record GoldenEnvironment(
    string? Sky = null,
    string? Lighting = null,
    float BackgroundIntensity = 1,
    float BackgroundBlurriness = 0,
    float[]? BackgroundRotation = null,
    float EnvironmentIntensity = 1,
    float[]? EnvironmentRotation = null,
    float Sigma = 0);

internal sealed record GoldenShadowMap(bool Enabled, int Type);
internal sealed record GoldenProjection(float Near, float Far, float Left = -5, float Right = 5, float Top = 5, float Bottom = -5);
internal sealed record GoldenShadow(float Bias = 0, float Radius = 1, int[]? MapSize = null, GoldenProjection? Camera = null);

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
    float[]? Target = null,
    bool CastShadow = false,
    string? Map = null,
    GoldenShadow? Shadow = null);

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
    int? RenderOrder = null,
    bool CastShadow = false,
    bool ReceiveShadow = false);

/// <summary>
/// A geometry type and its positional constructor parameters (Polyhedron takes arrays); <c>vertexColors: "normal"</c>
/// adds a colour attribute equal to <c>normal × 0.5 + 0.5</c>; <c>uv1: true</c> (schema 2) adds <c>uv1</c> = <c>uv</c>.
/// </summary>
internal sealed record GoldenGeometry(string Type, JsonElement[]? Params = null, string? VertexColors = null, bool? Uv1 = null);

/// <summary>
/// Material type and the properties the golden page passes to the three.js constructor. Schema 2 (plan m10b F2b):
/// map properties name an entry of the file-level <see cref="GoldenFile.Textures"/> dictionary.
/// </summary>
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
    float? Ior = null,
    float? AlphaTest = null,
    string? Map = null,
    string? AlphaMap = null,
    string? AoMap = null,
    string? LightMap = null,
    string? EmissiveMap = null,
    string? NormalMap = null,
    string? BumpMap = null,
    string? DisplacementMap = null,
    string? RoughnessMap = null,
    string? MetalnessMap = null,
    string? SpecularMap = null,
    string? GradientMap = null,
    string? Matcap = null,
    string? ClearcoatMap = null,
    string? ClearcoatRoughnessMap = null,
    string? ClearcoatNormalMap = null,
    string? SheenColorMap = null,
    string? SheenRoughnessMap = null,
    string? SpecularIntensityMap = null,
    string? SpecularColorMap = null,
    float[]? NormalScale = null,
    float[]? ClearcoatNormalScale = null,
    float? BumpScale = null,
    float? DisplacementScale = null,
    float? DisplacementBias = null,
    float? AoMapIntensity = null,
    float? LightMapIntensity = null,
    int NormalMapType = 0,
    string? EnvMap = null,
    float[]? EnvMapRotation = null,
    float EnvMapIntensity = 1,
    int Combine = 0,
    float Reflectivity = 1)
{
    /// <summary>The texture names this material references (schema 2 map properties).</summary>
    public IEnumerable<string> TextureNames() =>
        new[]
        {
            Map, AlphaMap, AoMap, LightMap, EmissiveMap, NormalMap, BumpMap, DisplacementMap, RoughnessMap, MetalnessMap,
            SpecularMap, GradientMap, Matcap, ClearcoatMap, ClearcoatRoughnessMap, ClearcoatNormalMap, SheenColorMap,
            SheenRoughnessMap, SpecularIntensityMap, SpecularColorMap, EnvMap,
        }.OfType<string>();
}

/// <summary>
/// A schema-2 texture (plan m10b F2b): an image file (<c>src</c>, relative to the goldens folder) or inline
/// <c>DataTexture</c> texels (<c>data</c>/<c>width</c>/<c>height</c>/<c>format</c>/<c>type</c>), plus r186 texture
/// properties with three.js numeric constants (<c>colorSpace</c> is <c>''</c>, <c>'srgb'</c> or <c>'srgb-linear'</c>).
/// </summary>
internal sealed record GoldenTexture(
    string? Src = null,
    float[]? Data = null,
    int? Width = null,
    int? Height = null,
    int? Format = null,
    int? Type = null,
    string? ColorSpace = null,
    int? WrapS = null,
    int? WrapT = null,
    int? MagFilter = null,
    int? MinFilter = null,
    bool? GenerateMipmaps = null,
    bool? FlipY = null,
    bool? PremultiplyAlpha = null,
    float[]? Repeat = null,
    float[]? Offset = null,
    float[]? Center = null,
    float? Rotation = null,
    int? Channel = null,
    int? Anisotropy = null);

/// <summary><c>renderer.setClearColor(color, alpha)</c>.</summary>
internal sealed record GoldenClear(int Color, float Alpha);

/// <summary>Root of <c>scenes.json</c>; schema 2 adds the shared <see cref="Textures"/> dictionary.</summary>
internal sealed record GoldenFile(int Schema, List<GoldenScene> Scenes, Dictionary<string, GoldenTexture>? Textures = null);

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

    /// <summary>The schema-2 texture dictionary (empty for schema 1).</summary>
    public static IReadOnlyDictionary<string, GoldenTexture> Textures =>
        File.Value.Textures ?? new Dictionary<string, GoldenTexture>(StringComparer.Ordinal);

    /// <summary>Whether <paramref name="scene"/> references textures (plan m10b F2b row 4, <c>TextureGoldenSceneTests</c>).</summary>
    public static bool IsTextured(GoldenScene scene) =>
        scene.Objects.Any(o => o.Material is { } m && m.TextureNames().Any());

    /// <summary>Names of the untextured scenes (F1b/F2a goldens) as xUnit theory data.</summary>
    public static TheoryData<string> Names() => NamesWhere(s => s.ShadowMap is null && s.EnvironmentSetup is null && !IsTextured(s));

    /// <summary>Names of the textured scenes (F2b row 4) as xUnit theory data.</summary>
    public static TheoryData<string> TexturedNames() => NamesWhere(s => s.ShadowMap is null && s.EnvironmentSetup is null && IsTextured(s));

    public static TheoryData<string> ShadowNames() => NamesWhere(s => s.ShadowMap is not null);

    public static TheoryData<string> EnvironmentNames() => NamesWhere(s => s.EnvironmentSetup is not null);

    private static TheoryData<string> NamesWhere(Func<GoldenScene, bool> predicate)
    {
        var data = new TheoryData<string>();
        foreach (GoldenScene s in All.Where(predicate))
        {
            data.Add(s.Name);
        }

        return data;
    }

    /// <summary>
    /// Builds the scene graph and camera of <paramref name="desc"/>. Image textures (schema 2 <c>src</c>) are created
    /// by <paramref name="loadImage"/> (given the absolute file path) and then configured from their description;
    /// inline data textures are built here. Each texture name yields one <see cref="Texture"/> per build.
    /// </summary>
    public static (Scene Scene, Camera Camera) Build(GoldenScene desc, Func<string, Texture>? loadImage = null, GoldenSources? sources = null)
    {
        var textures = new Dictionary<string, Texture>(StringComparer.Ordinal);
        Texture? Tex(string? name)
        {
            if (name is null)
            {
                return null;
            }

            if (name.StartsWith('#'))
            {
                return sources?.Resolve(name) ?? throw new InvalidDataException(name);
            }

            if (!textures.TryGetValue(name, out Texture? texture))
            {
                texture = TextureOf(Textures[name], loadImage);
                textures[name] = texture;
                sources?.Track(texture);
            }

            return texture;
        }

        var scene = new Scene();
        if (desc.Background is { } bg)
        {
            scene.Background = new Color(bg);
        }

        if (desc.EnvironmentSetup is { } env)
        {
            if (env.Sky is { } sky) scene.Background = Tex(sky)!;
            scene.Environment = Tex(env.Lighting);
            scene.BackgroundBlurriness = env.BackgroundBlurriness;
            scene.BackgroundIntensity = env.BackgroundIntensity;
            scene.EnvironmentIntensity = env.EnvironmentIntensity;
            SetEuler(ref scene.BackgroundRotation, env.BackgroundRotation);
            SetEuler(ref scene.EnvironmentRotation, env.EnvironmentRotation);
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
            light.CastShadow = l.CastShadow;
            if (light is SpotLight spot) spot.Map = Tex(l.Map);
            if (l.Shadow is { } settings)
            {
                LightShadow shadow = light switch
                {
                    DirectionalLight sun => sun.Shadow,
                    PointLight point => point.Shadow,
                    SpotLight beam => beam.Shadow,
                    _ => throw new InvalidDataException(l.Type),
                };
                shadow.Bias = settings.Bias;
                shadow.Radius = settings.Radius;
                if (settings.MapSize is { } size) shadow.MapSize.Set(size[0], size[1]);
                if (settings.Camera is { } c)
                {
                    shadow.Near = c.Near;
                    shadow.Far = c.Far;
                    if (shadow.Camera is OrthographicCamera ortho)
                    {
                        ortho.Left = c.Left;
                        ortho.Right = c.Right;
                        ortho.Top = c.Top;
                        ortho.Bottom = c.Bottom;
                        ortho.UpdateProjectionMatrix();
                    }
                }
            }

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
                : new Mesh(GeometryOf(o.Geometry!), MaterialOf(o.Material!, Tex));
            obj.CastShadow = o.CastShadow;
            obj.ReceiveShadow = o.ReceiveShadow;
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

        if (g.Uv1 == true)
        {
            // Shared with golden.js: uv1 = a copy of uv.
            geometry.SetAttribute("uv1", geometry.GetAttribute("uv")!.Clone());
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

    private static Material MaterialOf(GoldenMaterial m, Func<string?, Texture?> tex)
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

                basic.Map = tex(m.Map);
                basic.AlphaMap = tex(m.AlphaMap);
                basic.AoMap = tex(m.AoMap);
                basic.AoMapIntensity = m.AoMapIntensity ?? 1;
                basic.LightMap = tex(m.LightMap);
                basic.LightMapIntensity = m.LightMapIntensity ?? 1;
                basic.SpecularMap = tex(m.SpecularMap);
                basic.EnvMap = tex(m.EnvMap);
                basic.Combine = m.Combine;
                basic.Reflectivity = m.Reflectivity;
                SetEuler(ref basic.EnvMapRotation, m.EnvMapRotation);
                material = basic;
                break;
            case "MeshNormal":
                var normal = new MeshNormalMaterial
                {
                    Wireframe = m.Wireframe ?? false,
                    FlatShading = m.FlatShading ?? false,
                    NormalMap = tex(m.NormalMap),
                    NormalMapType = (NormalMapType)m.NormalMapType,
                    BumpMap = tex(m.BumpMap),
                    BumpScale = m.BumpScale ?? 1,
                    DisplacementMap = tex(m.DisplacementMap),
                    DisplacementScale = m.DisplacementScale ?? 1,
                    DisplacementBias = m.DisplacementBias ?? 0,
                };
                SetVector(ref normal.NormalScale, m.NormalScale);
                material = normal;
                break;
            case "MeshDepth":
                // Plan delta Q3: the golden comes from r186 WebGLRenderer (scene "renderer": "webgl").
                material = new MeshDepthMaterial
                {
                    Wireframe = m.Wireframe ?? false,
                    Map = tex(m.Map),
                    AlphaMap = tex(m.AlphaMap),
                    DisplacementMap = tex(m.DisplacementMap),
                    DisplacementScale = m.DisplacementScale ?? 1,
                    DisplacementBias = m.DisplacementBias ?? 0,
                };
                break;
            case "MeshLambert":
                var lambert = new MeshLambertMaterial { Wireframe = m.Wireframe ?? false, FlatShading = m.FlatShading ?? false };
                SetColor(ref lambert.Color, m.Color);
                SetColor(ref lambert.Emissive, m.Emissive);
                lambert.EmissiveIntensity = m.EmissiveIntensity ?? 1;
                lambert.Map = tex(m.Map);
                lambert.AlphaMap = tex(m.AlphaMap);
                lambert.AoMap = tex(m.AoMap);
                lambert.AoMapIntensity = m.AoMapIntensity ?? 1;
                lambert.LightMap = tex(m.LightMap);
                lambert.LightMapIntensity = m.LightMapIntensity ?? 1;
                lambert.EmissiveMap = tex(m.EmissiveMap);
                lambert.SpecularMap = tex(m.SpecularMap);
                lambert.EnvMap = tex(m.EnvMap);
                lambert.Combine = m.Combine;
                lambert.Reflectivity = m.Reflectivity;
                SetEuler(ref lambert.EnvMapRotation, m.EnvMapRotation);
                lambert.NormalMap = tex(m.NormalMap);
                lambert.NormalMapType = (NormalMapType)m.NormalMapType;
                SetVector(ref lambert.NormalScale, m.NormalScale);
                lambert.BumpMap = tex(m.BumpMap);
                lambert.BumpScale = m.BumpScale ?? 1;
                lambert.DisplacementMap = tex(m.DisplacementMap);
                lambert.DisplacementScale = m.DisplacementScale ?? 1;
                lambert.DisplacementBias = m.DisplacementBias ?? 0;
                material = lambert;
                break;
            case "MeshPhong":
                var phong = new MeshPhongMaterial { Wireframe = m.Wireframe ?? false, FlatShading = m.FlatShading ?? false };
                SetColor(ref phong.Color, m.Color);
                SetColor(ref phong.Emissive, m.Emissive);
                SetColor(ref phong.Specular, m.Specular);
                phong.EmissiveIntensity = m.EmissiveIntensity ?? 1;
                phong.Shininess = m.Shininess ?? 30;
                phong.Map = tex(m.Map);
                phong.AlphaMap = tex(m.AlphaMap);
                phong.AoMap = tex(m.AoMap);
                phong.AoMapIntensity = m.AoMapIntensity ?? 1;
                phong.LightMap = tex(m.LightMap);
                phong.LightMapIntensity = m.LightMapIntensity ?? 1;
                phong.EmissiveMap = tex(m.EmissiveMap);
                phong.SpecularMap = tex(m.SpecularMap);
                phong.EnvMap = tex(m.EnvMap);
                phong.Combine = m.Combine;
                phong.Reflectivity = m.Reflectivity;
                SetEuler(ref phong.EnvMapRotation, m.EnvMapRotation);
                phong.NormalMap = tex(m.NormalMap);
                phong.NormalMapType = (NormalMapType)m.NormalMapType;
                SetVector(ref phong.NormalScale, m.NormalScale);
                phong.BumpMap = tex(m.BumpMap);
                phong.BumpScale = m.BumpScale ?? 1;
                phong.DisplacementMap = tex(m.DisplacementMap);
                phong.DisplacementScale = m.DisplacementScale ?? 1;
                phong.DisplacementBias = m.DisplacementBias ?? 0;
                material = phong;
                break;
            case "MeshStandard":
                material = Standard(new MeshStandardMaterial(), m, tex);
                break;
            case "MeshPhysical":
                var physical = Standard(new MeshPhysicalMaterial(), m, tex);
                physical.Clearcoat = m.Clearcoat ?? 0;
                physical.ClearcoatRoughness = m.ClearcoatRoughness ?? 0;
                physical.Sheen = m.Sheen ?? 0;
                physical.SheenRoughness = m.SheenRoughness ?? 1;
                SetColor(ref physical.SheenColor, m.SheenColor);
                physical.SpecularIntensity = m.SpecularIntensity ?? 1;
                SetColor(ref physical.SpecularColor, m.SpecularColor);
                physical.Ior = m.Ior ?? 1.5f;
                physical.ClearcoatMap = tex(m.ClearcoatMap);
                physical.ClearcoatRoughnessMap = tex(m.ClearcoatRoughnessMap);
                physical.ClearcoatNormalMap = tex(m.ClearcoatNormalMap);
                SetVector(ref physical.ClearcoatNormalScale, m.ClearcoatNormalScale);
                physical.SheenColorMap = tex(m.SheenColorMap);
                physical.SheenRoughnessMap = tex(m.SheenRoughnessMap);
                physical.SpecularIntensityMap = tex(m.SpecularIntensityMap);
                physical.SpecularColorMap = tex(m.SpecularColorMap);
                material = physical;
                break;
            case "MeshToon":
                var toon = new MeshToonMaterial { Wireframe = m.Wireframe ?? false };
                SetColor(ref toon.Color, m.Color);
                SetColor(ref toon.Emissive, m.Emissive);
                toon.EmissiveIntensity = m.EmissiveIntensity ?? 1;
                toon.Map = tex(m.Map);
                toon.GradientMap = tex(m.GradientMap);
                toon.AlphaMap = tex(m.AlphaMap);
                toon.AoMap = tex(m.AoMap);
                toon.AoMapIntensity = m.AoMapIntensity ?? 1;
                toon.LightMap = tex(m.LightMap);
                toon.LightMapIntensity = m.LightMapIntensity ?? 1;
                toon.EmissiveMap = tex(m.EmissiveMap);
                toon.NormalMap = tex(m.NormalMap);
                toon.NormalMapType = (NormalMapType)m.NormalMapType;
                SetVector(ref toon.NormalScale, m.NormalScale);
                toon.BumpMap = tex(m.BumpMap);
                toon.BumpScale = m.BumpScale ?? 1;
                toon.DisplacementMap = tex(m.DisplacementMap);
                toon.DisplacementScale = m.DisplacementScale ?? 1;
                toon.DisplacementBias = m.DisplacementBias ?? 0;
                material = toon;
                break;
            case "MeshMatcap":
                var matcap = new MeshMatcapMaterial { Wireframe = m.Wireframe ?? false, FlatShading = m.FlatShading ?? false };
                SetColor(ref matcap.Color, m.Color);
                matcap.Matcap = tex(m.Matcap);
                matcap.Map = tex(m.Map);
                matcap.AlphaMap = tex(m.AlphaMap);
                matcap.NormalMap = tex(m.NormalMap);
                matcap.NormalMapType = (NormalMapType)m.NormalMapType;
                SetVector(ref matcap.NormalScale, m.NormalScale);
                matcap.BumpMap = tex(m.BumpMap);
                matcap.BumpScale = m.BumpScale ?? 1;
                matcap.DisplacementMap = tex(m.DisplacementMap);
                matcap.DisplacementScale = m.DisplacementScale ?? 1;
                matcap.DisplacementBias = m.DisplacementBias ?? 0;
                material = matcap;
                break;
            default:
                throw new NotSupportedException($"golden material {m.Type}");
        }

        material.VertexColors = m.VertexColors ?? false;
        material.Transparent = m.Transparent ?? false;
        material.Opacity = m.Opacity ?? 1;
        material.AlphaTest = m.AlphaTest ?? 0;
        material.Side = m.Side switch
        {
            "back" => Side.Back,
            "double" => Side.Double,
            _ => Side.Front,
        };
        return material;
    }

    private static T Standard<T>(T s, GoldenMaterial m, Func<string?, Texture?> tex)
        where T : MeshStandardMaterial
    {
        s.Wireframe = m.Wireframe ?? false;
        s.FlatShading = m.FlatShading ?? false;
        SetColor(ref s.Color, m.Color);
        SetColor(ref s.Emissive, m.Emissive);
        s.EmissiveIntensity = m.EmissiveIntensity ?? 1;
        s.Roughness = m.Roughness ?? 1;
        s.Metalness = m.Metalness ?? 0;
        s.EnvMap = tex(m.EnvMap);
        s.EnvMapIntensity = m.EnvMapIntensity;
        SetEuler(ref s.EnvMapRotation, m.EnvMapRotation);
        s.Map = tex(m.Map);
        s.AlphaMap = tex(m.AlphaMap);
        s.AoMap = tex(m.AoMap);
        s.AoMapIntensity = m.AoMapIntensity ?? 1;
        s.LightMap = tex(m.LightMap);
        s.LightMapIntensity = m.LightMapIntensity ?? 1;
        s.EmissiveMap = tex(m.EmissiveMap);
        s.RoughnessMap = tex(m.RoughnessMap);
        s.MetalnessMap = tex(m.MetalnessMap);
        s.NormalMap = tex(m.NormalMap);
        s.NormalMapType = (NormalMapType)m.NormalMapType;
        SetVector(ref s.NormalScale, m.NormalScale);
        s.BumpMap = tex(m.BumpMap);
        s.BumpScale = m.BumpScale ?? 1;
        s.DisplacementMap = tex(m.DisplacementMap);
        s.DisplacementScale = m.DisplacementScale ?? 1;
        s.DisplacementBias = m.DisplacementBias ?? 0;
        return s;
    }

    /// <summary>Creates and configures the texture <paramref name="t"/> describes (as <c>golden.js texturesOf</c>).</summary>
    internal static Texture TextureOf(GoldenTexture t, Func<string, Texture>? loadImage)
    {
        Texture texture;
        if (t.Data is { } data)
        {
            int format = t.Format ?? ThreeConstants.RGBAFormat;
            int w = t.Width ?? 1, h = t.Height ?? 1;
            texture = (t.Type ?? ThreeConstants.UnsignedByteType) switch
            {
                ThreeConstants.FloatType => new DataTexture(data, w, h, format),
                ThreeConstants.HalfFloatType => new DataTexture(data.Select(v => (Half)v).ToArray(), w, h, format),
                _ => new DataTexture(data.Select(v => (byte)v).ToArray(), w, h, format),
            };
        }
        else
        {
            if (loadImage is null)
            {
                throw new NotSupportedException($"golden texture {t.Src} needs an image loader");
            }

            texture = loadImage(Path.Combine(Directory, t.Src!));
        }

        texture.ColorSpace = t.ColorSpace switch
        {
            "srgb" => ColorSpace.SRGB,
            "srgb-linear" => ColorSpace.LinearSRGB,
            _ => texture.ColorSpace,
        };
        texture.WrapS = t.WrapS ?? texture.WrapS;
        texture.WrapT = t.WrapT ?? texture.WrapT;
        texture.MagFilter = t.MagFilter ?? texture.MagFilter;
        texture.MinFilter = t.MinFilter ?? texture.MinFilter;
        texture.GenerateMipmaps = t.GenerateMipmaps ?? texture.GenerateMipmaps;
        texture.FlipY = t.FlipY ?? texture.FlipY;
        texture.PremultiplyAlpha = t.PremultiplyAlpha ?? texture.PremultiplyAlpha;
        texture.Rotation = t.Rotation ?? texture.Rotation;
        texture.Channel = t.Channel ?? texture.Channel;
        texture.Anisotropy = t.Anisotropy ?? texture.Anisotropy;
        SetVector(ref texture.Repeat, t.Repeat);
        SetVector(ref texture.Offset, t.Offset);
        SetVector(ref texture.Center, t.Center);
        texture.NeedsUpdate = true;
        return texture;
    }

    private static void SetVector(ref Vector2 target, float[]? v)
    {
        if (v is { } xy)
        {
            target.Set(xy[0], xy[1]);
        }
    }

    private static void SetEuler(ref Euler target, float[]? angles)
    {
        if (angles is { } xyz)
        {
            target.Set(xyz[0], xyz[1], xyz[2]);
        }
    }

    private static void SetColor(ref Color target, int? hex)
    {
        if (hex is { } h)
        {
            target = new Color(h);
        }
    }
}
