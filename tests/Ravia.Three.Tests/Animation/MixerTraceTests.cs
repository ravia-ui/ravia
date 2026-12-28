using System.Globalization;
using System.Text.Json;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Tests.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Animation;

/// <summary>The mixer against recordings of three.js r186 (tools/three-reference/animation-traces.mjs).</summary>
public sealed class MixerTraceTests
{
    private const double Tolerance = 1e-5;

    [Theory]
    [InlineData("crossfade")]
    [InlineData("pingPong")]
    [InlineData("backwards")]
    [InlineData("once")]
    [InlineData("halt")]
    [InlineData("smooth")]
    [InlineData("additive")]
    [InlineData("order")]
    [InlineData("states")]
    [InlineData("subclip")]
    [InlineData("late")]
    public void PlaysLikeThreeJs(string name)
    {
        var scene = new AnimationScene();
        AnimationMixer mixer = scene.Mixer;
        int step = 0;
        var events = new List<double[]>();
        mixer.Looped += e => events.Add([step, 0, e.LoopDelta]);
        mixer.Finished += e => events.Add([step, 1, e.Direction]);
        Action<int> during = Start(name, mixer);
        JsonElement trace = AnimationScene.Trace(name);
        foreach (JsonElement expected in trace.GetProperty("values").EnumerateArray())
        {
            during(step);
            mixer.Update(AnimationScene.Deltas[step % 5]);
            Same(expected, scene.Values(), $"{name}, step {step}");
            step++;
        }

        JsonElement[] happened = [.. trace.GetProperty("events").EnumerateArray()];
        Assert.Equal(happened.Length, events.Count);
        for (int i = 0; i < happened.Length; i++) Same(happened[i], events[i], $"{name}, event {i}");
    }

    [Fact]
    public void PlaysAFileWithEveryInterpolationLikeThreeJs()
    {
        using var loop = new DocumentTests.Loop();
        using GltfAsset asset = SceneTests.LoadBytes(loop, "interpolations.glb", File.ReadAllBytes(AnimationScene.Fixture("interpolations.glb")));
        JsonElement trace = AnimationScene.Trace("gltf");
        Assert.Equal(trace.GetProperty("names").EnumerateArray().Select(static n => (n[0].GetString(), n[1].GetDouble())),
            asset.Animations.Select(static c => ((string?)c.Name, c.Duration)));
        var mixer = new AnimationMixer(asset.Scene);
        mixer.ClipAction(asset.Animations[0]).Play();
        Object3D a = asset.Scene.Children[0].Children[0], b = asset.Scene.Children[0].Children[1];
        int step = 0;
        foreach (JsonElement expected in trace.GetProperty("values").EnumerateArray())
        {
            mixer.Update(AnimationScene.Deltas[step % 5]);
            Same(expected,
            [
                a.Position.X, a.Position.Y, a.Position.Z, a.Quaternion.X, a.Quaternion.Y, a.Quaternion.Z, a.Quaternion.W, a.Scale.Y,
                b.Position.X, b.Position.Y, b.Position.Z
            ], $"step {step++}");
        }

        Assert.Empty(mixer.UnresolvedTracks);
    }

    [Fact]
    public void AFileMayLeaveOutNamesAndNodes()
    {
        float[] floats = [0, 1, 0, 0, 0, 5, 6, 7];
        var bytes = new byte[32];
        Buffer.BlockCopy(floats, 0, bytes, 0, 32);
        string json = $$$"""
            {"asset":{"version":"2.0"},"scenes":[{"nodes":[0]}],"nodes":[{}],
             "buffers":[{"uri":"data:application/octet-stream;base64,{{{Convert.ToBase64String(bytes)}}}","byteLength":32}],
             "bufferViews":[{"buffer":0,"byteLength":8},{"buffer":0,"byteOffset":8,"byteLength":24}],
             "accessors":[{"bufferView":0,"componentType":5126,"count":2,"type":"SCALAR","min":[0],"max":[1]},
               {"bufferView":1,"componentType":5126,"count":2,"type":"VEC3"}],
             "animations":[{"samplers":[{"input":0,"output":1}],
               "channels":[{"sampler":0,"target":{"node":0,"path":"scale"}},{"sampler":0,"target":{"path":"pointer"}}]}]}
            """;
        using var loop = new DocumentTests.Loop();
        using GltfAsset asset = SceneTests.LoadBytes(loop, "nameless.gltf", System.Text.Encoding.UTF8.GetBytes(json));
        AnimationClip clip = Assert.Single(asset.Animations);
        Assert.Matches("^node_0_[0-9a-f-]{36}\\.scale$", Assert.Single(clip.Tracks).Name);
        Assert.Equal((-1, "pointer"), (asset.SourceAnimations[0].Channels[1].Node, asset.SourceAnimations[0].Channels[1].Path));
        var mixer = new AnimationMixer(asset.Scene);
        mixer.ClipAction(clip).Play();
        mixer.Update(.5);
        Assert.Equal(3.5f, asset.Scene.Children[0].Scale.Z);
    }

    private static Action<int> Start(string name, AnimationMixer mixer)
    {
        AnimationAction Get(AnimationClip clip) => mixer.ClipAction(clip);
        switch (name)
        {
            case "crossfade":
                {
                    AnimationAction a = Get(AnimationScene.Walk()).Play(), b = Get(AnimationScene.Run());
                    return i =>
                    {
                        if (i == 30) b.Play().CrossFadeFrom(a, .35, true);
                        if (i == 110) a.Reset().Play().CrossFadeFrom(b, .5);
                    };
                }

            case "pingPong":
                AnimationAction swing = Get(AnimationScene.Walk()).SetLoop(AnimationLoop.PingPong, 3);
                swing.ClampWhenFinished = true;
                swing.Play();
                break;
            case "backwards":
                Get(AnimationScene.Run()).SetLoop(AnimationLoop.Repeat, 3).SetEffectiveTimeScale(-.75).Play();
                break;
            case "once":
                Get(AnimationScene.Walk()).SetLoop(AnimationLoop.Once, 1).StartAt(.4).FadeIn(.3).Play();
                return i =>
                {
                    if (i == 60) mixer.TimeScale = 2;
                };
            case "halt":
                {
                    AnimationAction a = Get(AnimationScene.Run()).Play().SetEffectiveWeight(.6);
                    return i =>
                    {
                        if (i == 20) a.Halt(.5);
                        if (i == 60) a.FadeOut(.25);
                    };
                }

            case "smooth":
                AnimationAction smooth = Get(AnimationScene.Curve()).SetLoop(AnimationLoop.Repeat, 2);
                smooth.ZeroSlopeAtEnd = false;
                smooth.Play();
                break;
            case "additive":
                {
                    Get(AnimationScene.Walk()).Play();
                    AnimationAction b = Get(AnimationUtils.MakeClipAdditive(AnimationScene.Nod(), 9)).Play().SetEffectiveWeight(.7);
                    return i =>
                    {
                        if (i == 70) b.SetEffectiveWeight(.2);
                    };
                }

            case "order":
                {
                    AnimationAction a = Get(AnimationScene.Walk()).Play().SetEffectiveWeight(.5);
                    AnimationAction b = Get(AnimationScene.Run()).Play().SetEffectiveWeight(.5);
                    Get(AnimationScene.Nod()).Play().SetEffectiveWeight(.5);
                    return i =>
                    {
                        if (i == 20) a.Stop();
                        if (i == 40) a.Play().SetEffectiveWeight(.4);
                        if (i == 80) b.Stop();
                    };
                }

            case "states":
                {
                    AnimationAction a = Get(AnimationScene.States()).Play();
                    Get(AnimationScene.Walk()).Play().SetEffectiveWeight(.3);
                    return i =>
                    {
                        if (i == 60) a.SetEffectiveWeight(.75);
                        if (i == 90) a.Stop();
                    };
                }

            case "late":
                {
                    mixer.Update(600);
                    AnimationAction a = Get(AnimationScene.Walk()).Play().FadeIn(.1).Warp(.5, 1.5, .3);
                    return i =>
                    {
                        if (i == 20) a.FadeOut(.15);
                    };
                }

            case "subclip":
                Get(AnimationUtils.Subclip(AnimationScene.Curve(), "Part", 7, 31)).Play();
                break;
        }

        return static _ => { };
    }

    private static void Same(JsonElement expected, double[] actual, string where)
    {
        Assert.Equal(expected.GetArrayLength(), actual.Length);
        for (int i = 0; i < actual.Length; i++)
        {
            double e = expected[i].GetDouble();
            Assert.True(System.Math.Abs(e - actual[i]) <= Tolerance,
                string.Create(CultureInfo.InvariantCulture, $"{where}, value {i}: three.js {e}, here {actual[i]}"));
        }
    }
}
