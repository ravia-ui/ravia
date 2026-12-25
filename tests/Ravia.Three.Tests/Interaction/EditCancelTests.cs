using Ravia.Host;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-3 matrix 2: every way out of an edit puts the object back exactly, reports it once and frees the pointer.</summary>
public sealed class EditCancelTests
{
    private static readonly Vector3 s_position = new(.1f, .2f, -.3f), s_scale = new(1.1f, .9f, 1.3f);
    private static readonly Euler s_rotation = new(.31f, -.42f, .53f);

    public static TheoryData<string, bool> Exits()
    {
        var data = new TheoryData<string, bool>();
        foreach (string exit in new[] { "escape", "back", "blur", "suspend", "camera", "disable", "unmount control", "unmount canvas", "unmount host", "reparent" })
        {
            data.Add(exit, false);
            data.Add(exit, true);
        }

        data.Add("detach", false);
        data.Add("object", false);
        data.Add("objects", true);
        return data;
    }

    [Theory]
    [MemberData(nameof(Exits))]
    public void EveryExitRestoresAndReportsOnce(string exit, bool drag)
    {
        using var rig = Create(drag);
        Object3D cube = rig.Cube;
        Hold(rig, drag);
        Assert.NotEqual(s_position, cube.Position);
        Leave(rig, exit);
        AssertRestored(cube);
        Assert.Equal(["start", "cancelled"], rig.Trace);
        if (exit.StartsWith("unmount", StringComparison.Ordinal)) return;

        // The rest of the press is dead, and nothing taps.
        rig.Mouse(PointerEventKind.Move, 160);
        rig.Mouse(PointerEventKind.Up, 160);
        AssertRestored(cube);
        Assert.Equal(2, rig.Trace.Count);
        if (exit is "camera" or "disable" or "detach" or "object" or "objects" or "reparent") return;
        rig.Trace.Clear();
        rig.Settle();
        Hold(rig, drag);
        rig.Mouse(PointerEventKind.Up, 140);
        Assert.Equal(["start", "end"], rig.Trace);
        Assert.NotEqual(s_position, cube.Position);
    }

    private static void Leave(EditorRig rig, string exit)
    {
        switch (exit)
        {
            case "escape": Assert.True(rig.Escape()); break;
            case "back": Assert.True(rig.Controller.HandleKeyDown(KeyCode.NavigateBack)); break;
            case "blur": rig.Controller.HandleWindowResignKey(); break;
            case "suspend": rig.Controller.HandlePointerCancel(); break;
            case "camera": rig.Set(static p => p.ShowSecond = true); break;
            case "disable": rig.Set(static p => p.EditorsEnabled = false); break;
            case "unmount control": rig.Set(static p => p.ShowDrag = p.ShowTransform = false); break;
            case "unmount canvas": rig.Set(static p => p.ShowCanvas = false); break;
            case "unmount host": rig.Rig.Harness.Scene.UnmountScene(); break;
            case "detach": rig.Page.Transform!.Detach(); break;
            case "object": rig.Set(static p => p.Target = p.Outer!.Object); break;
            case "objects": rig.Set(static p => p.DragObjects = [p.Outer!.Object.Children[0].Clone()]); break;
            default:
                rig.State.Scene.Add(rig.Cube);
                rig.Mouse(PointerEventKind.Move, 150);
                break;
        }
    }

    [Theory]
    [MemberData(nameof(Exits))]
    public void NoExitLeavesATap(string exit, bool drag)
    {
        using var rig = Create(drag, static p => p.Listen = true);
        Hold(rig, drag);
        Leave(rig, exit);
        if (exit != "unmount host") rig.Settle();

        // Back over the cube, where a press that still lived would click it.
        rig.Mouse(PointerEventKind.Move, 100);
        rig.Mouse(PointerEventKind.Up, 100);
        Assert.Equal(1, rig.Count("cancelled"));
        Assert.Equal(0, rig.Count("click") + rig.Count("up"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASecondFingerCancelsAlsoWithoutACameraController(bool drag)
    {
        using var rig = Create(drag);
        (float x, float y) = Grip(drag);
        rig.Finger(TouchEventKind.Down, 1, x, y);
        rig.Finger(TouchEventKind.Move, 1, x + 20, y);
        Assert.NotEqual(s_position, rig.Cube.Position);
        rig.Finger(TouchEventKind.Down, 2, 40, 40);
        AssertRestored(rig.Cube);
        Assert.Equal(["start", "cancelled"], rig.Trace);
        rig.Finger(TouchEventKind.Move, 2, 20, 20);
        rig.Finger(TouchEventKind.Up, 2, 20, 20);
        rig.Finger(TouchEventKind.Up, 1, x, y);
        AssertRestored(rig.Cube);
        Assert.Equal(2, rig.Trace.Count);
    }

    [Fact]
    public void ASecondFingerDropsACandidate()
    {
        using var rig = Create(drag: true, static p => p.Listen = true);
        rig.Finger(TouchEventKind.Down, 1, 100);
        rig.Finger(TouchEventKind.Down, 2, 40, 40);
        rig.Finger(TouchEventKind.Move, 1, 140);
        rig.Finger(TouchEventKind.Up, 2, 40, 40);
        rig.Finger(TouchEventKind.Up, 1, 140);
        AssertRestored(rig.Cube);
        Assert.Equal(1, rig.Count("cancel"));
        Assert.Equal(0, rig.Count("start") + rig.Count("click"));
    }

    [Fact]
    public void EscapeClosesAnOpenOverlayFirst()
    {
        using var rig = Create(drag: false);
        Hold(rig, false);
        rig.Set(static p => p.ShowPopup = true);
        Vector3 moved = rig.Cube.Position;
        Assert.True(rig.Escape());
        rig.Settle();
        Assert.Equal(1, rig.Page.Dismissals);
        Assert.Equal(moved, rig.Cube.Position);
        Assert.Equal(["start"], rig.Trace);
        Assert.True(rig.Escape());
        AssertRestored(rig.Cube);
        Assert.Equal(["start", "cancelled"], rig.Trace);
        Assert.False(rig.Escape());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BackIsOfferedOnlyDuringAnEdit(bool drag)
    {
        using var rig = Create(drag);
        var changes = new List<bool>();
        rig.Controller.CanHandleBackChanged += changes.Add;
        Hold(rig, drag);
        Assert.Equal([true], changes);
        rig.Mouse(PointerEventKind.Up, 140);
        rig.Settle();
        Assert.Equal([true, false], changes);
    }

    [Theory]
    [InlineData("start", true)]
    [InlineData("start", false)]
    [InlineData("change", true)]
    [InlineData("change", false)]
    public void AThrowingCallbackCancelsAndPropagates(string at, bool drag)
    {
        using var rig = Create(drag);
        Action boom = static () => throw new InvalidOperationException("mine");
        if (at == "start") rig.Page.Started = boom;
        else rig.Page.Changed = boom;
        (float x, float y) = Grip(drag);
        var error = Assert.Throws<InvalidOperationException>(() =>
        {
            rig.Mouse(PointerEventKind.Down, x, y);
            rig.Mouse(PointerEventKind.Move, x + 20, y);
        });
        Assert.Equal("mine", error.Message);
        AssertRestored(rig.Cube);
        Assert.Equal(["start", "cancelled"], rig.Trace);
        rig.Page.Started = rig.Page.Changed = null;
        rig.Mouse(PointerEventKind.Up, x + 20, y);
        rig.Trace.Clear();
        Hold(rig, drag);
        rig.Mouse(PointerEventKind.Up, 140);
        Assert.Equal(["start", "end"], rig.Trace);
    }

    [Fact]
    public void AThrowingOnEndKeepsTheResultAndPropagatesOnce()
    {
        using var rig = Create(drag: false);
        Hold(rig, false);
        rig.Page.Ended = static () => throw new InvalidOperationException("mine");
        Vector3 moved = rig.Cube.Position;
        Assert.Throws<InvalidOperationException>(() => rig.Mouse(PointerEventKind.Up, 140));
        Assert.Equal(moved, rig.Cube.Position);
        Assert.Equal(["start", "end"], rig.Trace);
    }

    /// <summary>A control that is taken away is gone, whatever its listener does.</summary>
    [Theory]
    [InlineData("unmount control", true)]
    [InlineData("unmount control", false)]
    [InlineData("object", false)]
    [InlineData("disable", true)]
    [InlineData("disable", false)]
    public void AThrowingOnEndCannotKeepAControlAlive(string exit, bool drag)
    {
        using var rig = Create(drag);
        Hold(rig, drag);
        EditControl editor = rig.State.Editors[0];
        rig.Page.Ended = static () => throw new InvalidOperationException("mine");
        Exception? error = Record.Exception(() => Leave(rig, exit));
        while (error?.InnerException is { } inner) error = inner;
        Assert.Equal("mine", error?.Message);
        AssertRestored(rig.Cube);
        rig.Page.Ended = null;
        rig.Settle();
        if (exit == "object") Assert.Same(rig.Page.Outer!.Object, ((Addons.Controls.TransformControls)editor).Object);
        else Assert.False(editor.Active && rig.State.Editors.Contains(editor));
        if (exit != "unmount control") return;
        Assert.Empty(rig.State.Editors);
        Assert.Empty(rig.State.Helpers.Children.Items);
    }

    [Theory]
    [InlineData("detach")]
    [InlineData("object")]
    [InlineData("canvas")]
    [InlineData("control")]
    [InlineData("disable")]
    public void CallbacksMayEndTheEditThemselves(string how)
    {
        foreach (string at in new[] { "start", "change", "end" })
        {
            using var rig = Create(drag: false);
            Object3D cube = rig.Cube;
            Action act = how switch
            {
                "detach" => () => rig.Page.Transform!.Detach(),
                "object" => () => rig.Page.Transform!.Attach(rig.Page.Outer!.Object),
                "canvas" => () => rig.Page.Set(static p => p.ShowCanvas = false),
                "control" => () => rig.Page.Set(static p => p.ShowTransform = false),
                _ => () => rig.Page.Set(static p => p.EditorsEnabled = false)
            };
            bool done = false;
            Action once = () => { if (!done) { done = true; act(); } };
            if (at == "start") rig.Page.Started = once;
            else if (at == "change") rig.Page.Changed = once;
            else rig.Page.Ended = once;
            (float x, float y) = Grip(false);
            rig.DragTo(x, y, x + 20, y);
            Assert.True(done);
            Assert.Equal(["start", at == "end" ? "end" : "cancelled"], rig.Trace);
            if (at == "end") Assert.NotEqual(s_position, cube.Position);
            else AssertRestored(cube);
        }
    }

    [Fact]
    public void ADeadOwnerIsNotCalled()
    {
        var owner = new ScopeProbe();
        using var rig = Create(drag: false, p => p.EventOwner = owner);
        Hold(rig, false);
        Assert.Equal(["start"], rig.Trace);
        using (var other = new Rendering.HeadlessHarness((RaviaComponent)owner, 8, 8))
        {
            _ = other.Controller.StepIfDirty();
            other.Scene.UnmountScene();
        }

        rig.Escape();
        AssertRestored(rig.Cube);
        Assert.Equal(["start"], rig.Trace);
    }

    private static EditorRig Create(bool drag, Action<EditorScene>? more = null)
    {
        var rig = new EditorRig(p =>
        {
            p.ShowDrag = drag;
            p.ShowTransform = !drag;
            more?.Invoke(p);
        });
        rig.Cube.Position = s_position;
        rig.Cube.Rotation = s_rotation;
        rig.Cube.Scale = s_scale;
        rig.State.Invalidate();
        rig.Settle();
        return rig;
    }

    /// <summary>A point on the X handle, or on the cube.</summary>
    private static (float X, float Y) Grip(bool drag) => drag ? (100, 100) : (122, 96);

    private static void Hold(EditorRig rig, bool drag)
    {
        (float x, float y) = Grip(drag);
        rig.DragTo(x, y, 140, y, release: false);
    }

    private static void AssertRestored(Object3D cube)
    {
        Quaternion quaternion = default;
        quaternion.SetFromEuler(s_rotation);
        Assert.Equal(s_position, cube.Position);
        Assert.Equal(quaternion, cube.Quaternion);
        Assert.Equal(s_rotation, cube.Rotation);
        Assert.Equal(s_scale, cube.Scale);
    }
}
