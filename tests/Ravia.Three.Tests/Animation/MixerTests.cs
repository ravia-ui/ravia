using Ravia.Three.Addons.Loaders;
using Ravia.Three.Tests.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Animation;

/// <summary>What the traces of three.js do not cover: caches, shared keys, paths and groups.</summary>
public sealed class MixerTests
{
    [Fact]
    public void ActionsAreKnownByClipRootAndMode()
    {
        var scene = new AnimationScene();
        AnimationMixer mixer = scene.Mixer;
        AnimationClip clip = AnimationScene.Walk();
        Assert.Null(mixer.ExistingAction(clip));
        AnimationAction action = mixer.ClipAction(clip);
        Assert.Same(action, mixer.ClipAction(clip));
        Assert.Same(action, mixer.ExistingAction(clip));
        Assert.NotSame(action, mixer.ClipAction(clip, scene.Arm));
        Assert.NotSame(action, mixer.ClipAction(clip, blendMode: AnimationBlendMode.Additive));
        Assert.Same(scene.Root, action.Root);
        Assert.Same(mixer, action.Mixer);
        Assert.Same(scene.Root, mixer.Root);
        Assert.Equal((3, 0, 0, 0), mixer.Counts);
        action.Play();
        Assert.True(action.IsScheduled());
        Assert.True(action.IsRunning());
        Assert.Equal((3, 1, 2, 2), mixer.Counts);
        mixer.StopAllAction();
        Assert.Equal((3, 0, 2, 0), mixer.Counts);
        mixer.UncacheRoot(scene.Arm);
        Assert.Equal(2, mixer.Counts.Actions);
        mixer.UncacheAction(clip);
        Assert.Equal((0, 0, 0, 0), mixer.Counts);

        // An action the mixer forgot comes back when it plays.
        action.Play();
        mixer.Update(.4);
        Assert.Equal(1, scene.Arm.Position.X, 5);
    }

    [Fact]
    public void StopGivesTheOriginalValuesBack()
    {
        var scene = new AnimationScene();
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).Play();
        AnimationAction run = scene.Mixer.ClipAction(AnimationScene.Run()).Play();
        scene.Mixer.Update(.3);
        Assert.NotEqual(new Vector3(.5f, -1, 2), scene.Arm.Position);
        walk.Stop();
        Assert.NotEqual(new Vector3(.5f, -1, 2), scene.Arm.Position);
        scene.Mixer.UncacheClip(run.Clip);
        Assert.Equal(new Vector3(.5f, -1, 2), scene.Arm.Position);
        Assert.Equal(1, scene.Mixer.Counts.Actions);
    }

    [Fact]
    public void ClonesPlayAloneAndKeysLiveAsLongAsAMixerNeedsThem()
    {
        using var loop = new DocumentTests.Loop();
        using GltfAsset asset = SceneTests.Load(loop, "Fox.glb");
        using GltfScene copy = asset.Scene.Clone();
        AnimationClip walk = asset.Animations[1], run = asset.Animations[2];
        AnimationMixer first = new(asset.Scene), second = new(copy);
        ClipData walkKeys = first.ClipAction(walk).Play().Data!, runKeys = first.ClipAction(run).Play().Data!;
        Assert.InRange(walkKeys.Bytes + runKeys.Bytes, 10_000, 100_000);
        Assert.Same(runKeys, second.ClipAction(run).Play().Data);
        Assert.Equal((1, 2), (walkKeys.Users, runKeys.Users));
        first.Update(.1);
        second.Update(.1);
        Object3D a = PropertyBinding.FindNode(asset.Scene, "b_Neck_04")!, b = PropertyBinding.FindNode(copy, "b_Neck_04")!;
        Assert.NotSame(a, b);
        Assert.NotEqual(a.Quaternion, b.Quaternion);

        // One mixer lets go of the clips; the other one plays on.
        first.UncacheClip(run);
        first.UncacheClip(walk);
        Assert.True(walkKeys.IsClosed);
        Assert.False(runKeys.IsClosed);
        Quaternion pose = b.Quaternion;
        second.Update(.1);
        Assert.NotEqual(pose, b.Quaternion);
        second.UncacheRoot(copy);
        Assert.True(runKeys.IsClosed);
        Assert.NotSame(runKeys, second.ClipAction(run).Play().Data);
    }

    [Fact]
    public void EditedKeysAreShownByTheNextUpdate()
    {
        var scene = new AnimationScene();
        AnimationClip clip = AnimationScene.Walk();
        AnimationAction action = scene.Mixer.ClipAction(clip).Play();
        scene.Mixer.Update(.4);
        Assert.Equal(3, scene.Arm.Position.Z, 5);
        clip.Tracks[0].Scale(.5f);
        action.Time = .2;
        scene.Mixer.Update(0);
        Assert.Equal(3, scene.Arm.Position.Z, 5);
        Assert.Equal(1, scene.Mixer.Counts.Actions);
    }

    [Fact]
    public void SetTimeAndSpeedHelpers()
    {
        var scene = new AnimationScene();
        AnimationMixer mixer = scene.Mixer;
        AnimationAction walk = mixer.ClipAction(AnimationScene.Walk()).Play(), run = mixer.ClipAction(AnimationScene.Run());
        mixer.SetTime(.5);
        Assert.Equal(.5, mixer.Time);
        Assert.Equal(.5, walk.Time);
        walk.SetDuration(2.4);
        Assert.Equal(.5, walk.TimeScale, 6);
        mixer.Update(.2);
        Assert.Equal(.5, walk.GetEffectiveTimeScale(), 6);
        run.SyncWith(walk).Play();
        Assert.Equal(walk.Time, run.Time);
        Assert.Equal(walk.TimeScale, run.TimeScale);
        walk.CrossFadeTo(run, .5);
        mixer.Update(.25);
        Assert.Equal(.5, walk.GetEffectiveWeight(), 5);
        Assert.Equal(.5, run.GetEffectiveWeight(), 5);
        walk.StopFading();
        mixer.Update(0);
        Assert.Equal(1, walk.GetEffectiveWeight());
        run.Warp(1, 3, 1);
        mixer.Update(.5);
        Assert.Equal(2, run.GetEffectiveTimeScale(), 5);
        run.StopWarping();
        walk.ZeroSlopeAtStart = false;
        Assert.False(walk.ZeroSlopeAtStart);
        Assert.Throws<ArgumentOutOfRangeException>(() => mixer.Update(double.NaN));
    }

    [Fact]
    public void AStandingActionCannotWarp()
    {
        var scene = new AnimationScene();
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).Play();
        walk.TimeScale = 0;
        walk.Warp(1, 2, .1).Halt(.1);
        scene.Mixer.Update(.05);
        scene.Mixer.Update(.2);
        Assert.Equal((0, 0), (walk.Time, walk.TimeScale));
        Assert.False(walk.Paused);
        Assert.Throws<ArgumentOutOfRangeException>(() => walk.Warp(1, 2, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => walk.FadeIn(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => walk.SetDuration(0));
    }

    [Fact]
    public void TheNewestActionOfAClipIsTheExistingOne()
    {
        var scene = new AnimationScene();
        AnimationClip clip = AnimationScene.Walk();
        AnimationAction normal = scene.Mixer.ClipAction(clip), additive = scene.Mixer.ClipAction(clip, blendMode: AnimationBlendMode.Additive);
        Assert.Same(additive, scene.Mixer.ExistingAction(clip));
        // Playing moves actions around in the lists, but makes none newer.
        additive.Play();
        normal.Play();
        additive.Stop();
        Assert.Same(additive, scene.Mixer.ExistingAction(clip));
        scene.Mixer.UncacheClip(clip);
        Assert.Null(scene.Mixer.ExistingAction(clip));
    }

    [Fact]
    public void AnActionMayBecomeAdditive()
    {
        var scene = new AnimationScene();
        var clip = new AnimationClip("Lift", [new VectorKeyframeTrack("Arm.position", [0], [0, 1, 0])]);
        AnimationAction lift = scene.Mixer.ClipAction(clip).Play();
        scene.Mixer.Update(.1);
        Assert.Equal(new Vector3(0, 1, 0), scene.Arm.Position);
        lift.BlendMode = AnimationBlendMode.Additive;
        scene.Mixer.Update(.1);
        Assert.Equal(new Vector3(.5f, 0, 2), scene.Arm.Position);
    }

    [Fact]
    public void ACrossfadeWithAPoseDoesNotWarp()
    {
        var scene = new AnimationScene();
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).Play();
        var pose = new AnimationClip("Pose", [new VectorKeyframeTrack("Arm.position", [0], [7, 7, 7])]);
        int looped = 0;
        scene.Mixer.Looped += _ => looped++;
        AnimationAction still = scene.Mixer.ClipAction(pose).Play().CrossFadeFrom(walk, .2, warp: true);
        for (int i = 0; i < 30; i++) scene.Mixer.Update(.01);
        Assert.Equal(new Vector3(7, 7, 7), scene.Arm.Position);
        Assert.Equal(1, still.GetEffectiveTimeScale());
        Assert.Equal(0, looped);
    }

    [Fact]
    public void LightsMaterialsAndPartsOfPropertiesFollow()
    {
        var root = new Group();
        var lamp = new PointLight { Name = "Lamp" };
        var paint = new MeshStandardMaterial();
        var basic = new Mesh(new BufferGeometry(), new MeshBasicMaterial()) { Name = "Plain" };
        root.Add(lamp);
        root.Add(new Mesh(new BufferGeometry(), paint) { Name = "Box" });
        root.Add(basic);
        float[] t = [0, 1];
        var clip = new AnimationClip("All",
        [
            new NumberKeyframeTrack("Lamp.intensity", t, [0, 4]),
            new ColorKeyframeTrack("Lamp.color", t, [0, 0, 0, 1, .5f, .25f]),
            new NumberKeyframeTrack("Box.material.roughness", t, [0, .5f]),
            new NumberKeyframeTrack("Box.material.metalness", t, [0, .6f]),
            new NumberKeyframeTrack("Box.material.emissiveIntensity", t, [0, 2]),
            new ColorKeyframeTrack("Box.material.emissive", t, [0, 0, 0, .2f, .4f, .6f]),
            new NumberKeyframeTrack("Box.material.color[g]", t, [0, .5f]),
            new VectorKeyframeTrack("Box.rotation", t, [0, 0, 0, .2f, .4f, .6f]),
            new NumberKeyframeTrack("Lamp.position[z]", t, [0, 2]),
            new ColorKeyframeTrack("Plain.material.color", t, [0, 0, 0, 1, 1, 1]),
            // Nothing of this exists.
            new NumberKeyframeTrack("Nobody.position[x]", t, [0, 1]),
            new NumberKeyframeTrack("Box.intensity", t, [0, 1]),
            new NumberKeyframeTrack("Plain.material.roughness", t, [0, 1]),
            new NumberKeyframeTrack("Lamp.material.opacity", t, [0, 1]),
            new NumberKeyframeTrack("Box.position[w]", t, [0, 1]),
            new NumberKeyframeTrack("Box.visible[x]", t, [0, 1]),
            new NumberKeyframeTrack("Box.position", t, [0, 1]),
            new NumberKeyframeTrack("Box.material[0].opacity", t, [0, 1]),
            new NumberKeyframeTrack("Box.bones[a].opacity", t, [0, 1]),
            new NumberKeyframeTrack("Box.name", t, [0, 1]),
            new NumberKeyframeTrack("broken", t, [0, 1])
        ]);
        var mixer = new AnimationMixer(root);
        mixer.ClipAction(clip).Play();
        mixer.Update(.5);
        Assert.Equal(11, mixer.UnresolvedTracks.Count);
        Assert.Equal(2, lamp.Intensity, 5);
        Assert.Equal(new Color(.5f, .25f, .125f), lamp.Color);
        Assert.Equal((.25f, .3f, 1f), (paint.Roughness, paint.Metalness, paint.EmissiveIntensity));
        Assert.Equal(.3f, paint.Emissive.B, 5);
        Assert.Equal(new Color(1f, .25f, 1f), paint.Color);
        Assert.Equal(.2f, root.Children[1].Rotation.Y, 5);
        Assert.Equal(1, lamp.Position.Z, 5);
        Assert.Equal(.5f, ((MeshBasicMaterial)basic.Material).Color.R, 5);
        mixer.StopAllAction();
        Assert.Equal((1f, 1f, 0f), (lamp.Intensity, paint.Roughness, paint.Metalness));
    }

    [Fact]
    public void EveryMaterialWithColoursFollows()
    {
        Material[] materials = [new MeshLambertMaterial(), new MeshPhongMaterial(), new MeshToonMaterial(), new MeshMatcapMaterial()];
        foreach (Material material in materials)
        {
            var mesh = new Mesh(new BufferGeometry(), material);
            var mixer = new AnimationMixer(mesh);
            mixer.ClipAction(new AnimationClip("Glow",
            [
                new ColorKeyframeTrack(".material.color", [0], [.1f, .2f, .3f]),
                new ColorKeyframeTrack(".material.emissive", [0], [.4f, .5f, .6f]),
                new NumberKeyframeTrack(".material.emissiveIntensity", [0], [3])
            ])).Play();
            mixer.Update(.1);
            Assert.Equal(new Color(.1f, .2f, .3f), MaterialColors.Color(material));
            Assert.Equal(material is MeshMatcapMaterial ? 2 : 0, mixer.UnresolvedTracks.Count);
            if (material is MeshMatcapMaterial) continue;
            Assert.Equal(new Color(.4f, .5f, .6f), MaterialColors.Emissive(material));
            Assert.Equal(3, MaterialColors.EmissiveIntensity(material));
        }
    }

    [Fact]
    public void TwoTracksOfDifferentTypesOnOnePropertyDoNotMix()
    {
        var scene = new AnimationScene();
        scene.Mixer.ClipAction(new AnimationClip("A", [new NumberKeyframeTrack(".visible", [0], [0])])).Play();
        AnimationAction other = scene.Mixer.ClipAction(new AnimationClip("B", [new BooleanKeyframeTrack(".visible", [0], [true])])).Play();
        scene.Mixer.Update(.1);
        Assert.False(scene.Root.Visible);
        Assert.Null(Assert.Single(other.Properties));
    }

    [Fact]
    public void AGroupMovesTogetherAndMayChange()
    {
        Mesh a = new() { Name = "Arm" }, b = new() { Name = "Arm" }, c = new() { Name = "Arm", Position = (9, 9, 9) };
        var group = new AnimationObjectGroup(a, b);
        var mixer = new AnimationMixer(group);
        Assert.Null(mixer.Root);
        AnimationAction walk = mixer.ClipAction(AnimationScene.Walk()).Play();
        Assert.Null(walk.Root);
        mixer.Update(.4);
        Assert.Equal((1f, 1f, 9f), (a.Position.X, b.Position.X, c.Position.X));
        group.Add(c);
        group.Add(a);
        group.Remove(b);
        Assert.Equal(2, group.Count);
        mixer.Update(.4);
        Assert.Equal((.5f, 1f, .5f), (MathF.Round(a.Position.X, 4), b.Position.X, MathF.Round(c.Position.X, 4)));
        walk.Stop();
        Assert.Equal(new Vector3(0, 0, 0), a.Position);

        // A clip on an empty group is fine.
        var nobody = new AnimationMixer(new AnimationObjectGroup());
        nobody.ClipAction(AnimationScene.Walk()).Play();
        nobody.Update(.1);
    }

    [Fact]
    public void AGroupKeepsTextsAndSwitchesApart()
    {
        // The wrong track comes first or second; the right one plays in both cases.
        foreach (bool first in new[] { true, false })
        {
            var part = new Group { Name = "A" };
            var mixer = new AnimationMixer(new AnimationObjectGroup(part));
            var text = new AnimationClip("Text", [new StringKeyframeTrack("A.name", [0], ["B"])]);
            var wrong = new AnimationClip("Switch", [new BooleanKeyframeTrack("A.name", [0], [true])]);
            if (first) mixer.ClipAction(wrong).Play();
            AnimationAction action = mixer.ClipAction(text).Play();
            mixer.Update(.1);
            Assert.Equal("B", part.Name);
            action.Stop();
            Assert.Equal("A", part.Name);
            mixer.ClipAction(wrong).Play();
            mixer.Update(.1);
            Assert.Equal("A", part.Name);
            Assert.Equal(["A.name"], mixer.UnresolvedTracks);
        }
    }

    [Fact]
    public void TimesThatNeverComeAreRefused()
    {
        var scene = new AnimationScene();
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).Play();
        foreach (double never in new[] { double.PositiveInfinity, double.NegativeInfinity, double.NaN })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => walk.StartAt(never));
            Assert.Throws<ArgumentOutOfRangeException>(() => walk.FadeOut(never));
            Assert.Throws<ArgumentOutOfRangeException>(() => walk.Warp(1, 2, never));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => walk.FadeIn(double.MaxValue));

        // Factors have single precision, and are relative to the speed.
        AnimationAction slow = scene.Mixer.ClipAction(AnimationScene.Run());
        slow.TimeScale = 1e-39;
        foreach (double speed in new[] { double.PositiveInfinity, double.NaN, 1e40 })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => walk.Warp(speed, 1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => walk.Warp(1, speed, 1));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => slow.Warp(1, 1, 1));

        // A factor that fits may still give a speed that does not.
        AnimationAction fast = scene.Mixer.ClipAction(AnimationScene.Nod());
        fast.TimeScale = double.MaxValue / 1.6;
        Assert.Throws<ArgumentOutOfRangeException>(() => fast.Warp(double.MaxValue, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => fast.Warp(1, double.MaxValue, 1));
        fast.TimeScale = double.PositiveInfinity;
        Assert.Throws<ArgumentOutOfRangeException>(() => fast.Warp(1, 1, 1));

        // The speed may also change later. Time stays a number.
        AnimationAction later = scene.Mixer.ClipAction(AnimationScene.Curve()).Play();
        later.Warp(2, 1, 1);
        foreach (double speed in new[] { double.MaxValue, double.MinValue, double.PositiveInfinity })
        {
            later.TimeScale = speed;
            foreach (double delta in new[] { 0, .1, 3 })
            {
                scene.Mixer.Update(delta);
                Assert.InRange(later.Time, 0, 1);
            }
        }

        later.Stop();
        scene.Mixer.SetTime(0);
        scene.Mixer.UncacheClip(later.Clip);

        // A crossfade happens as a whole or not at all.
        Assert.Throws<ArgumentOutOfRangeException>(() => slow.CrossFadeFrom(walk, 1, warp: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => walk.CrossFadeFrom(slow, double.NaN));
        Assert.Equal((1d, 1e-39), (walk.TimeScale, slow.TimeScale));
        Assert.True(walk.IsRunning());
        scene.Mixer.Update(.4);
        Assert.Equal((1d, 1d), (walk.GetEffectiveWeight(), walk.GetEffectiveTimeScale()));
        Assert.Equal(1, scene.Arm.Position.X, 5);
    }

    [Theory]
    [InlineData(1.17f, 0, double.MaxValue, 1)]
    [InlineData(1.17f, 0, double.MinValue, 1)]
    [InlineData(1.17f, 1e-200, 1, 1)]
    [InlineData(1.17f, 1e-200, double.MinValue, 1)]
    [InlineData(1.17f, 0, 1e18, -.3)]
    public void AHugeStepEndsInsideTheClip(float end, double duration, double speed, double delta)
    {
        foreach (AnimationLoop loop in new[] { AnimationLoop.Repeat, AnimationLoop.PingPong })
        {
            var part = new Group();
            var mixer = new AnimationMixer(part);
            AnimationClip clip = duration > 0 ? new("Move", Tracks(), duration) : new("Move", Tracks());
            AnimationAction action = mixer.ClipAction(clip).SetLoop(loop).Play();
            action.TimeScale = speed;
            var rounds = new List<double>();
            mixer.Looped += e => rounds.Add(e.LoopDelta);
            for (int i = 0; i < 3; i++)
            {
                mixer.Update(delta);
                Assert.InRange(action.Time, 0, clip.Duration);
                Assert.InRange(action.ClipTime, 0, clip.Duration);
                Assert.InRange(part.Position.X, 0, 1);
            }

            Assert.All(rounds, static r => Assert.True(double.IsFinite(r) && r != 0));
            Assert.NotEmpty(rounds);
        }

        KeyframeTrack[] Tracks() => [new VectorKeyframeTrack(".position", [0, end], [0, 0, 0, 1, 0, 0])];
    }

    [Theory]
    // An overflow with few rounds, of the product and of the sum. Backwards, the first round counts as the one before the start.
    [InlineData(1e308, 0, double.MinValue, (double.MinValue % 1e308) + 1e308, true, -2)]
    [InlineData(1e308, .75e308, 1.5e308, .25e308, false, 2)]
    // More rounds than a double can count: the place from before is not lost, and neither is the direction.
    [InlineData(1, .25, 18014398509481984, .25, false, 18014398509481984)]
    [InlineData(1, .25, -18014398509481984, .25, true, -18014398509481984)]
    [InlineData(3, 0, 72057594037927936, 1, true, 24019198012642645)]
    [InlineData(3, 2.5, 72057594037927936, .5, false, 24019198012642646)]
    [InlineData(1, .75, 9007199254740991, .75, true, 9007199254740991)]
    [InlineData(3, 0, 18014398509481988, 2, false, 6004799503160662)]
    [InlineData(3, 0, -18014398509481988, 1, false, -6004799503160663)]
    // Both have whole rounds, which together are too many for a double. The nearest one counts.
    [InlineData(3, 18014398509481988, 18014398509481988, 1, true, 12009599006321325)]
    // The rounds of each are too many for a double, those of the sum are 2^1023.
    [InlineData(.25, 8.9884656743115795e307, -.75 * 8.9884656743115795e307, 0, true, 8.9884656743115795e307)]
    // 14 * 2^103 and 11 * 2^52: the number of rounds is exactly in the middle between two doubles.
    [InlineData(3, 14d * (1L << 52) * (1L << 51), 11d * (1L << 52), 0, false, 47325622408520576332142592655360d)]
    public void AHugeStepEndsAtTheExactPlace(double duration, double from, double step, double place, bool turned, double rounds)
    {
        foreach (AnimationLoop loop in new[] { AnimationLoop.Repeat, AnimationLoop.PingPong })
        {
            var part = new Group();
            var mixer = new AnimationMixer(part);
            AnimationAction action = mixer.ClipAction(new AnimationClip("Move", [new VectorKeyframeTrack(".position", [0, 4], [0, 0, 0, 4, 0, 0])], duration)).SetLoop(loop).Play();
            action.Time = from;
            var over = new List<double>();
            mixer.Looped += e => over.Add(e.LoopDelta);
            mixer.Update(0);
            mixer.Update(step);
            Assert.Equal([rounds], over);
            Assert.Equal(place, action.Time, duration * 1e-12);
            bool pong = turned && loop == AnimationLoop.PingPong;
            Check();
            if (duration > 3) continue;

            // Each round after that turns it round.
            for (int i = 0; i < 3; i++)
            {
                mixer.Update(duration);
                pong ^= loop == AnimationLoop.PingPong;
                Check();
            }

            void Check()
            {
                Assert.Equal(pong ? duration - action.Time : action.Time, action.ClipTime);
                if (duration <= 3) Assert.Equal(action.ClipTime, part.Position.X, 5);
            }
        }
    }

    [Theory]
    [InlineData(1e308, .75e308, 1.5e308, 2, false)]
    [InlineData(1e308, .75e308, 1.5e308, 3, true)]
    [InlineData(3, 0, 18014398509481988, 6004799503160662, false)]
    [InlineData(3, 0, 18014398509481988, 6004799503160663, true)]
    public void AHugeStepUsesUpItsRounds(double duration, double from, double step, double repetitions, bool goesOn)
    {
        var mixer = new AnimationMixer(new Group());
        AnimationAction action = mixer.ClipAction(new AnimationClip("Move", [new VectorKeyframeTrack(".position", [0, 4], [0, 0, 0, 4, 0, 0])], duration)).SetLoop(AnimationLoop.Repeat, repetitions).Play();
        action.Time = from;
        int finished = 0;
        mixer.Finished += _ => finished++;
        mixer.Update(step);
        Assert.Equal((goesOn, goesOn ? 0 : 1), (action.IsRunning(), finished));
    }

    [Fact]
    public void AFadeNeedsAStartInSinglePrecision()
    {
        var scene = new AnimationScene();
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).Play(), run = scene.Mixer.ClipAction(AnimationScene.Run()).Play();
        scene.Mixer.Update(-1e40);
        Assert.Throws<ArgumentOutOfRangeException>(() => walk.Warp(1, 2, 1e40));
        Assert.Throws<ArgumentOutOfRangeException>(() => walk.FadeIn(1e40));
        Assert.Throws<ArgumentOutOfRangeException>(() => walk.Halt(1e40));
        Assert.Throws<ArgumentOutOfRangeException>(() => walk.CrossFadeTo(run, 1e40, warp: true));
        scene.Mixer.Update(0);
        Assert.InRange(walk.Time, 0, walk.Clip.Duration);
        Assert.Equal((1d, 1d, 1d), (walk.GetEffectiveWeight(), run.GetEffectiveWeight(), walk.GetEffectiveTimeScale()));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    public void AnOverflowingClockStaysANumber(bool paused, double speed)
    {
        var scene = new AnimationScene();
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).Play();
        scene.Mixer.Update(.4);
        (walk.Paused, walk.TimeScale) = (paused, speed);
        foreach (double scale in new[] { double.MaxValue, double.MinValue, double.PositiveInfinity })
        {
            scene.Mixer.TimeScale = scale;
            foreach (double delta in new[] { 2, 2, 0 })
            {
                scene.Mixer.Update(delta);
                Assert.True(double.IsFinite(scene.Mixer.Time));
                Assert.InRange(walk.Time, 0, walk.Clip.Duration);
            }
        }

        // It goes on from there.
        scene.Mixer.TimeScale = 1;
        (walk.Paused, walk.TimeScale) = (false, 1);
        scene.Mixer.SetTime(.4);
        Assert.Equal(1, scene.Arm.Position.X, 5);
    }

    [Fact]
    public void AHugeSpeedWithATinyStepIsExact()
    {
        var scene = new AnimationScene();
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).Play();
        walk.TimeScale = 1e201;
        scene.Mixer.Update(4e-202);
        Assert.Equal(.4, walk.Time, 12);
        Assert.Equal(1e201, walk.GetEffectiveTimeScale());
        Assert.Equal(1, scene.Arm.Position.X, 5);
    }
}
