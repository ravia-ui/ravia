using System.Runtime.CompilerServices;
using Ravia.Host;
using Ravia.Three.Tests.Components;
using Xunit;
using Look = Ravia.Three.Addons.Controls.PointerLockControls;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-3 matrix 8: looking around with a captured mouse.</summary>
public sealed class PointerLockControlsTests
{
    [Theory]
    [InlineData(100, 0, 1, -.2f, 0)]
    [InlineData(0, 100, 1, 0, -.2f)]
    [InlineData(-50, -25, 2, .2f, .1f)]
    [InlineData(0, 5000, 1, 0, -MathF.PI / 2)]
    [InlineData(0, -5000, 1, 0, MathF.PI / 2)]
    [InlineData(10, 10, 0, 0, 0)]
    public void TurnsLikeThreeJs(float dx, float dy, float speed, float yaw, float pitch)
    {
        foreach (float roll in new[] { 0f, .3f })
        {
            var camera = new PerspectiveCamera { Rotation = new(0, 0, roll, EulerOrder.YXZ) };
            var look = new Look { PointerSpeed = speed };
            look.Look(dx / 2, dy);
            look.Look(dx / 2, 0);
            look.Update(camera);
            Assert.False(look.Pending);
            Quaternion expected = default;
            expected.SetFromEuler(new Euler(pitch, yaw, roll, EulerOrder.YXZ));
            Assert.Equal(1, MathF.Abs(expected.Dot(camera.Quaternion)), 1e-6f);
        }
    }

    [Fact]
    public void KeepsTurningAtThePole()
    {
        var camera = new PerspectiveCamera();
        var look = new Look();
        look.Look(0, 5000);
        look.Update(camera);
        for (int i = 0; i < 100; i++)
        {
            look.Look(5, 3);
            look.Update(camera);
        }

        look.Look(0, -500);
        look.Update(camera);
        Euler angles = new();
        angles.SetFromQuaternion(camera.Quaternion, EulerOrder.YXZ);
        Assert.Equal(-1, angles.Y, .01f);
        Assert.Equal(1 - (MathF.PI / 2), angles.X, .01f);
        Assert.Equal(0, angles.Z, .01f);
        look.Look(float.NaN, 1);
        Assert.False(look.Pending);
        look.PointerSpeed = float.NaN;
        look.Look(1, 1);
        Assert.False(look.Update(camera));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HoldsTheCameraWhateverTheMountOrder(bool lookFirst)
    {
        using var rig = new LookRig(p => { p.ShowOrbit = true; p.LookFirst = lookFirst; });
        Assert.True(rig.Look.IsSupported);
        Assert.False(rig.Look.IsLocked);
        Assert.Same(rig.Page.Orbit, rig.State.Control);
        Assert.True(rig.Look.Lock());
        Assert.True(rig.Look.IsLocked);
        Assert.Same(rig.Look, rig.State.Control);
        Assert.True(rig.Look.Lock());
        rig.Settle();
        Assert.True(rig.Look.IsLocked);
        Assert.Equal((1, 0), (rig.Pointer.Locks, rig.Pointer.Releases));

        // A controller that arrives later does not take over.
        rig.Set(static p => p.ShowBall = true);
        Assert.Same(rig.Look, rig.State.Control);
        Vector3 position = rig.State.Camera.Position;
        rig.Pointer.Target!.Move(100, 0);
        rig.Settle();
        Assert.Equal(-.2f, rig.State.Camera.Rotation.Y, 1e-5f);
        Assert.Equal(position, rig.State.Camera.Position);
        rig.Pointer.Lose();
        Assert.False(rig.Look.IsLocked);
        Assert.Same(rig.Page.Ball, rig.State.Control);
        Assert.Equal(["locked", "free"], rig.Trace);
        Assert.Equal(0, rig.Pointer.Releases);

        // The first drag afterwards is a whole one.
        rig.DragTo(20, 20, 60, 20);
        Assert.True(rig.State.Camera.Position.DistanceTo(position) > .5f);
        Assert.True(rig.Rig.IsIdle);
    }

    [Fact]
    public void MotionIsAppliedOncePerFrameAndRestsAfterwards()
    {
        using var rig = new LookRig(static p => p.Loop = FrameLoop.Never);
        Assert.True(rig.Look.Lock());
        for (int i = 0; i < 10; i++) rig.Pointer.Target!.Move(10, 5);
        Assert.Equal(new Quaternion(), rig.State.Camera.Quaternion);
        rig.State.Advance(16);
        Assert.Equal(-.2f, rig.State.Camera.Quaternion.Y * 2, 1e-2f);
        Quaternion once = rig.State.Camera.Quaternion;
        rig.State.Advance(32);
        Assert.Equal(once, rig.State.Camera.Quaternion);

        using var demand = new LookRig();
        Assert.True(demand.Look.Lock());
        demand.Settle();
        long frames = demand.State.FrameCount;
        for (int i = 0; i < 10; i++) demand.Pointer.Target!.Move(10, 5);
        demand.Settle();
        Assert.Equal(frames + 1, demand.State.FrameCount);
        Assert.Equal(once, demand.State.Camera.Quaternion);
    }

    [Fact]
    public void AClickMeansTheCentreOfTheView()
    {
        using var rig = new LookRig(static p => p.Listen = p.ShowTransform = true);
        rig.Set(static p => p.Target = null);
        Assert.True(rig.Look.Lock());
        rig.Trace.Clear();
        rig.Pointer.Click();
        Assert.Equal(["over", "down", "up", "click", "out"], rig.Trace);
        rig.Trace.Clear();
        Thread.Sleep(400);
        rig.Pointer.Click();
        Assert.Equal(1, rig.Count("click"));
        Assert.Equal(0, rig.Count("double"));

        // One button at a time.
        rig.Trace.Clear();
        IRelativePointerTarget target = rig.Pointer.Target!;
        target.Button(false, true, KeyModifiers.None);
        target.Button(true, true, KeyModifiers.None);
        target.Button(true, false, KeyModifiers.None);
        target.Button(false, false, KeyModifiers.None);
        Assert.Equal(1, rig.Count("down"));
        Assert.Equal(1, rig.Count("up"));

        // Looking elsewhere, there is nothing to click.
        target.Move(800, 0);
        rig.Settle();
        rig.Trace.Clear();
        rig.Pointer.Click();
        Assert.Empty(rig.Trace);
    }

    [Fact]
    public void HandlesAreOutOfReach()
    {
        using var rig = new LookRig(static p => p.ShowTransform = p.Listen = true);
        Assert.True(rig.Look.Lock());
        rig.Trace.Clear();
        rig.Pointer.Target!.Button(false, true, KeyModifiers.None);
        Assert.False(rig.State.Input!.HoldsEdit);
        rig.Pointer.Target.Button(false, false, KeyModifiers.None);
        Assert.Equal(0, rig.Count("start"));
        Assert.Equal(1, rig.Count("click"));
    }

    [Fact]
    public void LosingTheMouseCancelsAHeldButton()
    {
        using var rig = new LookRig(static p => p.Listen = true);
        Assert.True(rig.Look.Lock());
        rig.Pointer.Target!.Button(false, true, KeyModifiers.None);
        rig.Trace.Clear();
        IRelativePointerTarget target = rig.Pointer.Target;
        rig.Pointer.Lose();
        Assert.Equal(1, rig.Count("cancel"));
        target.Button(false, false, KeyModifiers.None);
        target.Move(5, 5);
        Assert.Equal(0, rig.Count("up") + rig.Count("click"));
        rig.Settle();
        Assert.Equal(new Quaternion(), rig.State.Camera.Quaternion);
        rig.Mouse(PointerEventKind.Down, 100);
        rig.Mouse(PointerEventKind.Up, 100);
        Assert.Equal(1, rig.Count("click"));
    }

    [Theory]
    [InlineData("camera")]
    [InlineData("disable")]
    [InlineData("remove")]
    [InlineData("canvas")]
    [InlineData("host")]
    [InlineData("unlock")]
    public void EveryEndReleasesOnce(string how)
    {
        using var rig = new LookRig(static p => p.ShowOrbit = true);
        Assert.True(rig.Look.Lock());
        rig.Settle();
        var look = rig.Look;
        switch (how)
        {
            case "camera": rig.Set(static p => p.ShowSecond = true); break;
            case "disable": rig.Set(static p => p.LookEnabled = false); break;
            case "remove": rig.Set(static p => p.ShowLook = false); break;
            case "canvas": rig.Set(static p => p.ShowCanvas = false); break;
            case "host": rig.Rig.Harness.Scene.UnmountScene(); break;
            default: look.Unlock(); look.Unlock(); break;
        }

        Assert.Null(rig.Pointer.Target);
        Assert.Equal(1, rig.Pointer.Releases);
        Assert.False(look.IsLocked);
        Assert.Equal(["locked", "free"], rig.Trace);
        if (how is "disable" or "remove" or "canvas" or "host") Assert.False(look.Lock());
        if (how is not ("canvas" or "host")) Assert.Same(rig.Page.Orbit, rig.State.Control);
    }

    [Fact]
    public void TheViewStaysWhereTheMouseLeftIt()
    {
        using var rig = new LookRig(static p => p.ShowOrbit = true);
        Assert.True(rig.Look.Lock());
        rig.Settle();
        rig.Pointer.Target!.Move(100, 0);
        rig.Settle();
        Quaternion left = rig.State.Camera.Quaternion;
        Assert.NotEqual(new Quaternion(), left);
        rig.Look.Unlock();
        rig.Settle();
        Assert.Same(rig.Page.Orbit, rig.State.Control);
        Assert.Equal(left, rig.State.Camera.Quaternion);
    }

    [Fact]
    public void RefusalsChangeNothing()
    {
        using var rig = new LookRig(static p => p.ShowOrbit = true);
        rig.Pointer.Refuse = true;
        Assert.False(rig.Look.Lock());
        rig.Pointer.IsSupported = false;
        Assert.False(rig.Look.IsSupported);
        Assert.False(rig.Look.Lock());
        rig.Rig.Harness.Scene.Host.RelativePointer = null;
        Assert.False(rig.Look.IsSupported);
        Assert.False(rig.Look.Lock());
        Assert.Empty(rig.Trace);
        Assert.Same(rig.Page.Orbit, rig.State.Control);
        Assert.False(new Addons.Components.PointerLockControls().Lock());
        Assert.False(new Addons.Components.PointerLockControls().IsSupported);
    }

    [Fact]
    public void AListenerMayLetGoAtOnce()
    {
        using var rig = new LookRig();
        rig.Page.Changed = () => { if (rig.Look.IsLocked) rig.Look.Unlock(); };
        Assert.False(rig.Look.Lock());
        Assert.Equal((1, 1), (rig.Pointer.Locks, rig.Pointer.Releases));
        Assert.Equal(["locked", "free"], rig.Trace);
    }

    [Fact]
    public void AnEditEndsWhenTheMouseIsCaptured()
    {
        using var rig = new LookRig(static p => p.ShowTransform = true);
        rig.DragTo(EditorRig.OnX, 100, 160, 100, release: false);
        Assert.NotEqual(default, rig.Cube.Position);
        Assert.True(rig.Look.Lock());
        Assert.Equal(default, rig.Cube.Position);
        Assert.Equal(["start", "cancelled", "locked"], rig.Trace);
    }

    [Fact]
    public void TheExamplePageWorks()
    {
        var page = new EditorExample();
        using var rig = new CanvasTestRig<EditorExample>(page, 200, 300) { UnmountOnDispose = true };
        rig.RunUntilIdle(400);
        var pointer = new FakePointer();
        (float X, float Y) look = Centre(rig, "Look around");
        void Click(float x, float y)
        {
            rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y));
            rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary));
            rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary));
            rig.RunUntilIdle(400);
        }

        Click(look.X, look.Y);
        Assert.True(Shows(rig, "Not available here"));
        rig.Harness.Scene.Host.RelativePointer = pointer;
        Click(look.X, look.Y);
        Assert.NotNull(pointer.Target);
        Assert.True(Shows(rig, "Press Escape to stop"));
        pointer.Target.Move(0, 0);
        rig.RunUntilIdle(400);
        Assert.NotNull(pointer.Target);
        pointer.Lose();
        rig.RunUntilIdle(400);
        Assert.False(Shows(rig, "Press Escape to stop"));

        // A click selects the cube; its X handle then moves it in quarter steps, and Escape takes a move back.
        LayoutBox view = rig.Harness.Arena.ActiveLayoutBoxes[..(int)rig.Harness.Arena.NodeCount].ToArray().Last(static b => b.Width == 200 && b.Y > 20 && b.Height > 100);
        float y = view.Y + (view.Height / 2), unit = view.Height * .1303f, x = 100 + (.095f * view.Height);
        Assert.Null(SelectedOf(page));
        Click(100, y);
        Object3D cube = SelectedOf(page)!;
        Assert.NotNull(cube);
        void Pull(float from, float by)
        {
            rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, from, y));
            rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, from, y, PointerButton.Primary));
            rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, from + by, y));
            rig.RunUntilIdle(400);
        }

        Pull(x, .8f * unit);
        Assert.Equal(.75f, cube.Position.X, 1e-5f);
        rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x + (.8f * unit), y, PointerButton.Primary));
        rig.RunUntilIdle(400);
        Assert.True(Shows(rig, "Moved"));
        Vector3 moved = cube.Position;
        Pull(x + (.75f * unit), -.6f * unit);
        Assert.NotEqual(moved, cube.Position);
        Assert.True(rig.Controller.HandleKeyDown(KeyCode.Escape));
        rig.RunUntilIdle(400);
        Assert.Equal(moved, cube.Position);
        Assert.True(Shows(rig, "Cancelled"));
        (float X, float Y) mode = Centre(rig, "Mode");
        Click(mode.X, mode.Y);
        Assert.Equal(TransformMode.Rotate, ModeOf(page));
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_selected")]
    private static extern ref Object3D? SelectedOf(EditorExample page);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_mode")]
    private static extern ref TransformMode ModeOf(EditorExample page);

    /// <summary>A listener that always locks again must not do so for a control that is going away.</summary>
    [Fact]
    public void AControlThatLeavesCannotLockAgain()
    {
        using var rig = new LookRig();
        Addons.Components.PointerLockControls look = rig.Look;
        Assert.True(look.Lock());
        bool? again = null;
        rig.Page.Changed = () => again = look.Lock();
        rig.Set(static p => p.ShowLook = false);
        Assert.False(again);
        Assert.Null(rig.Pointer.Target);
        Assert.False(rig.State.IsPointerLocked);
        Assert.Equal((1, 1), (rig.Pointer.Locks, rig.Pointer.Releases));
    }

    /// <summary>A canvas that finds no input storage left must say so before it takes the mouse.</summary>
    [Fact]
    public void WithoutInputStorageTheMouseStaysFree()
    {
        using var rig = new LookRig();
        Assert.Null(rig.State.Input);
        int rest = 0;
        while (PickingBudget.TryScratch(64 * 1024)) rest += 64 * 1024;
        try
        {
            Assert.ThrowsAny<Exception>(() => rig.Look.Lock());
            Assert.Equal(0, rig.Pointer.Locks);
            Assert.False(rig.Look.IsLocked);
        }
        finally
        {
            PickingBudget.ReturnScratch(rest);
        }

        Assert.True(rig.Look.Lock());
    }

    [Fact]
    public void TheExamplePageIsTheOneInTheDocs()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "AGENTS.md"))) root = Path.GetDirectoryName(root)!;
        string[] test = File.ReadAllLines(Path.Combine(root, "tests/Ravia.Three.Tests/Interaction/EditorExample.ravia"));
        string[] docs = File.ReadAllLines(Path.Combine(root, "learn/snippets/Ravia.Learn.Snippets/LaneFW3bEditors.ravia"));
        Assert.Equal(test[1..], docs[1..]);
    }

    private static int Find(CanvasTestRig<EditorExample> rig, string text)
    {
        FrameArena arena = rig.Harness.Arena;
        byte[] wanted = System.Text.Encoding.UTF8.GetBytes(text);
        for (int i = 0; i < arena.NodeCount; i++)
            if (arena.GetNodeUtf8Text(in arena.ActiveNodes[i]).SequenceEqual(wanted)) return i;
        return -1;
    }

    private static bool Shows(CanvasTestRig<EditorExample> rig, string text) => Find(rig, text) >= 0;

    private static (float X, float Y) Centre(CanvasTestRig<EditorExample> rig, string text)
    {
        int node = Find(rig, text);
        Assert.True(node >= 0);
        LayoutBox box = rig.Harness.Arena.ActiveLayoutBoxes[node];
        return (box.X + (box.Width / 2), box.Y + (box.Height / 2));
    }

    private sealed class LookRig : IDisposable
    {
        private readonly EditorRig _rig;
        internal readonly FakePointer Pointer = new();

        internal LookRig(Action<EditorScene>? setup = null)
        {
            _rig = new EditorRig(p => { p.ShowLook = true; setup?.Invoke(p); });
            Rig.Harness.Scene.Host.RelativePointer = Pointer;
        }

        internal CanvasTestRig<EditorScene> Rig => _rig.Rig;

        internal EditorScene Page => _rig.Page;

        internal Ravia.Three.Components.ThreeState State => _rig.State;

        internal Addons.Components.PointerLockControls Look => Page.Looker!;

        internal Object3D Cube => _rig.Cube;

        internal List<string> Trace => _rig.Trace;

        internal int Count(string name) => _rig.Count(name);

        internal void Set(Action<EditorScene> change) => _rig.Set(change);

        internal void Settle() => _rig.Settle();

        internal void Mouse(PointerEventKind kind, float x) => _rig.Mouse(kind, x);

        internal void DragTo(float x0, float y0, float x1, float y1, bool release = true) => _rig.DragTo(x0, y0, x1, y1, release);

        public void Dispose() => _rig.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AResetWaitsForTheEndOfTheCapture(bool ball)
    {
        using var rig = new LookRig(p => (p.ShowOrbit, p.ShowBall) = (!ball, ball));
        Vector3 start = rig.State.Camera.Position;
        rig.State.Camera.Position = (3, 0, 5);
        Assert.True(rig.Look.Lock());
        rig.Pointer.Target!.Move(100, 0);
        rig.Settle();
        Quaternion turned = rig.State.Camera.Quaternion;
        rig.Page.Orbit?.Reset();
        rig.Page.Ball?.Reset();
        rig.Settle();
        Assert.Equal((new Vector3(3, 0, 5), turned), (rig.State.Camera.Position, rig.State.Camera.Quaternion));

        // A target that is set in the meantime is the later wish.
        rig.Set(static p => p.Focus = (2, 0, 0));
        Assert.Equal(turned, rig.State.Camera.Quaternion);
        rig.Pointer.Lose();
        rig.Settle();
        Assert.Equal(start, rig.State.Camera.Position);
        Vector3 direction = default, wanted = new(2, 0, 0);
        rig.State.Camera.GetWorldDirection(ref direction);
        Assert.InRange(wanted.Sub(start).AngleTo(direction), 0, 2e-3f);
    }
}
