using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Xunit;
using Display = Ravia.Tests.SurfaceTimeoutRecoveryTests.Display;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class SurfaceMacRecoveryTests
{
    private static FrameLoopController Park(Display display, FrameArena arena)
    {
        var loop = display.Create(arena);
        loop.StepIfDirty();
        loop.StepScheduledFrame(display.Ticket);
        Assert.Equal(SurfaceParkReason.Timeout, loop.ParkReason);
        return loop;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ModifiersDrainThroughLastReleaseOrFocusLoss(bool resign)
    {
        using var arena = new FrameArena();
        Display display = new();
        var loop = display.Create(arena);
        Assert.False(loop.FilterModifiers(KeyModifiers.Shift));
        loop.StepIfDirty();
        loop.StepScheduledFrame(display.Ticket);
        Assert.True(loop.FilterModifiers(KeyModifiers.Shift | KeyModifiers.Meta));
        Assert.Equal(1, display.Posts);
        Assert.True(loop.RequestSurfaceProbe());
        display.Status = RaviaStatus.Ok;
        loop.StepScheduledFrame(display.Ticket);
        Assert.True(loop.InputBlocked);
        Assert.True(loop.FilterModifiers(KeyModifiers.Shift));
        Assert.True(loop.InputBlocked);
        if (resign) loop.HandleWindowResignKey();
        else Assert.True(loop.FilterModifiers(KeyModifiers.None));
        Assert.False(loop.InputBlocked);
        Assert.False(loop.FilterHardwareKey(42, true, false));
    }

    [Fact]
    public void MetalAlphaFollowsConfiguredSurfaceDuringIsolationAndPlacementAfterRelease()
    {
        Assert.True(MetalLayerPolicy.ResolveAlpha(true, true, false));
        Assert.False(MetalLayerPolicy.ResolveAlpha(true, false, true));
        Assert.False(MetalLayerPolicy.ResolveAlpha(false, true, false));
        Assert.True(MetalLayerPolicy.ResolveAlpha(false, true, true));
    }

    [Fact]
    public void DetachedPressOnlyProbesItsOwnIsolationAndAttachment()
    {
        using var arena = new FrameArena();
        Display display = new();
        var loop = Park(display, arena);
        MacProxyRecovery route = new();
        route.Bind(loop);
        try
        {
            ulong token = route.DetachToken;
            Assert.True(MacProxyRecovery.Press(token));
            Assert.True(MacProxyRecovery.Press(token));
            Assert.Equal(2, display.Posts);
            display.Status = RaviaStatus.Ok;
            loop.StepScheduledFrame(display.Ticket);
            Assert.False(MacProxyRecovery.Press(token));
            Assert.Equal(0UL, route.DetachToken);
            display.Status = RaviaStatus.SurfaceTimeout;
            loop.MarkDirty();
            loop.StepIfDirty();
            loop.StepScheduledFrame(display.Ticket);
            Assert.False(MacProxyRecovery.Press(token));
            ulong next = route.DetachToken;
            Assert.NotEqual(0UL, next);
            loop.SuspendSurface();
            loop.ResumeSurface(display);
            Assert.False(MacProxyRecovery.Press(next));
            ulong replacement = route.DetachToken;
            route.Bind(null);
            Assert.False(MacProxyRecovery.Press(replacement));
        }
        finally
        {
            route.Bind(null);
        }
    }

    [Fact]
    public void MultipleWindowsReuseRouteStorageAndUnlinkIndependently()
    {
        using var firstArena = new FrameArena();
        using var secondArena = new FrameArena();
        Display firstDisplay = new();
        Display secondDisplay = new();
        MacProxyRecovery first = new();
        MacProxyRecovery second = new();
        first.Bind(Park(firstDisplay, firstArena));
        second.Bind(Park(secondDisplay, secondArena));
        try
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            ulong firstToken = first.DetachToken;
            ulong secondToken = second.DetachToken;
            ulong repeated = first.DetachToken;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, allocated);
            Assert.Equal(firstToken, repeated);
            Assert.NotEqual(firstToken, secondToken);
            Assert.True(MacProxyRecovery.Press(firstToken));
            Assert.Equal(2, firstDisplay.Posts);
            Assert.Equal(1, secondDisplay.Posts);
            first.Bind(null);
            Assert.False(MacProxyRecovery.Press(firstToken));
            Assert.True(MacProxyRecovery.Press(secondToken));
            Assert.Equal(2, secondDisplay.Posts);
        }
        finally
        {
            first.Bind(null);
            second.Bind(null);
        }
    }

    [Fact]
    public void WindowDragHandsPrimaryReleaseToAppKitWithoutLosingOtherHolds()
    {
        using var arena = new FrameArena();
        Display display = new();
        var loop = display.Create(arena);
        MacPointerRouting routing = new();
        Assert.Equal(MacPointerRoute.Normal, routing.Route(loop, PointerEventKind.Down, PointerButton.Secondary, true));
        Assert.Equal(MacPointerRoute.Normal, routing.Route(loop, PointerEventKind.Down, PointerButton.Primary, true));
        routing.HandOffWindowDrag(loop);
        Assert.Equal(MacPointerRoute.AppKit, routing.Route(loop, PointerEventKind.Move, PointerButton.Primary, false));
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.Equal(MacPointerRoute.Consume, routing.Route(loop, PointerEventKind.Down, PointerButton.Primary, true));
        Assert.Equal(2, display.Posts);
        display.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.Equal(MacPointerRoute.Consume, routing.Route(loop, PointerEventKind.Up, PointerButton.Primary, true));
        Assert.True(loop.InputBlocked);
        Assert.Equal(MacPointerRoute.Consume, routing.Route(loop, PointerEventKind.Up, PointerButton.Secondary, false));
        Assert.False(loop.InputBlocked);
    }

    [Theory]
    [InlineData(PointerButton.Primary)]
    [InlineData(PointerButton.Secondary)]
    public void ChromeBypassesRecoveryAndContentDragDrainsOutside(PointerButton button)
    {
        using var arena = new FrameArena();
        Display display = new();
        var loop = Park(display, arena);
        MacPointerRouting routing = new();
        Assert.Equal(MacPointerRoute.AppKit, routing.Route(loop, PointerEventKind.Down, button, false));
        Assert.Equal(MacPointerRoute.AppKit, routing.Route(loop, PointerEventKind.Move, button, true));
        Assert.Equal(MacPointerRoute.AppKit, routing.Route(loop, PointerEventKind.Up, button, true));
        Assert.Equal(1, display.Posts);
        Assert.Equal(MacPointerRoute.Consume, routing.Route(loop, PointerEventKind.Down, button, true));
        Assert.Equal(2, display.Posts);
        display.Status = RaviaStatus.Ok;
        loop.StepScheduledFrame(display.Ticket);
        Assert.True(loop.InputBlocked);
        Assert.Equal(MacPointerRoute.Consume, routing.Route(loop, PointerEventKind.Move, button, false));
        Assert.Equal(MacPointerRoute.Consume, routing.Route(loop, PointerEventKind.Up, button, false));
        Assert.False(loop.InputBlocked);
        Assert.Equal(MacPointerRoute.Normal, routing.Route(loop, PointerEventKind.Down, button, true));
        Assert.Equal(MacPointerRoute.Normal, routing.Route(loop, PointerEventKind.Up, button, false));
    }
}
