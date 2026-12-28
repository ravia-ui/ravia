using Ravia.Three.Components;
using Ravia.Three.Tests.Components;
using Xunit;

namespace Ravia.Three.Tests.Animation;

/// <summary><c>Motion</c>: changed parameters glide, the canvas draws until they arrive and rests then.</summary>
public sealed class MotionTests
{
    private const double Step = 1000 / 60d;

    private sealed class Rig : IDisposable
    {
        private readonly CanvasTestRig<MotionScene> _rig;
        private double _now;

        internal Rig(Motion3D motion)
        {
            Page = new MotionScene { Motion = motion };
            _rig = new CanvasTestRig<MotionScene>(Page) { UnmountOnDispose = true };
            _now = State.LastFrameMs;
            Settle();
        }

        internal MotionScene Page { get; }

        internal ThreeState State => Page.Canvas!.State!;

        internal ComponentHost Host => _rig.Harness.Scene.Host;

        /// <summary>Changes parameters. The host draws the first frame along with the page, by its own clock.</summary>
        internal void Set(Action<MotionScene> change)
        {
            Page.Set(change);
            _rig.Controller.StepIfDirty();
            _now = State.LastFrameMs;
        }

        internal bool Tick()
        {
            _now += Step;
            if (!State.Renderer.HasAnimationLoop) return false;
            State.RunFrame(_now);
            return true;
        }

        internal int Settle()
        {
            int frames = 0;
            while (Tick()) Assert.True(++frames < 1000, "The canvas does not rest.");
            return frames;
        }

        public void Dispose() => _rig.Dispose();
    }

    [Fact]
    public void ATweenTakesItsTimeAndEndsExactly()
    {
        using var rig = new Rig(Motion3D.Tween(.25f, EasingCurve.Linear));
        Object3D box = rig.Page.Box!.Object;
        rig.Set(static p => p.Place = (8, 4, -2));

        // The first frame shows the start: the rest before does not count.
        Assert.Equal(0, box.Position.X);
        for (int i = 0; i < 6; i++) rig.Tick();
        Assert.Equal(3.2f, box.Position.X, 3);
        Assert.Equal(1.6f, box.Position.Y, 3);
        Assert.Equal(-.8f, box.Position.Z, 3);
        Assert.InRange(rig.Settle(), 9, 10);
        Assert.Equal(new Vector3(8, 4, -2), box.Position);
        Assert.Equal(0, rig.State.MovingCount);
        Assert.False(rig.Tick());
    }

    [Fact]
    public void ASpringKeepsItsSpeedWhenTheTargetChanges()
    {
        using var canvas = new CanvasClock();
        var box = new Group();
        canvas.Settle();
        canvas.Now += 60_000;
        Send(10);
        canvas.Tick();
        Assert.Equal(0, box.Position.X);
        for (int i = 0; i < 6; i++) canvas.Tick();
        float shown = box.Position.X;
        Send(-10);
        canvas.Tick();
        Assert.True(box.Position.X > shown, "It cannot turn round at once.");
        canvas.Settle();
        Assert.Equal(-10, box.Position.X);

        void Send(float x)
        {
            ThreeState.Place(canvas.State, AnimatedProperty.Of(box, AnimatedKind.Position), [x, 0, 0], Motion3D.Spring(), atOnce: false);
            canvas.State.Invalidate();
        }
    }

    [Fact]
    public void AllGlidingParametersArrive()
    {
        using var rig = new Rig(Motion3D.Tween(.1f));
        MotionScene page = rig.Page;
        var tint = new Color(.2f, .4f, .8f);
        rig.Set(p => (p.Place, p.Size, p.Turn, p.Tint, p.Amount) = ((1, 2, 3), (2, 3, 4), new Euler(.1f, .2f, .3f), tint, .5f));
        Assert.Equal(23, rig.State.MovingCount);
        for (int i = 0; i < 4; i++) rig.Tick();
        MeshStandardMaterial paint = page.Paint!.Object;
        float[] halfway =
        [
            page.Box!.Object.Position.X / 1, page.Box.Object.Scale.Y - 1, page.Box.Object.Rotation.Z / .3f, paint.Color.G / .4f,
            paint.Emissive.B / .8f, paint.EmissiveIntensity / .5f, paint.Opacity / .5f, paint.Roughness / .5f, paint.Metalness / .5f,
            page.Lamp!.Object.Color.R / .2f, page.Lamp.Object.Intensity / .5f, page.Lamp.Object.Position.Z / 3,
            page.Lambert!.Object.Color.R / .2f, page.Phong!.Object.Emissive.G / .4f, page.Toon!.Object.EmissiveIntensity / .5f,
            page.Matcap!.Object.Color.B / .8f, page.Basic!.Object.Color.R / .2f
        ];
        Assert.All(halfway, static part => Assert.InRange(part, .05f, 1.9f));
        rig.Settle();
        Assert.Equal(new Vector3(1, 2, 3), page.Box.Object.Position);
        Assert.Equal(new Vector3(2, 3, 4), page.Box.Object.Scale);
        Assert.Equal(new Euler(.1f, .2f, .3f), page.Box.Object.Rotation);
        Color[] colours =
        [
            paint.Color, paint.Emissive, page.Lamp.Object.Color, page.Lambert.Object.Color, page.Lambert.Object.Emissive, page.Phong.Object.Color,
            page.Phong.Object.Emissive, page.Toon.Object.Color, page.Toon.Object.Emissive, page.Matcap.Object.Color, page.Basic.Object.Color
        ];
        Assert.All(colours, colour => Assert.Equal(tint, colour));
        float[] numbers =
        [
            paint.EmissiveIntensity, paint.Opacity, paint.Roughness, paint.Metalness, page.Lamp.Object.Intensity,
            page.Lambert.Object.EmissiveIntensity, page.Phong.Object.EmissiveIntensity, page.Toon.Object.EmissiveIntensity
        ];
        Assert.All(numbers, static number => Assert.Equal(.5f, number));
    }

    [Fact]
    public void WithoutMotionAndWithReducedMotionValuesJump()
    {
        using var rig = new Rig(Motion3D.None);
        Object3D box = rig.Page.Box!.Object;
        rig.Set(static p => p.Place = (1, 0, 0));
        Assert.Equal(1, box.Position.X);
        Assert.Equal(0, rig.Settle());

        // Switching it on does not move anything. Then the system setting changes on the way.
        rig.Set(static p => p.Motion = Motion3D.Spring());
        rig.Set(static p => p.Place = (5, 0, 0));
        for (int i = 0; i < 4; i++) rig.Tick();
        Assert.InRange(box.Position.X, 1.01f, 4.9f);
        rig.Host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedMotion: true));
        rig.Tick();
        Assert.Equal(5, box.Position.X);
        Assert.Equal(0, rig.State.MovingCount);
        rig.Set(static p => p.Place = (6, 0, 0));
        Assert.Equal(6, box.Position.X);
    }

    [Fact]
    public void TurningMotionOffEndsItAtTheNewValue()
    {
        using var rig = new Rig(Motion3D.Spring());
        Object3D box = rig.Page.Box!.Object;
        rig.Set(static p => p.Place = (5, 0, 0));
        for (int i = 0; i < 3; i++) rig.Tick();
        rig.Set(static p => (p.Motion, p.Place) = (Motion3D.Tween(0), (7, 0, 0)));
        Assert.Equal(7, box.Position.X);
        rig.Settle();
        Assert.Equal(7, box.Position.X);
    }

    [Fact]
    public void ASpringMayTurnIntoATween()
    {
        using var rig = new Rig(Motion3D.Spring());
        Object3D box = rig.Page.Box!.Object;
        rig.Set(static p => p.Place = (6, 6, 0));
        for (int i = 0; i < 5; i++) rig.Tick();
        float x = box.Position.X, y = box.Position.Y;

        // Y keeps its target and must not jump there.
        rig.Set(static p => (p.Motion, p.Place) = (Motion3D.Tween(.5f), (0, 6, 0)));
        rig.Tick();
        Assert.InRange(box.Position.Y, y - .01f, y + .2f);
        Assert.InRange(box.Position.X, x - .2f, x + .01f);
        rig.Settle();
        Assert.Equal(new Vector3(0, 6, 0), box.Position);
    }

    [Fact]
    public void AnotherRotationOrderKeepsTheShownTurn()
    {
        using var rig = new Rig(Motion3D.Spring());
        Object3D box = rig.Page.Box!.Object;
        rig.Set(static p => p.Turn = new Euler(.5f, .4f, .3f));
        rig.Settle();
        Quaternion shown = box.Quaternion;
        rig.Set(static p => p.Turn = new Euler(.1f, .2f, .3f, EulerOrder.ZYX));
        Assert.True(box.Quaternion.AngleTo(shown) < 1e-3f);
        rig.Settle();
        Assert.Equal(new Euler(.1f, .2f, .3f, EulerOrder.ZYX), box.Rotation);

        // Also on the way.
        rig.Set(static p => p.Turn = new Euler(1.1f, -.6f, .9f, EulerOrder.ZYX));
        for (int i = 0; i < 12; i++) rig.Tick();
        shown = box.Quaternion;
        rig.Set(static p => p.Turn = new Euler(1, .5f, .3f));
        Assert.True(box.Quaternion.AngleTo(shown) < 1e-3f);
        rig.Tick();
        Assert.True(box.Quaternion.AngleTo(shown) < .1f);
        rig.Settle();
        Assert.Equal(new Euler(1, .5f, .3f), box.Rotation);
    }

    [Fact]
    public void AnElementThatGoesAwayEndsItsMotion()
    {
        using var rig = new Rig(Motion3D.Spring());
        rig.Set(static p => (p.Place, p.Amount) = ((5, 0, 0), .5f));
        PointLight lamp = rig.Page.Lamp!.Object;
        rig.Tick();
        rig.Tick();
        int moving = rig.State.MovingCount;
        rig.Set(static p => p.ShowLight = false);
        Assert.Equal(moving - 2, rig.State.MovingCount);
        float x = lamp.Position.X;
        rig.Settle();
        Assert.Equal(x, lamp.Position.X);
    }

    [Fact]
    public void ManyMovingPropertiesAllocateNothingAndTheRestJump()
    {
        using var canvas = new CanvasClock();
        ThreeState state = canvas.State;
        Object3D[] objects = [.. Enumerable.Range(0, 130).Select(static _ => new Group())];
        foreach (Object3D item in objects) state.Scene.Add(item);
        Motion3D motion = Motion3D.Spring(SpringConfig.Gentle);
        Send(1);
        Assert.Equal(MotionChannels.Limit, state.MovingCount);
        Assert.Equal(0, objects[127].Rotation.X);
        Assert.Equal(1, objects[129].Rotation.X);
        for (int i = 0; i < 5; i++) canvas.Tick();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++) canvas.Tick();
        Send(2);
        for (int i = 0; i < 30; i++) canvas.Tick();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        canvas.Settle();
        Assert.All(objects, static o => Assert.Equal((2f, 2f, 2f), (o.Position.X, o.Rotation.X, o.Scale.X)));

        // The places are free again.
        Send(3);
        Assert.Equal(MotionChannels.Limit, state.MovingCount);
        state.StopMotion(objects[0]);
        Assert.Equal(MotionChannels.Limit - 3, state.MovingCount);

        void Send(float to)
        {
            foreach (Object3D item in objects)
                foreach (AnimatedKind kind in (ReadOnlySpan<AnimatedKind>)[AnimatedKind.Position, AnimatedKind.Rotation, AnimatedKind.Scale])
                    ThreeState.Place(state, AnimatedProperty.Of(item, kind), [to, to, to], motion, atOnce: false);
            state.Invalidate();
        }
    }

    [Fact]
    public void PropertiesThatArriveTogetherAllocateNothing()
    {
        using var canvas = new CanvasClock();
        var scene = new AnimationScene();
        canvas.State.AddMixer(scene.Mixer);
        scene.Mixer.ClipAction(AnimationScene.Walk()).Play();
        Object3D[] objects = [.. Enumerable.Range(0, MotionChannels.Limit).Select(static _ => new Group())];
        foreach (Object3D item in objects)
            ThreeState.Place(canvas.State, AnimatedProperty.Of(item, AnimatedKind.Position), [1, 2, 3], Motion3D.Tween(.2f), atOnce: false);
        for (int i = 0; i < 8; i++) canvas.Tick();
        Assert.Equal(MotionChannels.Limit, canvas.State.MovingCount);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 12; i++) canvas.Tick();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(0, canvas.State.MovingCount);
        Assert.All(objects, static o => Assert.Equal(new Vector3(1, 2, 3), o.Position));
    }

    [Fact]
    public void AClipGetsItsPropertyBackWithReducedMotionToo()
    {
        using var rig = new Rig(Motion3D.Tween(.1f));
        Object3D box = rig.Page.Box!.Object;
        AnimationAction pose = Pose(new AnimationMixer(box));
        rig.State.AddMixer(pose.Mixer);
        rig.Settle();
        Assert.Equal(1, box.Position.X);
        rig.Host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedMotion: true));
        rig.Set(static p => p.Place = (5, 0, 0));
        rig.Settle();
        Assert.Equal(1, box.Position.X);

        // An action without influence leaves the value alone.
        pose.Weight = 0;
        rig.Settle();
        rig.Set(static p => p.Place = (6, 0, 0));
        rig.Settle();
        Assert.Equal(6, box.Position.X);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APlainChangeStaysUntilAClipHasANewValue(bool onTheWay)
    {
        using var rig = new Rig(Motion3D.Tween(1));
        Object3D box = rig.Page.Box!.Object;
        AnimationAction pose = Pose(new AnimationMixer(box));
        rig.State.AddMixer(pose.Mixer);
        rig.Settle();
        if (onTheWay)
        {
            rig.Set(static p => p.Place = (5, 0, 0));
            for (int i = 0; i < 5; i++) rig.Tick();
            Assert.NotEqual(0, rig.State.MovingCount);
        }

        rig.Set(static p => (p.Motion, p.Place) = (Motion3D.None, (7, 0, 0)));
        rig.Settle();
        Assert.Equal((7f, 0), (box.Position.X, rig.State.MovingCount));
    }

    [Fact]
    public void APlainTurnInAnotherOrderStays()
    {
        using var rig = new Rig(Motion3D.Tween(1));
        Object3D box = rig.Page.Box!.Object;
        var mixer = new AnimationMixer(box);
        mixer.ClipAction(new AnimationClip("Pose", [new QuaternionKeyframeTrack(".quaternion", [0, 10], AnimationScene.Turns(AnimationScene.Turn(1, 0, 0), AnimationScene.Turn(1, 0, 0)))])).Play().Paused = true;
        rig.State.AddMixer(mixer);
        rig.Settle();
        rig.Set(static p => p.Turn = new Euler(.5f, .4f, .3f));
        for (int i = 0; i < 5; i++) rig.Tick();
        var turn = new Euler(.1f, .2f, .3f, EulerOrder.ZYX);
        rig.Set(p => (p.Motion, p.Turn) = (Motion3D.None, turn));
        rig.Settle();
        Assert.Equal(turn, box.Rotation);
    }

    [Fact]
    public void APlainChangeAfterTheLastTickStays()
    {
        using var canvas = new CanvasClock();
        var box = new Group();
        AnimationAction pose = Pose(new AnimationMixer(box));
        canvas.State.AddMixer(pose.Mixer);
        canvas.Settle();
        Send(5, Motion3D.Tween(.1f));
        canvas.State.Invalidate();
        for (int i = 0; i < 30 && canvas.State.MovingCount > 0; i++) Assert.True(canvas.Tick());
        Assert.Equal((5f, true), (box.Position.X, canvas.WantsFrame));
        Send(7, Motion3D.None);
        canvas.Settle();
        Assert.Equal(7, box.Position.X);

        // A new value of the clip goes over it.
        pose.Paused = false;
        pose.Weight = .5;
        canvas.Tick();
        canvas.Tick();
        Assert.Equal(.5f, box.Position.X);

        void Send(float x, Motion3D motion) =>
            ThreeState.Place(canvas.State, AnimatedProperty.Of(box, AnimatedKind.Position), [x, 0, 0], motion, atOnce: false);
    }

    [Fact]
    public void AMotionInAGroupConcernsOnlyItsObject()
    {
        using var canvas = new CanvasClock();
        Group a = new(), b = new();
        AnimationAction pose = Pose(new AnimationMixer(new AnimationObjectGroup(a, b)));
        canvas.State.AddMixer(pose.Mixer);
        canvas.Settle();
        Assert.Equal((1f, 1f), (a.Position.X, b.Position.X));
        Send(b, 7, Motion3D.None);
        Send(a, 5, Motion3D.Tween(.1f));
        canvas.State.Invalidate();
        canvas.Settle();
        Assert.Equal((1f, 7f), (a.Position.X, b.Position.X));
        pose.Weight = .5;
        canvas.Settle();
        Assert.Equal((.5f, .5f), (a.Position.X, b.Position.X));

        void Send(Object3D item, float x, Motion3D motion) =>
            ThreeState.Place(canvas.State, AnimatedProperty.Of(item, AnimatedKind.Position), [x, 0, 0], motion, atOnce: false);
    }

    [Fact]
    public void AClipGetsItsPropertyBackWhenThereIsNoRoomToMove()
    {
        using var canvas = new CanvasClock();
        var box = new Group();
        AnimationAction pose = Pose(new AnimationMixer(box));
        canvas.State.AddMixer(pose.Mixer);
        canvas.Settle();
        for (int i = 0; i < MotionChannels.Limit; i++) Send(new Group());
        Send(box);
        Assert.Equal((5f, MotionChannels.Limit), (box.Position.X, canvas.State.MovingCount));
        canvas.Tick();
        Assert.Equal(1, box.Position.X);

        void Send(Object3D item) =>
            ThreeState.Place(canvas.State, AnimatedProperty.Of(item, AnimatedKind.Position), [5, 0, 0], Motion3D.Tween(1), atOnce: false);
    }

    [Fact]
    public void AClipGetsANewObjectOfItsGroupBackToo()
    {
        using var canvas = new CanvasClock();
        Group a = new(), back = new() { Position = (1, 0, 0) }, plain = new() { Position = (1, 0, 0) }, other = new() { Position = (7, 0, 0) };
        var group = new AnimationObjectGroup(a);
        AnimationAction pose = Pose(new AnimationMixer(group));
        canvas.State.AddMixer(pose.Mixer);
        canvas.Settle();
        for (int i = 0; i < MotionChannels.Limit; i++) Send(new Group(), 5, Motion3D.Tween(1));

        // No frame between these, and no room to move.
        group.Add(plain, back, other);
        Send(plain, 5, Motion3D.Tween(1));
        Send(plain, 6, Motion3D.None);
        Send(back, 5, Motion3D.Tween(1));
        canvas.Tick();
        Assert.Equal((1f, 1f, 6f, 7f), (a.Position.X, back.Position.X, plain.Position.X, other.Position.X));

        // The others still are what they were in the order of the group, and follow the next value.
        group.Remove(a, back);
        pose.Weight = .5;
        canvas.Tick();
        Assert.Equal((.5f, .5f), (plain.Position.X, other.Position.X));

        void Send(Object3D item, float x, Motion3D motion) =>
            ThreeState.Place(canvas.State, AnimatedProperty.Of(item, AnimatedKind.Position), [x, 0, 0], motion, atOnce: false);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APlainChangeStaysInAGroupThatWasEmpty(bool ticks)
    {
        using var canvas = new CanvasClock();
        Group a = new() { Position = (1, 0, 0) }, b = new() { Position = (7, 0, 0) }, c = new() { Position = (7, 0, 0) };
        var group = new AnimationObjectGroup();
        AnimationAction pose = Pose(new AnimationMixer(group));
        canvas.State.AddMixer(pose.Mixer);
        canvas.Settle();
        for (int i = 0; i < MotionChannels.Limit; i++) Send(new Group(), 5, Motion3D.Tween(1));
        group.Add(a, b, c);
        if (ticks) canvas.Tick();
        Assert.Equal((1f, 7f), (a.Position.X, b.Position.X));

        // The value of the clip is the one that the first object has already, so nothing is written unless a motion asks for it.
        Send(b, 5, Motion3D.Tween(1));
        Send(b, 6, Motion3D.None);
        Send(c, 5, Motion3D.Tween(1));
        if (ticks) Send(a, 8, Motion3D.None);
        for (int i = 0; i < 3; i++) canvas.Tick();
        Assert.Equal((ticks ? 8f : 1f, 6f, 1f), (a.Position.X, b.Position.X, c.Position.X));

        void Send(Object3D item, float x, Motion3D motion) =>
            ThreeState.Place(canvas.State, AnimatedProperty.Of(item, AnimatedKind.Position), [x, 0, 0], motion, atOnce: false);
    }

    [Theory]
    [InlineData("stays", .25f)]
    [InlineData("replaced", .5f)]
    [InlineData("and back", .25f)]
    [InlineData("plain in between", .5f)]
    public void AJumpBelongsToTheMaterialThatMadeIt(string how, float expected)
    {
        using var canvas = new CanvasClock();
        Mesh a = new(new BufferGeometry(), new MeshStandardMaterial()), b = new(new BufferGeometry(), new MeshStandardMaterial());
        var group = new AnimationObjectGroup(a);
        AnimationAction pose = new AnimationMixer(group).ClipAction(new AnimationClip("Fade", [new NumberKeyframeTrack(".material.opacity", [0, 10], [.25f, .25f])])).Play();
        pose.Paused = true;
        canvas.State.AddMixer(pose.Mixer);
        canvas.Settle();
        for (int i = 0; i < MotionChannels.Limit; i++) Send(new MeshStandardMaterial(), Motion3D.Tween(1));
        group.Add(b);
        Material first = b.Material, second = new MeshStandardMaterial { Opacity = .5f };
        Send(first, Motion3D.Tween(1));
        if (how != "stays") b.Material = second;
        if (how == "plain in between") Send(first, Motion3D.None);
        if (how is "and back" or "plain in between") b.Material = first;
        canvas.Tick();
        Assert.Equal((.25f, expected), (a.Material.Opacity, b.Material.Opacity));

        void Send(Material item, Motion3D motion) =>
            ThreeState.Place(canvas.State, AnimatedProperty.Of(item, AnimatedKind.Opacity), [.5f], motion, atOnce: false);
    }

    private static AnimationAction Pose(AnimationMixer mixer)
    {
        AnimationAction pose = mixer.ClipAction(new AnimationClip("Pose", [new VectorKeyframeTrack(".position", [0, 10], [1, 0, 0, 1, 0, 0])])).Play();
        pose.Paused = true;
        return pose;
    }

    [Fact]
    public void MotionWinsOverAMixerWhileItMoves()
    {
        using var canvas = new CanvasClock();
        var scene = new AnimationScene();
        canvas.State.AddMixer(scene.Mixer);
        scene.Mixer.ClipAction(AnimationScene.Walk()).Play();
        for (int i = 0; i < 3; i++) canvas.Tick();
        ThreeState.Place(canvas.State, AnimatedProperty.Of(scene.Arm, AnimatedKind.Position), [100, 0, 0], Motion3D.Tween(.1f), atOnce: false);
        for (int i = 0; i < 6; i++) canvas.Tick();
        Assert.True(scene.Arm.Position.X > 50);
        for (int i = 0; i < 3; i++) canvas.Tick();
        Assert.True(scene.Arm.Position.X < 2);
    }

    [Theory]
    [InlineData("position")]
    [InlineData("part")]
    [InlineData("turn")]
    [InlineData("paused")]
    [InlineData("group")]
    public void AClipThatStandsStillGetsItsPropertyBack(string how)
    {
        using var canvas = new CanvasClock();
        var arm = new Group { Name = "Arm" };
        float[] times = [0, 10];
        KeyframeTrack track = how switch
        {
            "part" => new NumberKeyframeTrack("Arm.position[x]", times, [1, 1]),
            "turn" => new QuaternionKeyframeTrack("Arm.quaternion", times, AnimationScene.Turns(AnimationScene.Turn(1, 0, 0), AnimationScene.Turn(1, 0, 0))),
            _ => new VectorKeyframeTrack("Arm.position", times, [1, 0, 0, 1, 0, 0])
        };
        AnimationMixer mixer = how == "group" ? new(new AnimationObjectGroup(arm)) : new(arm);
        canvas.State.AddMixer(mixer);
        AnimationAction pose = mixer.ClipAction(new AnimationClip("Pose", [track])).Play();
        canvas.Tick();
        if (how == "paused")
        {
            pose.Paused = true;
            canvas.Settle();
        }

        float Shown() => how == "turn" ? arm.Rotation.X : arm.Position.X;
        Assert.Equal(1, Shown(), 5);
        ThreeState.Place(canvas.State, AnimatedProperty.Of(arm, how == "turn" ? AnimatedKind.Rotation : AnimatedKind.Position), [2, 0, 0], Motion3D.Tween(.1f), atOnce: false);
        canvas.State.Invalidate();
        for (int i = 0; i < 5; i++) canvas.Tick();
        Assert.InRange(Shown(), 1.1f, 2);
        for (int i = 0; i < 6; i++) canvas.Tick();
        Assert.Equal(0, canvas.State.MovingCount);
        Assert.Equal(1, Shown(), 5);
        if (how == "paused") Assert.InRange(canvas.Settle(), 0, 1);
    }

    [Fact]
    public void AClipThatIsOverLeavesThePropertyToMotion()
    {
        using var canvas = new CanvasClock();
        var scene = new AnimationScene();
        canvas.State.AddMixer(scene.Mixer);
        scene.Mixer.ClipAction(AnimationScene.Walk()).SetLoop(AnimationLoop.Once).Play();
        canvas.Settle();
        ThreeState.Place(canvas.State, AnimatedProperty.Of(scene.Arm, AnimatedKind.Position), [8, 0, 0], Motion3D.Tween(.1f), atOnce: false);
        canvas.State.Invalidate();
        for (int i = 0; i < 30 && canvas.State.MovingCount > 0; i++) Assert.True(canvas.Tick());
        Assert.Equal(0, canvas.State.MovingCount);
        Assert.False(canvas.WantsFrame);
        Assert.Equal(8, scene.Arm.Position.X);
    }

    [Fact]
    public void ATweenTurnsRoundAtOnce()
    {
        using var canvas = new CanvasClock();
        var box = new Group();
        Send(10);
        canvas.Tick();
        for (int i = 0; i < 24; i++) canvas.Tick();
        float shown = box.Position.X;
        Assert.InRange(shown, 3, 5);
        Send(0);
        canvas.Tick();
        Assert.InRange(box.Position.X, shown - .5f, shown - .01f);
        canvas.Settle();
        Assert.Equal(0, box.Position.X);

        void Send(float x)
        {
            ThreeState.Place(canvas.State, AnimatedProperty.Of(box, AnimatedKind.Position), [x, 0, 0], Motion3D.Tween(1, EasingCurve.Linear), atOnce: false);
            canvas.State.Invalidate();
        }
    }
}
