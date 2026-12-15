using Ravia.Testing;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

public sealed class ShadowGoldenSceneTests
{
    public static TheoryData<string> Scenes => GoldenScenes.ShadowNames();

    [Fact]
    public void SixScenes() => Assert.Equal(6, Scenes.Count);

    [MacOsGoldenTheory]
    [MemberData(nameof(Scenes))]
    public void ShadowSceneMatchesReference(string name)
    {
        Assert.True(GoldenRender.CanRun(out string reason), reason);
        GoldenScene scene = GoldenScenes.Get(name);
        RgbaImage golden = RgbaImage.LoadPng(Path.Combine(GoldenScenes.Directory, name + ".png"));
        var loader = new TextureLoader();
        DiffResult Compare(Action<Scene>? edit)
        {
            byte[] pixels = GoldenRender.Render(scene, edit, path => loader.Load(ImageSource.FromFile(path)));
            return PerceptualDiff.Compare(golden, pixels, GoldenRender.Background, 2);
        }

        DiffResult diff = Compare(null);
        Assert.True(diff.FailingRatio <= 0.001, $"{name} {diff}");
        if (name == "shadow_point_seam")
        {
            byte[] wrongFace = GoldenRender.Render(scene, null, null, SwapPointFaces);
            DiffResult orientation = PerceptualDiff.Compare(golden, wrongFace, GoldenRender.Background, 2);
            Assert.True(orientation.FailingRatio > 0.001, $"Face orientation {orientation}");
        }

        DiffResult control = Compare(s => s.Traverse(o =>
        {
            if (name == "spot_map_only" && o is SpotLight light) light.Map = null;
            else if (name == "shadow_vsm" && o is Light) o.CastShadow = false;
            else if (o is Mesh) o.CastShadow = false;
        }));
        Assert.True(control.FailingRatio > 0.001, $"Control {name} {control}");
    }

    private static unsafe void SwapPointFaces(DrawListWriter writer)
    {
        Assert.Equal(1, writer.ShadowCount);
        Assert.Equal(6u, writer.Shadows->FaceCount);
        float* matrices = writer.Shadows->Matrices;
        for (int i = 0; i < 16; i++)
        {
            (matrices[i], matrices[i + 16]) = (matrices[i + 16], matrices[i]);
        }
    }
}
