using Ravia.Gpu;
using Ravia.Host;
using Ravia.Video;
using Xunit;
using static Ravia.Tests.VideoAndNativeHostTestsSupport;

namespace Ravia.Rendering.Tests;

public sealed partial class VideoAndNativeHostTests
{
    /// <summary>Plays until <see cref="FailNextFrame"/>, then stops for good while its frame is being submitted.</summary>
    private sealed class FailsWhileSubmittingPlayer : IVideoPlayer
    {
        internal bool FailNextFrame;

        public bool WantsTick => State == VideoPlaybackState.Playing;
        public bool HasNewFrame => FailNextFrame && State == VideoPlaybackState.Playing;
        public VideoPlaybackState State { get; private set; } = VideoPlaybackState.Playing;
        public double PositionSeconds => 1;
        public double DurationSeconds => 10;
        public uint VideoWidth => 32;
        public uint VideoHeight => 32;
        public int LastErrorCode { get; private set; }
        public INativeHostSurface? DrmUnderlaySurface => null;
        public void AttachInvalidationHost(IVideoInvalidationHost? host) { }
        public void ApplyProps(in VideoProps props) { }
        public void Seek(double positionSeconds) { }
        public bool Tick(float deltaTimeSeconds) => false;
        public void NotifySurfacePurged() { }
        public void Dispose() { }

        public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle)
        {
            if (FailNextFrame)
            {
                State = VideoPlaybackState.Error;
                LastErrorCode = -2;
            }

            return false;
        }
    }

    [Fact]
    public void ErrorDuringACachedSubmission_IsReportedOnce_WithoutAnotherRender()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var gpu = new RaviaHeadlessRenderer(64, 64);
        var player = new FailsWhileSubmittingPlayer();
        using var videos = new VideoManager(gpu, new SinglePlayerFactory(player));
        var controller = new VideoController();
        var root = new SingleVideoComponent { Source = "fails://later", Playing = true, Controller = controller };
        var scene = new ComponentScene<SingleVideoComponent>(root);
        scene.AttachVideoManager(videos);
        var loop = new FrameLoopController(scene, arena, new RaviaApp.HeadlessFrameRenderer(ctx, gpu), ViewportMetrics.FromLogical(64, 64, 1f));
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.Equal(0, root.ErrorCount);

        player.FailNextFrame = true;
        videos.RequestVideoRedraw();
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);

        Assert.Equal(1, root.ErrorCount);
        Assert.Equal(-2, root.LastErrorCode);
        Assert.Equal(VideoPlaybackState.Error, controller.State);

        videos.RequestVideoRedraw();
        _ = loop.StepIfDirty();
        _ = loop.TickAnimations(1f / 60f);
        Assert.Equal(1, root.ErrorCount);
        scene.AttachVideoManager(null);
    }
}
