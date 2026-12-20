using Ravia.Three.Addons.Loaders;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

public sealed class SceneTests
{
    internal static byte[] Fixture(string name, [System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(file)!, "Fixtures", name));

    [Theory]
    [InlineData("""{"materials":[{"extensions":{"KHR_materials_unlit":false}}]}""")]
    [InlineData("""{"materials":[{"pbrMetallicRoughness":null}]}""")]
    [InlineData("""{"materials":[{"extensions":{"KHR_materials_ior":1}}]}""")]
    [InlineData("""{"cameras":[{"type":"perspective","perspective":{"yfov":1,"znear":1,"zfar":1.00000001}}]}""")]
    [InlineData("""{"cameras":[{"type":"orthographic","orthographic":{"xmag":1,"ymag":1,"znear":1,"zfar":1.00000001}}]}""")]
    public void InvalidSceneMetadataFailsBothEntryPoints(string fields)
    {
        using var loop = new DocumentTests.Loop();
        var bytes = System.Text.Encoding.UTF8.GetBytes("""{"asset":{"version":"2.0"},""" + fields[1..]);
        var loader = new GLTFLoader((_, _) => new MemoryStream(bytes, writable: false), loop.Manager);
        var document = loader.ParseAsync("asset://Demo/models/invalid.gltf");
        loop.Wait(() => document.IsCompleted);
        Assert.Equal("Malformed", Assert.IsType<GltfLoadException>(document.Exception!.InnerException).Code);
        Assert.Equal("Malformed", Assert.Throws<GltfLoadException>(() => LoadBytes(loop, "invalid.gltf", bytes)).Code);
    }

    [Theory]
    [InlineData("""{"type":"perspective","perspective":{"yfov":1,"znear":1e20,"zfar":2e20}}""")]
    [InlineData("""{"type":"perspective","perspective":{"yfov":1,"znear":1e-30,"zfar":2e-30}}""")]
    [InlineData("""{"type":"orthographic","orthographic":{"xmag":1e20,"ymag":1e20,"znear":0,"zfar":1}}""")]
    public void InvalidCameraProjectionFailsBeforePublication(string camera)
    {
        using var loop = new DocumentTests.Loop();
        var bytes = System.Text.Encoding.UTF8.GetBytes("""{"asset":{"version":"2.0"},"cameras":[""" + camera + "]}");
        Assert.Equal("Malformed", Assert.Throws<GltfLoadException>(() => LoadBytes(loop, "projection.gltf", bytes)).Code);
    }

    [Fact]
    public async Task SharedSceneSubscribersReportEachPrimitiveWarningOnce()
    {
        using var loop = new DocumentTests.Loop();
        using var read = new ManualResetEventSlim(false);
        var bytes = """
            {"asset":{"version":"2.0"},"nodes":[{"mesh":0}],"scenes":[{"nodes":[0]}],
             "accessors":[{"componentType":5126,"type":"VEC3","count":2,"min":[0,0,0],"max":[0,0,0]}],
             "meshes":[{"primitives":[{"attributes":{"POSITION":0},"mode":1}]}]}
            """u8.ToArray();
        var loader = new GLTFLoader((_, _) =>
        {
            if (!read.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            return new MemoryStream(bytes, writable: false);
        }, loop.Manager);
        const string address = "asset://Demo/models/lines.gltf";
        var first = loader.LoadAsync(address);
        var second = loader.LoadAsync(address);
        read.Set();
        loop.Wait(() => first.IsCompleted && second.IsCompleted);
        using var a = await first;
        using var b = await second;
        Assert.Contains("preserves mode 1", Assert.Single(a.Warnings));
        Assert.Equal(Assert.Single(a.Warnings), Assert.Single(b.Warnings));
    }

    [Fact]
    public void ExtensionOnlyTextureNeedsFallbackBeforePublication()
    {
        using var loop = new DocumentTests.Loop();
        var bytes = """
            {"asset":{"version":"2.0"},"extensionsUsed":["KHR_texture_basisu"],
             "textures":[{"extensions":{"KHR_texture_basisu":{"source":0}}}]}
            """u8.ToArray();
        var loader = new GLTFLoader((_, _) => new MemoryStream(bytes, writable: false), loop.Manager);
        var document = loader.ParseAsync("asset://Demo/models/unsupported.gltf");
        loop.Wait(() => document.IsCompleted);
        Assert.Equal("Malformed", Assert.IsType<GltfLoadException>(document.Exception!.InnerException).Code);
        Assert.Equal("Malformed", Assert.Throws<GltfLoadException>(() =>
            LoadBytes(loop, "unsupported.gltf", bytes)).Code);
    }

    internal static GltfAsset Load(DocumentTests.Loop loop, string name) => LoadBytes(loop, name, Fixture(name));

    internal static GltfAsset LoadBytes(DocumentTests.Loop loop, string name, byte[] bytes)
    {
        var loader = new GLTFLoader((_, _) => new MemoryStream(bytes, writable: false), loop.Manager);
        var task = loader.LoadAsync("asset://Demo/models/" + name);
        loop.Wait(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    [Fact]
    public void MatrixCameraAndPunctualLightsSurviveClone()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = LoadBytes(loop, "lights.gltf", """
            {"asset":{"version":"2.0"},"extensionsUsed":["KHR_lights_punctual"],
             "extensions":{"KHR_lights_punctual":{"lights":[
               {"type":"point","range":12,"intensity":3},
               {"type":"spot","spot":{"innerConeAngle":0.1,"outerConeAngle":0.4}}]}},
             "cameras":[{"type":"orthographic","orthographic":{"xmag":3,"ymag":2,"znear":0.1,"zfar":100}}],
             "nodes":[{"camera":0,"matrix":[-1,0,0,0,0,2,0,0,0,0,1,0,4,5,6,1]},
               {"extensions":{"KHR_lights_punctual":{"light":0}}},
               {"extensions":{"KHR_lights_punctual":{"light":1}}}],
             "scenes":[{"nodes":[0,1,2]}]}
            """u8.ToArray());
        using var copy = asset.Scene.Clone();
        asset.Dispose();
        var node = copy.Children[0];
        Assert.False(node.MatrixAutoUpdate);
        Assert.Equal(4f, node.Position.X);
        Assert.Equal(-1f, node.Matrix.Elements[0]);
        Assert.Equal(2f, node.Matrix.Elements[5]);
        var camera = Assert.IsType<OrthographicCamera>(node.Children[0]);
        Assert.Equal((-3f, 3f, 2f, -2f), (camera.Left, camera.Right, camera.Top, camera.Bottom));
        var point = Assert.IsType<PointLight>(copy.Children[1].Children[0]);
        Assert.Equal(12f, point.Distance);
        Assert.Equal(3f, point.Intensity);
        var spot = Assert.IsType<SpotLight>(copy.Children[2].Children[0]);
        Assert.Equal(0.75f, spot.Penumbra);
        Assert.Same(spot.Target, spot.Children[0]);
        Assert.Equal(-1f, spot.Target.Position.Z);
    }

    [Fact]
    public async Task CancellingLastSceneUnblocksSharedDocumentWhileImagePermitIsHeld()
    {
        using var loop = new DocumentTests.Loop();
        using var cancel = new CancellationTokenSource();
        using var read = new ManualResetEventSlim(false);
        var bytes = Fixture("bindings.glb");
        var loader = new GLTFLoader((_, _) =>
        {
            if (!read.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            return new MemoryStream(bytes, writable: false);
        }, loop.Manager);
        long retained = AssetWorker.Retained.Used;
        long transient = AssetWorker.Transient.Used;
        Assert.True(F3Admission.Heavy.Wait(0));
        try
        {
            const string address = "asset://Demo/models/bindings.glb";
            var parse = loader.ParseAsync(address);
            var scene = loader.LoadAsync(address, cancel.Token);
            read.Set();
            loop.Wait(() => AssetWorker.Retained.Used > retained &&
                AssetWorker.Transient.Used == AssetWorker.Transient.Limit, false);
            cancel.Cancel();
            loop.Wait(() => scene.IsCanceled && parse.IsCompleted);
            using var document = await parse;
            Assert.True(document.NodeCount > 0);
            Assert.Equal(transient, AssetWorker.Transient.Used);
        }
        finally
        {
            F3Admission.Heavy.Release();
        }
    }

    [Theory]
    [InlineData("scene.glb")]
    [InlineData("scene.gltf")]
    [InlineData("quantized.glb")]
    [InlineData("meshopt.glb")]
    public void TriangleStripKeepsSourceOrder(string name)
    {
        using var loop = new DocumentTests.Loop();
        using var asset = Load(loop, name);
        var mesh = Assert.IsType<GltfMesh>(asset.Scene.Children[0].Children[0]);
        Assert.Equal(new GltfSourceIds(0, 0, 0), mesh.SourceIds);
        Assert.Equal(6, mesh.Geometry.GetAttribute("position")!.Count);
        Assert.True(mesh.TryGetSourceFace(3, out var face));
        Assert.Equal(new GltfFace(1, 2, 1, 3, 2, 1, 3), face);
        Assert.False(mesh.TryGetSourceFace(1, out _));
        mesh.Geometry.SetAttribute("position", new Float32BufferAttribute(new float[18], 3));
        Assert.False(mesh.TryGetSourceFace(0, out _));
    }
}
