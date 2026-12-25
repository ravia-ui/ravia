using Ravia.Three.Tests.Loaders;
using Xunit;
using ControlsDrag = Ravia.Three.Addons.Controls.DragControls;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-3 matrix 5, first half: dragging objects.</summary>
public sealed class DragControlsTests
{
    [Fact]
    public void FollowsThePointerUnderATurnedStretchedParent()
    {
        using var rig = new EditorRig(static p =>
        {
            p.ShowDrag = true;
            p.GroupPosition = new(.2f, .1f, -.4f);
            p.GroupRotation = new(.3f, .5f, -.2f);
            p.GroupScale = new(1.5f, .8f, 2);
        });
        rig.Cube.Rotation = new(.2f, .4f, .1f);
        rig.Cube.Scale.Set(1, 1.2f, .7f);
        rig.State.Invalidate();
        rig.Settle();
        Quaternion turn = rig.Cube.Quaternion;
        Vector3 before = World(rig.Cube), size = rig.Cube.Scale;
        float unit = 100 / (5 - before.Z), x = 100 + (before.X * unit), y = 100 - (before.Y * unit);
        rig.DragTo(x, y, x + 30, y - 20);
        Vector3 after = World(rig.Cube);
        Assert.Equal(before.X + (30 / unit), after.X, 1e-4f);
        Assert.Equal(before.Y + (20 / unit), after.Y, 1e-4f);
        Assert.Equal(before.Z, after.Z, 1e-4f);
        Assert.Equal(turn, rig.Cube.Quaternion);
        Assert.Equal(size, rig.Cube.Scale);
    }

    [Theory]
    [InlineData(true, false, "cube")]
    [InlineData(false, false, "nothing")]
    [InlineData(true, true, "outer")]
    public void MovesWhatWasAskedFor(bool recursive, bool group, string moved)
    {
        using var rig = new EditorRig(p => { p.ShowDrag = true; p.Recursive = recursive; p.MoveGroup = group; });
        rig.Set(static p => p.DragObjects = [p.Outer!.Object]);
        rig.DragTo(100, 100, 120, 100);
        Assert.Equal(moved == "cube" ? 1 : 0, rig.Cube.Position.X, 3);
        Assert.Equal(moved == "outer" ? 1 : 0, rig.Page.Outer!.Object.Position.X, 3);
        Assert.Equal(moved == "nothing" ? [] : ["start", "end"], rig.Trace);
    }

    [Fact]
    public void AnObjectWithItsOwnMatrixIsLeftAlone()
    {
        using var rig = new EditorRig(static p => p.ShowDrag = true);
        rig.Cube.MatrixAutoUpdate = false;
        rig.DragTo(100, 100, 120, 100);
        Assert.Equal(default, rig.Cube.Position);
        Assert.Empty(rig.Trace);
    }

    [Fact]
    public void WithoutAGroupTheMeshItselfMoves()
    {
        using var rig = new EditorRig(static p => p.ShowDrag = p.MoveGroup = true);
        var loose = new Mesh(new BoxGeometry(), new MeshBasicMaterial()) { Position = (-2, 0, 0) };
        rig.State.Scene.Add(loose);
        rig.State.Invalidate();
        rig.Set(p => p.DragObjects = [null!, loose]);
        rig.DragTo(60, 100, 80, 100);
        Assert.Equal(-1, loose.Position.X, 3);
        loose.Visible = false;
        rig.State.Invalidate();
        rig.Settle();
        rig.DragTo(80, 100, 100, 100);
        Assert.Equal(-1, loose.Position.X, 3);
    }

    [Fact]
    public void ObjectsInFrontThatAreNotListedDoNotBlock()
    {
        using var rig = new EditorRig(static p => p.ShowDrag = true);
        rig.State.Scene.Add(new Mesh(new BoxGeometry(), new MeshBasicMaterial()) { Position = (0, 0, 2) });
        rig.State.Invalidate();
        rig.Settle();
        rig.DragTo(100, 100, 120, 100);
        Assert.Equal(1, rig.Cube.Position.X, 3);
    }

    [Fact]
    public void AnImportedCloneMovesWithoutItsOriginal()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.LoadBytes(loop, "strip.gltf", ImportedCloneInteractionTests.Strip(false));
        using var clone = asset.Scene.Clone();
        using var rig = new EditorRig(static p => p.ShowDrag = true);
        rig.Cube.Visible = false;
        rig.State.Scene.Add(clone);
        rig.Set(p => p.DragObjects = [clone]);
        rig.DragTo(100, 100, 125, 100);
        Object3D moved = clone;
        while (moved.Children.Count > 0) moved = moved.Children[0];
        Object3D original = asset.Scene;
        while (original.Children.Count > 0) original = original.Children[0];
        Assert.Equal(["start", "end"], rig.Trace);
        Assert.NotEqual(default, moved.Position);
        Assert.Equal(default, original.Position);
        rig.State.Scene.Remove(clone);
    }

    [Fact]
    public void AnArrayBuiltInlineDoesNotEndTheDrag()
    {
        using var rig = new EditorRig(static p =>
        {
            p.ShowDrag = p.Inline = true;
            p.Started = () => p.Set(static _ => { });
            p.Changed = () => p.Set(static _ => { });
        });
        rig.DragTo(100, 100, 140, 100);
        Assert.Equal(2, rig.Cube.Position.X, 3);
        Assert.Equal(["start", "end"], rig.Trace);
        rig.DragTo(140, 100, 160, 100, release: false);
        rig.Set(static p => p.Dragged = p.Outer!.Object);
        Assert.Equal(["start", "end", "start"], rig.Trace);
        rig.Set(static p => p.Recursive = false);
        Assert.Equal(["start", "end", "start", "cancelled"], rig.Trace);
        Assert.Equal(2, rig.Cube.Position.X, 3);
    }

    [Fact]
    public void AFlattenedParentRefusesTheDrag()
    {
        using var rig = new PointerRig();
        var parent = new Group();
        rig.Scene.Add(parent);
        parent.Add(rig.Cube);
        var controls = new ControlsDrag(rig.State);
        controls.SetObjects([rig.Cube], true);
        rig.State.AddEditor(controls);
        rig.Send(ViewAction.Down);
        parent.Scale.Set(1, 0, 1);
        Assert.True(rig.Send(ViewAction.Move, 70).Claim);
        Assert.Null(controls.Held);
        rig.Send(ViewAction.Up, 70);
        Assert.Equal(default, rig.Cube.Position);
        controls.SetObjects(null, true);
        Assert.False(controls.Active);
    }

    private static Vector3 World(Object3D node)
    {
        Vector3 position = default;
        return node.GetWorldPosition(ref position);
    }
}
