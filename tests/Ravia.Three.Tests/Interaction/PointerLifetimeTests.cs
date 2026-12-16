using Xunit;

namespace Ravia.Three.Tests.Interaction;

public sealed class PointerLifetimeTests
{
    private readonly List<string> _trace = [];
    private int _slot;
    private PointerDispatcher? _dispatcher;
    private ThreePointerEvent _saved;

    [Fact]
    public void StopAndRemoveCapturedBehind()
    {
        using var r = new PointerRig();
        _dispatcher = r.Dispatcher;
        var back = r.Cube.Clone();
        back.Position.Z = -1;
        r.Scene.Add(back);
        r.Scene.UpdateMatrixWorld();
        _slot = r.Add(back, default(PointerHandlers) with
        {
            PointerDown = new(this, static (o, e) => { ((PointerLifetimeTests)o)._saved = e; e.SetPointerCapture(); }),
            PointerOut = Record("out"),
            PointerLeave = Record("leave"),
            PointerCancel = Record("cancel"),
            PointerMove = Record("bad")
        });
        r.Add(r.Cube, default(PointerHandlers) with
        {
            PointerMove = new(this, static (o, e) =>
            {
                var self = (PointerLifetimeTests)o;
                self._trace.Add("front");
                e.StopPropagation();
                self._dispatcher!.Remove(self._slot);
            })
        });
        Assert.True(r.Send(ViewAction.Down).Claim);
        _saved.ReleasePointerCapture();
        r.Send(ViewAction.Move);
        r.Dispatcher.Cancel();
        Assert.Equal(new[] { "front", "out", "leave", "cancel" }, _trace);
    }

    [Fact]
    public void OverflowCancelsBeforeNewDeliveryAndAllowsRetry()
    {
        using var r = new PointerRig();
        r.Add(r.Cube, default(PointerHandlers) with
        {
            PointerDown = new(this, static (_, e) => e.SetPointerCapture()),
            PointerCancel = Record("cancel"),
            PointerMove = Record("move")
        });
        Assert.True(r.Send(ViewAction.Down).Claim);
        var group = new Group();
        r.Scene.Add(group);
        for (int i = 0; i < 256; i++)
        {
            var obj = r.Cube.Clone();
            group.Add(obj);
            r.Add(obj, default);
        }
        Assert.True(r.Send(ViewAction.Move).Aborted);
        Assert.Equal(new[] { "cancel" }, _trace);
        group.Visible = false;
        Assert.False(r.Send(ViewAction.Move).Aborted);
        Assert.Equal(new[] { "cancel", "move" }, _trace);
    }

    [Fact]
    public void CaptureOutsideHasLastHitUntilRelease()
    {
        using var r = new PointerRig();
        r.Add(r.Cube, default(PointerHandlers) with
        {
            PointerDown = new(this, static (_, e) => e.SetPointerCapture()),
            PointerMove = new(this, static (o, e) => ((PointerLifetimeTests)o)._saved = e)
        });
        r.Send(ViewAction.Down);
        r.Send(ViewAction.Move, 130);
        Assert.False(_saved.HasIntersection);
        Assert.Same(r.Cube, _saved.Object);
        r.Send(ViewAction.Up, 130);
        _saved = default;
        r.Send(ViewAction.Move, 130);
        Assert.Null(_saved.Object);
    }

    private RaviaCallback<ThreePointerEvent> Record(string text) => new(text, (_, _) => _trace.Add(text));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StableStopDoesNotReenterBlockedHover(bool over)
    {
        using var r = new PointerRig();
        var back = r.Cube.Clone();
        back.Position.Z = -1;
        r.Scene.Add(back);
        r.Scene.UpdateMatrixWorld();
        r.Add(back, default(PointerHandlers) with { PointerEnter = Record("back"), PointerLeave = Record("out") });
        var stop = new RaviaCallback<ThreePointerEvent>(this, static (_, e) => e.StopPropagation());
        r.Add(r.Cube, default(PointerHandlers) with
        {
            PointerEnter = Record("enter"),
            PointerOver = over ? stop : default,
            PointerMove = over ? Record("move") : stop,
            PointerDown = Record("down")
        });
        r.Send(ViewAction.Move);
        r.Send(ViewAction.Refresh);
        r.Send(ViewAction.Move);
        r.Send(ViewAction.Down);
        Assert.Equal(over ? new[] { "enter", "move", "move", "down" } : new[] { "enter", "back", "out", "down" }, _trace);
    }

    [Fact]
    public void FirstFailureSurvivesCleanupAndCancelsOnce()
    {
        using var r = new PointerRig();
        r.Add(r.Cube, default(PointerHandlers) with
        {
            PointerDown = new(this, static (_, e) => { e.SetPointerCapture(); throw new InvalidOperationException("down"); }),
            PointerOut = new(this, static (_, _) => throw new InvalidOperationException("out")),
            PointerLeave = Record("leave"),
            PointerCancel = Record("cancel")
        });
        Assert.Equal("down", Assert.Throws<InvalidOperationException>(() => r.Send(ViewAction.Down)).Message);
        r.Dispatcher.Cancel();
        Assert.Equal(new[] { "leave", "cancel" }, _trace);
    }

    [Fact]
    public void ReleasedCaptureKeepsClaimAndResetClearsDouble()
    {
        using var r = new PointerRig();
        r.Add(r.Cube, default(PointerHandlers) with
        {
            PointerDown = new(this, static (_, e) => e.SetPointerCapture()),
            PointerMove = new(this, static (o, e) => { ((PointerLifetimeTests)o)._trace.Add("release"); e.ReleasePointerCapture(); }),
            DoubleClick = Record("double")
        });
        r.Send(ViewAction.Down);
        Assert.True(r.Send(ViewAction.Move).Claim);
        r.Send(ViewAction.Up);
        r.Dispatcher.Cancel();
        r.Send(ViewAction.Down);
        r.Send(ViewAction.Up);
        r.Send(ViewAction.Down);
        r.Send(ViewAction.Move, 150);
        Assert.True(r.Send(ViewAction.Move, 150).Claim);
        Assert.Equal(new[] { "release", "release" }, _trace);
    }

    [Fact]
    public void EmptyHoldWithoutControlsRemainsProvisionalForScroll()
    {
        using var r = new PointerRig();
        r.Add(r.Cube, default(PointerHandlers) with { Click = Record("click") });
        r.Send(ViewAction.Down);
        Assert.False(r.Send(ViewAction.Hold).Claim);
        Assert.False(r.Send(ViewAction.Move, 55).Claim);
        r.Send(ViewAction.Up);
        Assert.Empty(_trace);
    }
}
