using Xunit;

namespace Ravia.Video.Tests;

public sealed class FragmentsAndVideoControlTests
{
    [Fact]
    public void VideoController_ImperativeCommands_ComposeLosslesslyUnderBursts_InvokeWakeup_And_ZeroGc()
    {
        var ctrl = new VideoController();
        int wakeups = 0;
        ctrl.AttachCommandWakeup(() => wakeups++);

        // Warmup
        ctrl.Play();
        Assert.True(ctrl.TryConsumePendingCommand(out VideoControlCommand first));
        Assert.Equal(VideoControlCommand.Play, first);
        Assert.Equal(1, wakeups);

        // Lossless composition across arbitrary bursts (>8 calls) with 0 B GC:
        long before = GC.GetAllocatedBytesForCurrentThread();

        // 1. Pause + TogglePlay -> Play; Mute + Unmute + ToggleMute -> Mute.
        ctrl.Pause();
        ctrl.TogglePlay();
        ctrl.SetMuted(true);
        ctrl.SetMuted(false);
        ctrl.ToggleMute();
        Assert.True(ctrl.TryConsumePendingCommand(out VideoControlCommand c1) && c1 == VideoControlCommand.Play);
        Assert.True(ctrl.TryConsumePendingCommand(out VideoControlCommand c2) && c2 == VideoControlCommand.Mute);
        Assert.False(ctrl.TryConsumePendingCommand(out _));

        // 2. Odd burst (15 toggles) preserves toggle parity without overflow loss.
        for (int i = 0; i < 15; i++)
        {
            ctrl.TogglePlay();
        }

        Assert.True(ctrl.TryConsumePendingCommand(out VideoControlCommand oddToggle) && oddToggle == VideoControlCommand.TogglePlay);
        Assert.False(ctrl.TryConsumePendingCommand(out _));

        // 3. Even burst (16 toggles) cancels cleanly to None.
        for (int i = 0; i < 16; i++)
        {
            ctrl.ToggleMute();
        }

        Assert.False(ctrl.TryConsumePendingCommand(out _));

        // 4. Play + TogglePlay -> Pause; Mute + ToggleMute -> Unmute.
        ctrl.Play();
        ctrl.TogglePlay();
        ctrl.SetMuted(true);
        ctrl.ToggleMute();
        Assert.True(ctrl.TryConsumePendingCommand(out VideoControlCommand c3) && c3 == VideoControlCommand.Pause);
        Assert.True(ctrl.TryConsumePendingCommand(out VideoControlCommand c4) && c4 == VideoControlCommand.Unmute);
        Assert.False(ctrl.TryConsumePendingCommand(out _));

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }

    [Fact]
    public void BuiltInVideo_ControlledTwoWay_CustomControlsFragment_And_ZeroSteadyStateGc()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var ctrl = new VideoController();
        var parent = new CustomControlsVideoParent(ctrl);
        ComponentId parentId = host.MountRoot(parent);

        void RenderFrame()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(800f, 450f, 1f);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, parentId);
            host.PruneUnvisitedChildren();
        }

        // Initial render mounts <Video> with custom <Controls Context="v">
        RenderFrame();
        Assert.True(parent.LastControlsInvoked);
        Assert.False(parent.LastSeenPlaying);

        // 1. Click custom <Button OnClick="@v.TogglePlay"> -> routes via UiCommand -> fires OnPlayingChanged(true)!
        var clickPlay = new UiEvent(UiEventKind.Click, stableKey: CustomControlsVideoParent.PlayBtnKey);
        Assert.True(host.DispatchEvent(parentId, CustomControlsVideoParent.PlayBtnSlot, in clickPlay));
        Assert.True(parent.ControlledPlaying);

        RenderFrame();
        Assert.True(parent.LastSeenPlaying);

        // 2. Imperative Controller.Pause() -> wakes Video -> drains on render -> invokes OnPlayingChanged(false)!
        ctrl.Pause();
        Assert.True(host.HasDirtyComponents);
        RenderFrame();
        Assert.False(parent.ControlledPlaying);

        // 3. Steady-state 0 B GC verification: re-rendering parent + <Video> + custom <Controls> fragment allocates 0 bytes!
        parent.MarkDirty();
        RenderFrame(); // warmup steady state

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
        {
            parent.MarkDirty();
            RenderFrame();
        }

        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, allocAfter - allocBefore);
    }

    [Fact]
    public void BuiltInVideo_FullLifecycle_DefaultOverlay_Events_Commands_And_ScrubberDrag()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var ctrl = new VideoController();
        ctrl.UpdateTelemetry(VideoPlaybackState.Playing, 2.5, 10.0, 1280, 720);
        Assert.InRange(ctrl.Progress, 0.24f, 0.26f);
        ctrl.SeekFraction(0.5f);
        Assert.True(ctrl.HasPendingSeek);
        Assert.True(ctrl.TryConsumePendingSeek(out double seekPos));
        Assert.InRange(seekPos, 4.9, 5.1);

        var video = new Ravia.Video.Video
        {
            Source = "clip1.mp4",
            Controller = ctrl,
            Title = "Demo Clip",
            AutoPlay = true,
            Loop = false,
            ShowControls = true,
            ShowHud = true,
        };
        VideoPlaybackState lastState = VideoPlaybackState.Idle;
        double lastPos = -1;
        bool ended = false;
        int lastErr = 0;
        bool? lastMutedCb = null;
        bool? lastPlayingCb = null;
        video.OnStateChanged = s => lastState = s;
        video.OnTimeUpdated = (p, _) => lastPos = p;
        video.OnEnded = () => ended = true;
        video.OnError = code => lastErr = code;
        video.OnMutedChanged = m => lastMutedCb = m;
        video.OnPlayingChanged = p => lastPlayingCb = p;

        ComponentId videoId = host.MountRoot(video);

        void RenderPass()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(800f, 450f, 1f);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, videoId);
            host.PruneUnvisitedChildren();
        }

        // Render default HUD + default transport bar + VideoScrubber across all playback states.
        RenderPass();
        foreach (VideoPlaybackState st in new[]
        {
            VideoPlaybackState.Loading,
            VideoPlaybackState.Ready,
            VideoPlaybackState.Playing,
            VideoPlaybackState.Paused,
            VideoPlaybackState.Idle,
        })
        {
            var stEv = new UiEvent(UiEventKind.VideoStateChanged, mediaPositionSeconds: 1.0, mediaDurationSeconds: 10.0, mediaState: st);
            host.DispatchEvent(videoId, 1, in stEv);
            Assert.Equal(st, lastState);
            RenderPass();
        }

        var timeEv = new UiEvent(UiEventKind.VideoTimeUpdated, mediaPositionSeconds: 3.5, mediaDurationSeconds: 10.0);
        host.DispatchEvent(videoId, 1, in timeEv);
        Assert.Equal(3.5, lastPos, 2);

        var endedEv = new UiEvent(UiEventKind.VideoEnded);
        host.DispatchEvent(videoId, 1, in endedEv);
        Assert.True(ended);
        Assert.Equal(false, lastPlayingCb);
        RenderPass();

        var errEv = new UiEvent(UiEventKind.VideoError, mediaErrorCode: -42);
        host.DispatchEvent(videoId, 1, in errEv);
        Assert.Equal(-42, lastErr);
        RenderPass();

        // Exercise imperative Play / Pause / TogglePlay / SetMuted / ToggleMute commands & built-in Play/Mute clicks.
        ctrl.Play();
        ctrl.ToggleMute();
        ctrl.SetMuted(false);
        ctrl.SetMuted(true);
        ctrl.TogglePlay();
        RenderPass();
        Assert.Equal(true, lastMutedCb);

        var muteClick = new UiEvent(UiEventKind.Click);
        host.DispatchEvent(videoId, 3, in muteClick);
        Assert.Equal(false, lastMutedCb);

        // Source switch resets telemetry cleanly.
        video.Source = "clip2.mp4";
        video.ShowHud = false;
        video.ShowControls = false;
        host.MarkComponentDirty(videoId);
        RenderPass();

        // Exercise custom Overlay fragment + controlled Muted.
        bool overlayCalled = false;
        video.Muted = false;
        video.Overlay = new RenderFragment<VideoControlsContext>(video, videoId, (_, scoped ref _, _, _, in _) => overlayCalled = true);
        host.MarkComponentDirty(videoId);
        RenderPass();
        Assert.True(overlayCalled);

        // Clean unmount detaches controller wakeup without throwing.
        host.Clear();

        // Exercise VideoScrubber pointer drag seeking directly.
        var scrubber = new VideoScrubber { Controller = ctrl, Progress = 0.25f };
        ComponentId scrubId = host.MountRoot(scrubber);
        host.BeginRenderFrame();
        FrameBuilder sb = arena.BeginFrame(400f, 40f, 1f);
        InteractionSnapshot sSnap = default;
        sb.AttachContext(in sSnap, host);
        host.RenderRoot(ref sb, scrubId);
        host.PruneUnvisitedChildren();

        var pDown = new UiEvent(UiEventKind.PointerDown, pointerX: 160f, pointerY: 5f);
        var pMove = new UiEvent(UiEventKind.PointerMove, pointerX: 240f, pointerY: 5f);
        var pUp = new UiEvent(UiEventKind.PointerUp, pointerX: 240f, pointerY: 5f);
        host.DispatchEvent(scrubId, 1, in pDown);
        host.DispatchEvent(scrubId, 1, in pMove);
        host.DispatchEvent(scrubId, 1, in pUp);
        Assert.True(ctrl.HasPendingSeek);
        host.Clear();
    }

    [Fact]
    public void Video_SharedControllerSwap_PreservesNewWakeup_And_DrainDoesNotReDirty()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var ctrl = new VideoController();
        var root = new SwappableVideoHostComponent(ctrl);
        ComponentId rootId = host.MountRoot(root);

        void RenderPass()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(800f, 450f, 1f);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        // Mount Video A
        RenderPass();
        ComponentId videoAId = root.LastVideoId;
        Assert.False(host.IsComponentDirty(videoAId));

        // Swap to Video B sharing the SAME VideoController -> Video A unmounts AFTER Video B renders!
        root.UseAlternateBranch = true;
        root.MarkDirty();
        RenderPass();
        ComponentId videoBId = root.LastVideoId;
        Assert.NotEqual(videoAId, videoBId);
        Assert.False(host.IsComponentDirty(videoBId));

        // Imperative ctrl.Pause() MUST still wake Video B (Video A's OnUnmount did NOT clobber wakeup!).
        ctrl.Pause();
        Assert.True(host.IsComponentDirty(videoBId));

        // Draining the queued command during Video B's Render MUST NOT leave Video B spuriously dirty!
        RenderPass();
        Assert.False(host.IsComponentDirty(videoBId));
    }

    private sealed class CustomControlsVideoParent : RaviaComponent
    {
        public const uint PlayBtnKey = 77u;
        public const ushort PlayBtnSlot = 1;

        private readonly VideoController _controller;
        private readonly Action<bool> _onPlayingChanged;
        public bool ControlledPlaying;
        public bool LastControlsInvoked;
        public bool LastSeenPlaying;

        public CustomControlsVideoParent(VideoController controller)
        {
            _controller = controller;
            _onPlayingChanged = next =>
            {
                ControlledPlaying = next;
                StateHasChanged();
            };
        }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild<Ravia.Video.Video>(selfId, 1u, 0u, out Ravia.Video.Video? video, out ComponentId videoId))
            {
                video = new Ravia.Video.Video();
                videoId = b.MountChild(selfId, 1u, 0u, video);
            }

            bool changed = false;
            if (RaviaParameterComparer.For(video.Source).HasChanged("synthetic://nv12", out string? s))
            {
                video.Source = s;
                changed = true;
            }

            if (RaviaParameterComparer.For(video.Controller).HasChanged((IVideoController)_controller, out IVideoController? c))
            {
                video.Controller = c;
                changed = true;
            }

            if (RaviaParameterComparer.For(video.Playing).HasChanged((bool?)ControlledPlaying, out bool? p))
            {
                video.Playing = p;
                changed = true;
            }

            if (RaviaParameterComparer.For(video.OnPlayingChanged).HasChanged(_onPlayingChanged, out Action<bool>? cb))
            {
                video.OnPlayingChanged = cb;
                changed = true;
            }

            var controlsFrag = new RenderFragment<VideoControlsContext>(this, selfId, ControlsThunk, 0u);
            if (RaviaParameterComparer.For(video.Controls).HasChanged(controlsFrag, out RenderFragment<VideoControlsContext> nextFrag))
            {
                video.Controls = nextFrag;
                changed = true;
            }

            b.RenderChild(video, videoId, changed, forceRender: true);
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == PlayBtnSlot && e.Kind == UiEventKind.Click)
            {
                _ = InvokeContextCommand(slotId, in e);
            }
        }

        private static void ControlsThunk(object owner, scoped ref FrameBuilder b, ComponentId selfId, uint scopeKey, in VideoControlsContext v) =>
            ((CustomControlsVideoParent)owner).ControlsBody(ref b, selfId, scopeKey, in v);

        private void ControlsBody(scoped ref FrameBuilder b, ComponentId selfId, uint scopeKey, in VideoControlsContext v)
        {
            _ = scopeKey;
            LastControlsInvoked = true;
            LastSeenPlaying = v.Playing;
            b.BindContextCommand(selfId, PlayBtnKey, PlayBtnSlot, UiEventKind.Click, v.TogglePlay);
            Style btnStyle = FrameBuilder.ButtonDefaultStyle;
            _ = b.OpenButton(in btnStyle, selfId.Value, PlayBtnKey, InteractionFlags.Clickable, PlayBtnSlot);
            Style txtStyle = Style.Default;
            _ = b.Text(in txtStyle, v.Playing ? "Pause"u8 : "Play"u8);
            b.CloseButton();
        }
    }

    private sealed class SwappableVideoHostComponent : RaviaComponent
    {
        private readonly VideoController _controller;
        public bool UseAlternateBranch { get; set; }
        public ComponentId LastVideoId { get; private set; }

        public SwappableVideoHostComponent(VideoController controller) => _controller = controller;

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            uint callSiteId = UseAlternateBranch ? 2u : 1u;
            if (!b.TryGetChild<Ravia.Video.Video>(selfId, callSiteId, 0u, out Ravia.Video.Video? video, out ComponentId videoId))
            {
                video = new Ravia.Video.Video();
                videoId = b.MountChild(selfId, callSiteId, 0u, video);
            }

            LastVideoId = videoId;
            bool changed = false;
            if (RaviaParameterComparer.For(video.Source).HasChanged("synthetic://nv12", out string? s))
            {
                video.Source = s;
                changed = true;
            }

            if (RaviaParameterComparer.For(video.Controller).HasChanged((IVideoController)_controller, out IVideoController? c))
            {
                video.Controller = c;
                changed = true;
            }

            b.RenderChild(video, videoId, changed);
        }
    }
}
