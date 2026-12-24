using Xunit;

namespace Ravia.Three.Tests.Interaction;

public sealed class InteractionPickingTests
{
    [Fact]
    public void ClipBeforeNearestAndPreservePublicRay()
    {
        using var r = new PointerRig();
        r.Camera.Near = 5;
        r.Camera.UpdateProjectionMatrix();
        r.Cube.Material.Side = Side.Double;
        int slot = r.Add(r.Cube, default);
        var picker = r.State.Picking;
        picker.Near = 10;
        picker.Set(new Vector3(7, 0, 3), new Vector3(1, 0, 0));
        var ray = picker.Ray;
        r.Send(ViewAction.Move);
        Assert.Equal(5.5f, r.Dispatcher.Registry.Slots[slot].Hit.Distance);
        Assert.Equal(10, picker.Near);
        Assert.Equal(ray, picker.Ray);
        r.Camera.Layers.Set(3);
        r.Send(ViewAction.Move);
        Assert.Equal(0, r.Dispatcher.Registry.Length);
    }

    [Fact]
    public void SharedRootDoesNotTruncate()
    {
        using var r = new PointerRig();
        var reg = r.Dispatcher.Registry;
        var events = new List<Object3D>();
        int slot = r.Add(r.Scene, default(PointerHandlers) with
        {
            PointerMove = new(events, static (o, e) => ((List<Object3D>)o).Add(e.Object))
        });
        for (int i = 0; i < 1023; i++) r.Add(new Group(), default);
        Object3D parent = r.Scene;
        for (int i = 0; i < 128; i++)
        {
            var group = new Group();
            parent.Add(group);
            parent = group;
        }
        for (int i = 0; i < 1030; i++) parent.Add(r.Cube.Clone());
        var near = r.Cube.Clone();
        near.Position.Z = 1;
        near.Geometry = new SphereGeometry();
        parent.Add(near);
        parent.Add(near.Clone());
        r.Scene.UpdateMatrixWorld();
        r.Send(ViewAction.Move);
        Assert.False(reg.Overflow);
        Assert.Equal(1, reg.Length);
        Assert.Same(near, reg.Slots[slot].Hit.Object);
        Assert.Same(near, Assert.Single(events));
        var picker = r.State.Picking;
        Assert.True(picker.Prepare(near.Geometry));
        Assert.True(SpinWait.SpinUntil(() =>
        {
            events.Clear();
            picker.PublishReady();
            r.Send(ViewAction.Move);
            return picker.AcceleratedQueries > 0;
        }, TimeSpan.FromSeconds(10)));
        Assert.Same(near, reg.Slots[slot].Hit.Object);
        Assert.Same(near, Assert.Single(events));
        parent.Visible = false;
        r.Send(ViewAction.Move);
        Assert.Same(r.Cube, reg.Slots[slot].Hit.Object);
    }

    [Fact]
    public void SixtyFifthRegisteredAncestorCancelsBeforeDelivery()
    {
        using var r = new PointerRig();
        Object3D parent = r.Scene;
        for (int i = 0; i < 65; i++)
        {
            var next = new Group();
            parent.Add(next);
            parent = next;
            r.Add(parent, default);
        }
        parent.Add(r.Cube);
        r.Add(r.Cube, default(PointerHandlers) with { PointerDown = new(this, static (_, _) => Assert.Fail()) });
        Assert.True(r.Send(ViewAction.Down).Aborted);
    }

    [Fact]
    public void PhoneScratchHoldsTwoCanvasesAndRejectsAThirdWithoutDisturbingThem()
    {
        using var first = new PointerRig();
        int reserve = (int)(PickingBudget.ScratchLimit - PickingBudget.DefaultScratchLimit(mobile: true));
        Assert.True(PickingBudget.TryScratch(reserve));
        try
        {
            using var second = new PointerRig();
            Assert.Throws<InvalidOperationException>(() =>
            {
                using var third = new PointerDispatcher(first.State);
            });
            second.Add(second.Cube, default);
            second.Send(ViewAction.Move);
            Assert.Equal(1, second.Dispatcher.Registry.Length);
            first.Add(first.Cube, default);
            first.Send(ViewAction.Move);
            Assert.Equal(1, first.Dispatcher.Registry.Length);
        }
        finally { PickingBudget.ReturnScratch(reserve); }
    }
}
