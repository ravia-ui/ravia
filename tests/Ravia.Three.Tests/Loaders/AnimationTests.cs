using Ravia.Three.Addons.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

public sealed class AnimationTests
{
    [Fact]
    public void FoxKeepsSourceJointsAndChannels()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "Fox.glb");
        var skin = Assert.Single(asset.Skins);
        Assert.Equal(24, skin.Joints.Count);
        Assert.Equal(24, skin.InverseBindMatrices.Count);
        Assert.Equal(new[] { "Survey", "Walk", "Run" }, asset.Animations.Select(x => x.Name));
        Assert.All(asset.Animations, clip => Assert.Equal(21, clip.Tracks.Count));
        Assert.All(asset.SourceAnimations, source => Assert.Equal(21, source.Channels.Count));
    }

    [Fact]
    public void ReparentedJointWarnsOnlyOnAffectedClone()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.LoadBytes(loop, "rig.gltf", Rig(6));
        var joint = asset.Scene.Children[1].Children[0];
        new Group().Add(joint);
        using var clone = asset.Scene.Clone();
        var copy = Assert.IsType<GltfMesh>(clone.Children[0].Children[0]);
        Assert.Null(copy.Bindings.Joints[1]);
        Assert.Contains("joint", Assert.Single(clone.CloneWarnings));
        Assert.Empty(asset.Scene.CloneWarnings);
    }

    private static byte[] Rig(int samples)
    {
        // Two triangles share the edge 0-2. Only source vertex 2 has a morph delta.
        var data = new byte[200];
        float[] positions = [0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 1];
        Buffer.BlockCopy(positions, 0, data, 0, 48);
        new byte[] { 0, 1, 2, 0, 2, 3 }.CopyTo(data, 48);
        data[56] = 2;
        BitConverter.GetBytes(0.5f).CopyTo(data, 68);
        data[80] = 1;
        for (int i = 0; i < 4; i++)
        {
            data[88 + 8 * i] = 255;
            data[89 + 8 * i] = 255;
        }

        BitConverter.GetBytes(1f).CopyTo(data, 124);
        for (int i = 0; i < 18; i++) BitConverter.GetBytes(i - 8f).CopyTo(data, 128 + 4 * i);
        const string model = """
            {"asset":{"version":"2.0"},"buffers":[{"uri":"data:application/octet-stream;base64,DATA","byteLength":200}],
             "bufferViews":[{"buffer":0,"byteLength":48},{"buffer":0,"byteOffset":48,"byteLength":6},
               {"buffer":0,"byteOffset":56,"byteLength":1},{"buffer":0,"byteOffset":60,"byteLength":12},
               {"buffer":0,"byteOffset":72,"byteLength":16},{"buffer":0,"byteOffset":88,"byteLength":32},
               {"buffer":0,"byteOffset":120,"byteLength":8},{"buffer":0,"byteOffset":128,"byteLength":72}],
             "accessors":[{"bufferView":0,"componentType":5126,"count":4,"type":"VEC3","min":[0,0,0],"max":[1,1,1]},
               {"bufferView":1,"componentType":5121,"count":6,"type":"SCALAR"},
               {"componentType":5126,"count":4,"type":"VEC3","min":[0,0,0],"max":[0,0,0.5],"sparse":{"count":1,
                 "indices":{"bufferView":2,"componentType":5121},"values":{"bufferView":3}}},
               {"bufferView":4,"componentType":5121,"count":4,"type":"VEC4"},
               {"bufferView":5,"componentType":5123,"normalized":true,"count":4,"type":"VEC4"},
               {"bufferView":6,"componentType":5126,"count":2,"type":"SCALAR","min":[0],"max":[1]},
               {"bufferView":7,"componentType":5126,"count":SAMPLES,"type":"VEC3"}],
             "scenes":[{"nodes":[0,1]}],"nodes":[{"mesh":0,"skin":0,"scale":[-1,1,1],"weights":[0.75]},
               {"children":[2]},{"rotation":[0,0,0,1]}],"skins":[{"joints":[1,2],"skeleton":1}],
             "meshes":[{"weights":[0.25],"extras":{"targetNames":["lift"]},"primitives":[{"indices":1,
               "attributes":{"POSITION":0,"JOINTS_0":3,"WEIGHTS_0":4},"targets":[{"POSITION":2}]}]}],
             "animations":[{"name":"bend","channels":[{"sampler":0,"target":{"node":2,"path":"translation"}}],
               "samplers":[{"input":5,"output":6,"interpolation":"CUBICSPLINE"}]}]}
            """;
        return System.Text.Encoding.UTF8.GetBytes(model.Replace("DATA", Convert.ToBase64String(data), StringComparison.Ordinal)
            .Replace("SAMPLES", samples.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }

    [Fact]
    public void MirroredHardEdgeExpandsSparseMorphAndSkinAndRetainsCubicTriples()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.LoadBytes(loop, "rig.gltf", Rig(6));
        var node = asset.Scene.Children[0];
        Assert.Equal(-1f, node.Scale.X);
        var mesh = Assert.IsType<GltfMesh>(node.Children[0]);
        Assert.Null(mesh.Geometry.Index);
        var normals = mesh.Geometry.GetAttribute("normal")!;
        Assert.Equal(6, normals.Count);
        Assert.Equal(1f, normals.GetZ(0));
        Assert.NotEqual(normals.GetZ(0), normals.GetZ(3));
        Assert.True(mesh.TryGetSourceFace(3, out var face));
        Assert.Equal(new GltfFace(1, 3, 4, 5, 0, 2, 3), face);
        var target = Assert.Single(mesh.MorphTargets);
        Assert.Equal("lift", target.Name);
        var delta = Assert.Single(target.Attributes);
        Assert.Equal(1, delta.SparseCount);
        Assert.Equal(18, delta.Values.Count);
        Assert.Equal(0.5f, delta.Values[8]);
        Assert.Equal(0.5f, delta.Values[14]);
        Assert.Equal(0f, delta.Values[17]);
        Assert.Equal(1f, mesh.Geometry.GetAttribute("skinIndex")!.GetX(4));
        Assert.Equal(1f, mesh.Geometry.GetAttribute("skinWeight")!.GetX(4));
        Assert.Same(asset.Scene.Children[1].Children[0], mesh.Bindings.Joints[1]);
        using var clone = asset.Scene.Clone();
        var copy = Assert.IsType<GltfMesh>(clone.Children[0].Children[0]);
        Assert.Same(clone.Children[1].Children[0], copy.Bindings.Joints[1]);
        copy.Bindings.Weights[0] = 0;
        Assert.Equal(0.75f, mesh.Bindings.Weights[0]);
        var clip = Assert.Single(asset.SourceAnimations);
        var sampler = Assert.Single(clip.Samplers);
        Assert.Equal("CUBICSPLINE", sampler.Interpolation);
        Assert.Equal(new[] { 0f, 1f }, sampler.Times);
        Assert.Equal(Enumerable.Range(-8, 18).Select(i => (float)i), sampler.Values);
        Assert.Equal("translation", Assert.Single(clip.Channels).Path);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void CubicTrackRejectsIncompleteTriples(int count)
    {
        using var loop = new DocumentTests.Loop();
        var failure = Assert.Throws<GltfLoadException>(() => SceneTests.LoadBytes(loop, "bad.gltf", Rig(count)));
        Assert.Equal("Malformed", failure.Code);
    }
}
