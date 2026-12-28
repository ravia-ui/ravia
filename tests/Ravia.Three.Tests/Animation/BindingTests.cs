using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Animation;

/// <summary>Which object a track means, when it is looked up, and what it leaves behind.</summary>
public sealed class BindingTests
{
    // One clip "Move" moves the last node from (0, 0, 0) to (5, 6, 7) within a second.
    private static byte[] File(params string[] nodes)
    {
        float[] floats = [0, 1, 0, 0, 0, 5, 6, 7];
        var bytes = new byte[32];
        Buffer.BlockCopy(floats, 0, bytes, 0, 32);
        string data = Convert.ToBase64String(bytes), list = string.Join(',', nodes.Select(static n => $$"""{"name":"{{n}}"}"""));
        return Encoding.UTF8.GetBytes($$$"""
            {"asset":{"version":"2.0"},"scenes":[{"nodes":[{{{string.Join(',', Enumerable.Range(0, nodes.Length))}}}]}],"nodes":[{{{list}}}],
             "buffers":[{"uri":"data:application/octet-stream;base64,{{{data}}}","byteLength":32}],
             "bufferViews":[{"buffer":0,"byteLength":8},{"buffer":0,"byteOffset":8,"byteLength":24}],
             "accessors":[{"bufferView":0,"componentType":5126,"count":2,"type":"SCALAR","min":[0],"max":[1]},
               {"bufferView":1,"componentType":5126,"count":2,"type":"VEC3"}],
             "animations":[{"name":"Move","samplers":[{"input":0,"output":1}],
               "channels":[{"sampler":0,"target":{"node":{{{nodes.Length - 1}}},"path":"translation"}}]}]}
            """);
    }

    [Fact]
    public void AClipFromAnotherFileFindsNodesByName()
    {
        using var loop = new DocumentTests.Loop();
        using GltfAsset model = SceneTests.LoadBytes(loop, "a.gltf", File("Left Arm.1", "Leg", "Head"));
        using GltfAsset moves = SceneTests.LoadBytes(loop, "b.gltf", File("Head", "Left Arm.1"));
        var mixer = new AnimationMixer(model.Scene);
        mixer.ClipAction(moves.Animations[0]).Play();
        mixer.Update(.5);
        Assert.Empty(mixer.UnresolvedTracks);
        Assert.Equal((2.5f, 0f, 0f), (Node(model, 0).Position.X, Node(model, 1).Position.X, Node(model, 2).Position.X));
    }

    [Fact]
    public void RepeatedNamesAreToldApartInEveryScene()
    {
        using var loop = new DocumentTests.Loop();
        using GltfAsset hero = SceneTests.LoadBytes(loop, "hero.gltf", File("Same", "Same"));
        using GltfAsset other = SceneTests.LoadBytes(loop, "other.gltf", File("Same", "Same"));
        using GltfScene copy = hero.Scene.Clone();
        AnimationClip clip = hero.Animations[0];
        Assert.Equal("Same_1.position", clip.Tracks[0].Name);
        Assert.Equal("Same", Node(hero, 1).Name);
        Play(new AnimationMixer(new AnimationObjectGroup(hero.Scene, copy)));
        Assert.Equal((0f, 2.5f), (Node(hero, 0).Position.X, Node(hero, 1).Position.X));
        Assert.Equal((0f, 2.5f), (copy.Children[0].Position.X, copy.Children[1].Position.X));
        Play(new AnimationMixer(other.Scene));
        Assert.Equal((0f, 2.5f), (Node(other, 0).Position.X, Node(other, 1).Position.X));

        // Below the first node there is no second one.
        var part = new AnimationMixer(Node(hero, 0));
        Play(part);
        Assert.Equal(0, Node(hero, 0).Position.X);
        Assert.Equal(["Same_1.position"], part.UnresolvedTracks);

        void Play(AnimationMixer mixer)
        {
            mixer.ClipAction(clip).Play();
            mixer.Update(.5);
        }
    }

    [Fact]
    public void ANumberThatAFileUsesItselfIsSkipped()
    {
        using var loop = new DocumentTests.Loop();
        using GltfAsset asset = SceneTests.LoadBytes(loop, "a.gltf", File("Same", "Same", "Same_1"));
        Assert.Equal("Same_1_1.position", asset.Animations[0].Tracks[0].Name);
        new AnimationMixer(asset.Scene).ClipAction(asset.Animations[0]).Play().Mixer.Update(.5);
        Assert.Equal((0f, 2.5f), (Node(asset, 1).Position.X, Node(asset, 2).Position.X));
    }

    [Fact]
    public void NodesWithoutANameAreFoundInTheirOwnFileOnly()
    {
        using var loop = new DocumentTests.Loop();
        using GltfAsset own = SceneTests.LoadBytes(loop, "own.gltf", File("", "..."));
        using GltfAsset other = SceneTests.LoadBytes(loop, "other.gltf", File("", "..."));
        AnimationMixer mixer = new(own.Scene), stranger = new(other.Scene);
        mixer.ClipAction(own.Animations[0]).Play();
        stranger.ClipAction(own.Animations[0]).Play();
        mixer.Update(.5);
        stranger.Update(.5);
        Assert.Equal((2.5f, 0f), (Node(own, 1).Position.X, Node(other, 1).Position.X));
        Assert.Single(stranger.UnresolvedTracks);
    }

    [Fact]
    public void NamesAreGivenInTheOrderOfThreeJs()
    {
        // Expected names: r186 with the same file.
        string json = """
            {"asset":{"version":"2.0"},"extensionsUsed":["KHR_lights_punctual"],
             "scenes":[{"name":"Panel","nodes":[0,2]}],
             "nodes":[{"name":"Body","mesh":0,"camera":0,"extensions":{"KHR_lights_punctual":{"light":0}},"children":[1]},
               {"name":"Head"},{"name":"Panel"}],
             "cameras":[{"name":"Head","type":"perspective","perspective":{"yfov":1,"znear":1}}],
             "extensions":{"KHR_lights_punctual":{"lights":[{"name":"Head","type":"point"}]}},
             "meshes":[{"name":"Head","primitives":[{"attributes":{"POSITION":0}}]}],
             "buffers":[{"uri":"data:application/octet-stream;base64,AAAAAAAAAAAAAAAAAACAPwAAAAAAAAAAAAAAAAAAgD8AAAAA","byteLength":36}],
             "bufferViews":[{"buffer":0,"byteLength":36}],
             "accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3","min":[0,0,0],"max":[1,1,0]}]}
            """;
        using var loop = new DocumentTests.Loop();
        using GltfAsset asset = SceneTests.LoadBytes(loop, "names.gltf", Encoding.UTF8.GetBytes(json));
        Object3D body = asset.Scene.Children[0];
        Assert.Equal(["Head_3", "Head", "Head_1", "Head_2"], body.Children.ToArray().Select(static c => c.ClipName));
        Assert.Equal(["Head", "Head", "Head", "Head"], body.Children.ToArray().Select(static c => c.Name));
        Assert.Same(body.Children[3], PropertyBinding.FindNode(asset.Scene, "Head_2"));
        Assert.Same(asset.Scene, PropertyBinding.FindNode(asset.Scene, "Panel"));
        Assert.Same(asset.Scene.Children[1], PropertyBinding.FindNode(asset.Scene, "Panel_1"));

        // A node with several parts is none of them, so it has no material.
        using GltfScene copy = asset.Scene.Clone();
        copy.Children[1].Add(new Mesh());
        var mixer = new AnimationMixer(copy);
        mixer.ClipAction(new AnimationClip("Fade",
        [
            new NumberKeyframeTrack("Head_3.material.opacity", [0], [.25f]), new NumberKeyframeTrack("Body.material.opacity", [0], [.5f]),
            new NumberKeyframeTrack("Panel_1.material.opacity", [0], [.5f])
        ])).Play();
        mixer.Update(.1);
        Assert.Equal(["Body.material.opacity", "Panel_1.material.opacity"], mixer.UnresolvedTracks);
        Assert.Equal(.25f, ((Mesh)copy.Children[0].Children[0]).Material.Opacity);
    }

    [Fact]
    public void AFileClipAndAWrittenOneBlendOnOneProperty()
    {
        using var loop = new DocumentTests.Loop();
        using GltfAsset asset = SceneTests.LoadBytes(loop, "a.gltf", File("Leg", "Arm"));
        Object3D arm = Node(asset, 1);
        arm.Position.Set(9, 9, 9);
        var mixer = new AnimationMixer(asset.Scene);
        AnimationAction file = mixer.ClipAction(asset.Animations[0]).Play();
        AnimationAction own = mixer.ClipAction(new AnimationClip("Own", [new VectorKeyframeTrack("Arm.position", [0], [10, 10, 10])])).Play();
        mixer.Update(.5);
        Assert.Equal(6.25f, arm.Position.X, 4);
        Assert.Equal(1, mixer.Counts.Properties);
        file.Stop();
        Assert.NotEqual(9, arm.Position.X);
        own.Stop();
        Assert.Equal(new Vector3(9, 9, 9), arm.Position);
    }

    [Fact]
    public void AMaterialWithTwoUsersIsOneProperty()
    {
        var paint = new MeshStandardMaterial();
        var root = new Group();
        root.Add(new Mesh(new BufferGeometry(), paint) { Name = "A" });
        root.Add(new Mesh(new BufferGeometry(), paint) { Name = "B" });
        var mixer = new AnimationMixer(root);
        AnimationAction a = Play("A", .2f), b = Play("B", .6f);
        mixer.Update(.1);
        Assert.Equal(.4f, paint.Opacity, 5);
        a.Stop();
        b.Stop();
        Assert.Equal(1, paint.Opacity);

        AnimationAction Play(string name, float opacity) =>
            mixer.ClipAction(new AnimationClip(name, [new NumberKeyframeTrack($"{name}.material.opacity", [0], [opacity])])).Play();
    }

    [Fact]
    public void ObjectsMayComeBetweenClipActionAndPlay()
    {
        var root = new Group();
        var mixer = new AnimationMixer(root);
        AnimationAction walk = mixer.ClipAction(AnimationScene.Walk());
        var arm = new Group { Name = "Arm" };
        root.Add(arm);
        Assert.Null(walk.Data);
        walk.Play();
        mixer.Update(.4);
        Assert.Empty(mixer.UnresolvedTracks);
        Assert.Equal(1, arm.Position.X, 5);

        // An action that never played can be forgotten too.
        AnimationAction run = mixer.ClipAction(AnimationScene.Run());
        mixer.UncacheClip(run.Clip);
        Assert.Equal(1, mixer.Counts.Actions);
    }

    [Fact]
    public void AGroupFilledLaterGetsItsOwnValuesBack()
    {
        var group = new AnimationObjectGroup();
        var mixer = new AnimationMixer(group);
        AnimationAction walk = mixer.ClipAction(AnimationScene.Walk()).Play();
        mixer.Update(.1);
        Assert.Empty(mixer.UnresolvedTracks);
        var arm = new Group { Name = "Arm", Position = (3, 4, 5) };
        arm.Quaternion = AnimationScene.Turn(.1f, .2f, .3f);
        Quaternion turn = arm.Quaternion;
        group.Add(new Group { Name = "Other" });
        mixer.Update(.1);
        group.Add(arm);
        mixer.Update(.2);
        Assert.Equal(1, arm.Position.X, 5);
        walk.Stop();
        Assert.Equal(new Vector3(3, 4, 5), arm.Position);
        Assert.Equal(turn, arm.Quaternion);
    }

    [Fact]
    public void AGroupReportsTracksThatMatchNothing()
    {
        var mixer = new AnimationMixer(new AnimationObjectGroup(new Group { Name = "Leg" }));
        mixer.ClipAction(AnimationScene.Walk()).Play();
        Assert.Equal(["Arm.position", "Arm.quaternion"], mixer.UnresolvedTracks);
        mixer.Update(.1);
    }

    [Fact]
    public void AGroupWakesEveryCanvasThatShowsIt()
    {
        using CanvasClock first = new(), second = new();
        var group = new AnimationObjectGroup();
        first.State.AddMixer(new AnimationMixer(group));
        second.State.AddMixer(new AnimationMixer(group));
        first.Settle();
        second.Settle();
        group.Add(new Group());
        Assert.True(first.WantsFrame);
        Assert.True(second.WantsFrame);
    }

    [Fact]
    public void AMixerNobodyKeepsGoesAndLeavesTheKeysToTheOthers()
    {
        AnimationClip clip = AnimationScene.Walk();
        var scene = new AnimationScene();
        var group = new AnimationObjectGroup(new Group { Name = "Arm" });
        using var canvas = new CanvasClock();
        ClipData keys = scene.Mixer.ClipAction(clip).Play().Data!;
        WeakReference dropped = Drop();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        // The group is still here and does not hold on to it.
        Assert.False(dropped.IsAlive);
        Assert.Equal(1, group.Count);
        Assert.False(keys.IsClosed);
        scene.Mixer.Update(.4);
        Assert.Equal(1, scene.Arm.Position.X, 5);

        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference Drop()
        {
            var other = new AnimationMixer(group);
            canvas.State.AddMixer(other);
            Assert.Same(keys, other.ClipAction(clip).Play().Data);
            other.Update(.1);
            canvas.State.RemoveMixer(other);
            return new WeakReference(other);
        }
    }

    private static Object3D Node(GltfAsset asset, int index) => asset.Scene.Children[index];

    [Theory]
    [InlineData("shared")]
    [InlineData("rig")]
    [InlineData("outside")]
    [InlineData("groups")]
    [InlineData("parts")]
    public void NamesFindWhatTheyFindInThreeJs(string title)
    {
        // Recorded by tools/three-reference/animation-traces.mjs. Every node stands at its own X.
        using JsonDocument recorded = JsonDocument.Parse(System.IO.File.ReadAllBytes(AnimationScene.Fixture("names.json")));
        JsonElement expected = recorded.RootElement.GetProperty(title);
        using var loop = new DocumentTests.Loop();
        using GltfAsset asset = SceneTests.LoadBytes(loop, $"{title}.glb", expected.GetProperty("file").GetBytesFromBase64());
        using GltfScene copy = asset.Scene.Clone();
        foreach (GltfScene scene in new[] { asset.Scene, copy })
        {
            scene.UpdateMatrixWorld(true);
            var seen = new HashSet<string>();
            foreach (JsonElement item in expected.GetProperty("objects").EnumerateArray())
            {
                string name = item[0].GetString()!;
                if (!seen.Add(name)) continue;
                Object3D? found = PropertyBinding.FindNode(scene, name);
                Assert.True(found != null, $"{name} is missing");
                Assert.Equal((name, item[1].GetSingle()), (name, found.MatrixWorld.Elements[12]));
            }

            // Nothing else has a name there.
            scene.Traverse(item =>
            {
                foreach (string? name in new[] { item.ClipName, item.Name })
                    if (!string.IsNullOrEmpty(name) && !seen.Contains(name)) Assert.Null(PropertyBinding.FindNode(scene, name));
            });
        }

        string[][] tracks = [.. expected.GetProperty("tracks").EnumerateArray().Select(static c => c.EnumerateArray().Select(static t => t.GetString()!).ToArray())];
        Assert.Equal(tracks, asset.Animations.Select(static c => c.Tracks.Select(static t => t.Name).ToArray()));
    }

    private static byte[] Lamps() => Encoding.UTF8.GetBytes("""
        {"asset":{"version":"2.0"},"extensionsUsed":["KHR_lights_punctual"],"scenes":[{"nodes":[0,1]}],
         "nodes":[{"name":"Lamp","extensions":{"KHR_lights_punctual":{"light":0}}},
           {"name":"Post","camera":0,"extensions":{"KHR_lights_punctual":{"light":1}}}],
         "cameras":[{"name":"Lens","type":"perspective","perspective":{"yfov":1,"znear":1}}],
         "extensions":{"KHR_lights_punctual":{"lights":[{"name":"Lamp","type":"point"},{"name":"Bulb","type":"point"}]}}}
        """);

    [Fact]
    public void ANodeWithALightIsThatLight()
    {
        using var loop = new DocumentTests.Loop();
        using GltfAsset asset = SceneTests.LoadBytes(loop, "lamps.gltf", Lamps());
        using GltfScene copy = asset.Scene.Clone();
        copy.Children[1].Add(new PointLight());
        var mixer = new AnimationMixer(copy);
        mixer.ClipAction(new AnimationClip("Glow",
        [
            new NumberKeyframeTrack("Lamp.intensity", [0], [5]), new ColorKeyframeTrack("Lamp.color", [0], [1, .5f, 0]),
            new VectorKeyframeTrack("Lamp.position", [0], [1, 2, 3]), new NumberKeyframeTrack("Post.intensity", [0], [5]),
            new NumberKeyframeTrack("Bulb.intensity", [0], [7])
        ])).Play();
        mixer.Update(.1);
        var light = (PointLight)copy.Children[0].Children[0];
        Assert.Equal((5f, .5f), (light.Intensity, light.Color.G));
        Assert.Equal((new Vector3(1, 2, 3), new Vector3()), (copy.Children[0].Position, light.Position));
        Assert.Equal(7, ((PointLight)copy.Children[1].Children[1]).Intensity);
        Assert.Equal(["Post.intensity"], mixer.UnresolvedTracks);
        Assert.Equal(1, ((PointLight)asset.Scene.Children[0].Children[0]).Intensity);
    }

    [Fact]
    public void AnImportedPartSpeaksOnlyForItsOwnNode()
    {
        using var loop = new DocumentTests.Loop();
        using GltfAsset asset = SceneTests.LoadBytes(loop, "lamps.gltf", Lamps());
        Object3D node = asset.Scene.Children[0], light = node.Children[0];
        var hand = new Group { Name = "Hand" };
        hand.Add(light.Clone());
        Assert.False(Finds(hand, "Hand.intensity"));
        Assert.True(Finds(node.Clone(), "Lamp.intensity"));
        Assert.True(Finds(node, "Lamp.intensity"));
        hand.Add(light);
        Assert.False(Finds(hand, "Hand.intensity"));

        static bool Finds(Object3D root, string path) => AnimatedProperty.TryFind(root, new NumberKeyframeTrack(path, [0], [1]).Target, out _);
    }

    [Fact]
    public void PartsThatNodesShareMoveOnTheirOwn()
    {
        using JsonDocument recorded = JsonDocument.Parse(System.IO.File.ReadAllBytes(AnimationScene.Fixture("names.json")));
        using var loop = new DocumentTests.Loop();
        using GltfAsset asset = SceneTests.LoadBytes(loop, "groups.glb", recorded.RootElement.GetProperty("groups").GetProperty("file").GetBytesFromBase64());
        using GltfScene copy = asset.Scene.Clone();
        var mixer = new AnimationMixer(copy);
        mixer.ClipAction(new AnimationClip("Lift", [new VectorKeyframeTrack("_instance_1.position", [0], [0, 4, 0])])).Play();
        mixer.Update(.1);
        copy.UpdateMatrixWorld(true);
        Assert.Empty(mixer.UnresolvedTracks);
        foreach (Object3D node in copy.Children)
        {
            int moved = 0, meshes = 0;
            node.Traverse(item =>
            {
                if (item is Mesh) meshes++;
                if (item.MatrixWorld.Elements[13] == 4) moved++;
                if (item is Camera) Assert.Equal(0, item.MatrixWorld.Elements[13]);
            });
            Assert.Equal((2, node.Name == "Right" ? 3 : 0), (meshes, moved));
        }
    }

    [Fact]
    public void ANodeKeepsItsClipWhenAPartWouldHaveItsName()
    {
        using JsonDocument recorded = JsonDocument.Parse(System.IO.File.ReadAllBytes(AnimationScene.Fixture("names.json")));
        using var loop = new DocumentTests.Loop();
        using GltfAsset asset = SceneTests.LoadBytes(loop, "parts.glb", recorded.RootElement.GetProperty("parts").GetProperty("file").GetBytesFromBase64());
        using GltfScene copy = asset.Scene.Clone();
        foreach (GltfScene scene in new[] { asset.Scene, copy })
        {
            new AnimationMixer(scene).ClipAction(asset.Animations[0]).Play().Mixer.Update(.5);
            Assert.Equal((4.5f, 4.5f), (scene.Children[2].Position.X, scene.Children[4].Position.X));
            Assert.Equal((0f, 0f), (scene.Children[0].Children[0].Position.X, scene.Children[4].Children[0].Position.X));
        }

        // A joint is not its mesh.
        Assert.False(AnimatedProperty.TryFind(copy, new NumberKeyframeTrack("Hand.material.opacity", [0], [1]).Target, out _));
        Assert.True(AnimatedProperty.TryFind(copy, new NumberKeyframeTrack("Shelf.material.opacity", [0], [1]).Target, out _));

        // A new name of the node changes nothing about that, and an object with a new name is found by it.
        asset.Scene.Children[0].Name = string.Empty;
        asset.Scene.Children[6].Children[0].Name = "Beacon";
        using GltfScene renamed = asset.Scene.Clone();
        foreach (GltfScene scene in new[] { asset.Scene, renamed })
        {
            Assert.Same(scene.Children[2], PropertyBinding.FindNode(scene, "Lens_instance_0"));
            Assert.Same(scene.Children[6].Children[0], PropertyBinding.FindNode(scene, "Beacon"));
            Assert.Null(PropertyBinding.FindNode(scene, "Bulb"));
            scene.Children[6].Children[0].Name = "Bulb";
            Assert.Null(PropertyBinding.FindNode(scene, "Bulb"));
        }

        // Out of its node, a part has its own name again.
        var hand = new Group { Name = "Hold" };
        hand.Add(copy.Children[6].Children[0]);
        Assert.Same(hand.Children[0], PropertyBinding.FindNode(hand, "Bulb"));
    }

    [Fact]
    public void ANameWithoutUsableCharactersCountsOnce()
    {
        string dots = new('.', 100_000), nodes = string.Join(',', Enumerable.Repeat("""{"camera":0,"extensions":{"KHR_lights_punctual":{"light":0}}}""", 1600));
        string json = $$$"""
            {"asset":{"version":"2.0"},"extensionsUsed":["KHR_lights_punctual"],"scenes":[{"nodes":[{{{string.Join(',', Enumerable.Range(0, 1600))}}}]}],
             "nodes":[{{{nodes}}}],"cameras":[{"name":"{{{dots}}}","type":"perspective","perspective":{"yfov":1,"znear":1}}],
             "extensions":{"KHR_lights_punctual":{"lights":[{"name":"{{{dots}}}","type":"point"}]} } }
            """;
        using var loop = new DocumentTests.Loop();
        long before = F3Admission.Assets.Used;
        using GltfAsset asset = SceneTests.LoadBytes(loop, "dots.gltf", Encoding.UTF8.GetBytes(json));
        Assert.Equal(1600, asset.Scene.Children.Count);
        Assert.InRange(F3Admission.Assets.Used - before, 0, 30_000_000);
    }

    [Theory]
    [InlineData("Same", "Same_1")]
    [InlineData("", null)]
    public void ANameThatComesBackBringsTheBindingBack(string name, string? clipName)
    {
        using var loop = new DocumentTests.Loop();
        using GltfAsset asset = SceneTests.LoadBytes(loop, "a.gltf", File(name, name));
        Object3D node = Node(asset, 1);
        string known = node.ClipName!;
        if (clipName != null) Assert.Equal(clipName, known);
        node.Name = new string(node.Name);
        Assert.Equal(known, node.ClipName);
        var mixer = new AnimationMixer(asset.Scene);
        AnimationAction sign = mixer.ClipAction(new AnimationClip("Sign", [new StringKeyframeTrack($"{known}.name", [0], ["Other"])])).Play();
        mixer.Update(.1);
        Assert.Equal(("Other", null), (node.Name, node.ClipName));
        using GltfScene during = asset.Scene.Clone();
        sign.Stop();
        Assert.Equal((name, known), (node.Name, node.ClipName));
        during.Children[1].Name = name;
        using GltfScene after = asset.Scene.Clone();
        foreach (GltfScene scene in new[] { asset.Scene, during, after })
        {
            new AnimationMixer(scene).ClipAction(asset.Animations[0]).Play().Mixer.Update(.5);
            Assert.Equal((0f, 2.5f), (scene.Children[0].Position.X, scene.Children[1].Position.X));
        }
    }

    [Fact]
    public void LongNamesCountAsMemory()
    {
        using var loop = new DocumentTests.Loop();
        long plain = Cost("Same", "Same", "Same"), long_ = Cost(new string('a', 100_000), new string('a', 100_000), new string('a', 100_000));
        // The file itself takes 4.5 times a name. Then come the three names that clips use, what numbers were added to, and the path of the track.
        Assert.InRange(long_ - plain, 9 * 200_000, 11 * 200_000);

        long Cost(params string[] names)
        {
            long before = F3Admission.Assets.Used;
            using GltfAsset asset = SceneTests.LoadBytes(loop, "a.gltf", File(names));
            return F3Admission.Assets.Used - before;
        }
    }
}
