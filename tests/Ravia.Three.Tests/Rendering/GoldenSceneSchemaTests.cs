using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// <c>scenes.json</c> schema 2 (plan m10b F2b step 1): the shared texture dictionary, the 12 textured row-4 scenes
/// kept apart from the F1b/F2a goldens, and the C# builder wiring every map exactly as <c>golden.js</c> does. CPU only.
/// </summary>
public sealed class GoldenSceneSchemaTests
{
    private static readonly string[] Row4 =
    [
        "map_basic_uv_grid", "wrap_modes", "filters_nearest_mip", "alpha_map_test", "standard_orm_normal",
        "phong_specular_bump", "toon_gradient_3tone", "matcap_clay", "lambert_light_emissive",
        "physical_clearcoat_sheen_maps", "displacement_plane", "normal_map_double_side",
    ];

    private static Texture StubImage(string path)
    {
        Assert.True(File.Exists(path), path);
        return new Texture(new TextureImage(256, 256));
    }

    [Fact]
    public void Schema2_SplitsUntexturedAndTexturedScenes()
    {
        Assert.Equal(44, ((IEnumerable<object[]>)GoldenScenes.Names()).Count());
        Assert.Equal(Row4.Order(), ((IEnumerable<object[]>)GoldenScenes.TexturedNames()).Select(d => (string)d[0]).Order());
        foreach (string name in Row4)
        {
            Assert.True(File.Exists(Path.Combine(GoldenScenes.Directory, name + ".png")), name);
        }
    }

    [Fact]
    public void EveryReferencedTexture_IsDefinedAndItsFileExists()
    {
        foreach (GoldenScene scene in GoldenScenes.All)
        {
            foreach (string name in scene.Objects.Where(o => o.Material is not null).SelectMany(o => o.Material!.TextureNames()))
            {
                if (name.StartsWith('#'))
                {
                    Assert.NotNull(scene.EnvironmentSetup);
                    Assert.True(name is "#cube" or "#studio" or "#filtered" or "#room", name);
                }
                else
                {
                    Assert.True(GoldenScenes.Textures.ContainsKey(name), $"{scene.Name}: {name}");
                }
            }
        }

        foreach ((string name, GoldenTexture t) in GoldenScenes.Textures)
        {
            Assert.True(t.Src is not null ^ t.Data is not null, name);
            if (t.Src is { } src)
            {
                Assert.True(File.Exists(Path.Combine(GoldenScenes.Directory, src)), src);
            }
        }
    }

    [Theory]
    [MemberData(nameof(TexturedScenes))]
    public void TexturedScene_BuildsWithEveryMapAssigned(string name)
    {
        GoldenScene desc = GoldenScenes.Get(name);
        bool hasImages = desc.Objects.SelectMany(o => o.Material?.TextureNames() ?? []).Any(n => GoldenScenes.Textures[n].Src is not null);
        if (hasImages)
        {
            // Image textures need the loader the texture golden test plugs in.
            Assert.Throws<NotSupportedException>(() => GoldenScenes.Build(desc));
        }

        (Scene scene, _) = GoldenScenes.Build(desc, StubImage);
        var meshes = scene.Children.ToArray().OfType<Mesh>().ToList();
        Assert.Equal(desc.Objects.Count, meshes.Count);
        for (int i = 0; i < meshes.Count; i++)
        {
            Material material = meshes[i].Material!;
            int expected = desc.Objects[i].Material!.TextureNames().Count();
            int assigned = material.GetType().GetProperties().Count(p => p.PropertyType == typeof(Texture) && p.GetValue(material) is not null);
            Assert.Equal(expected, assigned);
        }
    }

    public static TheoryData<string> TexturedScenes() => GoldenScenes.TexturedNames();

    [Fact]
    public void TextureDescriptions_ConfigureTheTexture()
    {
        Texture xform = GoldenScenes.TextureOf(GoldenScenes.Textures["uv_grid_xform"], StubImage);
        Assert.Equal(ColorSpace.SRGB, xform.ColorSpace);
        Assert.Equal(ThreeConstants.RepeatWrapping, xform.WrapS);
        Assert.Equal(new Vector2(2, 2), xform.Repeat);
        Assert.Equal(new Vector2(0.1f, 0.2f), xform.Offset);
        Assert.Equal(new Vector2(0.5f, 0.5f), xform.Center);
        Assert.Equal(0.3f, xform.Rotation);
        Assert.Equal(1, xform.Version);

        Texture nearest = GoldenScenes.TextureOf(GoldenScenes.Textures["uv_grid_nearest"], StubImage);
        Assert.Equal(ThreeConstants.NearestFilter, nearest.MagFilter);
        Assert.Equal(ThreeConstants.NearestMipmapNearestFilter, nearest.MinFilter);
        Assert.Equal(1, GoldenScenes.TextureOf(GoldenScenes.Textures["ao_rings_uv1"], StubImage).Channel);

        var toon = Assert.IsType<DataTexture>(GoldenScenes.TextureOf(GoldenScenes.Textures["toon_3tone"], null));
        Assert.Equal(new byte[] { 80, 160, 255 }, toon.Image!.Data);
        Assert.Equal(ThreeConstants.RedFormat, toon.Format);
        Assert.Equal(ThreeConstants.NearestFilter, toon.MinFilter);

        var half = Assert.IsType<DataTexture>(GoldenScenes.TextureOf(new GoldenTexture(Data: [1, 0, 0, 1], Type: ThreeConstants.HalfFloatType, ColorSpace: "srgb-linear", FlipY: true, GenerateMipmaps: true, PremultiplyAlpha: true, Anisotropy: 4, WrapT: ThreeConstants.MirroredRepeatWrapping), null));
        Assert.Equal(ThreeConstants.HalfFloatType, half.Type);
        Assert.Equal(ColorSpace.LinearSRGB, half.ColorSpace);
        Assert.True(half.FlipY && half.GenerateMipmaps && half.PremultiplyAlpha);
        Assert.Equal(4, half.Anisotropy);
        Assert.Equal(ThreeConstants.MirroredRepeatWrapping, half.WrapT);
        Assert.IsType<float[]>(GoldenScenes.TextureOf(new GoldenTexture(Data: [1], Format: ThreeConstants.RedFormat, Type: ThreeConstants.FloatType), null).Image!.Data);
    }

    [Fact]
    public void Uv1Geometry_CopiesUv()
    {
        (Scene scene, _) = GoldenScenes.Build(GoldenScenes.Get("lambert_light_emissive"), StubImage);
        BufferGeometry plane = scene.Children.ToArray().OfType<Mesh>().First().Geometry;
        BufferAttribute uv = plane.GetAttribute("uv")!;
        BufferAttribute uv1 = plane.GetAttribute("uv1")!;
        Assert.NotSame(uv, uv1);
        Assert.Equal(uv.Count, uv1.Count);
        for (int i = 0; i < uv.Count; i++)
        {
            Assert.Equal(uv.GetX(i), uv1.GetX(i));
            Assert.Equal(uv.GetY(i), uv1.GetY(i));
        }
    }
}
