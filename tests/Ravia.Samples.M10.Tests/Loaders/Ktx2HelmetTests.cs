using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using Ravia.Samples.M10.Shared;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Loaders;
using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Samples.M10.Tests.Loaders;

/// <summary>
/// Plan m10c F3a-3 K13 and §11: the committed SciFiHelmet (CC0-1.0, <c>Assets/SciFiHelmet-astc.md</c> in the shared M10
/// sample) loads its four ASTC chains within their GPU bytes and keeps no texture bytes in CPU memory. The model has no
/// emissive map, so a map generated in code covers that slot.
/// </summary>
public sealed class Ktx2HelmetTests
{
    /// <summary>One 1024² ASTC 4×4 chain of 11 levels: Σ ceil(w/4)·ceil(h/4)·16 B.</summary>
    private const int ChainBytes = 1_398_128;

    private static readonly string[] s_roles = ["baseColor", "metallicRoughness", "normal", "occlusion"];

    private static readonly byte[] s_glb = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "SciFiHelmet-astc.glb"));

    /// <summary>The GLB's JSON and BIN chunks.</summary>
    private static (JsonObject Json, byte[] Bin) Chunks()
    {
        int text = BinaryPrimitives.ReadInt32LittleEndian(s_glb.AsSpan(12));
        int bin = BinaryPrimitives.ReadInt32LittleEndian(s_glb.AsSpan(20 + text));
        return (JsonNode.Parse(s_glb.AsSpan(20, text))!.AsObject(), s_glb.AsSpan(28 + text, bin).ToArray());
    }

    /// <summary>The model as a .gltf with a geometry .bin and the KTX2 images as sidecar files.</summary>
    private static Ktx2TestStore Files()
    {
        var store = new Ktx2TestStore();
        store.Files["models/helmet.glb"] = s_glb;
        (JsonObject json, byte[] bin) = Chunks();
        JsonArray views = json["bufferViews"]!.AsArray();
        JsonArray images = json["images"]!.AsArray();
        int geometry = (int)views[(int)images[0]!["bufferView"]!]!["byteOffset"]!;
        for (int i = images.Count - 1; i >= 0; i--)
        {
            int at = (int)images[i]!["bufferView"]!;
            JsonNode view = views[at]!;
            store.Files[$"models/ktx2/{s_roles[i]}.ktx2"] = bin.AsSpan((int)view["byteOffset"]!, (int)view["byteLength"]!).ToArray();
            images[i] = new JsonObject { ["uri"] = $"ktx2/{s_roles[i]}.ktx2", ["mimeType"] = "image/ktx2" };
            views.RemoveAt(at);
        }

        json["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = geometry, ["uri"] = "helmet.bin" });
        store.Files["models/helmet.bin"] = bin[..geometry];
        store.Files["models/helmet.gltf"] = Encoding.UTF8.GetBytes(json.ToJsonString());
        return store;
    }

    [Fact]
    public void ChainsParseWithTheirLevelsAndBlockBytes()
    {
        using var loop = new DocumentLoop();
        Ktx2TestStore store = Files();
        var loader = new KTX2Loader(store.Open, loop.Manager);
        long retained = AssetWorker.Retained.Used;
        foreach (string role in s_roles)
        {
            CompressedTexture texture = Ktx2TestSupport.Load(loop, loader, $"models/ktx2/{role}.ktx2");
            Assert.Equal((1024, 1024, 11), (texture.Image!.Width, texture.Image.Height, texture.LevelCount));
            Assert.Equal(role == "baseColor" ? ColorSpace.SRGB : ColorSpace.NoColorSpace, texture.ColorSpace);
            Assert.Equal(Ravia.Three.CompressedTextureFormat.Astc4x4, texture.CompressedFormat);
            Assert.Equal(ChainBytes, texture.Source.Compressed!.Data!.Length);

            // Texture.Dispose frees GPU resources only (three.js); a never-uploaded chain keeps its CPU bytes until it
            // is uploaded, dropped or finalized, so drop it to return the charge.
            texture.Dispose();
            texture.Source.Compressed.Drop();
        }

        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    /// <summary>
    /// Every chain frees its own CPU copy after upload, and each image has a re-open recipe (the GLB's BIN range or the
    /// sidecar file, plan K12): construction frees the document sections holding the KTX2 payloads, so no texture byte
    /// stays in retained CPU memory (§11). What remains is the geometry, which the ledger charges twice
    /// (accessor arrays and attributes): the .bin section of a .gltf goes too. "phone" is the split the M10 routes load on
    /// phones (<see cref="SciFiHelmet"/>). The slack is a third of one chain.
    /// </summary>
    [MacOsGoldenTheory]
    [InlineData("helmet.glb")]
    [InlineData("helmet.gltf")]
    [InlineData("phone")]
    public void TheModelUploadsFourAstcChainsWithinTheirGpuBytes(string model)
    {
        const int GeometryCopies = 2;
        const long GeometryBytes = 3_643_848;
        using var rig = new ThreeTestRig(64, 64);
        using var loop = new DocumentLoop();
        Ktx2TestStore store = Files();
        ModelAssetOpen open = model == "phone" ? SciFiHelmet.Open : store.Open;
        var gltf = new GLTFLoader(open, loop.Manager).SetKTX2Loader(new KTX2Loader(open, loop.Manager));
        gltf.DetectSupport(rig.Renderer);
        long retained = AssetWorker.Retained.Used;
        var task = gltf.LoadAsync(model == "phone" ? SciFiHelmet.Uri : "asset://Demo/models/" + model);
        loop.Wait(() => task.IsCompleted);
        using (GltfAsset asset = task.GetAwaiter().GetResult())
        {
            var material = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]);
            var scene = new Scene();
            scene.Add(asset.Scene);
            var camera = new PerspectiveCamera(45, 1, 0.1f, 10);
            camera.Position.Set(0, 0, 4);
            rig.RenderWarm(scene, camera);
            for (int i = 0; i < 400 && rig.Renderer.Info.Memory.TextureBytes != 4 * ChainBytes; i++)
            {
                loop.Wait(() => !loop.HasPendingPost);
                rig.Frame();
                Thread.Sleep(1);
            }

            // The committing frames free each chain's CPU bytes once its upload is submitted (K12 recipe source).
            for (int i = 0; i < 60; i++)
            {
                loop.Wait(() => !loop.HasPendingPost);
                rig.Frame();
                Thread.Sleep(1);
            }

            Assert.Equal(0, rig.Renderer.Info.Render.Errors);
            Assert.Equal(4, rig.Renderer.Info.Memory.Textures);
            Assert.Equal(4 * ChainBytes, rig.Renderer.Info.Memory.TextureBytes);
            Assert.False(rig.Renderer.Info.Memory.TexturesOverBudget);
            Assert.Null(material.EmissiveMap);
            foreach (Texture? texture in new Texture?[] { material.Map, material.NormalMap, material.AoMap, material.RoughnessMap, material.MetalnessMap })
            {
                CompressedChain chain = Assert.IsType<CompressedTexture>(texture).Source.Compressed!;
                Assert.Equal((null, 0L), (chain.Data, chain.Charged));
            }

            long after = AssetWorker.Retained.Used - retained;
            Console.WriteLine($"helmet {model}: GPU textures {rig.Renderer.Info.Memory.TextureBytes} B, retained CPU after upload {after} B");
            Assert.InRange(after, 0, (GeometryCopies * GeometryBytes) + (ChainBytes / 3));
            scene.Remove(asset.Scene);
        }

        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    /// <summary>An emissive ASTC map lights an unlit black surface with its stored sRGB colour.</summary>
    [MacOsGoldenFact]
    public void AnEmissiveAstcMapGlowsWithoutLights()
    {
        using var rig = new ThreeTestRig(32, 32);
        using var loop = new DocumentLoop();
        var store = new Ktx2TestStore();
        store.Files["models/glow.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.AstcSrgb, 8, 8, 4, 201, 65, 33).Bytes();
        store.Files["models/glow.gltf"] = Encoding.UTF8.GetBytes("""
            {"asset":{"version":"2.0"},"extensionsUsed":["KHR_texture_basisu"],"extensionsRequired":["KHR_texture_basisu"],
             "images":[{"uri":"glow.ktx2"}],"textures":[{"extensions":{"KHR_texture_basisu":{"source":0}}}],
             "materials":[{"pbrMetallicRoughness":{"baseColorFactor":[0,0,0,1]},"emissiveFactor":[1,1,1],"emissiveTexture":{"index":0}}]}
            """);
        var gltf = new GLTFLoader(store.Open, loop.Manager).SetKTX2Loader(new KTX2Loader(store.Open, loop.Manager));
        var task = gltf.LoadAsync("asset://Demo/models/glow.gltf");
        loop.Wait(() => task.IsCompleted);
        using GltfAsset asset = task.GetAwaiter().GetResult();
        var material = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]);
        Assert.Equal(ColorSpace.SRGB, Assert.IsType<CompressedTexture>(material.EmissiveMap).ColorSpace);
        var plane = new PlaneGeometry(4, 4);
        var scene = new Scene();
        scene.Add(new Mesh(plane, material));
        var camera = new PerspectiveCamera(45, 1, 0.1f, 10);
        camera.Position.Set(0, 0, 2);
        rig.RenderWarm(scene, camera);
        for (int i = 0; i < 200 && rig.Centre[0] < 199; i++)
        {
            loop.Wait(() => !loop.HasPendingPost);
            rig.Frame();
            Thread.Sleep(1);
        }

        byte[] pixel = rig.Centre;
        Assert.InRange(pixel[0], 199, 203);
        Assert.InRange(pixel[1], 63, 67);
        Assert.InRange(pixel[2], 31, 35);
    }
}
