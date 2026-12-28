using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;
using Ravia.Three.Tests.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Animation;

/// <summary>A canvas advances mixers, draws while something moves and rests otherwise.</summary>
public sealed class MixerCanvasTests
{
    [Fact]
    public void ARestingCanvasWakesForPlayAndRestsAfterTheEnd()
    {
        using var canvas = new CanvasClock();
        var scene = new AnimationScene();
        canvas.State.AddMixer(scene.Mixer);
        canvas.State.AddMixer(scene.Mixer);
        Assert.Equal(1, canvas.State.MixerCount);
        Assert.Equal(1, canvas.Settle());
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).SetLoop(AnimationLoop.Once);
        Assert.True(canvas.WantsFrame);
        canvas.Settle();

        // A minute later the action starts at 0, not a minute further.
        canvas.Now += 60_000;
        walk.Play();
        Assert.True(canvas.Tick());
        Assert.Equal(0, walk.Time);
        Assert.True(canvas.Tick());
        Assert.Equal(1 / 60d, walk.Time, 6);
        Assert.InRange(canvas.Settle(), 70, 73);
        Assert.False(walk.IsRunning());
        for (int i = 0; i < 10; i++) Assert.False(canvas.Tick());
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("stop")]
    [InlineData("disable")]
    [InlineData("time scale")]
    [InlineData("mixer time scale")]
    [InlineData("halt")]
    [InlineData("fade out")]
    [InlineData("uncache")]
    [InlineData("remove")]
    public void NothingThatStandsStillAsksForFrames(string how)
    {
        using var canvas = new CanvasClock();
        var scene = new AnimationScene();
        canvas.State.AddMixer(scene.Mixer);
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).Play();
        for (int i = 0; i < 5; i++) Assert.True(canvas.Tick());
        switch (how)
        {
            case "pause": walk.Paused = true; break;
            case "stop": walk.Stop(); break;
            case "disable": walk.Enabled = false; break;
            case "time scale": walk.SetEffectiveTimeScale(0); break;
            case "mixer time scale": scene.Mixer.TimeScale = 0; break;
            case "halt": walk.Halt(.1); break;
            case "fade out": walk.FadeOut(.1); break;
            case "uncache": scene.Mixer.UncacheClip(walk.Clip); break;
            case "remove":
                Assert.True(canvas.State.RemoveMixer(scene.Mixer));
                Assert.False(canvas.State.RemoveMixer(scene.Mixer));
                break;
        }

        int expected = how is "halt" or "fade out" ? 8 : 1;
        Assert.InRange(canvas.Settle(), 1, expected);
        double time = walk.Time;
        Assert.False(canvas.Tick());

        // It goes on from there.
        if (how is "pause" or "disable" or "mixer time scale")
        {
            canvas.Now += 5000;
            if (how == "pause") walk.Paused = false;
            else if (how == "disable") walk.Enabled = true;
            else scene.Mixer.TimeScale = 1;
            Assert.True(canvas.Tick());
            Assert.Equal(time, walk.Time);
            Assert.True(canvas.Tick());
            Assert.Equal(time + (1 / 60d), walk.Time, 6);
        }
    }

    [Theory]
    [InlineData(AnimationLoop.Once, double.PositiveInfinity, true)]
    [InlineData(AnimationLoop.Repeat, 2, true)]
    [InlineData(AnimationLoop.PingPong, 2, true)]
    [InlineData(AnimationLoop.Repeat, double.PositiveInfinity, false)]
    public void APoseThatPlaysALimitedNumberOfTimesFinishes(AnimationLoop loop, double repetitions, bool ends)
    {
        using var canvas = new CanvasClock();
        var scene = new AnimationScene();
        int finished = 0;
        scene.Mixer.Finished += _ => finished++;
        canvas.State.AddMixer(scene.Mixer);
        AnimationAction pose = scene.Mixer.ClipAction(new AnimationClip("Pose", [new VectorKeyframeTrack("Arm.position", [0], [7, 7, 7])]));
        pose.ClampWhenFinished = true;
        pose.SetLoop(loop, repetitions).Play();
        Assert.InRange(canvas.Settle(), 1, 3);
        Assert.Equal((ends ? 1 : 0, ends), (finished, pose.Paused));
        Assert.Equal(new Vector3(7, 7, 7), scene.Arm.Position);
    }

    [Fact]
    public void AFadeInAMixerThatRunsBackwardsAsksForNoFrames()
    {
        using var canvas = new CanvasClock();
        var scene = new AnimationScene();
        canvas.State.AddMixer(scene.Mixer);
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).Play();
        walk.Paused = true;
        walk.FadeOut(.2);
        scene.Mixer.TimeScale = -1;
        Assert.InRange(canvas.Settle(), 1, 2);
        scene.Mixer.TimeScale = 1;
        for (int i = 0; i < 6; i++) Assert.True(canvas.Tick());
        Assert.InRange(walk.GetEffectiveWeight(), .3, .7);

        // Turned around in the middle, the fade goes back to its start and rests there.
        scene.Mixer.TimeScale = -1;
        Assert.InRange(canvas.Settle(), 5, 9);
        Assert.Equal(1, walk.GetEffectiveWeight());
        scene.Mixer.TimeScale = 1;
        Assert.True(canvas.Settle() > 10);
        Assert.False(walk.Enabled);
    }

    [Fact]
    public void AHandlerMayCloseTheCanvasOrMoveTheMixer()
    {
        using CanvasClock first = new(), second = new();
        AnimationScene scene = new(), other = new();
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).Play();
        first.State.AddMixer(scene.Mixer);
        second.State.Invalidate();
        second.Settle();
        void Move(AnimationEvent e)
        {
            first.State.RemoveMixer(scene.Mixer);
            second.State.AddMixer(scene.Mixer);
        }

        scene.Mixer.Looped += Move;
        first.Settle();
        scene.Mixer.Looped -= Move;

        // The other canvas goes on from there, however long it has rested.
        double time = walk.Time;
        second.Now += 60_000;
        Assert.True(second.Tick());
        Assert.Equal(time, walk.Time);

        other.Mixer.ClipAction(AnimationScene.Walk()).Play();
        first.State.AddMixer(other.Mixer);
        other.Mixer.Looped += _ =>
        {
            first.State.Scene.Position.X = 5;
            first.State.MarkDisposed();
        };
        for (int i = 0; i < 200 && !first.State.IsDisposed; i++) first.Tick();
        Assert.True(first.State.IsDisposed);
        // Rendering would have updated the matrix.
        Assert.Equal(0, first.State.Scene.MatrixWorld.Elements[12]);
    }

    [Fact]
    public void AWaitingActionAsksForFramesUntilItsStart()
    {
        using var canvas = new CanvasClock();
        var scene = new AnimationScene();
        canvas.State.AddMixer(scene.Mixer);
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).StartAt(.2).Play();
        for (int i = 0; i < 10; i++) Assert.True(canvas.Tick());
        Assert.Equal(0, walk.Time);
        for (int i = 0; i < 10; i++) Assert.True(canvas.Tick());
        Assert.InRange(walk.Time, .05, .15);
    }

    [Fact]
    public void AFinishedHandlerMayStartAnotherAction()
    {
        using var canvas = new CanvasClock();
        var scene = new AnimationScene();
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).SetLoop(AnimationLoop.Once).Play();
        AnimationAction run = scene.Mixer.ClipAction(AnimationScene.Run()).SetLoop(AnimationLoop.Once);
        var finished = new List<string>();
        scene.Mixer.Finished += e =>
        {
            finished.Add(e.Action.Clip.Name);
            if (e.Action == walk) run.Play();
        };
        canvas.State.AddMixer(scene.Mixer);
        Assert.InRange(canvas.Settle(), 120, 126);
        Assert.Equal(["Walk", "Run"], finished);
    }

    [Fact]
    public void EventsMayAddAndRemoveMixers()
    {
        using var canvas = new CanvasClock();
        AnimationScene[] scenes = [new(), new(), new()];
        var added = new AnimationScene();
        added.Mixer.ClipAction(AnimationScene.Run()).SetLoop(AnimationLoop.Once).Play();
        foreach (AnimationScene scene in scenes)
        {
            scene.Mixer.ClipAction(AnimationScene.Walk()).SetLoop(AnimationLoop.Once).Play();
            canvas.State.AddMixer(scene.Mixer);
        }

        scenes[1].Mixer.Finished += _ =>
        {
            canvas.State.RemoveMixer(scenes[0].Mixer);
            canvas.State.RemoveMixer(scenes[1].Mixer);
            canvas.State.AddMixer(added.Mixer);
        };
        int last = 0;
        scenes[2].Mixer.Finished += _ => last++;
        canvas.Settle();
        Assert.Equal(1, last);
        Assert.Equal(2, canvas.State.MixerCount);
        Assert.False(added.Mixer.ExistingAction(added.Mixer.ClipAction(AnimationScene.Run()).Clip)!.IsRunning());
    }

    [Fact]
    public void AThrowingHandlerCostsOnlyItsOwnMixer()
    {
        using var canvas = new CanvasClock();
        AnimationScene bad = new(), good = new();
        bad.Mixer.Looped += static _ => throw new InvalidOperationException("probe");
        bad.Mixer.ClipAction(AnimationScene.Walk()).Play();
        AnimationAction run = good.Mixer.ClipAction(AnimationScene.Run()).SetLoop(AnimationLoop.Repeat, 3).Play();
        canvas.State.AddMixer(bad.Mixer);
        canvas.State.AddMixer(good.Mixer);
        canvas.Settle();
        Assert.Equal(1, canvas.State.MixerCount);
        Assert.False(run.IsRunning());

        // Outside a canvas the exception reaches the caller, and the mixer still works.
        Assert.Throws<InvalidOperationException>(() => bad.Mixer.Update(1.3));
        bad.Mixer.Update(.1);
    }

    [Fact]
    public void AMixerBelongsToOneCanvas()
    {
        var scene = new AnimationScene();
        using var second = new CanvasClock();
        using (var first = new CanvasClock())
        {
            first.State.AddMixer(scene.Mixer);
            Assert.Throws<InvalidOperationException>(() => second.State.AddMixer(scene.Mixer));
        }

        // The first canvas is gone and gave the mixer back.
        second.State.AddMixer(scene.Mixer);
        second.Settle();
        scene.Mixer.ClipAction(AnimationScene.Walk()).Play();
        Assert.True(second.WantsFrame);
        second.Dispose();
        Assert.Throws<ObjectDisposedException>(() => second.State.AddMixer(scene.Mixer));
    }

    [Fact]
    public void AManualCanvasAdvancesMixersWithItsOwnTime()
    {
        var scene = new AnimationScene();
        var state = new ThreeState(new WebGPURenderer(), new Scene(), new PerspectiveCamera(), defaultManual: true, FrameLoop.Never);
        state.AddMixer(scene.Mixer);
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).Play();
        state.Advance(1000);
        state.Advance(1500);
        Assert.Equal(.5, walk.Time, 6);
        state.MarkDisposed();
        state.Renderer.Dispose();
    }

    [Fact]
    public void AGroupThatGrowsWakesTheCanvas()
    {
        using var canvas = new CanvasClock();
        Mesh a = new() { Name = "Arm" }, b = new() { Name = "Arm" };
        var group = new AnimationObjectGroup(a);
        var mixer = new AnimationMixer(group);
        mixer.ClipAction(AnimationScene.Walk()).SetLoop(AnimationLoop.Once).Play();
        canvas.State.AddMixer(mixer);
        canvas.Settle();
        group.Add(b);
        Assert.True(canvas.WantsFrame);
    }

    [Fact]
    public void FoxBlendsThreeClipsWithoutAllocating()
    {
        using var loop = new DocumentTests.Loop();
        using GltfAsset asset = SceneTests.Load(loop, "Fox.glb");
        using GltfScene copy = asset.Scene.Clone();
        using var canvas = new CanvasClock();
        AnimationMixer fox = new(asset.Scene), other = new(copy);
        foreach (AnimationClip clip in asset.Animations) fox.ClipAction(clip).Play().SetEffectiveWeight(.4);
        AnimationAction run = other.ClipAction(asset.Animations[2]).Play();
        int looped = 0;
        fox.Looped += _ => looped++;
        Assert.Empty(fox.UnresolvedTracks);
        canvas.State.AddMixer(fox);
        canvas.State.AddMixer(other);
        for (int i = 0; i < 300; i++) canvas.Tick();
        Assert.True(looped > 0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 300; i++) canvas.Tick();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        // Pausing, fading and stopping are free as well.
        for (int round = 0; round < 2; round++)
        {
            before = GC.GetAllocatedBytesForCurrentThread();
            run.Paused = true;
            canvas.Tick();
            run.Paused = false;
            run.FadeOut(.1);
            for (int i = 0; i < 10; i++) canvas.Tick();
            run.Stop();
            run.Play();
            canvas.Tick();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.NotEqual(Find(asset.Scene).Quaternion, Find(copy).Quaternion);

        static Object3D Find(Object3D root) => PropertyBinding.FindNode(root, "b_Neck_04")!;
    }

    [Fact]
    public void AWarpInAMixerThatRunsBackwardsAsksForNoFrames()
    {
        using var canvas = new CanvasClock();
        var scene = new AnimationScene();
        canvas.State.AddMixer(scene.Mixer);
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).Play().Warp(0, 1, 1);
        scene.Mixer.TimeScale = -1;
        Assert.InRange(canvas.Settle(), 1, 2);
        Assert.Equal(0, walk.Time);
        scene.Mixer.TimeScale = 1;
        for (int i = 0; i < 30; i++) Assert.True(canvas.Tick());
        Assert.InRange(walk.GetEffectiveTimeScale(), .4, .6);
        Assert.True(walk.Time > 0);

        // Standing still at the start of a warp that is not 0, the clip plays on backwards.
        scene.Mixer.TimeScale = -1;
        walk.Warp(1, 2, 1);
        for (int i = 0; i < 30; i++) Assert.True(canvas.Tick());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoFrameFollowsTheLastOne(bool clamp)
    {
        using var canvas = new CanvasClock();
        var scene = new AnimationScene();
        canvas.State.AddMixer(scene.Mixer);
        canvas.Settle();
        AnimationAction walk = scene.Mixer.ClipAction(AnimationScene.Walk()).SetLoop(AnimationLoop.Once);
        walk.ClampWhenFinished = clamp;
        walk.Play();
        int finished = 0;
        scene.Mixer.Finished += _ => finished++;
        for (int i = 0; i < 200 && finished == 0; i++) canvas.Tick();
        Assert.Equal(1, finished);
        Assert.False(canvas.WantsFrame);

        // A wish of a handler still counts.
        scene.Mixer.Finished += static e => e.Action.Reset();
        walk.Reset().Play();
        for (int i = 0; i < 200 && finished == 1; i++) canvas.Tick();
        Assert.True(canvas.WantsFrame);
        Assert.True(walk.IsRunning());
    }
}
