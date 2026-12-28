using System.Text.Json;
using Ravia.Host;
using Ravia.Three.Components;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

/// <summary>Camera controls face their target before the first input, as in three.js r186 (issue 16).</summary>
public sealed class ControlAimTests
{
    private static readonly Vector3 s_focus = new(1, .5f, -1);

    /// <summary>The members the two unrelated control classes share.</summary>
    private sealed class Handle(IDisposable control) : IDisposable
    {
        private readonly Addons.Controls.OrbitControls? _orbit = control as Addons.Controls.OrbitControls;
        private readonly Addons.Controls.TrackballControls? _ball = control as Addons.Controls.TrackballControls;

        internal static Handle Create(string name, Camera camera) => new(name switch
        {
            "OrbitControls" => new Addons.Controls.OrbitControls(camera),
            "MapControls" => new Addons.Controls.MapControls(camera),
            _ => new Addons.Controls.TrackballControls(camera)
        });

        internal bool Pending => _orbit?.Pending ?? _ball!.Pending;

        internal void Aim(Vector3 target)
        {
            if (_orbit != null) _orbit.Target = target;
            else _ball!.Target = target;
        }

        internal void Limit(float min, float max)
        {
            if (_orbit != null) (_orbit.MinDistance, _orbit.MaxDistance) = (min, max);
            else (_ball!.MinDistance, _ball.MaxDistance) = (min, max);
        }

        internal void Damp()
        {
            if (_orbit != null) _orbit.EnableDamping = true;
            else _ball!.EnableDamping = true;
        }

        internal void Enable(bool on)
        {
            if (_orbit != null) _orbit.Enabled = on;
            else _ball!.Enabled = on;
        }

        internal void Drag(float dx) => _ = _orbit?.Drag(dx, 0, 200, _orbit.Ground, 200) ?? _ball!.Drag(dx, 0, 200, 200, false);

        internal bool Update(double delta) => _orbit?.Update(delta) ?? _ball!.Update(delta);

        internal void Reset()
        {
            _orbit?.Reset();
            _ball?.Reset();
        }

        public void Dispose() => control.Dispose();
    }

    private static PerspectiveCamera Camera() => new(50, 1, .1f, 2000) { Position = (0, 1.2f, 6) };

    [Theory]
    [InlineData("OrbitControls")]
    [InlineData("MapControls")]
    [InlineData("TrackballControls")]
    public void FacesTheTargetLikeR186(string name)
    {
        using var fixture = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Interaction", "controls.json")));
        JsonElement reference = fixture.RootElement.GetProperty(name + ".aim");
        PerspectiveCamera camera = Camera();
        using Handle controls = Handle.Create(name, camera);
        Pose(reference.GetProperty("created"), camera);
        Assert.False(controls.Pending);
        Assert.False(controls.Update(0));

        controls.Aim(s_focus);
        Assert.True(controls.Update(0));
        Pose(reference.GetProperty("retargeted"), camera);
        Assert.False(controls.Update(0));

        controls.Limit(0, 3);
        Assert.True(controls.Update(0));
        Pose(reference.GetProperty("limited"), camera);
        Assert.False(controls.Update(0));

        controls.Reset();
        Pose(reference.GetProperty("reset"), camera);
    }

    [Theory]
    [InlineData("OrbitControls")]
    [InlineData("TrackballControls")]
    public void AimingIsNotDampedAndRestStaysAtRest(string name)
    {
        PerspectiveCamera camera = Camera();
        using Handle controls = Handle.Create(name, camera);
        controls.Damp();
        controls.Aim(s_focus);
        Assert.True(controls.Update(0));
        Faces(camera, s_focus);
        Assert.False(controls.Pending);

        // A turn of 0.0001 radians counts, the other sign of the same turn does not.
        controls.Aim(new(s_focus.X + 7e-4f, s_focus.Y, s_focus.Z));
        Assert.True(controls.Update(0));
        Quaternion same = camera.Quaternion;
        camera.Quaternion.Set(-same.X, -same.Y, -same.Z, -same.W);
        Assert.False(controls.Update(0));
        controls.Aim(s_focus);
        controls.Update(0);

        // The app moved the camera.
        camera.Position = new(-3, 2, 4);
        Assert.True(controls.Update(.016));
        Faces(camera, s_focus);
        Assert.Equal(new Vector3(-3, 2, 4), camera.Position);

        // The limits hold at every distance without creeping, and nonsense is ignored.
        foreach ((float min, float max) in new[] { (7f, 9f), (.1f, 1.1f), (1 / 3f, 1 / 3f), (5f, 2f) })
        {
            controls.Limit(min, max);
            Assert.True(controls.Update(.016));
            Assert.Equal(MathF.Max(min, MathF.Min(max, camera.Position.DistanceTo(s_focus))), camera.Position.DistanceTo(s_focus), 1e-4f);
            Vector3 rest = camera.Position;
            for (int i = 0; i < 100; i++) Assert.False(controls.Update(.016));
            Assert.Equal(rest, camera.Position);
        }

        Vector3 last = camera.Position;
        controls.Limit(float.NaN, float.NaN);
        Assert.False(controls.Update(.016));
        controls.Limit(float.PositiveInfinity, float.PositiveInfinity);
        Assert.False(controls.Update(.016));
        Assert.Equal(last, camera.Position);
    }

    [Theory]
    [InlineData("OrbitControls")]
    [InlineData("TrackballControls")]
    public void ADisabledControlLeavesTheCameraAlone(string name)
    {
        PerspectiveCamera camera = Camera();
        using Handle controls = Handle.Create(name, camera);
        controls.Enable(false);
        controls.Aim(s_focus);
        Quaternion before = camera.Quaternion;
        Assert.False(controls.Update(.016));
        Assert.Equal(before, camera.Quaternion);
        controls.Enable(true);
        Assert.True(controls.Update(.016));
        Faces(camera, s_focus);
    }

    [Theory]
    [InlineData("OrbitControls")]
    [InlineData("MapControls")]
    [InlineData("TrackballControls")]
    public void TheFirstDragMovesOnlyByTheDrag(string name)
    {
        PerspectiveCamera camera = Camera();
        using Handle controls = Handle.Create(name, camera);
        Vector3 from = default, to = default;
        camera.GetWorldDirection(ref from);
        Vector3 position = camera.Position;
        controls.Drag(1);
        Assert.True(controls.Update(.016));
        camera.GetWorldDirection(ref to);
        Assert.InRange(from.AngleTo(to), 0, .04f);
        Assert.InRange(position.DistanceTo(camera.Position), 1e-3f, .25f);
    }

    [Fact]
    public void OrthographicCamerasAimToo()
    {
        foreach (string name in new[] { "OrbitControls", "TrackballControls" })
        {
            var camera = new OrthographicCamera(-2, 2, 2, -2) { Position = (0, 1.2f, 6) };
            using Handle controls = Handle.Create(name, camera);
            Faces(camera, default);
            controls.Limit(0, 3);

            // As in r186: Orbit limits the distance of every camera, Trackball only of a perspective one.
            Assert.Equal(name == "OrbitControls", controls.Update(0));
            Assert.Equal(name == "OrbitControls" ? 3 : 6.1188f, camera.Position.Length(), 1e-3f);
            Assert.Equal(1, camera.Zoom);
        }
    }

    [Theory]
    [InlineData("OrbitControls")]
    [InlineData("TrackballControls")]
    public void AimingAllocatesNothing(string name)
    {
        PerspectiveCamera camera = Camera();
        using Handle controls = Handle.Create(name, camera);
        for (int i = 0; i < 64; i++) Step(controls, i);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) Step(controls, i);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        static void Step(Handle controls, int i)
        {
            controls.Aim(new Vector3(i & 1, 0, 0));
            controls.Update(.016);
            controls.Update(.016);
        }
    }

    private static readonly CanvasCamera s_high = new() { Position = (0, 1.2f, 6), Fov = 90 };

    public static TheoryData<string> Tags => ["orbit", "map", "ball"];

    private static void Show(EditorScene page, string tag)
    {
        page.ShowOrbit = tag == "orbit";
        page.ShowMap = tag == "map";
        page.ShowBall = tag == "ball";
    }

    [Theory]
    [MemberData(nameof(Tags))]
    public void ATagAimsBeforeTheFirstFrame(string tag)
    {
        var page = new EditorScene { View = s_high, Focus = s_focus };
        Show(page, tag);
        using var rig = new Components.CanvasTestRig<EditorScene>(page, 200, 240) { UnmountOnDispose = true };
        for (int i = 0; i < 10 && page.Canvas?.State is not { FrameCount: > 0 }; i++) rig.Frame();
        Assert.Equal(1, page.Canvas!.State!.FrameCount);
        Faces(page.Canvas.State.Camera, s_focus);
        rig.RunUntilIdle();
        Assert.True(rig.IsIdle);
    }

    [Theory]
    [MemberData(nameof(Tags))]
    public void ATagAimsForANewTargetLimitOrCameraAndThenRests(string tag)
    {
        using var rig = new EditorRig(p => { p.View = s_high; Show(p, tag); });
        rig.Set(static p => p.Focus = s_focus);
        Faces(rig.State.Camera, s_focus);
        Assert.True(rig.Rig.IsIdle);

        rig.Set(static p => p.Farthest = 3);
        Assert.Equal(3, rig.State.Camera.Position.DistanceTo(s_focus), 1e-3f);

        rig.Set(static p => p.Farthest = 100);
        Camera first = rig.State.Camera;
        rig.Set(static p => p.ShowSecond = true);
        Assert.NotSame(first, rig.State.Camera);
        Faces(rig.State.Camera, s_focus);

        // At rest nothing is drawn, and the pose stays as the app sets it until something changes.
        long frames = rig.State.FrameCount;
        for (int i = 0; i < 20; i++) rig.Rig.Frame();
        Assert.Equal(frames, rig.State.FrameCount);
        Vector3 aside = new(9, 9, 9);
        rig.State.Camera.LookAt(aside);
        rig.State.Invalidate();
        rig.Settle();
        Faces(rig.State.Camera, aside);
    }

    [Fact]
    public void OnlyTheControlInUseAims()
    {
        // Orbit is mounted first and enabled, the Trackball last but disabled.
        using var rig = new EditorRig(static p =>
        {
            p.View = s_high;
            p.Focus = s_focus;
            p.ShowOrbit = p.ShowBall = true;
            p.BallEnabled = false;
        });
        Faces(rig.State.Camera, s_focus);
        Vector3 aside = new(9, 9, 9);
        rig.State.Camera.LookAt(aside);
        rig.Set(static p => p.OrbitEnabled = false);
        Faces(rig.State.Camera, aside);
        rig.Set(static p => p.Focus = new(0, 1, 0));
        Faces(rig.State.Camera, aside);

        // Turning a control on aims it, so that its first drag does not jump.
        rig.Set(static p => p.OrbitEnabled = true);
        Faces(rig.State.Camera, new(0, 1, 0));
    }

    [Theory]
    [InlineData("orbit")]
    [InlineData("ball")]
    public void ResetFacesTheFirstTarget(string tag)
    {
        using var rig = new EditorRig(p => { p.View = s_high; p.Focus = s_focus; Show(p, tag); });
        rig.DragTo(20, 20, 60, 60);
        Assert.True(rig.State.Camera.Position.DistanceTo(new Vector3(0, 1.2f, 6)) > .5f);
        rig.Page.Orbit?.Reset();
        rig.Page.Ball?.Reset();
        rig.Settle();
        Assert.Equal(new Vector3(0, 1.2f, 6), rig.State.Camera.Position);
        Faces(rig.State.Camera, s_focus);
    }

    [Fact]
    public void ATargetThatFollowsTheDraggedObjectWaitsForTheEnd()
    {
        using var rig = new EditorRig(static p => p.ShowOrbit = p.ShowTransform = true);
        rig.Page.Changed = () =>
        {
            rig.Page.Focus = rig.Cube.Position;
            rig.Page.Set(static _ => { });
        };
        Quaternion before = rig.State.Camera.Quaternion;
        rig.DragTo(EditorRig.OnX, 100, EditorRig.OnX + 40, 100, release: false);
        Assert.True(rig.Cube.Position.X > .5f);
        Assert.Equal(before, rig.State.Camera.Quaternion);
        rig.Mouse(PointerEventKind.Up, EditorRig.OnX + 40);
        rig.Settle();
        Faces(rig.State.Camera, rig.Cube.Position);
    }

    [Theory]
    [InlineData("orbit")]
    [InlineData("ball")]
    public void ATargetChangedDuringATapIsNotLost(string tag)
    {
        // A press on a mesh that can be dragged holds the pointer, even if it never becomes a drag.
        using var rig = new EditorRig(p => { p.ShowDrag = true; Show(p, tag); });
        rig.Mouse(PointerEventKind.Move, 100);
        rig.Mouse(PointerEventKind.Down, 100);
        rig.Settle();
        Assert.True(rig.State.Input!.HoldsEdit);
        Quaternion before = rig.State.Camera.Quaternion;
        rig.Set(static p => p.Focus = s_focus);
        Assert.Equal(before, rig.State.Camera.Quaternion);
        rig.Mouse(PointerEventKind.Up, 100);
        rig.Settle();
        Assert.Empty(rig.Trace);
        Faces(rig.State.Camera, s_focus);
        Assert.True(rig.Rig.IsIdle);
    }

    [Theory]
    [MemberData(nameof(Tags))]
    public void ResetKeepsTheLimitSoThatTheNextDragDoesNotJump(string tag)
    {
        using var rig = new EditorRig(p => { p.View = new CanvasCamera { Position = (0, 0, 10), Fov = 90 }; p.Farthest = 5; Show(p, tag); });
        Assert.Equal(5, rig.State.Camera.Position.Length(), 1e-3f);
        rig.Page.Orbit?.Reset();
        rig.Page.Map?.Reset();
        rig.Page.Ball?.Reset();
        rig.Settle();
        Assert.Equal(5, rig.State.Camera.Position.Length(), 1e-3f);
        Assert.True(rig.Rig.IsIdle);
    }

    [Fact]
    public void TheControlThatTakesOverAimsEveryTime()
    {
        // Both are enabled and the last one wins. Without it, the first one is in use again.
        using var rig = new EditorRig(static p => p.ShowOrbit = p.ShowBall = true);
        for (int i = 0; i < 3; i++)
        {
            rig.State.Camera.LookAt(new Vector3(9, 9, 9));
            rig.Set(static p => p.BallEnabled = false);
            Assert.IsType<Addons.Components.OrbitControls>(rig.State.Control);
            Faces(rig.State.Camera, default);
            rig.State.Camera.LookAt(new Vector3(9, 9, 9));
            rig.Set(static p => p.BallEnabled = true);
            Faces(rig.State.Camera, default);
        }
    }

    [Theory]
    [MemberData(nameof(Tags))]
    public void AimingFromAComponentAllocatesNothing(string tag)
    {
        using var rig = new EditorRig(p => Show(p, tag));
        ICameraController control = rig.State.Control!;
        Camera camera = rig.State.Camera;
        Vector3 aside = new(9, 9, 9);
        void Take()
        {
            camera.LookAt(aside);
            control.Bind(camera, takesOver: true);
            Assert.True(control.Update(16));
        }

        for (int i = 0; i < 50; i++) Take();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) Take();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Faces(camera, default);
    }

    [Fact]
    public void ManualCanvasesAimWithTheNextAdvance()
    {
        using var rig = new EditorRig(static p => { p.ShowOrbit = true; p.Loop = FrameLoop.Never; });
        rig.State.Advance(0);
        rig.Set(static p => p.Focus = s_focus);
        Assert.Equal(new Quaternion(), rig.State.Camera.Quaternion);
        rig.State.Advance(16);
        Faces(rig.State.Camera, s_focus);
    }

    [Theory]
    [InlineData("OrbitControls")]
    [InlineData("TrackballControls")]
    public void LimitsHoldFarFromTheOriginWithoutCreeping(string name)
    {
        var random = new Random(7);
        float Next(float size) => ((random.NextSingle() * 2) - 1) * size;
        foreach (float scale in new[] { 1f, 100, 1000, 20000 })
        {
            for (int i = 0; i < 2000; i++)
            {
                Vector3 target = new(Next(scale), Next(scale), Next(scale));
                PerspectiveCamera camera = new() { Position = (target.X + Next(9), target.Y + Next(9), target.Z + Next(9)) };
                using Handle controls = Handle.Create(name, camera);
                controls.Aim(target);
                controls.Limit(.5f, 3);
                controls.Update(0);
                Assert.False(controls.Update(0), $"{scale} {i}");
                Assert.InRange(camera.Position.DistanceTo(target), .5f - (1e-6f * scale) - 1e-5f, 3 + (1e-6f * scale) + 1e-5f);
            }
        }
    }

    [Fact]
    public void ACameraInsideAnotherObjectStaysAtRest()
    {
        var parent = new Group { Position = (2, 1, 0) };
        PerspectiveCamera camera = Camera();
        parent.Add(camera);
        using var controls = new Addons.Controls.OrbitControls(camera) { Target = s_focus };
        Assert.True(controls.Update(0));
        Vector3 direction = default, place = default, wanted = s_focus;
        camera.GetWorldDirection(ref direction);
        camera.GetWorldPosition(ref place);
        Assert.InRange(wanted.Sub(place).AngleTo(direction), 0, 2e-3f);
        Assert.False(controls.Update(0));
    }

    [Fact]
    public void ACanvasCameraFacesTheOriginLikeR3f()
    {
        foreach (bool orthographic in new[] { false, true })
        {
            using var rig = new EditorRig(p => p.View = s_high with { Orthographic = orthographic, Position = (3, 2, 5) });
            Faces(rig.State.Camera, default);
        }

        using var straight = new EditorRig();
        Assert.Equal(new Quaternion(), straight.State.Camera.Quaternion);
    }

    [Theory]
    [InlineData("orbit", true)]
    [InlineData("ball", true)]
    [InlineData("orbit", false)]
    [InlineData("ball", false)]
    public void ResetWaitsWhileAnObjectIsHeld(string tag, bool enabled)
    {
        using var rig = new EditorRig(p => { p.View = s_high; p.Focus = s_focus; p.ShowTransform = true; Show(p, tag); });
        rig.State.Camera.Position = (0, 0, 5);
        rig.State.Camera.LookAt(default(Vector3));
        rig.Set(p => p.OrbitEnabled = p.BallEnabled = enabled);
        rig.State.Camera.Position = (0, 0, 5);
        rig.State.Camera.LookAt(default(Vector3));
        rig.State.Invalidate();
        rig.Settle();
        rig.DragTo(EditorRig.OnX, 100, EditorRig.OnX + 10, 100, release: false);
        Assert.True(rig.State.Input!.HoldsEdit);
        rig.Page.Orbit?.Reset();
        rig.Page.Ball?.Reset();
        rig.Mouse(PointerEventKind.Move, EditorRig.OnX + 20);
        rig.Settle();
        Assert.Equal(new Vector3(0, 0, 5), rig.State.Camera.Position);
        rig.Mouse(PointerEventKind.Up, EditorRig.OnX + 20);
        rig.Settle();
        Assert.Equal(new Vector3(0, 1.2f, 6), rig.State.Camera.Position);
        Faces(rig.State.Camera, s_focus);
        Assert.True(rig.Rig.IsIdle);
    }

    [Theory]
    [InlineData("orbit", true)]
    [InlineData("ball", true)]
    [InlineData("orbit", false)]
    [InlineData("ball", false)]
    public void ATargetSetAfterAWaitingResetStays(string tag, bool resetFirst)
    {
        Vector3 later = new(2, 0, 0);
        using var rig = new EditorRig(p => { p.View = s_high; p.Focus = s_focus; p.ShowTransform = true; Show(p, tag); });
        rig.State.Camera.Position = (0, 0, 5);
        rig.State.Camera.LookAt(default(Vector3));
        rig.State.Invalidate();
        rig.Settle();
        rig.DragTo(EditorRig.OnX, 100, EditorRig.OnX + 10, 100, release: false);
        Assert.True(rig.State.Input!.HoldsEdit);
        if (resetFirst) Reset();
        rig.Set(p => p.Focus = later);
        if (!resetFirst) Reset();
        rig.Mouse(PointerEventKind.Up, EditorRig.OnX + 10);
        rig.Settle();
        Assert.Equal(new Vector3(0, 1.2f, 6), rig.State.Camera.Position);
        Faces(rig.State.Camera, resetFirst ? later : s_focus);
        Assert.True(rig.Rig.IsIdle);

        void Reset()
        {
            rig.Page.Orbit?.Reset();
            rig.Page.Ball?.Reset();
        }
    }

    [Theory]
    [InlineData("OrbitControls")]
    [InlineData("MapControls")]
    [InlineData("TrackballControls")]
    public void ACameraAtItsTargetFarFromTheOriginMovesOnce(string name)
    {
        Vector3 far = new(1e7f, 0, 0);
        PerspectiveCamera camera = new() { Position = far };
        using Handle controls = Handle.Create(name, camera);
        camera.Position = far;
        controls.Aim(far);
        controls.Limit(2, 100);
        Assert.True(controls.Update(0));
        Assert.Equal(2, camera.Position.DistanceTo(far), 1e-4f);
        Assert.Equal(2, camera.Position.Y, 1e-4f);
        Assert.False(controls.Update(0));
    }

    [Theory]
    [InlineData("OrbitControls")]
    [InlineData("MapControls")]
    [InlineData("TrackballControls")]
    public void ACameraAtItsTargetMovesToTheNearestDistance(string name)
    {
        foreach (Vector3 up in new Vector3[] { new(0, 1, 0), new(0, 0, 1), new(1, 0, 0) })
        {
            PerspectiveCamera camera = new() { Position = s_focus, Up = up };
            using Handle controls = Handle.Create(name, camera);
            camera.Position = s_focus;
            controls.Aim(s_focus);
            controls.Update(0);
            Assert.Equal(s_focus, camera.Position);
            controls.Limit(2, 100);
            Assert.True(controls.Update(0));

            // r186's OrbitControls looks down from above.
            Assert.Equal(2, camera.Position.DistanceTo(s_focus), 1e-4f);
            Vector3 offset = camera.Position;
            Assert.Equal(2, offset.Sub(s_focus).Dot(up), 1e-4f);
            Faces(camera, s_focus);
            Assert.False(controls.Update(0));
            controls.Drag(20);
            controls.Update(.016);
            Assert.Equal(2, camera.Position.DistanceTo(s_focus), 1e-3f);
            Faces(camera, s_focus);
        }
    }

    private static void Faces(Camera camera, Vector3 target)
    {
        Vector3 direction = default;
        camera.GetWorldDirection(ref direction);
        Vector3 wanted = target;
        Assert.InRange(wanted.Sub(camera.Position).AngleTo(direction), 0, 2e-3f);
    }

    private static void Pose(JsonElement expected, Camera camera)
    {
        for (int i = 0; i < 3; i++) Assert.Equal(expected[i].GetSingle(), camera.Position.GetComponent(i), 1e-5f);
        Quaternion q = camera.Quaternion;
        Assert.Equal(expected[3].GetSingle(), q.X, 1e-5f);
        Assert.Equal(expected[4].GetSingle(), q.Y, 1e-5f);
        Assert.Equal(expected[5].GetSingle(), q.Z, 1e-5f);
        Assert.Equal(expected[6].GetSingle(), q.W, 1e-5f);
    }
}
