using System.Text;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

/// <summary>
/// Plan m10c F3a-3 step 3a.4: KHR_texture_basisu. Precompressed KTX2 payloads load as a warned Ravia superset and
/// sRGB/linear uses share one chain; Basis payloads (step 3b) transcode without a warning; an unsupported Basis payload
/// falls back to the ordinary source with a warning or fails
/// with UnsupportedFormat (no source, or the extension required); a KTX2 image used as an ordinary source is malformed.
/// </summary>
public sealed class Ktx2GltfTests
{
    private static readonly byte[] Png = SceneTests.Fixture("transparent.png");

    private static string Json(string textures, bool required = false, string? ktx2Uri = null) => """
        {"asset":{"version":"2.0"},"extensionsUsed":["KHR_texture_basisu"],REQUIRED
         "scenes":[{"nodes":[0]}],"nodes":[{"mesh":0}],
         "images":[{"uri":"KTX2"},{"uri":"data:image/png;base64,PNG"}],"textures":TEXTURES,
         "accessors":[{"type":"VEC3","componentType":5126,"count":3,"min":[0,0,0],"max":[0,0,0]},
                      {"type":"VEC2","componentType":5126,"count":3}],
         "meshes":[{"primitives":[{"material":0,"attributes":{"POSITION":0,"TEXCOORD_0":1}}]}],
         "materials":[{"pbrMetallicRoughness":{"baseColorTexture":{"index":0}},"normalTexture":{"index":1}}]}
        """.Replace("REQUIRED", required ? "\"extensionsRequired\":[\"KHR_texture_basisu\"]," : string.Empty, StringComparison.Ordinal)
        .Replace("TEXTURES", textures, StringComparison.Ordinal)
        .Replace("KTX2", ktx2Uri ?? "albedo.ktx2", StringComparison.Ordinal)
        .Replace("PNG", Convert.ToBase64String(Png), StringComparison.Ordinal);

    private const string Shared = """[{"extensions":{"KHR_texture_basisu":{"source":0}}},{"source":1,"extensions":{"KHR_texture_basisu":{"source":0}}}]""";
    private const string WithSource = """[{"source":1,"extensions":{"KHR_texture_basisu":{"source":0}}},{"source":1}]""";
    private const string NoSource = """[{"extensions":{"KHR_texture_basisu":{"source":0}}},{"source":1}]""";

    private static Task<GltfAsset> Start(DocumentTests.Loop loop, string json, byte[] ktx2, bool withKtx2 = true)
    {
        var store = new Ktx2Tests.Store();
        store.Files["models/m.gltf"] = Encoding.UTF8.GetBytes(json);
        store.Files["models/albedo.ktx2"] = ktx2;
        var gltf = new GLTFLoader(store.Open, loop.Manager);
        if (withKtx2) gltf.SetKTX2Loader(new KTX2Loader(store.Open, loop.Manager));
        var task = gltf.LoadAsync("asset://Demo/models/m.gltf");
        loop.Wait(() => task.IsCompleted);
        return task;
    }

    private static GltfAsset Load(DocumentTests.Loop loop, string json, byte[] ktx2, bool withKtx2 = true) =>
        Start(loop, json, ktx2, withKtx2).GetAwaiter().GetResult();

    private static string Fails(DocumentTests.Loop loop, string json, byte[] ktx2, bool withKtx2 = true) =>
        Assert.Throws<GltfLoadException>(() => Start(loop, json, ktx2, withKtx2).GetAwaiter().GetResult()).Code;

    private static byte[] Astc() => Ktx2Fixture.Solid(Ktx2Fixture.AstcSrgb, 8, 8, 4, 201, 65, 33).Bytes();

    private static byte[] Basis() => BasisFixture.Uastc(8, 8, 1, 0, 1, 1, 1, layers: 2);

    [Fact]
    public void PrecompressedPayloadsAreAWarnedSupersetSharingOneChain()
    {
        using var loop = new DocumentTests.Loop();
        long retained = AssetWorker.Retained.Used;
        using (var asset = Load(loop, Json(Shared), Astc()))
        {
            var material = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]);
            var map = Assert.IsType<CompressedTexture>(material.Map);
            var normal = Assert.IsType<CompressedTexture>(material.NormalMap);
            Assert.Same(map.Source, normal.Source);
            Assert.Equal(ColorSpace.SRGB, map.ColorSpace);
            Assert.Equal(ColorSpace.NoColorSpace, normal.ColorSpace);
            Assert.Equal(CompressedTextureFormat.Astc4x4, map.CompressedFormat);
            Assert.Equal(4, map.LevelCount);
            Assert.False(map.FlipY);
            Assert.Single(asset.Warnings, w => w.Contains("non-standard KTX2 payload (ASTC 4x4)", StringComparison.Ordinal));
            Assert.DoesNotContain(asset.Warnings, w => w.Contains("preserved without interpretation", StringComparison.Ordinal));
            Assert.True(AssetWorker.Retained.Used > retained);
            Assert.NotNull(map.Source.Compressed!.Data);
        }

        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    [Fact]
    public void RequiredExtensionWithAPrecompressedPayloadLoads()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = Load(loop, Json(NoSource, required: true), Astc());
        Assert.IsType<CompressedTexture>(Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map);
    }

    [Fact]
    public void KtxDataUrisLoadEmbedded()
    {
        using var loop = new DocumentTests.Loop();
        string uri = "data:image/ktx2;base64," + Convert.ToBase64String(Astc());
        using (var asset = Load(loop, Json(NoSource, ktx2Uri: uri), []))
            Assert.IsType<CompressedTexture>(Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map);

        Assert.Equal("InvalidDataUri", Fails(loop, Json(NoSource, ktx2Uri: "data:image/ktx2;base64," + Convert.ToBase64String(Png)), []));
    }

    [Fact]
    public void BasisPayloadsTranscodeAsStandardKhrTextureBasisu()
    {
        using var loop = new DocumentTests.Loop();
        long retained = AssetWorker.Retained.Used;
        using (var asset = Load(loop, Json(Shared, required: true), BasisFixture.Uastc(8, 8, 4, 2, 201, 65, 33)))
        {
            var material = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]);
            var map = Assert.IsType<CompressedTexture>(material.Map);
            var normal = Assert.IsType<CompressedTexture>(material.NormalMap);
            Assert.Same(map.Source, normal.Source);
            CompressedChain chain = map.Source.Compressed!;
            Assert.True(chain.Transcoded);
            Assert.True(chain.UpgradePending, "A pre-ready glTF Basis image re-reads its document for the device.");
            Assert.Equal((CompressedTextureFormat.Rgba8, 4), (map.CompressedFormat, map.LevelCount));
            Assert.DoesNotContain(asset.Warnings, w => w.Contains("non-standard", StringComparison.Ordinal));
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    [Fact]
    public void BasisPayloadsFallBackToTheOrdinarySourceOrFail()
    {
        using var loop = new DocumentTests.Loop();
        using (var asset = Load(loop, Json(WithSource), Basis()))
        {
            var map = Assert.IsAssignableFrom<Texture>(Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map);
            Assert.IsNotType<CompressedTexture>(map);
            Assert.Single(asset.Warnings, w => w.Contains("uses its ordinary source", StringComparison.Ordinal));
        }

        Assert.Equal("UnsupportedFormat", Fails(loop, Json(NoSource), Basis()));
        Assert.Equal("UnsupportedFormat", Fails(loop, Json(WithSource, required: true), Basis()));
    }

    private const string FallbackOnly = """[{"source":1,"extensions":{"KHR_texture_basisu":{"source":0}}},{"source":1,"extensions":{"KHR_texture_basisu":{"source":0}}}]""";

    /// <summary>
    /// The PNG is only the fallback of textures that use the KTX2 image: it is never decoded, so its pixels do not sit in
    /// the transient partition (no map would ever upload them) and refuse the next load.
    /// </summary>
    [MacOsGoldenFact]
    public void AnUnusedFallbackIsNotDecodedAndASecondAssetLoadsAfterOneRender()
    {
        using var loop = new DocumentTests.Loop();
        using var rig = new ThreeTestRig(8, 8);
        long transient = AssetWorker.Transient.Used;
        using var first = Load(loop, Json(FallbackOnly), Astc());
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial
        {
            Map = Assert.IsType<CompressedTexture>(Assert.IsType<MeshStandardMaterial>(first.Materials[0]).Map),
        });
        rig.RenderWarm(scene, camera);
        Assert.Equal(transient, AssetWorker.Transient.Used);
        using var second = Load(loop, Json(FallbackOnly), Astc());
        Assert.IsType<CompressedTexture>(Assert.IsType<MeshStandardMaterial>(second.Materials[0]).Map);
        Assert.Equal(transient, AssetWorker.Transient.Used);
    }

    [Fact]
    public void AnOrdinaryImageAnyTextureUsesOrNoTextureNamesIsStillDecoded()
    {
        using var loop = new DocumentTests.Loop();
        long transient = AssetWorker.Transient.Used;
        using (var asset = Load(loop, Json(WithSource), Astc()))
        {
            var material = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]);
            Assert.IsType<CompressedTexture>(material.Map);
            Assert.IsNotType<CompressedTexture>(material.NormalMap);
            Assert.NotNull(material.NormalMap!.Source.Imported);
            Assert.True(AssetWorker.Transient.Used > transient);
        }

        string unnamed = """[{"extensions":{"KHR_texture_basisu":{"source":0}}},{"extensions":{"KHR_texture_basisu":{"source":0}}}]""";
        using (Load(loop, Json(unnamed), Astc())) Assert.True(AssetWorker.Transient.Used > transient);
        Assert.Equal(transient, AssetWorker.Transient.Used);
    }

    [Fact]
    public void WithoutAKtx2LoaderTheOrdinarySourceIsUsed()
    {
        using var loop = new DocumentTests.Loop();
        using (var asset = Load(loop, Json(WithSource), Astc(), withKtx2: false))
        {
            Assert.IsNotType<CompressedTexture>(Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map);
            Assert.Contains(asset.Warnings, w => w.Contains("uses its ordinary source", StringComparison.Ordinal));
        }

        Assert.Equal("UnsupportedFormat", Fails(loop, Json(NoSource), Astc(), withKtx2: false));
    }

    [Fact]
    public void MalformedPayloadsAndKtx2OrdinarySourcesFail()
    {
        using var loop = new DocumentTests.Loop();
        byte[] truncated = Astc()[..120];
        Assert.Equal("Malformed", Fails(loop, Json(WithSource), truncated));
        Assert.Equal("Malformed", Fails(loop, Json("""[{"source":0},{"source":1}]"""), Astc()));
    }

    [Fact]
    public void DetectSupportForwardsToTheKtx2Loader()
    {
        using var loop = new DocumentTests.Loop();
        var store = new Ktx2Tests.Store();
        using var renderer = new WebGPURenderer();
        var ktx2 = new KTX2Loader(store.Open, loop.Manager);
        var gltf = new GLTFLoader(store.Open, loop.Manager);
        Assert.Same(gltf, gltf.DetectSupport(renderer));
        Assert.Same(gltf, gltf.SetKTX2Loader(ktx2).DetectSupport(renderer));
        Assert.Throws<ArgumentNullException>(() => gltf.DetectSupport(null!));
        Assert.Same(gltf, gltf.SetKTX2Loader(null));
    }
}
