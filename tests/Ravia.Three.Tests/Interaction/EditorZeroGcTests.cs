using Ravia.Host;
using Ravia.Three.Components;
using Xunit;
using Ball = Ravia.Three.Addons.Controls.TrackballControls;
using Drag = Ravia.Three.Addons.Controls.DragControls;
using Transform = Ravia.Three.Addons.Controls.TransformControls;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-3 matrix 7: editors and the captured mouse cost no managed memory once warm, and nothing at rest.</summary>
public sealed class EditorZeroGcTests
{
    private const int Warm = 1024, Runs = 10_000;

    private int _changes;

    /// <summary>An 80 x 80 page that is one canvas, driven through the host's input and frame loop.</summary>
    private sealed class HostRig : IDisposable
    {
        internal readonly PointerRig Pointer = new();
        internal readonly Rendering.HeadlessHarness Display;
        internal readonly Transform Transform;
        internal readonly Drag Drag;
        private int _edits;

        internal HostRig(EditorZeroGcTests test)
        {
            var view = Pointer.State.View = new ThreeView { OwnerState = Pointer.State, Renderer = Pointer.State.Renderer, Camera = Pointer.Camera };
            Transform = new Transform(Pointer.State) { Object = Pointer.Cube, OnChange = new(test, static (o, _) => ((EditorZeroGcTests)o)._changes++) };
            Drag = new Drag(Pointer.State) { Enabled = false, OnChange = Transform.OnChange };
            Drag.SetObjects([Pointer.Cube], true);
            Pointer.State.AddEditor(Transform);
            Pointer.State.AddEditor(Drag);
            Pointer.Add(Pointer.Cube, default(PointerHandlers) with { PointerDown = new(test, static (_, _) => { }) });
            Display = new Rendering.HeadlessHarness((RaviaComponent)view, 80, 80);
            Frame();
            Frame();
        }

        internal void Frame()
        {
            Pointer.State.Advance(Pointer.State.FrameCount * 16);
            Display.Controller.StepIfDirty();
        }

        internal void Send(PointerEventKind kind, float x, float y = 40) =>
            Display.Controller.HandlePointerEvent(new PointerInputEvent(kind, x, y, kind == PointerEventKind.Move ? PointerButton.None : PointerButton.Primary));

        /// <summary>One whole edit from the handle at a point; every twentieth is drawn, while it is held and after it.</summary>
        internal void Edit(float x, float y = 40)
        {
            Send(PointerEventKind.Down, x, y);
            Send(PointerEventKind.Move, x + 6, y + 6);
            bool draw = _edits++ % 20 == 0;
            if (draw) Frame();
            Send(PointerEventKind.Move, x, y);
            Send(PointerEventKind.Up, x, y);
            if (draw) Frame();
        }

        public void Dispose()
        {
            Display.Dispose();
            Pointer.Dispose();
            Transform.Dispose();
        }
    }

    [Theory]
    [InlineData("hover")]
    [InlineData("translate")]
    [InlineData("rotate")]
    [InlineData("scale")]
    [InlineData("drag")]
    [InlineData("frames")]
    public void EditingAllocatesNothing(string what)
    {
        using var rig = new HostRig(this);
        switch (what)
        {
            case "rotate": rig.Transform.Configure(TransformMode.Rotate, TransformSpace.Local, 1, new(0, .1f, 0)); break;
            case "scale": rig.Transform.Configure(TransformMode.Scale, TransformSpace.World, 1, new(0, 0, .1f)); break;
            case "translate": rig.Transform.Configure(TransformMode.Translate, TransformSpace.Local, 1, new(.1f, 0, 0)); break;
            case "drag": rig.Transform.Enabled = false; rig.Drag.Enabled = true; break;
        }

        rig.Frame();
        (float x, float y) = what == "drag" ? (40, 40) : Handle(rig);
        void Cycle()
        {
            if (what == "frames") rig.Frame();
            else if (what == "hover")
            {
                rig.Send(PointerEventKind.Move, x, y);
                rig.Send(PointerEventKind.Move, 2, 2);
            }
            else rig.Edit(x, y);
        }

        for (int i = 0; i < Warm; i++) Cycle();
        _changes = 0;
        long submitted = rig.Pointer.State.Renderer.SubmitCount;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < Runs; i++) Cycle();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        if (what is not ("hover" or "frames")) Assert.True(_changes >= Runs, $"{_changes} changes");
        Assert.Equal(submitted + (what switch { "hover" => 0, "frames" => Runs, _ => Runs / 10 }), rig.Pointer.State.Renderer.SubmitCount);
        Assert.Null(rig.Transform.Held);
        Assert.Equal(what is "hover" or "frames" or "drag" ? Addons.Controls.TransformAxis.None : Addons.Controls.TransformAxis.X, rig.Transform.Gizmo.Highlight);
    }

    [Fact]
    public void LookingAroundAllocatesNothing()
    {
        using var rig = new HostRig(this);
        ThreeState state = rig.Pointer.State;
        var control = new Looker();
        var pointer = new FakePointer();
        state.Host = new ComponentHost { RelativePointer = pointer };
        Assert.True(state.LockPointer(control));
        void Cycle()
        {
            pointer.Target!.Move(1, .5f);
            pointer.Target.Move(1, -.5f);
            pointer.Click();
            rig.Frame();
        }

        for (int i = 0; i < Warm; i++) Cycle();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < Runs; i++) Cycle();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        state.UnlockPointer();
        Assert.NotEqual(new Quaternion(), rig.Pointer.Camera.Quaternion);
    }

    [Fact]
    public void TheTrackballAllocatesNothing()
    {
        var camera = new PerspectiveCamera { Position = (0, 0, 5) };
        using var controls = new Ball(camera) { EnableDamping = true };
        void Cycle()
        {
            controls.Drag(2, 1, 200, 100, false);
            controls.Drag(1, 1, 200, 100, true);
            controls.Zoom(1);
            controls.Update(.016);
        }

        for (int i = 0; i < Warm; i++) Cycle();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < Runs; i++) Cycle();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void NothingRunsWhileTheMouseRestsOnAHandle()
    {
        using var rig = new EditorRig(static p => p.ShowTransform = p.ShowDrag = true);
        rig.Mouse(PointerEventKind.Move, EditorRig.OnX);
        rig.Settle();
        Assert.NotEqual(Addons.Controls.TransformAxis.None, rig.Page.Transform!.Controller!.Gizmo.Highlight);
        long frames = rig.State.FrameCount;
        for (int i = 0; i < 60; i++) Assert.Equal(FrameStepKind.Idle, rig.Rig.Frame());
        rig.Mouse(PointerEventKind.Move, EditorRig.OnX);
        rig.Settle();
        Assert.Equal(frames, rig.State.FrameCount);
        Assert.True(rig.Rig.IsIdle);
    }

    [Fact]
    public void AHundredMountsLeaveNothingBehind()
    {
        using var rig = new EditorRig(static p => p.ShowDrag = p.ShowBall = p.ShowLook = true);
        void Cycle()
        {
            rig.Set(static p => p.ShowTransform = true);
            Assert.True(rig.Page.Transform!.Controller!.Gizmo.Root.Visible);
            rig.Set(static p => p.ShowTransform = false);
        }

        Cycle();
        rig.State.Invalidate();
        rig.Settle();
        RendererMemoryInfo memory = rig.State.Renderer.Info.Memory;
        var before = (memory.Geometries, memory.Materials, memory.Textures);
        for (int i = 0; i < 100; i++) Cycle();
        rig.State.Invalidate();
        rig.Settle();
        Assert.Equal(before, (memory.Geometries, memory.Materials, memory.Textures));
        Assert.Empty(rig.State.Helpers.Children.Items);

        // Once in memory and once more on the GPU.
        Assert.True(2 * HandleBytes() <= 256 * 1024, $"2 x {HandleBytes()} bytes of handle geometry");
    }

    [Fact]
    public void AHundredCanvasesGiveTheirInputStorageBack()
    {
        using var rig = new EditorRig(static p => p.ShowTransform = p.ShowDrag = p.ShowBall = p.ShowLook = true);
        long before = Ravia.Three.Loaders.F3Admission.Interaction.Used;
        Assert.True(before > 0);
        for (int i = 0; i < 100; i++)
        {
            rig.Page.Set(static p => p.ShowCanvas = false);
            _ = rig.Rig.Frame();
            rig.Page.Set(static p => p.ShowCanvas = true);
            _ = rig.Rig.Frame();
        }

        rig.Settle();
        Assert.Equal(before, Ravia.Three.Loaders.F3Admission.Interaction.Used);
        rig.Set(static p => p.ShowCanvas = false);
        Assert.True(Ravia.Three.Loaders.F3Admission.Interaction.Used < before);
    }

    /// <summary>Where the X handle, or its ring, is on the 80 x 80 page.</summary>
    private static (float X, float Y) Handle(HostRig rig)
    {
        for (float x = 41; x < 79; x++)
        {
            for (float y = 40; y < 79; y += 2)
            {
                var at = new EditPointer(new((x / 40) - 1, 1 - (y / 40)));
                if (rig.Transform.Hover(at, inside: true) && rig.Transform.Gizmo.Highlight == Addons.Controls.TransformAxis.X)
                {
                    rig.Transform.Hover(at, inside: false);
                    return (x, y);
                }
            }
        }

        throw new InvalidOperationException("no handle");
    }

    private static long HandleBytes()
    {
        using var gizmo = new Addons.Controls.TransformGizmo();
        var seen = new HashSet<BufferGeometry>();
        long bytes = 0;
        gizmo.Root.Traverse(node =>
        {
            if (node is not Mesh mesh || !seen.Add(mesh.Geometry)) return;
            foreach (string name in new[] { "position", "normal", "uv" })
                if (mesh.Geometry.GetAttribute(name) is { } attribute) bytes += (long)attribute.Count * attribute.ItemSize * 4;
            bytes += (mesh.Geometry.Index?.Count ?? 0) * 4L;
        });
        return bytes;
    }

    private sealed class Looker : ILookControl
    {
        private readonly Addons.Controls.PointerLockControls _look = new();
        private Camera? _camera;

        public RaviaCallback<bool> LockChanged => default;

        public bool Active => true;

        public bool CanPinch => false;

        public bool Pending => _look.Pending;

        public void Look(float dx, float dy) => _look.Look(dx, dy);

        public void Bind(Camera camera, bool takesOver) => _camera = camera;

        public bool Update(double dt) => _look.Update(_camera!);

        public void Cancel() => _look.Cancel();

        public bool Drag(float dx, float dy, float width, float height, bool secondary) => false;

        public float Zoom(float delta) => 0;
    }
}
