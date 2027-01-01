using Xunit;
using static Ravia.Tests.VideoAndNativeHostTestsSupport;

namespace Ravia.Video.Tests;

public sealed class VideoAndNativeHostTests
{
    [Fact]
    public void VideoSlotTable_DispatchesStateChanged_WhenVideoDimensionsArriveLate()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var player = new LateDimensionPlayer();
        var factory = new SinglePlayerFactory(player);
        using var manager = new VideoManager(backend: null, playerFactory: factory);
        host.AttachVideoManager(manager);

        var controller = new VideoController();
        var root = new LateDimVideoComponent(controller);
        ComponentId rootId = host.MountRoot(root);

        // Frame 1: Playing with 0x0 initial dimensions -> 1 state event.
        host.BeginRenderFrame();
        FrameBuilder b1 = arena.BeginFrame(800f, 600f, 1f, default, host);
        host.RenderRoot(ref b1, rootId);
        host.VideoSlots.TickAll(0.016f, host);
        Assert.Equal(1, root.StateChangedCount);
        Assert.Equal(0u, controller.VideoWidth);

        // Next tick: decoder reports 720x1280 portrait dimensions without changing VideoPlaybackState -> MUST notify!
        player.SetDimensions(720, 1280);
        host.VideoSlots.TickAll(0.016f, host);
        Assert.Equal(2, root.StateChangedCount);
        Assert.Equal(720u, controller.VideoWidth);
        Assert.Equal(1280u, controller.VideoHeight);

        // Subsequent tick with unchanged dimensions -> no spurious event.
        host.VideoSlots.TickAll(0.016f, host);
        Assert.Equal(2, root.StateChangedCount);
    }

    [Fact]
    public void ApplePendingFrameGate_RetriesPausedInitialFrameAfterTransientMiss_AndCapsIdleWait()
    {
        var gate = default(Ravia.Video.Apple.ApplePendingFrameGate);
        gate.RequestFrame(drmProtected: false);
        Assert.True(gate.IsAwaitingFrame);

        // Disposed or missing player never requests ticks.
        Assert.False(gate.ShouldTick(disposed: true, hasPlayer: true, drmProtected: false, VideoPlaybackState.Ready, playing: false));
        Assert.False(gate.ShouldTick(disposed: false, hasPlayer: false, drmProtected: false, VideoPlaybackState.Ready, playing: false));

        // Loading always ticks; Playing while playing always ticks.
        Assert.True(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: false, VideoPlaybackState.Loading, playing: false));
        Assert.True(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: false, VideoPlaybackState.Playing, playing: true));

        // Paused video transitions Loading -> Ready, first SubmitLatestFrame misses (pb == 0):
        // gate MUST remain WantsTick=true so subsequent vsync ticks retry until the initial frame arrives.
        Assert.True(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: false, VideoPlaybackState.Ready, playing: false));
        Assert.True(gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: 0.016f, hasNewPixelBuffer: false, drmProtected: false));
        Assert.True(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: false, VideoPlaybackState.Ready, playing: false));

        // Next vsync delivers the pixel buffer -> MarkFrameSubmitted immediately drops WantsTick to false (0% idle CPU).
        Assert.True(gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: 0.016f, hasNewPixelBuffer: true, drmProtected: false));
        gate.MarkFrameSubmitted();
        Assert.False(gate.IsAwaitingFrame);
        Assert.False(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: false, VideoPlaybackState.Ready, playing: false));
        Assert.False(gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: 0.016f, hasNewPixelBuffer: false, drmProtected: false));

        // Post-seek / post-purge paused retry: bounded timeout guarantees 0% idle CPU even for audio-only streams.
        gate.RequestFrame(drmProtected: false);
        Assert.True(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: false, VideoPlaybackState.Paused, playing: false));
        Assert.True(gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: 0.5f, hasNewPixelBuffer: false, drmProtected: false));
        Assert.True(gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: 0.5f, hasNewPixelBuffer: false, drmProtected: false));
        Assert.False(gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: 0.6f, hasNewPixelBuffer: false, drmProtected: false));
        Assert.False(gate.IsAwaitingFrame);
        Assert.False(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: false, VideoPlaybackState.Paused, playing: false));

        // Playing mode retries without timing out paused budget; DRM never polls paused frames.
        gate.RequestFrame(drmProtected: false);
        Assert.True(gate.AdvanceAndShouldSubmit(playing: true, deltaTimeSeconds: 2.0f, hasNewPixelBuffer: false, drmProtected: false));
        Assert.True(gate.IsAwaitingFrame);

        gate.RequestFrame(drmProtected: true);
        Assert.False(gate.IsAwaitingFrame);
        Assert.False(gate.ShouldTick(disposed: false, hasPlayer: true, drmProtected: true, VideoPlaybackState.Ready, playing: false));
        Assert.False(gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: 0.016f, hasNewPixelBuffer: true, drmProtected: true));

        // Non-finite / zero dt fallback stays bounded and allocates 0 B GC.
        gate.RequestFrame(drmProtected: false);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            _ = gate.AdvanceAndShouldSubmit(playing: false, deltaTimeSeconds: float.NaN, hasNewPixelBuffer: false, drmProtected: false);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
        Assert.False(gate.IsAwaitingFrame);
    }

    private sealed class LateDimVideoComponent(IVideoController controller) : RaviaComponent
    {
        public int StateChangedCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(180f) };
            var props = new VideoProps(source: "late://clip.mp4", controller: controller, playing: true);
            _ = b.OpenVideo(in s, in props, componentId: selfId.Value, stableKey: 1u, eventSlotId: 1);
            b.CloseVideo();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.VideoStateChanged)
            {
                StateChangedCount++;
            }
        }
    }

    private sealed class LateDimensionPlayer : IVideoPlayer
    {
        public bool WantsTick => true;
        public bool HasNewFrame => false;
        public VideoPlaybackState State => VideoPlaybackState.Playing;
        public double PositionSeconds => 0.0;
        public double DurationSeconds => 10.0;
        public uint VideoWidth { get; private set; }
        public uint VideoHeight { get; private set; }
        public int LastErrorCode => 0;
        public INativeHostSurface? DrmUnderlaySurface => null;

        public void SetDimensions(uint w, uint h)
        {
            VideoWidth = w;
            VideoHeight = h;
        }

        public void AttachInvalidationHost(IVideoInvalidationHost? host) { }
        public void ApplyProps(in VideoProps props) { }
        public void Seek(double positionSeconds) { }
        public bool Tick(float deltaTimeSeconds) => false;
        public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle) => false;
        public void NotifySurfacePurged() { }
        public void Dispose() { }
    }
}
