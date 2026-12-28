using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Ravia.Testing;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

/// <summary>
/// Plan m10c F3a-4 row 7: Ravia's reader loads what tools/ravia-model writes. The models in Fixtures/optimized are the
/// tool's own output, and tool.test.mjs fails when they no longer are. Each one is compared with the model it was made from.
/// </summary>
public sealed class OptimizedModelTests
{
    private static GltfAsset Load(DocumentTests.Loop loop, string name)
    {
        var store = new Ktx2Tests.Store();
        store.Files["models/m.glb"] = SceneTests.Fixture(name);
        var loader = new GLTFLoader(store.Open, loop.Manager);
        loader.SetKTX2Loader(new KTX2Loader(store.Open, loop.Manager));
        var task = loader.LoadAsync("asset://Demo/models/m.glb");
        loop.Wait(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    [Theory]
    [InlineData("Fox.glb", "optimized/Fox.glb")]
    [InlineData("optimized/everything.source.glb", "optimized/everything.glb")]
    public void GeometrySkinsAndClipsEqualTheSource(string source, string optimized)
    {
        // One after the other: undrawn PNG pixels of the first model would keep the second one out.
        using var loop = new DocumentTests.Loop();
        List<string> expected, actual;
        using (var asset = Load(loop, source)) expected = Describe(asset);
        using (var asset = Load(loop, optimized)) actual = Describe(asset);
        foreach (string part in new[] { "node ", "material ", "attribute ", "skin ", "clip " })
            Assert.Contains(expected, line => line.StartsWith(part, StringComparison.Ordinal));
        Assert.Equal(source != "Fox.glb", expected.Any(line => line.StartsWith("index ", StringComparison.Ordinal)));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void OneImageWithTwoRolesBecomesTwoTexturesWithFullChains()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = Load(loop, "optimized/everything.glb");
        var material = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]);
        var map = Assert.IsType<CompressedTexture>(material.Map);
        var normal = Assert.IsType<CompressedTexture>(material.NormalMap);
        Assert.NotSame(map.Source, normal.Source);
        Assert.Equal((ColorSpace.SRGB, ColorSpace.NoColorSpace), (map.ColorSpace, normal.ColorSpace));

        // 16 x 16 in the source and MaxTextureSize 8: the largest level is gone and the rest is a complete chain.
        Assert.Equal((8, 8, 4), (map.Source.Compressed!.Width, map.Source.Compressed.Height, map.LevelCount));
        Assert.Equal((8, 8, 4), (normal.Source.Compressed!.Width, normal.Source.Compressed.Height, normal.LevelCount));
        Assert.Equal((true, false), (map.Source.Compressed.Srgb, normal.Source.Compressed.Srgb));
        Assert.True(map.Source.Compressed.Transcoded);
    }

    [Fact]
    public void WithoutAKtx2LoaderTheModelFailsInsteadOfLosingItsTextures()
    {
        using var loop = new DocumentTests.Loop();
        Assert.Equal("UnsupportedFormat", Assert.Throws<GltfLoadException>(() => SceneTests.Load(loop, "optimized/everything.glb")).Code);
    }

    [MacOsGoldenFact]
    public void TheOptimizedFoxLooksLikeTheFox()
    {
        Assert.True(GoldenRender.CanRun(out string reason), reason);
        using var loop = new DocumentTests.Loop();
        byte[] before = Picture(loop, "Fox.glb"), after = Picture(loop, "optimized/Fox.glb");
        int drawn = 0;
        for (int i = 0; i < before.Length; i += 4) drawn += before[i] + before[i + 1] + before[i + 2] > 30 ? 1 : 0;
        Assert.InRange(drawn, 20_000, 250_000);

        // UASTC and a 256 px texture change colours a little at the edges of the painted areas.
        var diff = PerceptualDiff.Compare(new RgbaImage(512, 512, before), after, GoldenRender.Background, 6);
        Assert.True(diff.FailingRatio <= 0.01, diff.ToString());
    }

    private static byte[] Picture(DocumentTests.Loop loop, string name)
    {
        using var asset = Load(loop, name);
        var description = new GoldenScene("fox", [512, 512],
            new GoldenCamera("Perspective", [45, 1, 1, 2000], [160, 90, 130], [0, 35, 0]), [], Clear: new GoldenClear(0, 1));
        return GoldenRender.Render(description, scene =>
        {
            scene.Add(new AmbientLight(0xffffff, 3));
            scene.Add(asset.Scene);
        });
    }

    /// <summary>Everything a texture change must not touch, one line each. Numbers are compared bit by bit.</summary>
    private static List<string> Describe(GltfAsset asset)
    {
        List<string> lines = [.. asset.Warnings.Select(w => "warning " + w), .. asset.Materials.Select(m => "material " + m.Name)];
        List<Object3D> nodes = [asset.Scene];
        for (int i = 0; i < nodes.Count; i++)
        {
            foreach (var child in nodes[i].Children) nodes.Add(child);
            lines.Add($"node {nodes[i].Name} under {nodes[i].Parent?.Name}");
            if (nodes[i] is not GltfMesh mesh) continue;
            lines.Add($"mesh {mesh.SourceIds} mode {mesh.SourceMode} joints {string.Join(',', mesh.Bindings.Joints.Select(j => j?.Name))}");
            lines.AddRange(mesh.Attributes.Select(Describe));
            foreach (var target in mesh.MorphTargets) lines.AddRange(target.Attributes.Select(a => $"morph {target.Name} {Describe(a)}"));
            if (mesh.Geometry.Index is { } index) lines.Add("index " + Bits(Enumerable.Range(0, index.Count).Select(k => index.GetX(k))));
        }

        lines.AddRange(asset.Skins.Select(s => $"skin {s.Name} {string.Join(',', s.Joints)} {Bits(s.InverseBindMatrices.SelectMany(m => Enumerable.Range(0, 16).Select(k => m.Elements[k])))}"));
        foreach (var clip in asset.SourceAnimations)
        {
            lines.Add($"clip {clip.Name} {string.Join(' ', clip.Channels)}");
            lines.AddRange(clip.Samplers.Select(s => $"sampler {s.Interpolation} {Bits(s.Times)} {Bits(s.Values)}"));
        }

        return lines;
    }

    private static string Describe(GltfAttribute a) =>
        $"attribute {a.Semantic} {a.ComponentType} x{a.Components} normalized {a.Normalized} sparse {a.SparseCount} {Bits(a.Values)}";

    private static string Bits(IEnumerable<float> values)
    {
        float[] all = [.. values];
        return $"{all.Length}:{Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes<float>(all)))}";
    }
}
