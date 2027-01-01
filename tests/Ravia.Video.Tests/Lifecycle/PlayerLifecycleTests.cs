using Xunit;

namespace Ravia.Video.Tests.Lifecycle;

/// <summary>Frames, source changes, errors, detach and destruction.</summary>
public sealed class PlayerLifecycleTests
{
    [Theory]
    [InlineData(FrameSource.Cpu)]
    [InlineData(FrameSource.ApplePixelBuffer)]
    [InlineData(FrameSource.AndroidHardwareBuffer)]
    public void Frames_TakeTheirOwnSubmitPath_AndReuseOneHandle(FrameSource source)
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory(source);
        using var stage = new VideoStage(backend, factory, new VideoRoot(new VideoItem { Playing = true }));
        stage.Settle();
        VideoHandle handle = backend.LastHandle;

        for (int i = 0; i < 5; i++)
        {
            Assert.True(stage.Tick());
            Assert.Equal(StageStep.CachedRedraw, stage.Step());
            Assert.Equal(handle, backend.LastHandle);
        }

        stage.Root.Changed();
        _ = stage.Tick();
        Assert.Equal(StageStep.FullRender, stage.Step());

        Assert.Equal(handle, stage.NodeHandle);
        Assert.Equal(1, backend.Creates);
        Assert.Equal(0, backend.InvalidUses);
        Assert.Equal(source == FrameSource.Cpu ? 7 : 0, backend.CpuSubmits);
        Assert.Equal(source == FrameSource.ApplePixelBuffer ? 7 : 0, backend.AppleImports);
        Assert.Equal(source == FrameSource.AndroidHardwareBuffer ? 7 : 0, backend.AndroidImports);
        if (source != FrameSource.AndroidHardwareBuffer)
        {
            Assert.Equal(ThirdPartyPlayer.Meta, backend.LastMeta); // The Android import takes no metadata.
        }

        if (source != FrameSource.Cpu)
        {
            Assert.Equal(ThirdPartyPlayer.NativeBuffer, backend.LastNativeBuffer);
        }
    }

    [Fact]
    public void SourceReplacement_DisposesTheOldPlayerOnce_AndKeepsTheHandle()
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var item = new VideoItem();
        var stage = new VideoStage(backend, factory, new VideoRoot(item));
        using (stage)
        {
            stage.Settle();
            VideoHandle handle = stage.NodeHandle;
            item.Source = "third://b";
            stage.Root.Changed();
            stage.Settle();

            ThirdPartyPlayer old = factory.Players[0];
            Assert.Equal(1, old.DisposeCount);
            Assert.Null(old.Host);
            Assert.Equal("third://b", factory.Players[1].Source);
            Assert.Equal(handle, stage.NodeHandle);
            Assert.Equal(1, backend.Creates);
            Assert.Equal(2, backend.Frames);

            stage.Root.Changed();
            stage.Settle();
            Assert.Equal(2, factory.Players.Count);
        }

        Assert.All(factory.Players, static p => Assert.Equal(1, p.DisposeCount));
        Assert.All(factory.Players, static p => Assert.Equal(0, p.UsesAfterDispose));
        backend.AssertBalanced();
    }

    [Fact]
    public void ErrorDuringPlay_IsReportedOnce_AndStopsTheLoop()
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        var item = new VideoItem { Playing = true, Controller = controller };
        using var stage = new VideoStage(backend, factory, new VideoRoot(item));
        stage.Settle();
        factory.Last.DuringTick = () => factory.Last.Fail(-42);

        _ = stage.Tick();
        stage.Settle();

        Assert.Equal(1, item.ErrorEvents);
        Assert.Equal(-42, item.LastErrorCode);
        Assert.Equal(VideoPlaybackState.Error, controller.State);
        AssertQuietAfterError(stage, item, factory.Last);
    }

    [Theory]
    [InlineData(SeekSite.Render)]
    [InlineData(SeekSite.Tick)]
    [InlineData(SeekSite.Prepare)]
    [InlineData(SeekSite.CachedRedraw)]
    public void ErrorDuringSeek_IsReportedOnce_AndStopsTheLoop(SeekSite site)
    {
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        var item = new VideoItem { Controller = controller };
        using var stage = new VideoStage(new RecordingVideoBackend(), factory, new VideoRoot(item));
        stage.Settle();
        factory.Last.DuringSeek = _ => factory.Last.Fail(-7);

        stage.SeekAt(site, controller, 3);
        stage.FinishFrame(site);
        stage.Settle();

        Assert.Equal(1, item.ErrorEvents);
        Assert.Equal(-7, item.LastErrorCode);
        Assert.Equal(VideoPlaybackState.Error, controller.State);
        AssertQuietAfterError(stage, item, factory.Last);
    }

    [Fact]
    public void ReplacedController_NoLongerSeeksOrWakesTheVideo()
    {
        var factory = new ThirdPartyFactory();
        var old = new VideoController();
        var current = new VideoController();
        var item = new VideoItem { Controller = old };
        using var stage = new VideoStage(new RecordingVideoBackend(), factory, new VideoRoot(item));
        stage.Settle();
        item.Controller = current;
        stage.Root.Changed();
        stage.Settle();
        int wakeups = stage.Wakeups;

        old.Seek(3);
        Assert.Equal(wakeups, stage.Wakeups);
        Assert.False(stage.IsDirty);
        Assert.True(old.HasPendingSeek);

        current.Seek(4);
        Assert.Equal(wakeups + 1, stage.Wakeups);
        Assert.Equal(StageStep.CachedRedraw, stage.Step());
        Assert.Equal(1, factory.Last.SeekCount);
        Assert.Equal(4, factory.Last.LastSubmittedPosition);
    }

    [Fact]
    public void DetachedManager_DisposesPlayers_AndStopsWakeups_ThenAttachesAgain()
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        var item = new VideoItem { Controller = controller, Playing = true };
        var stage = new VideoStage(backend, factory, new VideoRoot(item));
        using (stage)
        {
            stage.Settle();
            stage.Host.AttachVideoManager(null);
            int wakeups = stage.Wakeups;

            Assert.Equal(1, factory.Last.DisposeCount);
            Assert.Null(factory.Last.Host);
            controller.Seek(3);
            Assert.False(stage.Tick());
            Assert.False(stage.Host.SubmitDirtyVideosOnly());
            Assert.Equal(wakeups, stage.Wakeups);
            Assert.True(controller.HasPendingSeek);
            Assert.False(stage.Host.HasActiveVideoPlayback);
            Assert.Equal(0, factory.Last.UsesAfterDispose);

            stage.Host.AttachVideoManager(stage.Manager);
            stage.Root.Changed();
            stage.Settle();
            Assert.Equal(2, factory.Players.Count);
            Assert.Equal(1, factory.Last.SeekCount);
            Assert.Equal(1, backend.LiveCount);
            Assert.True(backend.IsLive(stage.NodeHandle));
        }

        Assert.All(factory.Players, static p => Assert.Equal(1, p.DisposeCount));
        backend.AssertBalanced();
    }

    [Fact]
    public void Unmount_DestroysHandleAndPlayerOnce()
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        var item = new VideoItem { Controller = controller, Playing = true };
        using var stage = new VideoStage(backend, factory, new VideoRoot(item));
        stage.Settle();

        item.Visible = false;
        stage.Root.Changed();
        stage.Settle();
        int wakeups = stage.Wakeups;
        controller.Seek(1);

        Assert.Equal(1, factory.Last.DisposeCount);
        Assert.Null(factory.Last.Host);
        backend.AssertBalanced();
        Assert.Equal(wakeups, stage.Wakeups);
        Assert.False(stage.Host.HasVideos);
        Assert.False(stage.IsDirty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Dispose_IsIdempotent_InEitherOrder(bool hostFirst)
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var stage = new VideoStage(backend, factory, new VideoRoot(new VideoItem(), new VideoItem { Key = 2 }));
        using (stage)
        {
            stage.Settle();
            Assert.Equal(2, backend.LiveCount);
            if (hostFirst)
            {
                stage.Host.Clear();
            }

            stage.Manager.Dispose();
            stage.Manager.Dispose();
            backend.AssertBalanced();
            stage.Host.Clear();
        }

        Assert.Equal(2, factory.Players.Count);
        Assert.All(factory.Players, static p => Assert.Equal(1, p.DisposeCount));
        backend.AssertBalanced();
    }

    [Fact]
    public void LongMixedLifecycle_DestroysEveryHandleItCreates()
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var first = new VideoItem { Playing = true };
        var second = new VideoItem { Key = 2 };
        var stage = new VideoStage(backend, factory, new VideoRoot(first, second));
        using (stage)
        {
            for (int i = 0; i < 24; i++)
            {
                first.Visible = i % 5 != 4;
                first.Drm = i % 3 == 2;
                second.Source = i % 4 == 3 ? "third://b" : "third://a";
                second.Key = (uint)(2 + (i / 6));
                if (i % 7 == 6)
                {
                    stage.Host.NotifyVideoDeviceLost();
                }

                stage.Root.Changed();
                stage.Settle();
                _ = stage.Tick();
                stage.Settle();
                int clear = (first.Visible && !first.Drm ? 1 : 0) + 1;
                Assert.Equal(clear, backend.LiveCount);
            }
        }

        Assert.True(backend.Creates > 10);
        Assert.All(factory.Players, static p => Assert.Equal(1, p.DisposeCount));
        Assert.All(factory.Players, static p => Assert.Equal(0, p.UsesAfterDispose));
        backend.AssertBalanced();
    }

    private static void AssertQuietAfterError(VideoStage stage, VideoItem item, ThirdPartyPlayer player)
    {
        int ticks = player.TickCount;
        stage.AssertSilent(10);

        Assert.Equal(1, item.ErrorEvents);
        Assert.Equal(ticks, player.TickCount);
    }
}
