using System.Text.Json;
using Ravia.Testing;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

public sealed class SceneGoldenTests
{
    [MacOsGoldenFact]
    public void ImportedPanelMatchesWebGpu()
    {
        Assert.True(GoldenRender.CanRun(out string reason), reason);
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "scene.glb");
        var description = new GoldenScene("scene", [512, 512],
            new GoldenCamera("Perspective", [50, 1, 0.1f, 2000], [0, 0, 5]), [], Clear: new GoldenClear(0, 1));
        var golden = RgbaImage.LoadPng(GoldenPath());
        var actual = GoldenRender.Render(description, scene => scene.Add(asset.Scene));
        var limit = GoldenThreshold.Default;
        var diff = PerceptualDiff.Compare(golden, actual, GoldenRender.Background, limit.DeltaE);
        Assert.True(diff.FailingRatio <= limit.FailingRatio, diff.ToString());
    }

    private static string GoldenPath([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.Combine(Path.GetDirectoryName(file)!, "Goldens", "scene.png");

    [Theory]
    [InlineData("scene.gltf")]
    [InlineData("scene.glb")]
    [InlineData("meshopt.glb")]
    [InlineData("quantized.glb")]
    [InlineData("bindings.glb")]
    [InlineData("Fox.glb")]
    public void ReferenceTopologyAndClips(string name)
    {
        using var expected = JsonDocument.Parse(SceneTests.Fixture("expected.json"));
        var model = expected.RootElement.GetProperty(name);
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, name);
        asset.Scene.UpdateMatrixWorld(true);
        var nodes = new List<Group>();
        CollectNodes(asset.Scene, nodes);
        var hierarchy = model.GetProperty("nodes");
        Assert.Equal(hierarchy.GetArrayLength(), nodes.Count);
        var byId = new Dictionary<int, Group>();
        for (int i = 0; i < nodes.Count; i++)
        {
            var entry = hierarchy[i];
            int parent = entry.GetProperty("parent").GetInt32();
            Assert.Same(parent < 0 ? asset.Scene : byId[parent], nodes[i].Parent);
            byId.Add(entry.GetProperty("id").GetInt32(), nodes[i]);
            var local = entry.GetProperty("local");
            for (int k = 0; k < 16; k++)
                Assert.InRange(MathF.Abs(local[k].GetSingle() - nodes[i].Matrix.Elements[k]), 0, 0.00001f);
        }

        var meshes = new List<GltfMesh>();
        Collect(asset.Scene, meshes);
        var references = model.GetProperty("meshes");
        Assert.Equal(references.GetArrayLength(), meshes.Count);
        for (int i = 0; i < meshes.Count; i++)
        {
            var mesh = meshes[i];
            var reference = references[i];
            if (reference.TryGetProperty("mesh", out var id)) Assert.Equal(id.GetInt32(), mesh.SourceIds.Mesh);
            if (reference.TryGetProperty("primitive", out var part)) Assert.Equal(part.GetInt32(), mesh.SourceIds.Primitive);
            var vertices = reference.GetProperty("vertices");
            var faces = reference.GetProperty("faces");
            Assert.Same(byId[mesh.SourceIds.Node], mesh.Parent);
            var position = mesh.Geometry.GetAttribute("position")!;
            int count = reference.GetProperty("vertexCount").GetInt32();
            int indices = reference.GetProperty("indexCount").GetInt32();
            Assert.True(count > 0);
            Assert.Equal(count, mesh.Attributes.Single(a => a.Semantic == "POSITION").Count);
            Assert.Equal(indices == 0 ? count : indices, mesh.Geometry.Index?.Count ?? position.Count);
            CheckMaterial(asset.Materials[reference.GetProperty("materialIndex").GetInt32()], reference);
            if (name == "Fox.glb")
            {
                Assert.Equal(count, position.Count);
                Assert.Equal(indices, mesh.Geometry.Index?.Count ?? 0);
                var uv = mesh.Geometry.GetAttribute("uv")!;
                foreach (var sample in reference.GetProperty("samples").EnumerateArray())
                {
                    int vertex = sample.GetProperty("index").GetInt32();
                    var point = sample.GetProperty("point");
                    Assert.Equal(point[0].GetSingle(), position.GetX(vertex));
                    Assert.Equal(point[1].GetSingle(), position.GetY(vertex));
                    Assert.Equal(point[2].GetSingle(), position.GetZ(vertex));
                    Assert.Equal(sample.GetProperty("uv")[0].GetSingle(), uv.GetX(vertex));
                    Assert.Equal(sample.GetProperty("uv")[1].GetSingle(), uv.GetY(vertex));
                }

                var joints = reference.GetProperty("joints");
                Assert.Equal(joints.GetArrayLength(), mesh.Bindings.Joints.Count);
                for (int j = 0; j < mesh.Bindings.Joints.Count; j++)
                    Assert.Same(byId[joints[j].GetInt32()], mesh.Bindings.Joints[j]);
                continue;
            }
            Assert.Equal(faces.GetArrayLength(), mesh.Geometry.Index?.Count ?? position.Count);
            for (int first = 0; first < faces.GetArrayLength(); first += 3)
            {
                Assert.True(mesh.TryGetSourceFace(first, out var face));
                // Three may use a cyclically equivalent first corner on odd strip faces.
                int rotation = 0;
                while (rotation < 3 && faces[first + rotation].GetInt32() != face.A) rotation++;
                Assert.InRange(rotation, 0, 2);
                for (int j = 0; j < 3; j++)
                {
                    int vertex = faces[first + (rotation + j) % 3].GetInt32();
                    Assert.Equal(vertex, j == 0 ? face.A : j == 1 ? face.B : face.C);
                    int corner = mesh.Geometry.Index is { } index ? (int)index.GetX(first + j) : first + j;
                    var point = vertices[vertex];
                    Assert.Equal(point[0].GetSingle(), position.GetX(corner), 5);
                    Assert.Equal(point[1].GetSingle(), position.GetY(corner), 5);
                    Assert.Equal(point[2].GetSingle(), position.GetZ(corner), 5);
                }
            }
        }

        Assert.Equal(model.GetProperty("cameras").GetArrayLength(), asset.Cameras.Count);
        var clips = model.GetProperty("clips");
        Assert.Equal(clips.GetArrayLength(), asset.SourceAnimations.Count);
        for (int i = 0; i < asset.SourceAnimations.Count; i++)
        {
            Assert.Equal(clips[i].GetProperty("name").GetString(), asset.SourceAnimations[i].Name);
            var clip = asset.SourceAnimations[i];
            Assert.Equal(clips[i].GetProperty("channels").GetInt32(), clip.Channels.Count);
            var tracks = clips[i].GetProperty("tracks");
            for (int j = 0; j < clip.Channels.Count; j++)
            {
                var channel = clip.Channels[j];
                Assert.Equal(tracks[j].GetProperty("node").GetInt32(), channel.Node);
                var sampler = clip.Samplers[channel.Sampler];
                string property = channel.Path switch { "rotation" => "quaternion", "translation" => "position", _ => channel.Path };
                Assert.Equal(tracks[j].GetProperty("path").GetString(), property);
                Assert.Equal(tracks[j].GetProperty("keys").GetInt32(), sampler.Times.Count);
                Assert.Equal(tracks[j].GetProperty("first").GetSingle(), sampler.Times[0]);
                Assert.Equal(tracks[j].GetProperty("last").GetSingle(), sampler.Times[^1]);
                Assert.Equal(tracks[j].GetProperty("value").GetSingle(), sampler.Values[0], 5);
            }
        }
    }

    private static void CheckMaterial(Material material, JsonElement reference)
    {
        Assert.Equal(reference.GetProperty("material").GetString(), material.Type);
        Assert.Equal(reference.GetProperty("side").GetInt32(), (int)material.Side);
        Assert.Equal(reference.GetProperty("alphaTest").GetSingle(), material.AlphaTest);
        if (!reference.TryGetProperty("map", out var colorSpace)) return;
        var map = Assert.IsType<MeshStandardMaterial>(material).Map!;
        Assert.Equal("srgb", colorSpace.GetString());
        Assert.Equal(ColorSpace.SRGB, map.ColorSpace);
        Assert.Equal(reference.GetProperty("channel").GetInt32(), map.Channel);
        Assert.Equal(reference.GetProperty("rotation").GetSingle(), map.Rotation);
        Assert.Equal(reference.GetProperty("offset")[0].GetSingle(), map.Offset.X);
        Assert.Equal(reference.GetProperty("offset")[1].GetSingle(), map.Offset.Y);
        Assert.Equal(reference.GetProperty("repeat")[0].GetSingle(), map.Repeat.X);
        Assert.Equal(reference.GetProperty("repeat")[1].GetSingle(), map.Repeat.Y);
    }

    private static void CollectNodes(Group parent, List<Group> nodes)
    {
        foreach (var child in parent.Children)
        {
            if (child is not Group node) continue;
            nodes.Add(node);
            CollectNodes(node, nodes);
        }
    }

    private static void Collect(Object3D node, List<GltfMesh> result)
    {
        if (node is GltfMesh mesh) result.Add(mesh);
        foreach (var child in node.Children) Collect(child, result);
    }
}
