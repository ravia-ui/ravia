using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Three.Interop;
using Xunit;

namespace Ravia.Three.Tests.Animation;

/// <summary>What mixers, clips and groups hold on to, how much, and until when.</summary>
public sealed class LifetimeTests
{
    [Fact]
    public void KeysThatTracksShareAreCopiedOnce()
    {
        float[] times = [0, 1], values = [0, 0, 0, 4, 0, 0];
        AnimationClip clip = new("Crowd",
            [.. Enumerable.Range(0, 1000).Select(i => new VectorKeyframeTrack($"N{i}.position", times, values)), new NumberKeyframeTrack("N0.scale[x]", times, [1, 3])]);
        var root = new Group();
        for (int i = 0; i < 1000; i += 999) root.Add(new Group { Name = $"N{i}" });
        var mixer = new AnimationMixer(root);
        ClipData data = mixer.ClipAction(clip).Play().Data!;
        Assert.Equal(4 * (2 + 6 + 2), data.Bytes);
        mixer.Update(.5);
        Assert.Equal((2f, 2f, 2f), (root.Children[0].Position.X, root.Children[1].Position.X, root.Children[0].Scale.X));

        // A track that gets keys of its own has them from then on.
        clip.Tracks[999].Scale(.5f);
        mixer.Update(0);
        Assert.Equal((2f, 4f), (root.Children[0].Position.X, root.Children[1].Position.X));
        Assert.Equal(4 * (2 + 6 + 2 + 2 + 6), mixer.ExistingAction(clip)!.Data!.Bytes);
    }

    [Fact]
    public void AForgottenMixerDoesNotKeepTheKeysForTheOthers()
    {
        AnimationClip clip = AnimationScene.Walk();
        var scene = new AnimationScene();
        WeakReference keys = Play();
        Collect();
        Assert.True(keys.IsAlive);
        scene.Mixer.UncacheClip(clip);
        Collect();
        Assert.False(keys.IsAlive);

        // The clip still plays.
        scene.Mixer.ClipAction(clip).Play();
        scene.Mixer.Update(.4);
        Assert.Equal(1, scene.Arm.Position.X, 5);

        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference Play()
        {
            new AnimationScene().Mixer.ClipAction(clip).Play();
            return new WeakReference(scene.Mixer.ClipAction(clip).Play().Data);
        }
    }

    [Fact]
    public void AGroupLetsGoOfWhatIsRemoved()
    {
        var stays = new Group { Name = "Arm" };
        var group = new AnimationObjectGroup(stays);
        AnimationMixer stopped = new(group), standing = new(group);
        WeakReference removed = AddAndRemove();
        Collect();
        Assert.False(removed.IsAlive);
        Assert.Equal(1, group.Count);

        // The others go on.
        stopped.ClipAction(AnimationScene.Walk()).Play();
        stopped.Update(.4);
        Assert.Equal(1, stays.Position.X, 5);

        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference AddAndRemove()
        {
            var part = new Group { Name = "Arm" };
            group.Add(part);
            AnimationAction walk = stopped.ClipAction(AnimationScene.Walk()).Play(), pose = standing.ClipAction(AnimationScene.Walk()).Play();
            stopped.Update(.1);
            standing.Update(.1);
            Assert.NotEqual(0, part.Position.X);
            walk.Stop();
            pose.Paused = true;
            group.Remove(part);
            return new WeakReference(part);
        }
    }

    [Fact]
    public void AGroupThatChangesAllocatesNothing()
    {
        Group stays = new() { Name = "Arm" }, comes = new();
        comes.Add(new Mesh { Name = "Arm" });
        var group = new AnimationObjectGroup(stays, comes);
        var mixer = new AnimationMixer(group);
        mixer.ClipAction(new AnimationClip("All",
        [
            new VectorKeyframeTrack("Arm.position", [0, 1], [0, 0, 0, 4, 0, 0]), new NumberKeyframeTrack("Arm.scale[x]", [0, 1], [1, 2]),
            new NumberKeyframeTrack("Arm.material.opacity", [0, 1], [1, 0])
        ])).Play();
        for (int i = 0; i < 5; i++) Change();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) Change();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(stays.Position, comes.Children[0].Position);
        Assert.NotEqual(0, stays.Position.X);

        void Change()
        {
            group.Remove(comes);
            mixer.Update(.01);
            group.Add(comes);
            group.Add(stays);
            mixer.Update(.01);
        }
    }

    [Fact]
    public void AGroupThatChangesKeepsWhatWasFound()
    {
        Group stays = new() { Name = "Arm" }, goes = new() { Name = "Arm" };
        var group = new AnimationObjectGroup(goes, stays);
        var mixer = new AnimationMixer(group);
        AnimationAction name = mixer.ClipAction(new AnimationClip("Name", [new StringKeyframeTrack("Arm.name", [0], ["Soldier"])])).Play();
        AnimationAction move = mixer.ClipAction(new AnimationClip("Move", [new VectorKeyframeTrack("Arm.position", [0, 1], [0, 0, 0, 4, 0, 0])])).Play();
        mixer.Update(.25);
        Assert.Equal(("Soldier", "Soldier", 1f), (stays.Name, goes.Name, stays.Position.X));
        group.Remove(goes);
        mixer.Update(.25);
        Assert.Equal((2f, 1f), (stays.Position.X, goes.Position.X));
        name.Stop();
        move.Stop();
        Assert.Equal(("Arm", "Soldier", 0f), (stays.Name, goes.Name, stays.Position.X));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANewMemberIsFoundBeforeAClipRenamesIt(bool nameFirst)
    {
        Group first = new() { Name = "Arm" }, second = new() { Name = "Arm" };
        var group = new AnimationObjectGroup(first);
        var mixer = new AnimationMixer(group);
        KeyframeTrack name = new StringKeyframeTrack("Arm.name", [0, .5f], ["Arm", "Soldier"]), move = new VectorKeyframeTrack("Arm.position", [0, 1], [0, 0, 0, 4, 0, 0]);
        mixer.ClipAction(new AnimationClip("Both", nameFirst ? [name, move] : [move, name])).Play();
        mixer.Update(.25);
        group.Add(second);
        mixer.Update(.35);
        Assert.Equal(("Soldier", "Soldier"), (first.Name, second.Name));
        Assert.Equal((2.4f, 2.4f), (first.Position.X, second.Position.X));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void ANewMemberMayStillChangeUntilAValueIsWritten(bool nameFirst, bool rests)
    {
        var first = new Mesh(new BufferGeometry(), new MeshStandardMaterial()) { Name = "Arm" };
        var group = new AnimationObjectGroup(first);
        var mixer = new AnimationMixer(group);
        KeyframeTrack name = new StringKeyframeTrack("Arm.name", [0, .3f], ["Arm", "Soldier"]), fade = new NumberKeyframeTrack("Arm.material.opacity", [0, 1], [1, 0]);
        AnimationAction both = mixer.ClipAction(new AnimationClip("Both", nameFirst ? [name, fade] : [fade, name])).Play();
        mixer.Update(.25);

        // One gets another material, the other its arm.
        Mesh second = new(new BufferGeometry(), new MeshStandardMaterial()) { Name = "Arm" }, late = new(new BufferGeometry(), new MeshStandardMaterial()) { Name = "Arm" };
        Material old = second.Material;
        var body = new Group();
        group.Add(second, body);
        if (rests)
        {
            // Neither a frame without a new value nor a look at the objects is a use.
            both.Paused = true;
            mixer.Update(.1);
            AnimationAction other = mixer.ClipAction(new AnimationClip("Other", [new NumberKeyframeTrack("Arm.material.opacity", [0], [0])]));
            other.Weight = 0;
            other.Play();
            mixer.Update(.1);
            both.Paused = false;
        }

        second.Material = new MeshStandardMaterial();
        body.Add(late);
        mixer.Update(.25);
        Assert.Equal((.5f, .5f, .5f), (first.Material.Opacity, second.Material.Opacity, late.Material.Opacity));
        Assert.Equal(("Soldier", "Soldier", 1f), (second.Name, late.Name, old.Opacity));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGroupThatWasEmptyWaitsForItsFirstPart(bool rests)
    {
        var group = new AnimationObjectGroup();
        var mixer = new AnimationMixer(group);
        AnimationAction walk = mixer.ClipAction(AnimationScene.Walk()).Play();
        walk.Paused = rests;
        walk.Time = rests ? .4 : 0;
        mixer.Update(.1);
        Group body = new(), arm = new() { Name = "Arm", Position = (9, 0, 0) };
        group.Add(body);
        mixer.Update(.1);
        mixer.Update(.1);
        body.Add(arm);
        mixer.Update(.1);
        Assert.Equal(1, arm.Position.X, 5);
        walk.Stop();
        Assert.Equal(9, arm.Position.X);
    }

    [Fact]
    public void ObjectsAtPlayAreLookedAtOnlyThen()
    {
        Group before = new(), after = new();
        var group = new AnimationObjectGroup(before);
        var mixer = new AnimationMixer(group);
        mixer.ClipAction(AnimationScene.Walk()).Play();
        mixer.Update(.1);
        group.Add(after);
        mixer.Update(.1);
        Group late = new() { Name = "Arm", Position = (9, 0, 0) }, arm = new() { Name = "Arm", Position = (9, 0, 0) };
        before.Add(late);
        after.Add(arm);
        mixer.Update(.2);
        Assert.Equal(9, late.Position.X);
        Assert.Equal(1, arm.Position.X, 5);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APartMayBeReplacedUntilTheClipFindsIt(bool playedBefore)
    {
        var group = new AnimationObjectGroup();
        var mixer = new AnimationMixer(group);
        AnimationAction walk = mixer.ClipAction(AnimationScene.Walk());
        if (playedBefore)
        {
            var known = new Group { Name = "Arm" };
            group.Add(known);
            walk.Play();
            mixer.Update(.1);
            group.Remove(known);
            walk.Stop();
        }

        walk.Play();
        walk.Paused = true;
        walk.Time = .4;
        mixer.Update(.1);
        Group body = new(), first = Arm(), second = Arm(), third = Arm();
        body.Add(first);
        group.Add(body);
        body.Remove(first);
        mixer.Update(.1);
        body.Add(second);
        mixer.Update(.1);
        Assert.Equal((9f, 1f), (first.Position.X, second.Position.X));

        // Now it has started, and keeps what it has found.
        body.Remove(second);
        body.Add(third);
        walk.Time = .2;
        mixer.Update(.1);
        Assert.Equal((9f, .5f, 9f), (first.Position.X, second.Position.X, third.Position.X));
        walk.Stop();
        Assert.Equal((9f, 9f, 9f), (first.Position.X, second.Position.X, third.Position.X));

        static Group Arm() => new() { Name = "Arm", Position = (9, 0, 0) };
    }

    [Theory]
    [InlineData(1)]
    [InlineData(.5)]
    [InlineData(0)]
    public void ALateFirstObjectStartsWithTheNextUpdate(double weight)
    {
        var group = new AnimationObjectGroup();
        var mixer = new AnimationMixer(group);
        AnimationAction pose = mixer.ClipAction(new AnimationClip("Fade", [new NumberKeyframeTrack(".material.opacity", [0], [.25f])])).Play();
        pose.Paused = true;
        pose.Weight = weight;
        mixer.Update(.1);
        Material first = new MeshStandardMaterial { Opacity = .25f }, second = new MeshStandardMaterial { Opacity = .75f }, third = new MeshStandardMaterial { Opacity = .5f };
        var mesh = new Mesh(new BufferGeometry(), first);
        group.Add(mesh);
        mesh.Material = second;
        mixer.Update(.1);
        Assert.Equal((.25f, (float)(.75 - (.5 * weight))), (first.Opacity, second.Opacity));

        // From now on it is the second one, as after Play.
        mesh.Material = third;
        mixer.Update(.1);
        pose.Stop();
        Assert.Equal((.25f, .75f, .5f), (first.Opacity, second.Opacity, third.Opacity));

        // Before that update there is nothing to take back.
        group.Remove(mesh);
        pose.Play();
        mixer.Update(.1);
        group.Add(mesh);
        pose.Stop();
        Assert.Equal(.5f, third.Opacity);
    }

    [Fact]
    public void TheLastTextOfAForgottenClipIsLetGo()
    {
        var part = new Group { Name = "Arm" };
        var mixer = new AnimationMixer(part);
        AnimationAction known = mixer.ClipAction(new AnimationClip("Known", [new StringKeyframeTrack(".name", [0], ["Soldier"])])).Play();
        known.Stop();
        WeakReference text = PlayAndForget();
        Collect();
        Assert.False(text.IsAlive);
        known.Play();
        mixer.Update(.1);
        Assert.Equal("Soldier", part.Name);
        known.Stop();
        Assert.Equal("Arm", part.Name);

        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference PlayAndForget()
        {
            string made = new('x', 1000);
            var clip = new AnimationClip("Other", [new StringKeyframeTrack(".name", [0], [made])]);
            mixer.ClipAction(clip).Play();
            mixer.Update(.1);
            Assert.Same(made, part.Name);
            mixer.UncacheClip(clip);
            Assert.Equal("Arm", part.Name);
            return new WeakReference(made);
        }
    }

    [Fact]
    public void ANumberThatMeansAnotherTextReachesNewObjectsToo()
    {
        Group a = new() { Name = "A" }, b = new() { Name = "B" };
        var group = new AnimationObjectGroup(a);
        var mixer = new AnimationMixer(group);
        AnimationClip soldier = Text("Soldier");
        mixer.ClipAction(soldier).Play();
        AnimationAction silent = mixer.ClipAction(Text("Nobody"));
        silent.Weight = 0;
        silent.Play();
        mixer.Update(.1);
        Assert.Equal("Soldier", a.Name);
        group.Add(b);
        mixer.UncacheClip(soldier);
        AnimationAction guard = mixer.ClipAction(Text("Guard")).Play();
        mixer.Update(.1);
        Assert.Equal(("Guard", "Guard"), (a.Name, b.Name));

        // Another number for the same text is no change, and neither is a text that comes in.
        a.Name = "Plain";
        guard.Weight = 0;
        mixer.ClipAction(new AnimationClip("Two", [new StringKeyframeTrack(".name", [0, 1], ["Guard", "Other"])])).Play();
        mixer.Update(.1);
        Assert.Equal(("Plain", "Guard"), (a.Name, b.Name));
        mixer.StopAllAction();
        Assert.Equal(("A", "A"), (a.Name, b.Name));

        static AnimationClip Text(string text) => new(text, [new StringKeyframeTrack(".name", [0], [text])]);
    }

    [Theory]
    [InlineData("replaced", 1)]
    [InlineData("replaced", 0)]
    [InlineData("plain", 1)]
    [InlineData("stopped", 0)]
    public void AMaterialThatANewMemberLosesIsLetGo(string how, double weight)
    {
        using var canvas = new CanvasClock();
        var group = new AnimationObjectGroup(new Mesh(new BufferGeometry(), new MeshStandardMaterial()));
        AnimationAction pose = new AnimationMixer(group).ClipAction(new AnimationClip("Fade", [new NumberKeyframeTrack(".material.opacity", [0, 10], [.25f, .25f])])).Play();
        (pose.Paused, pose.Weight) = (true, weight);
        canvas.State.AddMixer(pose.Mixer);
        canvas.Settle();
        for (int i = 0; i < Ravia.Three.Components.MotionChannels.Limit; i++) Send(new MeshStandardMaterial(), .5f, Ravia.Three.Components.Motion3D.Tween(100));
        var mesh = new Mesh();
        group.Add(mesh);
        WeakReference gone = Replace();
        Collect();
        Assert.False(gone.IsAlive);
        Assert.Equal(1, mesh.Material.Opacity);
        GC.KeepAlive(pose);

        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference Replace()
        {
            var old = new MeshStandardMaterial();
            mesh.Material = old;
            Send(old, .5f, Ravia.Three.Components.Motion3D.Tween(1));
            if (how == "plain") Send(old, .6f, Ravia.Three.Components.Motion3D.None);
            mesh.Material = new MeshStandardMaterial();
            if (how == "stopped") pose.Mixer.UncacheClip(pose.Clip);
            canvas.State.Invalidate();
            canvas.Tick();
            return new WeakReference(old);
        }

        void Send(Material item, float opacity, Ravia.Three.Components.Motion3D motion) =>
            Ravia.Three.Components.ThreeState.Place(canvas.State, AnimatedProperty.Of(item, AnimatedKind.Opacity), [opacity], motion, atOnce: false);
    }

    /// <summary>An app may compare its objects by name.</summary>
    private sealed class Named : Group
    {
        public override bool Equals(object? obj) => obj is Named other && other.Name == Name;

        public override int GetHashCode() => Name.GetHashCode(StringComparison.Ordinal);
    }

    [Fact]
    public void ObjectsThatAnAppCallsEqualAreStillTwo()
    {
        Named a = new() { Name = "Arm" }, b = new() { Name = "Arm" };
        var group = new AnimationObjectGroup(a);
        var mixer = new AnimationMixer(group);
        mixer.ClipAction(new AnimationClip("Move", [new VectorKeyframeTrack("Arm.position", [0, 1], [0, 0, 0, 4, 0, 0])])).Play();
        group.Remove(b);
        Assert.Equal(1, group.Count);
        group.Add(b);
        Assert.Equal(2, group.Count);
        mixer.Update(.25);
        group.Remove(a);
        mixer.Update(.25);
        Assert.Equal((1f, 2f, 1), (a.Position.X, b.Position.X, group.Count));

        // The property of an object stays the same when its hash changes.
        var own = new AnimationMixer(a);
        AnimationAction name = own.ClipAction(new AnimationClip("Name", [new StringKeyframeTrack(".name", [0], ["Soldier"])])).Play();
        own.Update(.1);
        own.ClipAction(new AnimationClip("Other", [new StringKeyframeTrack(".name", [0], ["Guard"])])).Play();
        Assert.Equal(1, own.Counts.Properties);
        own.UncacheRoot(a);
        Assert.Equal(("Arm", 0), (a.Name, own.Counts.Properties));
        Assert.False(name.IsScheduled());
    }

    [Fact]
    public void AnObjectThatGoesAwayInMotionIsLetGoAtOnce()
    {
        using var canvas = new CanvasClock();
        canvas.State.AddMixer(new AnimationMixer(new Group()));
        WeakReference gone = Start();

        // No frame has come in between; an app that draws by hand may take its time.
        Collect();
        Assert.False(gone.IsAlive);

        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference Start()
        {
            var part = new Group();
            Ravia.Three.Components.ThreeState.Place(canvas.State, AnimatedProperty.Of(part, AnimatedKind.Position), [1, 0, 0], Ravia.Three.Components.Motion3D.Spring(), atOnce: false);
            Assert.Equal(1, canvas.State.MovingCount);
            canvas.State.StopMotion(part);
            Assert.Equal(0, canvas.State.MovingCount);
            return new WeakReference(part);
        }
    }

    [Fact]
    public void TextsAreForgottenWithoutGarbage()
    {
        var root = new Group();
        for (int i = 0; i < 100; i++) root.Add(new Group { Name = $"N{i}" });
        var mixer = new AnimationMixer(root);
        AnimationClip clip = Names("a"), other = Names("b");
        long used = 0;
        for (int round = 0; round < 3; round++)
        {
            mixer.ClipAction(other).Play();
            mixer.ClipAction(clip).Play();
            mixer.UncacheClip(clip);
            long before = GC.GetAllocatedBytesForCurrentThread();
            mixer.UncacheClip(other);
            used = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        // What is left does not grow with the tracks.
        Assert.InRange(used, 0, 1000);

        static AnimationClip Names(string text) => new(text, [.. Enumerable.Range(0, 100).Select(i => new StringKeyframeTrack($"N{i}.name", [0], [text]))]);
    }

    [Fact]
    public void AMissingTrackIsReportedOnce()
    {
        using var listener = new Listener("OnlyHere");
        System.Diagnostics.Trace.Listeners.Add(listener);
        try
        {
            var mixer = new AnimationMixer(new Group());
            for (int i = 0; i < 3; i++) mixer.ClipAction(new AnimationClip($"{i}", [new VectorKeyframeTrack("OnlyHere.position", [0], [1, 2, 3])])).Play();
            Assert.Equal(["OnlyHere.position"], mixer.UnresolvedTracks);
        }
        finally
        {
            System.Diagnostics.Trace.Listeners.Remove(listener);
        }

#if DEBUG
        Assert.Equal(1, listener.Count);
#else
        Assert.Equal(0, listener.Count);
#endif
    }

    private sealed class Listener(string part) : System.Diagnostics.TraceListener
    {
        internal int Count { get; private set; }

        public override void Write(string? message) { }

        public override void WriteLine(string? message) => Count += message?.Contains(part, StringComparison.Ordinal) == true ? 1 : 0;
    }

    [Fact]
    public void TemporaryClipsLeaveNothingBehind()
    {
        var root = new Group { Name = "Sign" };
        var mixer = new AnimationMixer(root);
        AnimationAction own = mixer.ClipAction(Text("own", "still own")).Play();
        AnimationClip? last = null;
        for (int i = 0; i < 100; i++)
        {
            // The new clip comes before the old one goes, so their places in the list of texts alternate.
            AnimationClip clip = Text([.. Enumerable.Range(0, 1 + (i % 3)).Select(j => $"{i}.{j}")]);
            own.Weight = 0;
            mixer.ClipAction(clip).Play();
            if (last != null) mixer.UncacheClip(last);
            mixer.Update(.1);
            Assert.Equal($"{i}.0", root.Name);
            last = clip;
        }

        PropertyMixer property = own.Properties[0]!;
        Assert.InRange(property.AddTexts(["probe"]), 0u, 12u);
        WeakReference keys = Temporary();
        Collect();
        Assert.False(keys.IsAlive);
        mixer.UncacheClip(last!);
        (own.Weight, own.Paused, own.Time) = (1, true, 1);
        mixer.Update(.1);
        Assert.Equal("still own", root.Name);
        own.Stop();
        Assert.Equal("Sign", root.Name);

        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference Temporary()
        {
            var first = new AnimationClip("first", [new NumberKeyframeTrack(".scale[x]", [0], [2])]);
            var second = new AnimationClip("second", [new NumberKeyframeTrack(".scale[x]", [0], [4])]);
            mixer.ClipAction(first).Play();
            mixer.ClipAction(second).Play();
            mixer.UncacheClip(first);
            return new WeakReference(first.Tracks[0]);
        }

        static AnimationClip Text(params string[] texts) =>
            new(texts[0], [new StringKeyframeTrack(".name", [.. Enumerable.Range(0, texts.Length).Select(static i => (float)i)], texts)]);
    }

    [Fact]
    public void ATextThatStartsAgainAllocatesNothing()
    {
        var root = new Group { Name = "Sign" };
        var mixer = new AnimationMixer(root);
        AnimationAction action = mixer.ClipAction(new AnimationClip("Text", [new StringKeyframeTrack(".name", [0, 1], ["on", "off"])]));
        for (int i = 0; i < 5; i++) Restart();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) Restart();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal("on", root.Name);
        action.Stop();
        Assert.Equal("Sign", root.Name);

        void Restart()
        {
            action.Stop();
            action.Play();
            mixer.Update(.1);
        }
    }

    [Fact]
    public void OnlyMissingPathsOfKnownActionsAreListed()
    {
        var root = new Group();
        var mixer = new AnimationMixer(root);
        AnimationClip walk = AnimationScene.Walk(), other = new("Other",
            [new NumberKeyframeTrack("Arm.position[x]", [0], [1]), new VectorKeyframeTrack("Leg.position", [0], [1, 2, 3]), new VectorKeyframeTrack("Arm.position", [0], [1, 2, 3])]);
        mixer.ClipAction(walk).Play();
        mixer.ClipAction(other).Play();
        Assert.Equal(["Arm.position", "Arm.quaternion", "Arm.position[x]", "Leg.position"], mixer.UnresolvedTracks);
        mixer.UncacheClip(walk);
        Assert.Equal(["Arm.position[x]", "Leg.position", "Arm.position"], mixer.UnresolvedTracks);
        root.Add(new Group { Name = "Arm" });
        mixer.UncacheClip(other);
        Assert.Empty(mixer.UnresolvedTracks);
        mixer.ClipAction(walk).Play();
        Assert.Empty(mixer.UnresolvedTracks);
    }

    [Fact]
    public void TheRecordsHaveTheLayoutOfTheNativeSide()
    {
        // The same numbers as in native/ravia_three/src/animation/mod.rs.
        Assert.Equal((48, 32, 32, 72),
            (Unsafe.SizeOf<ThreeAnimTrack>(), Unsafe.SizeOf<ThreeAnimAction>(), Unsafe.SizeOf<ThreeAnimBinding>(), Unsafe.SizeOf<ThreeAnimFrame>()));
        Offsets<ThreeAnimTrack>(("Times", 0), ("Values", 8), ("Cursor", 16), ("Keys", 24), ("Interpolation", 28), ("Action", 32), ("Binding", 36), ("Base", 40), ("Floats", 44));
        Offsets<ThreeAnimAction>(("Time", 0), ("Weight", 8), ("Additive", 16), ("EndingStart", 20), ("EndingEnd", 24), ("Reserved", 28));
        Offsets<ThreeAnimBinding>(("Offset", 0), ("Size", 4), ("Mix", 8), ("Changed", 12), ("Weight", 16), ("Additive", 24));
        Offsets<ThreeAnimFrame>(("StructSize", 0), ("Version", 4), ("Tracks", 8), ("Actions", 16), ("Bindings", 24), ("Original", 32), ("Output", 40), ("Work", 48),
            ("TrackCount", 56), ("ActionCount", 60), ("BindingCount", 64), ("Floats", 68));

        static void Offsets<T>(params ReadOnlySpan<(string Field, int Offset)> fields)
            where T : unmanaged
        {
            foreach ((string field, int offset) in fields) Assert.Equal((field, offset), (field, (int)Marshal.OffsetOf<T>(field)));
            Assert.Equal(typeof(T).GetFields().Length, fields.Length);
            Assert.Equal(8, Unsafe.SizeOf<Shifted<T>>() - Unsafe.SizeOf<T>());
        }
    }

    /// <summary>The padding after the byte is the alignment.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Shifted<T>
        where T : unmanaged
    {
        public byte First;
        public T Second;
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
