using Xunit;

namespace Ravia.Video.Tests.Lifecycle;

/// <summary>
/// Regression proofs for DX3 W2 Video findings F1–F4,
/// driven through the <c>ManagedOnly</c> <see cref="VideoStage"/> harness.
/// </summary>
public sealed class VideoLifecycleFindingsTests
{
    [Fact]
    public void F1_RemountWithNewKey_KeepsSeekWakeup_AndDeliversPausedSeekOnce()
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        var item = new VideoItem { Controller = controller };
        using var stage = new VideoStage(backend, factory, new VideoRoot(item));
        stage.Settle();

        item.Key = 2;
        stage.Root.Changed();
        stage.Settle();

        Assert.Equal(2, factory.Players.Count);
        ThirdPartyPlayer oldPlayer = factory.Players[0];
        ThirdPartyPlayer newPlayer = factory.Players[1];
        Assert.Equal(1, oldPlayer.DisposeCount);

        int wakeups = stage.Wakeups;
        int frames = backend.Frames;
        controller.Seek(3.5);

        Assert.Equal(wakeups + 1, stage.Wakeups);
        Assert.True(stage.IsDirty);
        Assert.Equal(StageStep.CachedRedraw, stage.Step());
        Assert.Equal(0, oldPlayer.SeekCount);
        Assert.Equal(0, oldPlayer.UsesAfterDispose);
        Assert.Equal(1, newPlayer.SeekCount);
        Assert.Equal(3.5, newPlayer.LastSubmittedPosition);
        Assert.Equal(3.5, controller.PositionSeconds);
        Assert.Equal(frames + 1, backend.Frames);
        stage.AssertSilent(10);
    }

    [Fact]
    public void F1_SharedController_SurvivorKeepsSeekWakeup_AndDeliversPausedSeekOnce()
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        var first = new VideoItem { Controller = controller, Key = 1 };
        var second = new VideoItem { Controller = controller, Key = 2 };
        using var stage = new VideoStage(backend, factory, new VideoRoot(first, second));
        stage.Settle();

        second.Visible = false;
        stage.Root.Changed();
        stage.Settle();

        ThirdPartyPlayer survivor = factory.Players[0];
        ThirdPartyPlayer removed = factory.Players[1];
        Assert.Equal(1, removed.DisposeCount);

        int wakeups = stage.Wakeups;
        controller.Seek(4.25);

        Assert.Equal(wakeups + 1, stage.Wakeups);
        Assert.Equal(StageStep.CachedRedraw, stage.Step());
        Assert.Equal(1, survivor.SeekCount);
        Assert.Equal(4.25, survivor.LastSubmittedPosition);
        Assert.Equal(0, removed.SeekCount);
        Assert.Equal(0, removed.UsesAfterDispose);
        stage.AssertSilent(10);
    }

    [Fact]
    public void F1_ControllerMovedToEarlierVideo_KeepsSeekWakeup_AndDeliversPausedSeekOnce()
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        var earlier = new VideoItem { Key = 1 };
        var later = new VideoItem { Controller = controller, Key = 2 };
        using var stage = new VideoStage(backend, factory, new VideoRoot(earlier, later));
        stage.Settle();

        earlier.Controller = controller;
        later.Controller = null;
        stage.Root.Changed();
        stage.Settle();

        ThirdPartyPlayer earlierPlayer = factory.Players[0];
        ThirdPartyPlayer laterPlayer = factory.Players[1];

        int wakeups = stage.Wakeups;
        controller.Seek(2.75);

        Assert.Equal(wakeups + 1, stage.Wakeups);
        Assert.Equal(StageStep.CachedRedraw, stage.Step());
        Assert.Equal(1, earlierPlayer.SeekCount);
        Assert.Equal(2.75, earlierPlayer.LastSubmittedPosition);
        Assert.Equal(0, laterPlayer.SeekCount);
        stage.AssertSilent(10);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void F3_RejectedFrame_SettlesWhilePaused_AndResumesOnSubsequentRealInput(bool synthetic)
    {
        var backend = new ToggleRejectingVideoBackend { RejectSubmissions = true };
        var thirdParty = new ThirdPartyFactory();
        var controller = new VideoController();
        IVideoPlayerFactory factory = synthetic ? RaviaVideo.CreateSyntheticFactory() : thirdParty;
        var item = new VideoItem
        {
            Source = synthetic ? "synthetic://nv12" : "third://a",
            Controller = controller,
        };
        using var stage = new VideoStage(backend, factory, new VideoRoot(item));

        // Initial render attempts upload, backend rejects (e.g. over VRAM budget) -> must settle cleanly to idle!
        stage.Settle();
        int rejectedAttempts = backend.Attempts;
        Assert.True(rejectedAttempts >= 1);
        Assert.Equal(0, backend.AcceptedFrames);
        stage.AssertSilent(20);
        Assert.Equal(rejectedAttempts, backend.Attempts);

        // Paused seek while still over budget consumes seek, fails once, and returns immediately to idle (0% spin).
        controller.Seek(2.0);
        Assert.Equal(StageStep.Idle, stage.Step());
        Assert.Equal(2.0, controller.PositionSeconds);
        stage.AssertSilent(10);

        // Once budget becomes available, subsequent real input (paused seek) resumes cleanly and submits the frame.
        backend.RejectSubmissions = false;
        controller.Seek(5.0);
        Assert.Equal(StageStep.CachedRedraw, stage.Step());
        Assert.Equal(1, backend.AcceptedFrames);
        Assert.Equal(5.0, controller.PositionSeconds);
        stage.AssertSilent(10);
    }

    [Fact]
    public void F3_RejectedCachedSubmission_SettlesToIdle_AndRecoversOnFullRender()
    {
        var backend = new ToggleRejectingVideoBackend { RejectSubmissions = false };
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        using var stage = new VideoStage(backend, factory, new VideoRoot(new VideoItem { Controller = controller }));
        stage.Settle();
        Assert.Equal(1, backend.AcceptedFrames);

        // Budget shrinks before a paused seek -> cached submission rejected -> must settle immediately to idle.
        backend.RejectSubmissions = true;
        controller.Seek(3.0);
        Assert.Equal(StageStep.Idle, stage.Step());
        stage.AssertSilent(10);

        // Budget recovers -> subsequent full render (e.g. user UI input) uploads the retained frame cleanly.
        backend.RejectSubmissions = false;
        stage.Root.Changed();
        Assert.Equal(StageStep.FullRender, stage.Step());
        Assert.Equal(2, backend.AcceptedFrames);
        Assert.Equal(3.0, factory.Last.LastSubmittedPosition);
        stage.AssertSilent(10);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void F2_DelayedFactory_ReachesMemoizedVideo_AndEstablishesPlayback(bool playing)
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        var item = new VideoItem { Controller = controller, Playing = playing };
        using var stage = new VideoStage(backend, factory: null, new VideoRoot(item, inChild: true));
        stage.Settle();

        Assert.Equal(1, stage.Root.LeafRenders);
        Assert.Equal(0, backend.Creates);
        Assert.False(stage.Host.HasActiveVideoPlayback);

        int wakeups = stage.Wakeups;
        stage.Manager.SetPlayerFactory(factory);

        Assert.Equal(wakeups + 1, stage.Wakeups);
        Assert.True(stage.Host.HasDirtyComponents);
        Assert.Equal(StageStep.FullRender, stage.Step());
        Assert.Equal(2, stage.Root.LeafRenders);
        ThirdPartyPlayer player = Assert.Single(factory.Players);
        Assert.Equal(1, backend.Creates);
        Assert.Equal(1, backend.Frames);
        Assert.True(backend.IsLive(stage.NodeHandle));
        Assert.Equal(playing, stage.Host.HasActiveVideoPlayback);

        if (playing)
        {
            Assert.True(stage.Tick());
            Assert.Equal(StageStep.CachedRedraw, stage.Step());
            Assert.Equal(2, backend.Frames);
            Assert.Equal(VideoPlaybackState.Playing, player.State);
        }
        else
        {
            stage.AssertSilent(10);
        }
    }

    [Fact]
    public void F4_NullBackendWithFactory_SettlesImmediately_AndRecoversWhenBackendArrives()
    {
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        using var stage = new VideoStage(backend: null, factory, new VideoRoot(new VideoItem { Controller = controller }, inChild: true));

        // Initial frame creates player, clears dirty state, and settles in one step (no repeated renders).
        Assert.Equal(StageStep.FullRender, stage.Step());
        Assert.Single(factory.Players);
        Assert.False(stage.IsDirty);
        stage.AssertSilent(20);

        // Rebinding a live backend wakes the loop, allocates a handle, submits the frame, and settles cleanly.
        var backend = new RecordingVideoBackend();
        int wakeups = stage.Wakeups;
        stage.Manager.RebindBackend(backend);

        Assert.Equal(wakeups + 1, stage.Wakeups);
        Assert.True(stage.IsDirty);
        stage.Settle();
        Assert.Equal(1, backend.Creates);
        Assert.Equal(1, backend.Frames);
        Assert.True(backend.IsLive(stage.NodeHandle));
        stage.AssertSilent(10);
    }

    [Fact]
    public void F4_RebindBackendToNull_WithPurgeRedrawPlayer_DoesNotReArmOrDuplicateWakeup()
    {
        var backend = new RecordingVideoBackend();
        var factory = new PurgeRedrawFactory();
        using var stage = new VideoStage(backend, factory, new VideoRoot(new VideoItem()));
        stage.Settle();

        PurgeRedrawPlayer player = Assert.Single(factory.Players);
        Assert.Equal(1, backend.Frames);
        Assert.Equal(0, player.PurgeCalls);

        int wakeupsBeforeDetach = stage.Wakeups;
        stage.Manager.RebindBackend(null);

        Assert.Equal(1, player.PurgeCalls);
        Assert.Equal(wakeupsBeforeDetach, stage.Wakeups);
        Assert.False(stage.Manager.HasPendingRedraws);
        Assert.False(stage.IsDirty);
        stage.AssertSilent(10);

        // Rebinding a new backend notifies once, wakes once, and submits a fresh frame cleanly.
        var recovered = new RecordingVideoBackend();
        stage.Manager.RebindBackend(recovered);

        Assert.Equal(2, player.PurgeCalls);
        Assert.Equal(wakeupsBeforeDetach + 1, stage.Wakeups);
        Assert.True(stage.IsDirty);
        stage.Settle();
        Assert.Equal(1, recovered.Creates);
        Assert.Equal(1, recovered.Frames);
        stage.AssertSilent(10);
    }

    [Fact]
    public void F2_LateAttachVideoManager_WithReadyFactory_WakesIdleHostAndEstablishesPlayback()
    {
        var root = new VideoRoot(new VideoItem { Playing = true }, inChild: true);
        using var arena = new FrameArena();
        var host = new ComponentHost();
        int wakeups = 0;
        host.SetCrossThreadWakeup(() => wakeups++);
        ComponentId rootId = host.MountRoot(root);

        // Initial render before any VideoManager is attached settles idle with a memoized child.
        InteractionSnapshot interaction = default;
        host.BeginRenderFrame();
        FrameBuilder builder = arena.BeginFrame(320, 180, 1, in interaction, host);
        host.RenderRoot(ref builder, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(1, root.LeafRenders);
        Assert.False(host.HasDirtyComponents);

        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        using var manager = new VideoManager(backend, factory);
        int wakeupsBeforeAttach = wakeups;
        host.AttachVideoManager(manager);

        Assert.Equal(wakeupsBeforeAttach + 1, wakeups);
        Assert.True(host.HasDirtyComponents);
        Assert.True(manager.HasPendingRedraws);

        host.BeginRenderFrame();
        builder = arena.BeginFrame(320, 180, 1, in interaction, host);
        host.RenderRoot(ref builder, rootId);
        host.PruneUnvisitedChildren();
        host.PrepareVideos(arena);

        Assert.Equal(2, root.LeafRenders);
        Assert.Single(factory.Players);
        Assert.Equal(1, backend.Creates);
        Assert.Equal(1, backend.Frames);
        Assert.False(host.HasDirtyComponents);
        Assert.False(manager.HasPendingRedraws);
        host.AttachVideoManager(null);
    }

    [Fact]
    public void F5_PausedDrmDeferredSeek_UpdatesControllerTelemetryOnPreparedAndSettlesIdle()
    {
        var controller = new VideoController();
        var item = new VideoItem { Controller = controller, Playing = false, Drm = true };
        var backend = new RecordingVideoBackend();
        var factory = new DeferredDrmFactory();
        using var stage = new VideoStage(backend, factory, new VideoRoot(item));
        stage.Settle();

        DeferredDrmPlayer player = Assert.Single(factory.Players);
        Assert.Equal(0, backend.Creates);
        Assert.Equal(VideoPlaybackState.Loading, controller.State);
        Assert.Equal(0.0, controller.PositionSeconds, precision: 6);

        // Seek while Loading & paused is consumed by the runtime once and deferred by the DRM player.
        int wakeupsBeforeSeek = stage.Wakeups;
        controller.Seek(3.5);
        Assert.Equal(wakeupsBeforeSeek + 1, stage.Wakeups);
        stage.Settle();
        Assert.False(controller.HasPendingSeek);
        Assert.Equal(VideoPlaybackState.Loading, controller.State);
        Assert.Equal(0.0, controller.PositionSeconds, precision: 6);

        // Async OnPrepared applies the deferred seek, transitions to Ready, and requests a redraw.
        int wakeupsBeforePrepared = stage.Wakeups;
        player.CompletePrepare(durationSeconds: 10.0, width: 1280, height: 720);
        Assert.Equal(wakeupsBeforePrepared + 1, stage.Wakeups);
        Assert.True(stage.IsDirty);

        Assert.Equal(StageStep.Idle, stage.Step());
        Assert.Equal(VideoPlaybackState.Ready, controller.State);
        Assert.Equal(3.5, controller.PositionSeconds, precision: 6);
        Assert.Equal(10.0, controller.DurationSeconds, precision: 6);
        Assert.Equal(1280u, controller.VideoWidth);
        Assert.Equal(720u, controller.VideoHeight);
        Assert.Equal(0, backend.Creates);
        Assert.Equal(0, backend.Frames);
        Assert.False(stage.IsDirty);
        stage.AssertSilent(10);
    }

    [Fact]
    public void HostlessTelemetryRefresh_UpdatesControllerWithoutSwallowingPendingEvents()
    {
        var controller = new VideoController();
        var item = new VideoItem { Controller = controller, Playing = false, Drm = true };
        var backend = new RecordingVideoBackend();
        var factory = new DeferredDrmFactory();
        using var stage = new VideoStage(backend, factory, new VideoRoot(item));
        stage.Settle();

        DeferredDrmPlayer player = Assert.Single(factory.Players);
        player.CompletePrepare(durationSeconds: 10.0, width: 1280, height: 720);
        Assert.Equal(StageStep.Idle, stage.Step());
        int stateEventsAfterReady = item.StateEvents;
        Assert.Equal(0, item.EndedEvents);
        Assert.Equal(0, item.ErrorEvents);

        // Transition to Ended and invoke hostless SubmitDirtyVideosOnly(slotTable, host: null).
        player.CompleteEnd();
        Assert.False(stage.Manager.SubmitDirtyVideosOnly(stage.Host.VideoSlots, host: null));

        // Controller sees Ended immediately, while undelivered UI events remain pending until a host-backed pass.
        Assert.Equal(VideoPlaybackState.Ended, controller.State);
        Assert.Equal(10.0, controller.PositionSeconds, precision: 6);
        Assert.Equal(stateEventsAfterReady, item.StateEvents);
        Assert.Equal(0, item.EndedEvents);

        stage.Prepare();
        Assert.Equal(stateEventsAfterReady + 1, item.StateEvents);
        Assert.Equal(1, item.EndedEvents);

        // Subsequent host-backed prepare must not duplicate VideoEnded.
        stage.Prepare();
        Assert.Equal(stateEventsAfterReady + 1, item.StateEvents);
        Assert.Equal(1, item.EndedEvents);

        // Repeat with Error transition through hostless refresh followed by host-backed Prepare.
        player.CompleteError(42);
        Assert.False(stage.Manager.SubmitDirtyVideosOnly(stage.Host.VideoSlots, host: null));
        Assert.Equal(VideoPlaybackState.Error, controller.State);
        Assert.Equal(0, item.ErrorEvents);

        stage.Prepare();
        Assert.Equal(1, item.ErrorEvents);
        Assert.Equal(42, item.LastErrorCode);

        stage.Prepare();
        Assert.Equal(1, item.ErrorEvents);
    }

    private sealed class DeferredDrmFactory : IVideoPlayerFactory
    {
        public List<DeferredDrmPlayer> Players { get; } = [];

        public IVideoPlayer CreatePlayer(string? source, bool drmProtected)
        {
            Assert.True(drmProtected);
            var player = new DeferredDrmPlayer();
            Players.Add(player);
            return player;
        }
    }

    private sealed class DeferredDrmPlayer : IVideoPlayer
    {
        private Ravia.Host.Android.AndroidPendingSeekState _pendingSeek;
        private readonly FakeUnderlay _underlay = new();
        private IVideoInvalidationHost? _host;
        private bool _prepared;

        public bool WantsTick => false;
        public bool HasNewFrame => false;
        public VideoPlaybackState State { get; private set; } = VideoPlaybackState.Loading;
        public double PositionSeconds { get; private set; }
        public double DurationSeconds { get; private set; }
        public uint VideoWidth { get; private set; }
        public uint VideoHeight { get; private set; }
        public int LastErrorCode { get; private set; }
        public INativeHostSurface? DrmUnderlaySurface => _underlay;

        public void AttachInvalidationHost(IVideoInvalidationHost? host) => _host = host;
        public void ApplyProps(in VideoProps props) { }

        public void Seek(double positionSeconds)
        {
            if (_pendingSeek.TryPrepareSeek(disposed: false, hasMediaPlayer: true, _prepared, positionSeconds, DurationSeconds, out double clamped, out _))
            {
                PositionSeconds = clamped;
                _host?.RequestVideoRedraw();
            }
        }

        public void CompletePrepare(double durationSeconds, uint width, uint height)
        {
            _prepared = true;
            DurationSeconds = durationSeconds;
            VideoWidth = width;
            VideoHeight = height;
            if (_pendingSeek.TryConsumeOnPrepared(DurationSeconds, out double clamped, out _))
            {
                PositionSeconds = clamped;
            }

            State = VideoPlaybackState.Ready;
            _host?.RequestVideoRedraw();
        }

        public void CompleteEnd()
        {
            PositionSeconds = DurationSeconds;
            State = VideoPlaybackState.Ended;
            _host?.RequestVideoRedraw();
        }

        public void CompleteError(int errorCode)
        {
            LastErrorCode = errorCode;
            State = VideoPlaybackState.Error;
            _host?.RequestVideoRedraw();
        }

        public bool Tick(float deltaTimeSeconds) => false;
        public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle) => false;
        public void NotifySurfacePurged() { }
        public void Dispose() => _pendingSeek.Clear();

        private sealed class FakeUnderlay : INativeHostSurface;
    }

    private sealed class PurgeRedrawFactory : IVideoPlayerFactory
    {
        public List<PurgeRedrawPlayer> Players { get; } = [];

        public IVideoPlayer CreatePlayer(string? source, bool drmProtected)
        {
            var player = new PurgeRedrawPlayer();
            Players.Add(player);
            return player;
        }
    }

    private sealed class PurgeRedrawPlayer : IVideoPlayer
    {
        private static readonly byte[] s_plane = new byte[64 * 36 * 2];
        private IVideoInvalidationHost? _host;

        public int PurgeCalls { get; private set; }
        public bool WantsTick => false;
        public bool HasNewFrame { get; private set; } = true;
        public VideoPlaybackState State => VideoPlaybackState.Ready;
        public double PositionSeconds => 0.0;
        public double DurationSeconds => SyntheticYuvVideoPlayer.DefaultDurationSeconds;
        public uint VideoWidth => 64;
        public uint VideoHeight => 36;
        public int LastErrorCode => 0;
        public INativeHostSurface? DrmUnderlaySurface => null;

        public void AttachInvalidationHost(IVideoInvalidationHost? host) => _host = host;
        public void ApplyProps(in VideoProps props) { }
        public void Seek(double positionSeconds) { }
        public bool Tick(float deltaTimeSeconds) => false;

        public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle)
        {
            var meta = new VideoFrameMeta(64, 36);
            if (!backend.TrySubmitVideoYuvPlanes(handle, in meta, s_plane, s_plane, 64, 64))
            {
                return false;
            }

            HasNewFrame = false;
            return true;
        }

        public void NotifySurfacePurged()
        {
            PurgeCalls++;
            HasNewFrame = true;
            _host?.RequestVideoRedraw();
        }

        public void Dispose() { }
    }

    private sealed class ToggleRejectingVideoBackend : IVideoSurfaceBackend
    {
        private uint _nextId = 1;

        public bool RejectSubmissions { get; set; }
        public int Attempts { get; private set; }
        public int AcceptedFrames { get; private set; }

        public void SetVideoBudget(ulong maxBytes)
        {
        }

        public VideoHandle CreateVideo() => new(_nextId++, 1);

        public void DestroyVideo(VideoHandle handle)
        {
        }

        public bool TrySubmitVideoYuvPlanes(
            VideoHandle handle,
            in VideoFrameMeta meta,
            ReadOnlySpan<byte> yPlane,
            ReadOnlySpan<byte> uvPlane,
            uint yStrideBytes,
            uint uvStrideBytes)
        {
            Attempts++;
            if (RejectSubmissions)
            {
                return false;
            }

            AcceptedFrames++;
            return true;
        }

        public bool TryImportApplePixelBuffer(VideoHandle handle, nint cvPixelBufferRef, in VideoFrameMeta overrideMeta)
        {
            Attempts++;
            if (RejectSubmissions)
            {
                return false;
            }

            AcceptedFrames++;
            return true;
        }

        public bool TryImportAndroidHardwareBuffer(VideoHandle handle, nint aHardwareBufferPtr)
        {
            Attempts++;
            if (RejectSubmissions)
            {
                return false;
            }

            AcceptedFrames++;
            return true;
        }

        public void PurgeVideos(bool aggressive)
        {
        }

        public VideoGpuStats GetVideoStats() => default;
    }
}
