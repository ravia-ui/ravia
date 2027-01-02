using Ravia.Host.Android;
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
    /// Third-party player contract: when an external player itself ignores <see cref="IVideoPlayer.Seek"/>
    /// before preparation, the runtime has already consumed the controller seek once and does not repeat it
    /// (players own pre-prepare deferral; <c>AndroidMediaVideoPlayer</c> now preserves it via
    /// <see cref="AndroidPendingSeekState"/>, verified below).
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

    /// <summary>
    /// F5 end-to-end lifecycle proof: a player using <see cref="AndroidPendingSeekState"/> preserves a seek
    /// issued before preparation at any of the four runtime seek sites, applies it once upon preparation,
    /// and discards a queued seek if the source is replaced before preparation completes.
    /// </summary>
    [Theory]
    [InlineData(SeekSite.Render)]
    [InlineData(SeekSite.Tick)]
    [InlineData(SeekSite.Prepare)]
    [InlineData(SeekSite.CachedRedraw)]
    public void F5_UnpreparedPlayerWithPendingSeekState_AppliesSeekOnPrepare_AndDiscardsOnSourceReplacement(SeekSite site)
    {
        var backend = new RecordingVideoBackend();
        var factory = new DeferringSeekFactory();
        var controller = new VideoController();
        var item = new VideoItem { Source = "android://a", Controller = controller };
        using var stage = new VideoStage(backend, factory, new VideoRoot(item));
        stage.Settle();

        DeferringSeekPlayer first = Assert.Single(factory.Players);
        stage.SeekAt(site, controller, 4.5);
        stage.FinishFrame(site);
        stage.Settle();

        Assert.Equal(0, first.AppliedSeekCount);
        Assert.False(controller.HasPendingSeek);

        first.CompletePrepare();
        stage.Settle();

        Assert.Equal(1, first.AppliedSeekCount);
        Assert.Equal(4.5, first.LastSubmittedPosition);
        Assert.Equal(4.5, controller.PositionSeconds);
        stage.AssertSilent(5);

        // Source replacement before preparation discards the pending seek on the old source.
        item.Source = "android://b";
        stage.Root.Changed();
        stage.Settle();
        DeferringSeekPlayer second = factory.Players[1];
        stage.SeekAt(site, controller, 8.0);
        stage.FinishFrame(site);
        stage.Settle();
        Assert.Equal(0, second.AppliedSeekCount);

        item.Source = "android://c";
        stage.Root.Changed();
        stage.Settle();
        DeferringSeekPlayer third = factory.Players[2];
        Assert.Equal(1, second.DisposeCount);
        Assert.False(second.HasPendingSeek);

        third.CompletePrepare();
        stage.Settle();
        Assert.Equal(0, third.AppliedSeekCount);
        Assert.Equal(0.0, third.LastSubmittedPosition);
        Assert.Equal(0.0, controller.PositionSeconds);
    }

    private sealed class DeferringSeekFactory : IVideoPlayerFactory
    {
        public List<DeferringSeekPlayer> Players { get; } = [];

        public IVideoPlayer CreatePlayer(string? source, bool drmProtected)
        {
            var player = new DeferringSeekPlayer();
            Players.Add(player);
            return player;
        }
    }

    private sealed class DeferringSeekPlayer : IVideoPlayer
    {
        private static readonly byte[] s_plane = new byte[64 * 36 * 2];
        private IVideoInvalidationHost? _host;
        private AndroidPendingSeekState _pendingSeek;
        private bool _prepared;
        private bool _disposed;

        public int AppliedSeekCount { get; private set; }
        public int DisposeCount { get; private set; }
        public double LastSubmittedPosition { get; private set; } = double.NaN;
        public bool HasPendingSeek => _pendingSeek.HasPending;

        public bool WantsTick => false;
        public bool HasNewFrame { get; private set; }
        public VideoPlaybackState State { get; private set; } = VideoPlaybackState.Loading;
        public double PositionSeconds { get; private set; }
        public double DurationSeconds => _prepared ? ThirdPartyPlayer.Duration : 0.0;
        public uint VideoWidth => _prepared ? 64u : 0u;
        public uint VideoHeight => _prepared ? 36u : 0u;
        public int LastErrorCode => 0;
        public INativeHostSurface? DrmUnderlaySurface => null;

        public void AttachInvalidationHost(IVideoInvalidationHost? host) => _host = host;
        public void ApplyProps(in VideoProps props) { }

        public void Seek(double positionSeconds)
        {
            if (_pendingSeek.TryPrepareSeek(_disposed, hasMediaPlayer: true, _prepared, positionSeconds, DurationSeconds, out double clamped, out _))
            {
                ApplySeek(clamped);
            }
        }

        public void CompletePrepare()
        {
            if (_disposed)
            {
                return;
            }

            _prepared = true;
            State = VideoPlaybackState.Ready;
            if (_pendingSeek.TryConsumeOnPrepared(DurationSeconds, out double clamped, out _))
            {
                ApplySeek(clamped);
            }
            else
            {
                HasNewFrame = true;
                _host?.RequestVideoRedraw();
            }
        }

        public bool Tick(float deltaTimeSeconds) => false;

        public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle)
        {
            if (_disposed || !_prepared)
            {
                return false;
            }

            VideoFrameMeta meta = ThirdPartyPlayer.Meta;
            if (!backend.TrySubmitVideoYuvPlanes(handle, in meta, s_plane, s_plane, 128, 128))
            {
                return false;
            }

            HasNewFrame = false;
            LastSubmittedPosition = PositionSeconds;
            return true;
        }

        public void NotifySurfacePurged()
        {
            if (_prepared)
            {
                HasNewFrame = true;
                _host?.RequestVideoRedraw();
            }
        }

        public void Dispose()
        {
            _disposed = true;
            _pendingSeek.Clear();
            DisposeCount++;
        }

        private void ApplySeek(double clampedSeconds)
        {
            AppliedSeekCount++;
            PositionSeconds = clampedSeconds;
            HasNewFrame = true;
            _host?.RequestVideoRedraw();
        }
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
