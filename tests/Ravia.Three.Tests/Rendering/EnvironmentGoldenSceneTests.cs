using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ravia.Testing;
using Ravia.Three.Addons.Environments;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Tests.Textures;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Three.Tests.Rendering;

internal sealed record EnvironmentFixture(
    string Three, Dictionary<string, string> Hashes, int CubeMapping, bool CubeFlipY, int HdrType,
    float BackgroundIntensity, float BackgroundBlurriness, float EnvironmentIntensity, int Combine,
    float Reflectivity, float RefractionRatio, float EnvMapIntensity);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(EnvironmentFixture))]
internal sealed partial class EnvironmentJsonContext : JsonSerializerContext;

/// <summary>Renderer-scoped owner for exactly the sources requested by one schema-3 scene.</summary>
internal sealed class GoldenSources(WebGPURenderer renderer, GoldenEnvironment settings) : IDisposable
{
    internal static readonly string[] Faces = ["px", "nx", "py", "ny", "pz", "nz"];
    private readonly Dictionary<string, Texture> _named = new(StringComparer.Ordinal);
    private readonly List<Texture> _sources = [];
    private readonly List<PMREMTarget> _targets = [];
    private PMREMGenerator? _generator;
    private RoomEnvironment? _room;

    internal static ImageSource FileSource(string name) =>
        ImageSource.FromFile(Path.Combine(GoldenScenes.Directory, "textures", name + ".hdr"));

    internal void Track(Texture texture) => _sources.Add(texture);

    internal Texture Resolve(string name)
    {
        if (_named.TryGetValue(name, out Texture? existing)) return existing;
        Texture result;
        switch (name)
        {
            case "#studio":
                result = new HDRLoader().Load(FileSource("studio"));
                result.Mapping = ThreeConstants.EquirectangularReflectionMapping;
                Track(result);
                break;
            case "#cube":
                result = new CubeTextureLoader().Load(Faces.Select(FileSource).ToArray());
                Track(result);
                break;
            case "#filtered":
            case "#room":
                _generator ??= new PMREMGenerator(renderer);
                PMREMTarget target = name == "#filtered"
                    ? _generator.FromCubemap((CubeTexture)Resolve("#cube"))
                    : _generator.FromScene(_room = new RoomEnvironment(), settings.Sigma);
                _targets.Add(target);
                result = target.Texture;
                break;
            default:
                throw new InvalidDataException(name);
        }

        _named.Add(name, result);
        return result;
    }

    internal void WaitForDecodes()
    {
        DecodeWait.Settled([.. _sources]);
        Assert.All(_sources, t => Assert.Equal(TextureLoadState.Ready, t.Source.LoadState));
    }

    internal void AssertPrepared() => Assert.All(_targets, target => Assert.True(target.IsReady));

    public void Dispose()
    {
        foreach (PMREMTarget target in _targets) target.Dispose();
        _generator?.Dispose();
        _room?.Dispose();
        foreach (Texture texture in _sources) texture.Dispose();
    }
}

/// <summary>F2d reference parity and one-error-at-a-time negative controls.</summary>
public sealed class EnvironmentGoldenSceneTests(ITestOutputHelper output)
{
    public static TheoryData<string> Scenes => GoldenScenes.EnvironmentNames();

    [Fact]
    public void PinnedInputsAndDefaults()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "three-r186", "environments.json");
        EnvironmentFixture reference = JsonSerializer.Deserialize(File.ReadAllBytes(path), EnvironmentJsonContext.Default.EnvironmentFixture)!;
        Assert.Equal("186", reference.Three);
        Assert.Equal(12, Scenes.Count);
        Assert.Equal(74, GoldenScenes.All.Count);
        Assert.Equal(19, reference.Hashes.Count);
        IEnumerable<string> names = GoldenScenes.All.Where(s => s.EnvironmentSetup is not null).Select(s => s.Name + ".png");
        foreach (string file in names.Concat(GoldenSources.Faces.Append("studio").Select(n => $"textures/{n}.hdr")))
        {
            byte[] data = File.ReadAllBytes(Path.Combine(GoldenScenes.Directory, file));
            Assert.Equal(reference.Hashes[file], Convert.ToHexStringLower(SHA256.HashData(data)));
        }

        var cube = new CubeTexture();
        Assert.Equal(reference.CubeMapping, cube.Mapping);
        Assert.Equal(reference.CubeFlipY, cube.FlipY);
        var scene = new Scene();
        Assert.Equal(reference.BackgroundIntensity, scene.BackgroundIntensity);
        Assert.Equal(reference.BackgroundBlurriness, scene.BackgroundBlurriness);
        Assert.Equal(reference.EnvironmentIntensity, scene.EnvironmentIntensity);
        var basic = new MeshBasicMaterial();
        Assert.Equal(reference.Combine, basic.Combine);
        Assert.Equal(reference.Reflectivity, basic.Reflectivity);
        Assert.Equal(reference.RefractionRatio, basic.RefractionRatio);
        Assert.Equal(reference.EnvMapIntensity, new MeshStandardMaterial().EnvMapIntensity);
        var hdr = new HDRLoader().Load(GoldenSources.FileSource("studio"));
        try
        {
            DecodeWait.Settled(hdr);
            Assert.Equal(TextureLoadState.Ready, hdr.Source.LoadState);
            Assert.Equal(reference.HdrType, hdr.Type);
        }
        finally
        {
            hdr.Dispose();
        }
    }

    [MacOsGoldenTheory]
    [MemberData(nameof(Scenes))]
    public void Environment_MatchesR186(string name) =>
        Assert.True(Compare(name, null).FailingRatio <= GoldenThreshold.Default.FailingRatio, name);

    [MacOsGoldenTheory]
    [InlineData("env_blur", "invertY")]
    [InlineData("webgl_materials_standard", "sharp")]
    [InlineData("webgl_materials_physical", "wrongOverride")]
    [InlineData("webgl_materials_physical", "missingAO")]
    [InlineData("env_depth_maps", "missingAlpha")]
    [InlineData("env_normal_maps", "missingBump")]
    public void NegativeControl_Fails(string name, string defect)
    {
        DiffResult diff = Compare(name, scene =>
        {
            IEnumerable<Material> materials = scene.Children.ToArray().OfType<Mesh>().Select(m => m.Material!);
            switch (defect)
            {
                case "invertY":
                    scene.Environment!.FlipY = false;
                    break;
                case "sharp":
                    // Force the sharpest PMREM level on the entire metal/roughness sweep.
                    foreach (MeshStandardMaterial m in materials.Cast<MeshStandardMaterial>()) m.Roughness = 0;
                    break;
                case "wrongOverride":
                    foreach (MeshPhysicalMaterial m in materials.Cast<MeshPhysicalMaterial>()) m.EnvMap = null;
                    break;
                case "missingAO":
                    foreach (MeshPhysicalMaterial m in materials.Cast<MeshPhysicalMaterial>()) m.AoMap = null;
                    break;
                case "missingAlpha":
                    materials.Cast<MeshDepthMaterial>().Single().AlphaMap = null;
                    break;
                case "missingBump":
                    materials.Cast<MeshNormalMaterial>().Last().BumpMap = null;
                    break;
                default:
                    throw new InvalidDataException(defect);
            }
        });
        Assert.True(diff.FailingRatio > GoldenThreshold.Default.FailingRatio, $"{defect} {diff}");
    }

    private DiffResult Compare(string name, Action<Scene>? edit)
    {
        Assert.True(GoldenRender.CanRun(out string reason), reason);
        var loader = new TextureLoader();
        GoldenScene scene = GoldenScenes.Get(name);
        RgbaImage golden = RgbaImage.LoadPng(Path.Combine(GoldenScenes.Directory, name + ".png"));
        byte[] actual = GoldenRender.Render(scene, edit, path => loader.Load(ImageSource.FromFile(path)));
        GoldenThreshold threshold = GoldenThreshold.For(name);
        Assert.Equal(GoldenThreshold.Default, threshold);
        DiffResult diff = PerceptualDiff.Compare(golden, actual, GoldenRender.Background, threshold.DeltaE);
        output.WriteLine($"{name} {diff}");
        return diff;
    }
}
