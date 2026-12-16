using Xunit;
using ThreeState = Ravia.Three.Components.ThreeState;

namespace Ravia.Three.Tests.Interaction;

internal sealed class PointerRig : IDisposable
{
    internal readonly PerspectiveCamera Camera = new() { Position = (0, 0, 5) };
    internal readonly Scene Scene = new();
    internal readonly Mesh Cube = new(new BoxGeometry());
    internal readonly ThreeState State;
    internal readonly PointerDispatcher Dispatcher;
    internal PointerRig()
    {
        Camera.UpdateMatrixWorld();
        Scene.Add(Cube);
        State = new(new WebGPURenderer(), Scene, Camera, false, FrameLoop.Never);
        Dispatcher = State.EnsureInput();
    }

    internal int Add(Object3D target, PointerHandlers handlers) =>
        Dispatcher.Registry.Add(target, new ComponentId(1, 1), handlers);

    internal ViewInput Send(ViewAction kind, float x = 50, double time = 0)
    {
        ViewInput e = new() { Action = kind, Width = 100, Height = 100, X = x, Y = 50, Time = time };
        Dispatcher.Dispatch(ref e);
        return e;
    }

    public void Dispose()
    {
        State.MarkDisposed();
        State.Renderer.Dispose();
    }
}

public sealed class PointerDispatchTests
{
    [Fact]
    public void NearestAndCommonAncestorOnlyOnce()
    {
        using var r = new PointerRig();
        var trace = new List<int>();
        var handler = new RaviaCallback<ThreePointerEvent>(trace, static (o, e) => ((List<int>)o).Add(e.EventObject.Id));
        var back = r.Cube.Clone();
        back.Position.Z = -1;
        r.Scene.Add(back);
        r.Scene.UpdateMatrixWorld();
        foreach (var target in new Object3D[] { back, r.Scene, r.Cube })
            r.Add(target, default(PointerHandlers) with { Click = handler });
        r.Send(ViewAction.Down);
        r.Send(ViewAction.Up);
        Assert.Equal(new[] { r.Cube.Id, r.Scene.Id, back.Id }, trace);
    }

    [Fact]
    public void DoubleAndSlop()
    {
        using var r = new PointerRig();
        var trace = new List<string>();
        r.Add(r.Cube, default(PointerHandlers) with
        {
            Click = new(trace, static (o, _) => ((List<string>)o).Add("tap")),
            DoubleClick = new(trace, static (o, _) => ((List<string>)o).Add("double")),
            ContextMenu = new(trace, static (o, _) => ((List<string>)o).Add("hold"))
        });
        r.Send(ViewAction.Down);
        r.Send(ViewAction.Up, 54);
        r.Send(ViewAction.Down);
        r.Send(ViewAction.Up, time: .3);
        r.Send(ViewAction.Down);
        r.Send(ViewAction.Up, 55);
        r.Send(ViewAction.Down);
        r.Send(ViewAction.Hold);
        r.Send(ViewAction.Up);
        Assert.Equal(new[] { "tap", "tap", "double", "hold" }, trace);
    }

    [Fact]
    public void SecondaryContextIsNotAClickAndSlotReuseDoesNotInheritDown()
    {
        using var r = new PointerRig();
        var trace = new List<string>();
        var handlers = default(PointerHandlers) with
        {
            Click = new(trace, static (o, _) => ((List<string>)o).Add("click")),
            ContextMenu = new(trace, static (o, _) => ((List<string>)o).Add("menu")),
            PointerCancel = new(trace, static (o, _) => ((List<string>)o).Add("cancel"))
        };
        int index = r.Add(r.Cube, handlers);
        ViewInput secondary = new() { Action = ViewAction.Down, Width = 100, Height = 100, X = 50, Y = 50, Secondary = true };
        r.Dispatcher.Dispatch(ref secondary);
        secondary.Action = ViewAction.Up;
        r.Dispatcher.Dispatch(ref secondary);
        r.Send(ViewAction.Down);
        r.Dispatcher.Remove(index);
        Assert.Equal(index, r.Add(r.Cube, handlers));
        r.Send(ViewAction.Up);
        Assert.Equal(new[] { "menu", "cancel" }, trace);
    }
}
