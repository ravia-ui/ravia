using Xunit;

namespace Ravia.Video.Tests.Lifecycle;

/// <summary>
/// The runtime, not the player, hands a controller seek to the player. It does so at four places, for any player
/// that a factory returns. These tests fix that contract.
/// </summary>
public sealed class SeekSiteTests
{
    [Theory]
    [InlineData(SeekSite.Render)]
    [InlineData(SeekSite.Tick)]
    [InlineData(SeekSite.Prepare)]
    [InlineData(SeekSite.CachedRedraw)]
    public void ThirdPartyPlayer_ReceivesControllerSeekOnce(SeekSite site)
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        using var stage = new VideoStage(backend, factory, new VideoRoot(new VideoItem { Controller = controller }));
        stage.Settle();
        ThirdPartyPlayer player = Assert.Single(factory.Players);
        int frames = backend.Frames;

        stage.SeekAt(site, controller, 7.5);

        Assert.Equal(1, player.SeekCount);
        Assert.Equal(7.5, player.LastSeek);
        Assert.False(controller.HasPendingSeek);

        stage.FinishFrame(site);
        stage.Settle();
        Assert.Equal(1, player.SeekCount);
        Assert.Equal(7.5, player.LastSubmittedPosition);
        Assert.Equal(7.5, controller.PositionSeconds);
        Assert.Equal(frames + 1, backend.Frames);
        Assert.Equal(StageStep.Idle, stage.Step());
    }

    [Fact]
    public void EveryControllerSeek_IsOnePlayerSeek_OnMixedPaths()
    {
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        using var stage = new VideoStage(new RecordingVideoBackend(), factory, new VideoRoot(new VideoItem { Controller = controller }));
        stage.Settle();

        for (int i = 1; i <= 40; i++)
        {
            var site = (SeekSite)(i % 4);
            double target = i * 0.25;
            stage.SeekAt(site, controller, target);
            stage.FinishFrame(site);
            stage.Settle();
            Assert.Equal(i, factory.Last.SeekCount);
            Assert.Equal(target, factory.Last.LastSeek);
        }
    }

    [Fact]
    public void SeekBeforeFirstRender_IsAppliedBeforeTheFirstFrame()
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        controller.Seek(3);
        using var stage = new VideoStage(backend, factory, new VideoRoot(new VideoItem { Controller = controller }));

        stage.Render();

        Assert.Equal(1, factory.Last.SeekCount);
        Assert.Equal(1, factory.Last.ApplyCount);
        Assert.Equal(0, backend.Frames);
        Assert.Equal(3, controller.PositionSeconds);

        stage.Prepare();
        Assert.Equal(1, backend.Frames);
        Assert.Equal(3, factory.Last.LastSubmittedPosition);
        Assert.Equal(1, factory.Last.SeekCount);
        Assert.Equal(StageStep.Idle, stage.Step());
    }

    [Fact]
    public void SeekWithRerender_KeepsOnlyTheLastTarget_AndSubmitsOneFrame()
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        using var stage = new VideoStage(backend, factory, new VideoRoot(new VideoItem { Controller = controller }));
        stage.Settle();

        controller.Seek(4);
        controller.Seek(5);
        stage.Root.Changed();

        Assert.Equal(StageStep.FullRender, stage.Step());
        Assert.Equal(1, factory.Last.SeekCount);
        Assert.Equal(5, factory.Last.LastSubmittedPosition);
        Assert.Equal(2, backend.Frames);
        Assert.Equal(StageStep.Idle, stage.Step());
    }

    [Fact]
    public void SeekWithRestartFromEnded_WinsOverTheRestartPosition()
    {
        var controller = new VideoController();
        var item = new VideoItem { Source = "synthetic://nv12", Controller = controller, Playing = true };
        using var stage = new VideoStage(new RecordingVideoBackend(), RaviaVideo.CreateSyntheticFactory(), new VideoRoot(item));
        stage.Settle();
        stage.SeekAt(SeekSite.Tick, controller, ThirdPartyPlayer.Duration - 0.01);
        Assert.Equal(VideoPlaybackState.Ended, controller.State);
        Assert.Equal(1, item.EndedEvents);

        controller.Seek(6);
        stage.Root.Changed();
        _ = stage.Step();

        Assert.Equal(VideoPlaybackState.Playing, controller.State);
        Assert.Equal(6, controller.PositionSeconds);
    }

    [Fact]
    public void SeekInMemoizedSubtree_IsAppliedWithoutRenderingIt()
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        using var stage = new VideoStage(backend, factory, new VideoRoot(new VideoItem { Controller = controller }, inChild: true));
        stage.Settle();
        int applied = factory.Last.ApplyCount;
        int leafRenders = stage.Root.LeafRenders;

        controller.Seek(4);
        stage.Root.Changed();

        Assert.Equal(StageStep.FullRender, stage.Step());
        Assert.Equal(leafRenders, stage.Root.LeafRenders);
        Assert.Equal(applied, factory.Last.ApplyCount);
        Assert.Equal(1, factory.Last.SeekCount);
        Assert.Equal(4, factory.Last.LastSubmittedPosition);
        Assert.Equal(backend.LastHandle, stage.NodeHandle);
        Assert.Equal(StageStep.Idle, stage.Step());
    }

    [Fact]
    public void SeekWithSourceChange_GoesToTheNewPlayerOnly()
    {
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        var item = new VideoItem { Controller = controller };
        using var stage = new VideoStage(new RecordingVideoBackend(), factory, new VideoRoot(item));
        stage.Settle();

        controller.Seek(6);
        item.Source = "third://b";
        stage.Root.Changed();
        stage.Settle();

        Assert.Equal(2, factory.Players.Count);
        Assert.Equal(0, factory.Players[0].SeekCount);
        Assert.Equal(0, factory.Players[0].UsesAfterDispose);
        Assert.Equal(1, factory.Players[1].SeekCount);
        Assert.Equal(6, factory.Players[1].LastSubmittedPosition);
    }

    /// <summary>
    /// Current limit: a platform player ignores a seek until its media is ready. The runtime has consumed the seek
    /// by then and does not repeat it.
    /// </summary>
    [Theory]
    [InlineData(SeekSite.Render)]
    [InlineData(SeekSite.Tick)]
    [InlineData(SeekSite.Prepare)]
    [InlineData(SeekSite.CachedRedraw)]
    public void SeekDroppedByAnUnpreparedPlayer_IsNotRepeated(SeekSite site)
    {
        var factory = new ThirdPartyFactory(prepared: false);
        var controller = new VideoController();
        using var stage = new VideoStage(new RecordingVideoBackend(), factory, new VideoRoot(new VideoItem { Controller = controller }));
        stage.Settle();

        stage.SeekAt(site, controller, 4);
        stage.FinishFrame(site);
        stage.Settle();
        Assert.Equal(1, factory.Last.SeekCount);
        Assert.False(controller.HasPendingSeek);

        factory.Last.Prepare();
        stage.Settle();
        stage.Root.Changed();
        stage.Settle();

        Assert.Equal(1, factory.Last.SeekCount);
        Assert.Equal(0, factory.Last.LastSubmittedPosition);
        Assert.Equal(0, controller.PositionSeconds);
    }

    [Theory]
    [InlineData(SeekSite.Render)]
    [InlineData(SeekSite.Tick)]
    [InlineData(SeekSite.Prepare)]
    [InlineData(SeekSite.CachedRedraw)]
    public void ControllerWithDefaultHasPendingSeek_IsStillConsumedAtEverySite(SeekSite site)
    {
        var factory = new ThirdPartyFactory();
        var controller = new MinimalController();
        using var stage = new VideoStage(new RecordingVideoBackend(), factory, new VideoRoot(new VideoItem { Controller = controller }));
        stage.Settle();

        stage.SeekAt(site, controller, 2);
        stage.FinishFrame(site);
        stage.Settle();

        Assert.False(controller.StillHoldsSeek);
        Assert.Equal(1, factory.Last.SeekCount);
        Assert.Equal(2, factory.Last.LastSubmittedPosition);
        Assert.Equal(2, controller.PositionSeconds);
    }

    /// <summary>Current limit: such a controller cannot wake a paused video. The seek waits for the next frame.</summary>
    [Fact]
    public void ControllerWithDefaultHasPendingSeek_WaitsWhilePausedAndIdle()
    {
        var factory = new ThirdPartyFactory();
        var controller = new MinimalController();
        using var stage = new VideoStage(new RecordingVideoBackend(), factory, new VideoRoot(new VideoItem { Controller = controller }));
        stage.Settle();
        int wakeups = stage.Wakeups;

        controller.Seek(2);

        Assert.False(stage.IsDirty);
        Assert.Equal(StageStep.Idle, stage.Step());
        Assert.Equal(wakeups, stage.Wakeups);
        Assert.True(controller.StillHoldsSeek);

        stage.Manager.RequestVideoRedraw();
        Assert.Equal(StageStep.CachedRedraw, stage.Step());
        Assert.Equal(1, factory.Last.SeekCount);
        Assert.Equal(2, factory.Last.LastSubmittedPosition);
    }
}
