using Xunit;

namespace Ravia.Three.Tests.Rendering;

public sealed class DynamicRenderTests
{
    [Fact]
    public void CanvasCallbackCannotFreeOrReenterTheActiveRenderer()
    {
        using var rig = new ThreeTestRig(32, 32);
        var scene = new Scene();
        var camera = new PerspectiveCamera();
        int calls = 0;
        var canvas = new CanvasTexture(32, 32, (ref CanvasDrawContext c) =>
        {
            Assert.Throws<InvalidOperationException>(rig.Renderer.PurgeTextures);
            Assert.Throws<InvalidOperationException>(rig.Renderer.Dispose);
            Assert.Throws<InvalidOperationException>(() => rig.Renderer.Render(scene, camera));
            c.FillRect(0, 0, 32, 32, ColorToken.FromRgba(255, 0, 0));
            calls++;
        });
        scene.Background = canvas;
        rig.RenderWarm(scene, camera);
        Assert.Equal(1, calls);
        rig.Renderer.PurgeTextures();
        rig.Frame();
        Assert.Equal(2, calls);
        canvas.Dispose();
    }

    [Fact]
    public void Canvas_PublishesDirtyOnly_RecoversAndRetires()
    {
        int draws = 0;
        var canvas = new CanvasTexture(32, 32, (ref CanvasDrawContext c) =>
        {
            draws++;
            c.FillRect(0, 0, 32, 32, ColorToken.FromRgba(255, 0, 0));
            c.FillRect(0, 0, 32, 16, ColorToken.FromRgba(0, 0, 255));
        });
        using var rig = new ThreeTestRig(32, 32);
        var material = new MeshBasicMaterial { Map = canvas };
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(material);
        rig.RenderWarm(scene, camera);
        Assert.Equal(1, draws);
        Assert.Equal(0, rig.Renderer.Info.Render.Errors);
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
        Assert.Equal(TextureBudget.BytesOf(32, 32, 4, true), rig.Renderer.Info.Memory.TextureBytes);
        Assert.Equal((16L << 20) + 32 * 32 * 8, rig.Renderer.Tracker.WorkBytes);
        byte[] top = rig.Harness.Pixel(10, 5);
        byte[] bottom = rig.Harness.Pixel(10, 26);
        Assert.True(top[2] > 200 && bottom[0] > 200);
        rig.Frame();
        Assert.Equal(1, draws);
        canvas.FlipY = false;
        canvas.NeedsUpdate = true;
        rig.Frame();
        Assert.Equal(2, draws);
        Assert.Equal(bottom, rig.Harness.Pixel(10, 5));
        canvas.SetSize(16, 16);
        rig.Frame();
        Assert.Equal(3, draws);
        Assert.Equal(TextureBudget.BytesOf(16, 16, 4, true), rig.Renderer.Info.Memory.TextureBytes);
        Assert.True(rig.Renderer.Info.Memory.TextureWorkBytes > 0);
        rig.Renderer.PurgeTextures();
        Assert.Equal(0, rig.Renderer.Info.Memory.TextureWorkBytes);
        Assert.Equal(0, rig.Renderer.Tracker.WorkBytes);
        rig.Frame();
        Assert.Equal(4, draws);
        canvas.Dispose();
        material.Map = null;
        rig.Frame();
        Assert.Equal(0, rig.Renderer.Info.Memory.TextureBytes);
        Assert.Equal(0, rig.Renderer.Tracker.WorkBytes);
    }

    [Fact]
    public void Canvas_PathBudgetIsHardAndLastGoodFrameSurvives()
    {
        var large = new CanvasPath();
        large.AddRect(0, 0, 2048, 2048);
        var small = new CanvasPath();
        small.AddCircle(1024, 1024, 20);
        int mode = 0;
        var canvas = new CanvasTexture(2048, 2048, (ref CanvasDrawContext c) =>
        {
            c.FillPath(mode == 2 ? small : large, ColorToken.FromRgba(255, 0, 0));
            if (mode != 0) c.FillPath(mode == 2 ? small : large, ColorToken.FromRgba(0, 0, 255));
        })
        { GenerateMipmaps = false };
        using var rig = new ThreeTestRig(32, 32);
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = canvas });
        rig.RenderWarm(scene, camera);
        Assert.Equal(64L << 20, rig.Renderer.Tracker.WorkBytes);
        Assert.Equal(16L << 20, rig.Renderer.Tracker.TextureBytes);
        Assert.True(rig.Centre[0] > 200);
        mode = 1;
        canvas.NeedsUpdate = true;
        rig.Frame();
        Assert.Equal(1, rig.Renderer.Info.Render.Errors);
        Assert.True(rig.Renderer.Info.Memory.TexturesOverBudget);
        Assert.True(rig.Centre[0] > 200);
        mode = 2;
        canvas.NeedsUpdate = true;
        rig.Frame();
        Assert.Equal(0, rig.Renderer.Info.Render.Errors);
        mode = 1;
        canvas.NeedsUpdate = true;
        rig.Frame();
        Assert.Equal(1, rig.Renderer.Info.Render.Errors);
    }

    private sealed class DelayedFile : IVideoPlayerFactory, IVideoPlayer
    {
        public IVideoPlayer CreatePlayer(string? source, bool drmProtected) => this;
        public VideoPlaybackState State { get; set; }
        public bool WantsTick => State == VideoPlaybackState.Playing;
        public bool HasNewFrame => false;
        public double PositionSeconds { get; private set; }
        public double DurationSeconds => 10;
        public uint VideoWidth => 16;
        public uint VideoHeight => 16;
        public int LastErrorCode => 0;
        public INativeHostSurface? DrmUnderlaySurface => null;
        internal int Seeks;
        public void AttachInvalidationHost(IVideoInvalidationHost? host) { }
        public void ApplyProps(in VideoProps props)
        {
            if (props.Source is null)
            {
                PositionSeconds = 0;
                State = VideoPlaybackState.Idle;
            }
            else if (State == VideoPlaybackState.Idle) State = VideoPlaybackState.Loading;
            else if (State != VideoPlaybackState.Loading) State = props.Playing ? VideoPlaybackState.Playing : VideoPlaybackState.Paused;
        }
        public void Seek(double positionSeconds)
        {
            Assert.NotEqual(VideoPlaybackState.Loading, State);
            Seeks++;
            PositionSeconds = positionSeconds;
        }
        public bool Tick(float deltaTimeSeconds) => throw new InvalidOperationException();
        public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle) => false;
        public void NotifySurfacePurged() { }
        public void Dispose() { }
    }

    [Fact]
    public void FileOpeningDefersPlaybackAndCoalescesSeeksWithoutTickingDecoder()
    {
        var player = new DelayedFile();
        var video = new VideoTexture(player, "file.mp4", releasePausedFile: true);
        try
        {
            video.Play();
            video.Seek(2);
            video.Seek(4);
            for (int i = 0; i < 119; i++)
            {
                Assert.True(video.WantsTick);
                Assert.False(video.Tick(.01f));
            }
            Assert.True(video.Tick(.01f));
            Assert.False(video.WantsTick);
            Assert.Equal(VideoPlaybackState.Error, video.State);
            Assert.Equal(VideoPlaybackState.Idle, player.State);
            Assert.Equal(0, player.Seeks);
            using var timeoutRig = new ThreeTestRig(32, 32);
            (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = video });
            timeoutRig.RenderWarm(scene, camera);
            Assert.Equal(0, timeoutRig.Renderer.Tracker.WorkBytes);
            Assert.True(video.FileClosed);
            video.Play();
            Assert.Equal(VideoPlaybackState.Loading, player.State);
            player.State = VideoPlaybackState.Paused;
            Assert.False(video.WaitForFile());
            Assert.Equal(1, player.Seeks);
            Assert.Equal(4, player.PositionSeconds);
            Assert.Equal(VideoPlaybackState.Playing, player.State);
            video.Pause();
            Assert.False(video.FileClosed);
            video.OnFramePublished(video.SeekVersion);
            Assert.True(video.FileClosed);
            Assert.Equal(0, player.PositionSeconds);
            video.Play();
            video.Pause();
            Assert.True(video.WantsTick);
            player.State = VideoPlaybackState.Paused;
            Assert.True(video.Tick(.01f));
            Assert.Equal(2, player.Seeks);
            Assert.Equal(4, player.PositionSeconds);
            Assert.Equal(VideoPlaybackState.Paused, player.State);
            video.Seek(5);
            Assert.Equal(VideoPlaybackState.Loading, player.State);
            video.Suspend();
            Assert.True(video.FileClosed);
            Assert.False(video.WantsTick);
            Assert.True(video.Attach(timeoutRig.Renderer));
            player.State = VideoPlaybackState.Paused;
            Assert.True(video.Tick(.01f));
            Assert.Equal(5, player.PositionSeconds);
            // The decoder accepted the seek but never supplies a frame.
            for (int i = 0; i < 119; i++)
            {
                ((IVideoInvalidationHost)video).RequestVideoRedraw();
                Assert.True(video.Attach(timeoutRig.Renderer));
                Assert.False(video.Tick(.01f));
            }
            Assert.True(video.Tick(.01f));
            Assert.Equal(VideoPlaybackState.Error, video.State);
            Assert.True(video.FileClosed);
            video.Play();
            player.State = VideoPlaybackState.Paused;
            Assert.True(video.Tick(.01f));
            Assert.Equal(5, player.PositionSeconds);
            video.Pause();
            video.OnFramePublished(video.SeekVersion);
            Assert.True(video.FileClosed);
            Assert.False(video.WantsTick);
        }
        finally
        {
            video.Dispose();
        }
    }

    [Fact]
    public void CompetingCanvasRecoversWhenPrivatePathReservationRetires()
    {
        long saved = WebGPURenderer.MaxTextureBytes;
        try
        {
            using var first = new ThreeTestRig(32, 32);
            using var second = new ThreeTestRig(32, 32);
            var path = new CanvasPath();
            path.AddCircle(16, 16, 13);
            var canvas = new CanvasTexture(32, 32, (ref CanvasDrawContext c) => c.FillPath(path, ColorToken.FromRgba(255, 0, 0)))
            {
                GenerateMipmaps = false
            };
            long work = (32L << 20) + 32 * 32 * 8;
            long bytes = 32 * 32 * 4;
            WebGPURenderer.MaxTextureBytes = TextureBudget.WorkBytes + TextureBudget.UsedBytes + work + bytes;
            (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = canvas });
            first.RenderWarm(scene, camera);
            Assert.Equal(work, first.Renderer.Tracker.WorkBytes);
            second.RenderWarm(scene, camera);
            Assert.True(second.Renderer.Info.Memory.TexturesOverBudget);
            Assert.Equal(0, second.Renderer.Tracker.WorkBytes);
            Assert.Equal(0, second.Renderer.Tracker.TextureBytes);
            second.Frame();
            Assert.Equal(0, second.Renderer.Info.Render.Errors);
            first.Renderer.PurgeTextures();
            second.Frame();
            Assert.False(second.Renderer.Info.Memory.TexturesOverBudget);
            Assert.Equal(work, second.Renderer.Tracker.WorkBytes);
            Assert.True(second.Centre[0] > 200);
        }
        finally
        {
            WebGPURenderer.MaxTextureBytes = saved;
        }
    }

    [Fact]
    public void UnattachedCanvasDefersAndResumesFromCallbackFailure()
    {
        int draws = 0;
        var canvas = new CanvasTexture(32, 32, (ref CanvasDrawContext c) =>
        {
            draws++;
            if (draws == 2) throw new InvalidOperationException("expected test failure");
            c.FillRect(0, 0, 32, 32, ColorToken.FromRgba(0, 255, 0));
        });
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = canvas });
        using var rig = new ThreeTestRig(32, 32);
        rig.Renderer.Render(scene, camera);
        Assert.Equal(0, draws);
        rig.RenderWarm(scene, camera);
        Assert.Equal(1, draws);
        canvas.NeedsUpdate = true;
        Assert.Throws<InvalidOperationException>(() => rig.Renderer.Render(scene, camera));
        rig.Frame();
        Assert.Equal(3, draws);
        Assert.True(rig.Centre[1] > 200);
    }

    [Fact]
    public void TranslucentCanvasGradientPreservesOpacityAndStraightColors()
    {
        using var rig = new ThreeTestRig(32, 32);
        var canvas = new CanvasTexture(32, 32, static (ref CanvasDrawContext context) =>
        {
            GradientSpec gradient = GradientSpec.Linear(90f, ColorToken.FromRgba(255, 0, 0, 128), ColorToken.FromRgba(0, 0, 255, 128));
            context.FillRectGradient(0, 0, 32, 32, in gradient);
        });
        var material = new MeshBasicMaterial { Map = canvas, Transparent = true };
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(material);
        scene.Background = new Color(0);
        rig.RenderWarm(scene, camera);
        byte[] left = rig.Harness.Pixel(2, 16);
        byte[] right = rig.Harness.Pixel(29, 16);
        Assert.True(left[0] > left[2] && right[0] < right[2]);
        Assert.InRange(left[0], (byte)150, (byte)202);
        Assert.InRange(right[2], (byte)150, (byte)202);
        canvas.Dispose();
    }
}
