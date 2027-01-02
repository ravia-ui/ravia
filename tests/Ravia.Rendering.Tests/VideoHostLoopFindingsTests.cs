using Ravia.Gpu;
using Ravia.Host;
using Ravia.Video;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Real <see cref="FrameLoopController"/> regression proofs for DX3 W2 Video findings
/// (F1, F3, F2, F4), adapted from <c>artifacts/dx3/w2/lane-c/product-findings/HostLoopFindings.cs.txt</c>
/// while keeping <c>Ravia.Video.Tests</c> strictly <c>ManagedOnly</c>.
/// </summary>
public sealed class VideoHostLoopFindingsTests
{
    [Fact]
    public void F1_RemountWithNewKey_KeepsSeekWakeup_AndDeliversPausedSeekOnce()
    {
        var backend = new LoopVideoBackend();
        var factory = new LoopPlayerFactory();
        var controller = new VideoController();
        var item = new LoopVideoItem { Controller = controller };
        using var loop = new RealLoop(backend, factory, new LoopVideoRoot(item));
        loop.Settle();

        item.Key = 2;
        loop.Root.Changed();
        loop.Settle();

        int wakeups = loop.Wakeups;
        controller.Seek(3.0);

        Assert.Equal(wakeups + 1, loop.Wakeups);
        Assert.True(loop.Loop.IsDirty);
        Assert.Equal(FrameStepKind.CachedVideoRedraw, loop.Loop.StepIfDirty().Kind);
        Assert.Equal(0, factory.Players[0].SeekCount);
        Assert.Equal(1, factory.Players[1].SeekCount);
        Assert.Equal(3.0, factory.Players[1].LastSubmittedPosition);
        Assert.False(loop.Loop.IsDirty);
        Assert.Equal(FrameStepKind.Idle, loop.Loop.StepIfDirty().Kind);
    }

    [Fact]
    public void F1_SharedController_SurvivorKeepsSeekWakeup_AndDeliversPausedSeekOnce()
    {
        var backend = new LoopVideoBackend();
        var factory = new LoopPlayerFactory();
        var controller = new VideoController();
        var a = new LoopVideoItem { Controller = controller, Key = 1 };
        var b = new LoopVideoItem { Controller = controller, Key = 2 };
        using var loop = new RealLoop(backend, factory, new LoopVideoRoot(a, b));
        loop.Settle();

        b.Visible = false;
        loop.Root.Changed();
        loop.Settle();

        int wakeups = loop.Wakeups;
        controller.Seek(3.0);

        Assert.Equal(wakeups + 1, loop.Wakeups);
        Assert.Equal(FrameStepKind.CachedVideoRedraw, loop.Loop.StepIfDirty().Kind);
        Assert.Equal(1, factory.Players[0].SeekCount);
        Assert.Equal(0, factory.Players[1].SeekCount);
        Assert.False(loop.Loop.IsDirty);
    }

    [Fact]
    public void F1_ControllerMovedToEarlierVideo_KeepsSeekWakeup_AndDeliversPausedSeekOnce()
    {
        var backend = new LoopVideoBackend();
        var factory = new LoopPlayerFactory();
        var controller = new VideoController();
        var a = new LoopVideoItem { Key = 1 };
        var b = new LoopVideoItem { Controller = controller, Key = 2 };
        using var loop = new RealLoop(backend, factory, new LoopVideoRoot(a, b));
        loop.Settle();

        a.Controller = controller;
        b.Controller = null;
        loop.Root.Changed();
        loop.Settle();

        int wakeups = loop.Wakeups;
        controller.Seek(3.0);

        Assert.Equal(wakeups + 1, loop.Wakeups);
        Assert.Equal(FrameStepKind.CachedVideoRedraw, loop.Loop.StepIfDirty().Kind);
        Assert.Equal(1, factory.Players[0].SeekCount);
        Assert.Equal(0, factory.Players[1].SeekCount);
        Assert.False(loop.Loop.IsDirty);
    }

    [Fact]
    public void F3_RejectedFrame_SettlesWhilePaused_AndResumesOnSubsequentRealInput()
    {
        var backend = new LoopVideoBackend { RejectSubmissions = true };
        var controller = new VideoController();
        using var loop = new RealLoop(
            backend,
            RaviaVideo.CreateSyntheticFactory(),
            new LoopVideoRoot(new LoopVideoItem { Source = "synthetic://nv12", Controller = controller }));

        loop.Settle();
        Assert.False(loop.Loop.IsDirty);
        Assert.Equal(0, backend.Frames);
        Assert.Equal(FrameStepKind.Idle, loop.Loop.StepIfDirty().Kind);

        // Subsequent real input once budget is freed resumes cleanly.
        backend.RejectSubmissions = false;
        controller.Seek(4.0);
        Assert.True(loop.Loop.IsDirty);
        Assert.Equal(FrameStepKind.CachedVideoRedraw, loop.Loop.StepIfDirty().Kind);
        Assert.Equal(1, backend.Frames);
        Assert.Equal(4.0, controller.PositionSeconds);
        Assert.False(loop.Loop.IsDirty);
    }

    [Fact]
    public void F2_DelayedFactory_ReachesMemoizedVideo_AndEstablishesPlayback()
    {
        var backend = new LoopVideoBackend();
        var factory = new LoopPlayerFactory();
        var item = new LoopVideoItem { Playing = true };
        using var loop = new RealLoop(backend, factory: null, new LoopVideoRoot(item, inChild: true));
        loop.Settle();

        Assert.Empty(factory.Players);
        Assert.False(loop.Loop.HasActiveAnimations);

        int wakeups = loop.Wakeups;
        loop.Manager.SetPlayerFactory(factory);
        Assert.Equal(wakeups + 1, loop.Wakeups);
        Assert.True(loop.Loop.IsDirty);

        loop.Settle();
        Assert.Single(factory.Players);
        Assert.Equal(1, backend.Creates);
        Assert.Equal(1, backend.Frames);
        Assert.True(loop.Loop.HasActiveAnimations);
        Assert.True(loop.Loop.TickAnimations(1f / 30f));
        Assert.Equal(FrameStepKind.CachedVideoRedraw, loop.Loop.StepIfDirty().Kind);
        Assert.Equal(2, backend.Frames);
    }

    [Fact]
    public void F4_NullBackend_SettlesWithSingleRender_AndRecoversOnRebindBackend()
    {
        var factory = new LoopPlayerFactory();
        using var loop = new RealLoop(backend: null, factory, new LoopVideoRoot(new LoopVideoItem(), inChild: true));

        loop.Settle();
        Assert.Equal(1, loop.Loop.FullRenderCount);
        Assert.Equal(0, loop.Loop.CachedRedrawCount);
        Assert.False(loop.Loop.IsDirty);
        Assert.Equal(FrameStepKind.Idle, loop.Loop.StepIfDirty().Kind);
        Assert.Equal(1, loop.Loop.FullRenderCount);

        // Backend becomes available -> wakes loop, allocates handle, submits frame, and settles cleanly.
        var backend = new LoopVideoBackend();
        int wakeups = loop.Wakeups;
        loop.Manager.RebindBackend(backend);
        Assert.Equal(wakeups + 1, loop.Wakeups);
        Assert.True(loop.Loop.IsDirty);

        loop.Settle();
        Assert.Equal(1, backend.Creates);
        Assert.Equal(1, backend.Frames);
        Assert.False(loop.Loop.IsDirty);
        Assert.Equal(FrameStepKind.Idle, loop.Loop.StepIfDirty().Kind);
    }

    [Fact]
    public void F4_RebindBackendToNull_WithPurgeRedrawPlayer_SettlesWithZeroWakeupsAndRecovers()
    {
        var initialBackend = new LoopVideoBackend();
        var factory = new LoopPlayerFactory { RequestRedrawOnPurge = true };
        using var loop = new RealLoop(initialBackend, factory, new LoopVideoRoot(new LoopVideoItem(), inChild: true));

        loop.Settle();
        LoopVideoPlayer player = Assert.Single(factory.Players);
        Assert.Equal(1, initialBackend.Frames);
        Assert.Equal(0, player.PurgeCalls);

        int wakeupsBeforeDetach = loop.Wakeups;
        loop.Manager.RebindBackend(null);

        Assert.Equal(1, player.PurgeCalls);
        Assert.Equal(wakeupsBeforeDetach, loop.Wakeups);
        Assert.False(loop.Manager.HasPendingRedraws);
        Assert.False(loop.Loop.IsDirty);
        Assert.Equal(FrameStepKind.Idle, loop.Loop.StepIfDirty().Kind);

        var recovered = new LoopVideoBackend();
        loop.Manager.RebindBackend(recovered);

        Assert.Equal(2, player.PurgeCalls);
        Assert.Equal(wakeupsBeforeDetach + 1, loop.Wakeups);
        Assert.True(loop.Loop.IsDirty);
        loop.Settle();
        Assert.Equal(1, recovered.Creates);
        Assert.Equal(1, recovered.Frames);
        Assert.False(loop.Loop.IsDirty);
    }

    [Fact]
    public void F5_PausedDrmDeferredSeek_UpdatesControllerTelemetryAndSettlesIdle()
    {
        var controller = new VideoController();
        var item = new LoopVideoItem { Controller = controller, Playing = false, DrmProtected = true };
        var backend = new LoopVideoBackend();
        var factory = new DeferredDrmLoopFactory();
        using var loop = new RealLoop(backend, factory, new LoopVideoRoot(item));

        loop.Settle();
        DeferredDrmLoopPlayer player = Assert.Single(factory.Players);
        Assert.Equal(1, loop.Loop.FullRenderCount);
        Assert.Equal(0, loop.Loop.CachedRedrawCount);
        Assert.Equal(0, backend.Creates);
        Assert.Equal(VideoPlaybackState.Loading, controller.State);
        Assert.Equal(0.0, controller.PositionSeconds, precision: 6);

        // Consume seek while Loading & paused; DRM player defers applying it until prepared.
        controller.Seek(3.5);
        loop.Settle();
        Assert.False(controller.HasPendingSeek);
        Assert.Equal(VideoPlaybackState.Loading, controller.State);
        Assert.Equal(0.0, controller.PositionSeconds, precision: 6);

        // OnPrepared applies deferred seek, moves to Ready, and requests a callback redraw.
        int wakeupsBeforePrepared = loop.Wakeups;
        player.CompletePrepare(durationSeconds: 10.0, width: 1280, height: 720);
        Assert.Equal(wakeupsBeforePrepared + 1, loop.Wakeups);
        Assert.True(loop.Loop.IsDirty);

        FrameStepResult step = loop.Loop.StepIfDirty();
        Assert.Equal(FrameStepKind.Idle, step.Kind);
        Assert.Equal(VideoPlaybackState.Ready, controller.State);
        Assert.Equal(3.5, controller.PositionSeconds, precision: 6);
        Assert.Equal(10.0, controller.DurationSeconds, precision: 6);
        Assert.Equal(1280u, controller.VideoWidth);
        Assert.Equal(720u, controller.VideoHeight);
        Assert.Equal(0, backend.Creates);
        Assert.Equal(0, backend.Frames);
        Assert.Equal(1, loop.Loop.FullRenderCount);
        Assert.Equal(0, loop.Loop.CachedRedrawCount);
        Assert.False(loop.Loop.IsDirty);
        Assert.Equal(wakeupsBeforePrepared + 1, loop.Wakeups);
        Assert.Equal(FrameStepKind.Idle, loop.Loop.StepIfDirty().Kind);
    }

    private sealed class DeferredDrmLoopFactory : IVideoPlayerFactory
    {
        public List<DeferredDrmLoopPlayer> Players { get; } = [];

        public IVideoPlayer CreatePlayer(string? source, bool drmProtected)
        {
            Assert.True(drmProtected);
            var player = new DeferredDrmLoopPlayer();
            Players.Add(player);
            return player;
        }
    }

    private sealed class DeferredDrmLoopPlayer : IVideoPlayer
    {
        private readonly NullNativeHostSurface _underlay = new();
        private IVideoInvalidationHost? _host;
        private double? _deferredSeek;
        private bool _prepared;

        public bool WantsTick => false;
        public bool HasNewFrame => false;
        public VideoPlaybackState State { get; private set; } = VideoPlaybackState.Loading;
        public double PositionSeconds { get; private set; }
        public double DurationSeconds { get; private set; }
        public uint VideoWidth { get; private set; }
        public uint VideoHeight { get; private set; }
        public int LastErrorCode => 0;
        public INativeHostSurface? DrmUnderlaySurface => _underlay;

        public void AttachInvalidationHost(IVideoInvalidationHost? host) => _host = host;
        public void ApplyProps(in VideoProps props) { }

        public void Seek(double positionSeconds)
        {
            if (!_prepared)
            {
                _deferredSeek = Math.Max(0.0, positionSeconds);
                return;
            }

            PositionSeconds = Math.Clamp(positionSeconds, 0.0, DurationSeconds);
            _host?.RequestVideoRedraw();
        }

        public void CompletePrepare(double durationSeconds, uint width, uint height)
        {
            _prepared = true;
            DurationSeconds = durationSeconds;
            VideoWidth = width;
            VideoHeight = height;
            if (_deferredSeek.HasValue)
            {
                PositionSeconds = Math.Clamp(_deferredSeek.Value, 0.0, DurationSeconds);
                _deferredSeek = null;
            }

            State = VideoPlaybackState.Ready;
            _host?.RequestVideoRedraw();
        }

        public bool Tick(float deltaTimeSeconds) => false;
        public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle) => false;
        public void NotifySurfacePurged() { }
        public void Dispose() { }

        private sealed class NullNativeHostSurface : INativeHostSurface;
    }

    private sealed class RealLoop : IDisposable
    {
        private readonly FrameArena _arena = new();

        public RealLoop(IVideoSurfaceBackend? backend, IVideoPlayerFactory? factory, LoopVideoRoot root)
        {
            Root = root;
            Manager = new VideoManager(backend, factory);
            Scene = new ComponentScene<LoopVideoRoot>(root);
            Scene.AttachVideoManager(Manager);
            Scene.AttachWakeup(() => Wakeups++);
            Loop = new FrameLoopController(Scene, _arena, new NullRenderer(), ViewportMetrics.FromLogical(320, 180, 1f));
        }

        public LoopVideoRoot Root { get; }
        public VideoManager Manager { get; }
        public ComponentScene<LoopVideoRoot> Scene { get; }
        public FrameLoopController Loop { get; }
        public int Wakeups { get; private set; }

        public void Settle()
        {
            for (int i = 0; i < 16; i++)
            {
                if (!Loop.IsDirty)
                {
                    return;
                }

                _ = Loop.StepIfDirty();
            }

            Assert.Fail($"Still dirty after 16 steps, {Loop.FullRenderCount} full renders, {Loop.CachedRedrawCount} cached.");
        }

        public void Dispose()
        {
            Scene.DetachWakeup();
            Scene.AttachVideoManager(null);
            Manager.Dispose();
            _arena.Dispose();
        }
    }

    private sealed class NullRenderer : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena) => default;
        public RaviaRenderStats RedrawCached() => default;
    }

    private sealed class LoopVideoBackend : IVideoSurfaceBackend
    {
        private uint _nextId = 1;

        public bool RejectSubmissions { get; set; }
        public int Creates { get; private set; }
        public int Frames { get; private set; }

        public void SetVideoBudget(ulong maxBytes) { }
        public VideoHandle CreateVideo() { Creates++; return new VideoHandle(_nextId++, 1); }
        public void DestroyVideo(VideoHandle handle) { }

        public bool TrySubmitVideoYuvPlanes(
            VideoHandle handle,
            in VideoFrameMeta meta,
            ReadOnlySpan<byte> yPlane,
            ReadOnlySpan<byte> uvPlane,
            uint yStrideBytes,
            uint uvStrideBytes)
        {
            if (RejectSubmissions)
            {
                return false;
            }

            Frames++;
            return true;
        }

        public bool TryImportApplePixelBuffer(VideoHandle handle, nint cvPixelBufferRef, in VideoFrameMeta overrideMeta) => false;
        public bool TryImportAndroidHardwareBuffer(VideoHandle handle, nint aHardwareBufferPtr) => false;
        public void PurgeVideos(bool aggressive) { }
        public VideoGpuStats GetVideoStats() => default;
    }

    private sealed class LoopVideoPlayer : IVideoPlayer
    {
        private static readonly byte[] s_plane = new byte[64 * 36 * 2];
        private IVideoInvalidationHost? _host;
        private bool _playing;

        public int SeekCount { get; private set; }
        public int PurgeCalls { get; private set; }
        public bool RequestRedrawOnPurge { get; init; }
        public double LastSubmittedPosition { get; private set; } = double.NaN;

        public bool WantsTick => _playing && State == VideoPlaybackState.Playing;
        public bool HasNewFrame { get; private set; } = true;
        public VideoPlaybackState State { get; private set; } = VideoPlaybackState.Ready;
        public double PositionSeconds { get; private set; }
        public double DurationSeconds => SyntheticYuvVideoPlayer.DefaultDurationSeconds;
        public uint VideoWidth => 64;
        public uint VideoHeight => 36;
        public int LastErrorCode => 0;
        public INativeHostSurface? DrmUnderlaySurface => null;

        public void AttachInvalidationHost(IVideoInvalidationHost? host) => _host = host;

        public void ApplyProps(in VideoProps props)
        {
            _playing = props.Playing;
            State = _playing ? VideoPlaybackState.Playing : VideoPlaybackState.Ready;
        }

        public void Seek(double positionSeconds)
        {
            SeekCount++;
            PositionSeconds = Math.Clamp(positionSeconds, 0.0, DurationSeconds);
            HasNewFrame = true;
            _host?.RequestVideoRedraw();
        }

        public bool Tick(float deltaTimeSeconds)
        {
            if (!_playing)
            {
                return false;
            }

            PositionSeconds += deltaTimeSeconds;
            HasNewFrame = true;
            return true;
        }

        public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle)
        {
            var meta = new VideoFrameMeta(64, 36);
            if (!backend.TrySubmitVideoYuvPlanes(handle, in meta, s_plane, s_plane, 64, 64))
            {
                return false;
            }

            HasNewFrame = false;
            LastSubmittedPosition = PositionSeconds;
            return true;
        }

        public void NotifySurfacePurged()
        {
            PurgeCalls++;
            HasNewFrame = true;
            if (RequestRedrawOnPurge)
            {
                _host?.RequestVideoRedraw();
            }
        }
        public void Dispose() { }
    }

    private sealed class LoopPlayerFactory : IVideoPlayerFactory
    {
        public bool RequestRedrawOnPurge { get; init; }
        public List<LoopVideoPlayer> Players { get; } = [];

        public IVideoPlayer CreatePlayer(string? source, bool drmProtected)
        {
            var player = new LoopVideoPlayer { RequestRedrawOnPurge = RequestRedrawOnPurge };
            Players.Add(player);
            return player;
        }
    }

    private sealed class LoopVideoItem
    {
        public string? Source { get; set; } = "third://a";
        public IVideoController? Controller { get; set; }
        public bool Playing { get; set; }
        public bool DrmProtected { get; set; }
        public bool Visible { get; set; } = true;
        public uint Key { get; set; } = 1;

        public void Render(scoped ref FrameBuilder b, ushort eventSlot)
        {
            if (!Visible)
            {
                return;
            }

            Style style = Style.Default with { Width = Dimension.Px(64), Height = Dimension.Px(36) };
            var props = new VideoProps(Source, Controller, Playing, muted: true, drmProtected: DrmProtected);
            _ = b.OpenVideo(in style, in props, b.OwnerId.Value, Key, InteractionFlags.None, eventSlot);
            b.CloseVideo();
        }
    }

    private sealed class LoopVideoRoot(LoopVideoItem first, LoopVideoItem? second = null, bool inChild = false) : RaviaComponent
    {
        private Leaf? _leaf;
        private ComponentId _leafId;

        public void Changed() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            Style style = Style.Default;
            _ = b.OpenCol(in style);
            if (inChild)
            {
                if (_leaf is null)
                {
                    _leaf = new Leaf(first, second);
                    _leafId = b.MountChild(b.OwnerId, 1, 1, _leaf);
                }

                b.RenderChild(_leaf, _leafId, paramsChanged: false);
            }
            else
            {
                first.Render(ref b, 1);
                second?.Render(ref b, 2);
            }

            b.CloseCol();
        }

        private sealed class Leaf(LoopVideoItem first, LoopVideoItem? second) : RaviaComponent
        {
            public override void Render(scoped ref FrameBuilder b)
            {
                first.Render(ref b, 1);
                second?.Render(ref b, 2);
            }
        }
    }
}
