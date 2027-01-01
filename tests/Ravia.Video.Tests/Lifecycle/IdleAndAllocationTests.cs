using Xunit;

namespace Ravia.Video.Tests.Lifecycle;

/// <summary>A paused video costs nothing, and a warm frame allocates nothing.</summary>
public sealed class IdleAndAllocationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PausedVideo_IsSilent(bool synthetic)
    {
        var backend = new RecordingVideoBackend();
        var thirdParty = new ThirdPartyFactory();
        using var stage = new VideoStage(backend, Factory(synthetic, thirdParty), new VideoRoot(Item(synthetic, new VideoController())));
        stage.Settle();
        AssertMounted(stage, backend);
        Assert.Equal(synthetic ? 0 : 1, thirdParty.Players.Count);
        int frames = backend.Frames;

        stage.AssertSilent(120);

        Assert.Equal(frames, backend.Frames);
        Assert.All(thirdParty.Players, static p => Assert.Equal(0, p.TickCount));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OneSeekWhilePaused_GivesOneRedraw_ThenSilence(bool synthetic)
    {
        var backend = new RecordingVideoBackend();
        var controller = new VideoController();
        using var stage = new VideoStage(backend, Factory(synthetic, new ThirdPartyFactory()), new VideoRoot(Item(synthetic, controller)));
        stage.Settle();
        AssertMounted(stage, backend);
        int wakeups = stage.Wakeups;
        int frames = backend.Frames;

        controller.Seek(3);

        Assert.Equal(StageStep.CachedRedraw, stage.Step());
        stage.AssertSilent(30);

        Assert.Equal(frames + 1, backend.Frames);
        Assert.Equal(wakeups + 1, stage.Wakeups);
        Assert.Equal(3, controller.PositionSeconds);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void WarmFrames_AllocateNothing(bool synthetic, bool seek)
    {
        var backend = new RecordingVideoBackend();
        var controller = new VideoController();
        VideoItem item = Item(synthetic, controller);
        item.Playing = true;
        item.Loop = true;
        using var stage = new VideoStage(backend, Factory(synthetic, new ThirdPartyFactory()), new VideoRoot(item));
        stage.Settle();
        RunFrames(stage, controller, seek, 64);
        int frames = backend.Frames;

        long before = GC.GetAllocatedBytesForCurrentThread();
        RunFrames(stage, controller, seek, 60);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.True(backend.Frames - frames >= 120, "Each round must submit a cached and a full frame.");
    }

    /// <summary>Without a mounted video that has shown a frame, silence proves nothing.</summary>
    private static void AssertMounted(VideoStage stage, RecordingVideoBackend backend)
    {
        Assert.True(backend.IsLive(stage.NodeHandle));
        Assert.True(backend.Frames > 0);
    }

    private static void RunFrames(VideoStage stage, VideoController controller, bool seek, int rounds)
    {
        for (int i = 0; i < rounds; i++)
        {
            double target = 1 + ((i % 8) * 0.5);
            if (seek)
            {
                stage.SeekAt(SeekSite.Tick, controller, target);
                stage.SeekAt(SeekSite.CachedRedraw, controller, target + 0.1);
                stage.SeekAt(SeekSite.Render, controller, target + 0.2);
                stage.FinishFrame(SeekSite.Render);
                stage.SeekAt(SeekSite.Prepare, controller, target + 0.3);
            }
            else
            {
                _ = stage.Tick(0.1f);
                _ = stage.Step();
                _ = stage.Tick(0.1f);
                stage.Root.Changed();
                _ = stage.Step();
            }
        }
    }

    private static IVideoPlayerFactory Factory(bool synthetic, ThirdPartyFactory thirdParty) =>
        synthetic ? RaviaVideo.CreateSyntheticFactory() : thirdParty;

    private static VideoItem Item(bool synthetic, IVideoController controller) =>
        new() { Source = synthetic ? "synthetic://nv12" : "third://a", Controller = controller };
}
