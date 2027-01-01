using Ravia.Host;
using Ravia.Tests;
using Xunit;

namespace Ravia.Portable.Tests;

public sealed class ThreeInteractionTouchTests
{
    [Theory]
    [InlineData(5)]
    [InlineData(20)]
    public void FirstMoveAndPinchTakeover(float dx)
    {
        using var arena = new FrameArena();
        var page = new ViewPage();
        var loop = page.Create(arena);
        var touch = new TouchScrollGestureRecognizer(loop);
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 20, 20, 1));
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 20 + dx, 20, 1.01));
        Assert.Equal(1, page.Moves);
        Assert.True(loop.HasRawPointerMoveCapture);
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 60, 20, 1.02));
        Assert.True(touch.IsPinching);
        Assert.Equal(1, page.Pinches);
        Assert.False(loop.HasRawPointerMoveCapture);
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 25, 20, 1.03));
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, 60, 20, 1.04));
        Assert.Equal(0, page.Ups);
    }

    [Fact]
    public void DeclineOnceBeforeScrollSlopAndSuspendPair()
    {
        using var arena = new FrameArena();
        var page = new ViewPage { Claim = false };
        var loop = page.Create(arena);
        var touch = new TouchScrollGestureRecognizer(loop);
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 20, 20, 1));
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 25, 20, 1.01));
        Assert.Equal(1, page.Resets);
        page.Claim = true;
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 27, 20, 1.02));
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 30, 20, 1.03));
        Assert.True(touch.IsDragging);
        Assert.Equal(1, page.Moves);
        Assert.Equal(1, page.Resets);
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 60, 20, 1.04));
        Assert.True(touch.IsPinching);
        loop.SuspendSurface();
        Assert.False(touch.IsPinching);
        Assert.False(touch.HasActivePointer);
    }
}
