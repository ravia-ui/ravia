using Ravia.Testing;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Must-fail #4 (plan m10b F2b): the 12 textured scenes of <c>scenes.json</c>, with their image textures loaded through
/// <see cref="TextureLoader"/> (worker decode → decoded handle → upload) and their data textures built inline, match
/// the three.js r186 goldens within the F2a default threshold (ΔE 2, 0.1 % failing pixels). macOS only, as the other
/// goldens.
/// </summary>
public sealed class TextureGoldenSceneTests(ITestOutputHelper output)
{
    public static TheoryData<string> Scenes => GoldenScenes.TexturedNames();

    [Fact]
    public void TwelveTexturedScenes()
    {
        Assert.Equal(12, Scenes.Count);
    }

    [MacOsGoldenTheory]
    [MemberData(nameof(Scenes))]
    public void TexturedScene_MatchesR186Golden(string name)
    {
        Assert.True(GoldenRender.CanRun(out string reason), reason);

        GoldenScene scene = GoldenScenes.Get(name);
        RgbaImage golden = RgbaImage.LoadPng(Path.Combine(GoldenScenes.Directory, name + ".png"));
        var loader = new TextureLoader();
        byte[] actual = GoldenRender.Render(scene, null, path => loader.Load(ImageSource.FromFile(path)));
        GoldenThreshold limit = GoldenThreshold.For(name);
        DiffResult diff = PerceptualDiff.Compare(golden, actual, GoldenRender.Background, limit.DeltaE);
        output.WriteLine($"{name}: {diff} (threshold ΔE {limit.DeltaE}, failing ≤ {limit.FailingRatio * 100:F2} %)");
        Assert.True(diff.FailingRatio <= limit.FailingRatio, $"{name}: {diff}");
    }

    [MacOsGoldenFact]
    public void NegativeControl_MissingMap_Fails()
    {
        Assert.True(GoldenRender.CanRun(out string reason), reason);

        GoldenScene scene = GoldenScenes.Get("map_basic_uv_grid");
        RgbaImage golden = RgbaImage.LoadPng(Path.Combine(GoldenScenes.Directory, scene.Name + ".png"));
        var loader = new TextureLoader();
        byte[] actual = GoldenRender.Render(
            scene,
            s => s.Traverse(o =>
            {
                if (o is Mesh { Material: MeshBasicMaterial basic })
                {
                    basic.Map = null;
                }
            }),
            path => loader.Load(ImageSource.FromFile(path)));
        DiffResult diff = PerceptualDiff.Compare(golden, actual, GoldenRender.Background, 2);
        output.WriteLine($"no map: {diff}");
        Assert.True(diff.FailingRatio > GoldenThreshold.Default.FailingRatio);
    }

    [MacOsGoldenFact]
    public void NegativeControl_MissingBumpMap_Fails()
    {
        Assert.True(GoldenRender.CanRun(out string reason), reason);

        // phong_specular_bump keeps a moderate bumpScale (precision headroom on the torus knot): its bump must still
        // be visible to the default threshold.
        GoldenScene scene = GoldenScenes.Get("phong_specular_bump");
        RgbaImage golden = RgbaImage.LoadPng(Path.Combine(GoldenScenes.Directory, scene.Name + ".png"));
        var loader = new TextureLoader();
        byte[] actual = GoldenRender.Render(
            scene,
            s => s.Traverse(o =>
            {
                if (o is Mesh { Material: MeshPhongMaterial phong })
                {
                    phong.BumpMap = null;
                }
            }),
            path => loader.Load(ImageSource.FromFile(path)));
        DiffResult diff = PerceptualDiff.Compare(golden, actual, GoldenRender.Background, 2);
        output.WriteLine($"no bump map: {diff}");
        Assert.True(diff.FailingRatio > GoldenThreshold.Default.FailingRatio);
    }
}
