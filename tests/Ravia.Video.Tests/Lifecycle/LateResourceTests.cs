using Xunit;

namespace Ravia.Video.Tests.Lifecycle;

/// <summary>Players, backends and surfaces that are missing, arrive late, or go away and come back.</summary>
public sealed class LateResourceTests
{
    [Fact]
    public void SeekWithoutPlayer_StaysPending_AndReachesTheLatePlayerOnce()
    {
        var backend = new RecordingVideoBackend();
        var controller = new VideoController();
        using var stage = new VideoStage(backend, factory: null, new VideoRoot(new VideoItem { Controller = controller }));
        stage.Settle();

        controller.Seek(4);
        Assert.Equal(StageStep.Idle, stage.Step());
        stage.Root.Changed();
        Assert.Equal(StageStep.FullRender, stage.Step());
        Assert.False(stage.Tick());
        Assert.True(controller.HasPendingSeek);
        Assert.False(stage.IsDirty);
        Assert.Equal(0, backend.Creates);

        int wakeups = stage.Wakeups;
        var factory = new ThirdPartyFactory();
        stage.Manager.SetPlayerFactory(factory);
        Assert.Equal(wakeups + 1, stage.Wakeups);
        Assert.Equal(StageStep.FullRender, stage.Step());

        ThirdPartyPlayer player = Assert.Single(factory.Players);
        Assert.Equal(1, player.SeekCount);
        Assert.Equal(4, player.LastSubmittedPosition);
        Assert.False(controller.HasPendingSeek);
        Assert.Equal(StageStep.Idle, stage.Step());
    }

    [Fact]
    public void DelayedFactory_GivesAPlayingVideoItsPlayer()
    {
        var backend = new RecordingVideoBackend();
        var item = new VideoItem { Playing = true };
        using var stage = new VideoStage(backend, factory: null, new VideoRoot(item));
        stage.Settle();
        Assert.False(stage.Host.HasActiveVideoPlayback);

        var factory = new ThirdPartyFactory();
        stage.Manager.SetPlayerFactory(factory);
        stage.Settle();

        Assert.True(stage.Host.HasActiveVideoPlayback);
        Assert.True(stage.Tick());
        Assert.Equal(StageStep.CachedRedraw, stage.Step());
        Assert.Equal(2, backend.Frames);
        Assert.True(backend.IsLive(stage.NodeHandle));
        Assert.Equal(1, item.StateEvents);
    }

    [Fact]
    public void SeekWithoutBackend_StaysPending_UntilABackendArrives()
    {
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        using var stage = new VideoStage(backend: null, factory, new VideoRoot(new VideoItem { Controller = controller }, inChild: true));
        _ = stage.Step();

        controller.Seek(4);
        Assert.False(stage.Host.SubmitDirtyVideosOnly());
        stage.Root.Changed();
        _ = stage.Step(); // The child is memoized, so only the prepare pass could take the seek.
        Assert.True(controller.HasPendingSeek);
        Assert.Equal(0, factory.Last.SeekCount);

        var backend = new RecordingVideoBackend();
        stage.Manager.RebindBackend(backend);
        stage.Settle();

        Assert.Equal(1, factory.Last.SeekCount);
        Assert.Equal(4, factory.Last.LastSubmittedPosition);
        Assert.False(controller.HasPendingSeek);
        Assert.Equal(1, backend.Creates);
    }

    [Fact]
    public void BackgroundPurge_ResubmitsTheSamePositionOnTheSameHandle()
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        using var stage = new VideoStage(backend, factory, new VideoRoot(new VideoItem { Controller = controller }));
        stage.Settle();
        controller.Seek(5);
        stage.Settle();
        VideoHandle handle = backend.LastHandle;
        int frames = backend.Frames;

        stage.Host.PurgeVideos(aggressive: true);
        stage.Resize(); // The frame loop renders in full after resume.

        Assert.Equal(StageStep.FullRender, stage.Step());
        Assert.Equal(1, backend.Purges);
        Assert.Equal(1, factory.Last.PurgeCount);
        Assert.Equal(frames + 1, backend.Frames);
        Assert.Equal(handle, backend.LastHandle);
        Assert.Equal(5, factory.Last.LastSubmittedPosition);
        Assert.Equal(1, factory.Last.SeekCount);
        Assert.Equal(StageStep.Idle, stage.Step());
    }

    [Fact]
    public void DeviceLoss_ReplacesTheHandle_AndKeepsPlayerAndPosition()
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        var stage = new VideoStage(backend, factory, new VideoRoot(new VideoItem { Controller = controller }));
        using (stage)
        {
            stage.Settle();
            controller.Seek(5);
            stage.Settle();
            VideoHandle old = backend.LastHandle;

            stage.Host.NotifyVideoDeviceLost();
            Assert.Equal(0, backend.LiveCount);
            stage.Settle();

            Assert.NotEqual(old, backend.LastHandle);
            Assert.Equal(backend.LastHandle, stage.NodeHandle);
            Assert.Equal(5, factory.Last.LastSubmittedPosition);
            Assert.Single(factory.Players);
        }

        backend.AssertBalanced();
    }

    [Fact]
    public void SurfaceDestroyedAndRecreated_KeepsPosition_AndAppliesTheSeekMadeInBetween()
    {
        var first = new RecordingVideoBackend();
        var second = new RecordingVideoBackend(firstId: 100);
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        var stage = new VideoStage(first, factory, new VideoRoot(new VideoItem { Controller = controller }, inChild: true));
        using (stage)
        {
            stage.Settle();
            controller.Seek(5);
            stage.Settle();

            stage.Manager.RebindBackend(null);
            first.AssertBalanced();
            int framesOnFirst = first.Frames;
            controller.Seek(6);
            _ = stage.Step();
            Assert.Equal(5, factory.Last.PositionSeconds);

            stage.Manager.RebindBackend(second);
            stage.Settle();

            Assert.Equal(2, factory.Last.SeekCount);
            Assert.Equal(6, factory.Last.LastSubmittedPosition);
            Assert.Equal(framesOnFirst, first.Frames);
            Assert.Equal(1, second.Creates);
            Assert.True(second.IsLive(stage.NodeHandle));
        }

        first.AssertBalanced();
        second.AssertBalanced();
    }
}
