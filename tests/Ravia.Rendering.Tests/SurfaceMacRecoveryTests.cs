using Ravia.Gpu;
using Xunit;
using Display = Ravia.Tests.SurfaceTimeoutRecoveryTestsSupport.Display;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class SurfaceMacRecoveryTests
{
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
}
