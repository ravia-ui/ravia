using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M2a2.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAW3LottieTests
{
    [Fact]
    public async Task M2a2_Showcase_Renders_All_M8b_Modes_ZeroGc()
    {
        using RaviaTestHost<Ravia.Samples.M2a2.App> testHost = RaviaTestHost.Create(new Ravia.Samples.M2a2.App(), new RaviaTestHostOptions
        {
            LogicalWidth = 640f,
            LogicalHeight = 480f,
            DpiScale = 1f,
            EnableGpuRendering = true,
        });

        // Default startup feed view settles (hero/avatars decode) and then stays idle with 0 active frames.
        _ = testHost.PumpAndSettle();
        Assert.Equal(FrameStepKind.Idle, testHost.Pump().Kind);
        FrameMetricsSnapshot startupBefore = testHost.GetFrameMetrics();
        Assert.False(startupBefore.HasActiveAnimations);
        _ = testHost.AdvanceTime(0.25f);
        Assert.Equal(startupBefore.TotalPresentedFrames, testHost.GetFrameMetrics().TotalPresentedFrames);

        // Activate interactive M8b showcase tab.
        testHost.Root.SetM8bShowcaseActive(active: true, paused: false);
        _ = testHost.Pump();
        _ = testHost.AdvanceTime(0.1f);

        // Verify all M8b controls exist in the mounted showcase tree.
        Assert.NotNull(await testHost.FindByKeyAsync("m8b-anim-toggle"));
        Assert.NotNull(await testHost.FindByKeyAsync("m8b-compressed-tile"));
        Assert.NotNull(await testHost.FindByKeyAsync("m8b-lottie-toggle"));
        Assert.NotNull(await testHost.FindByKeyAsync("m8b-lottie-scrub"));
        Assert.NotNull(await testHost.FindByKeyAsync("m8b-lottie-speed"));

        // Verify steady-state 0 B GC across 30 rendered frames on the active M8b showcase.
        _ = testHost.AdvanceTime(0.15f);

        long framesBeforeActive = testHost.GetFrameMetrics().TotalPresentedFrames;
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        _ = testHost.AdvanceTime(0.5f);
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        long renderedActiveFrames = testHost.GetFrameMetrics().TotalPresentedFrames - framesBeforeActive;
        Assert.True(renderedActiveFrames >= 25, $"Expected active M8b showcase to animate continuously, got {renderedActiveFrames} frames.");
        Assert.Equal(0L, allocAfter - allocBefore);

        // Pausing M8b showcase settles to 0 active animations and 0 idle frames.
        testHost.Root.SetM8bShowcaseActive(active: true, paused: true);
        _ = testHost.PumpAndSettle();
        Assert.Equal(FrameStepKind.Idle, testHost.Pump().Kind);
        FrameMetricsSnapshot pausedBefore = testHost.GetFrameMetrics();
        Assert.False(pausedBefore.HasActiveAnimations);
        _ = testHost.AdvanceTime(0.25f);
        Assert.Equal(pausedBefore.TotalPresentedFrames, testHost.GetFrameMetrics().TotalPresentedFrames);
    }
}
