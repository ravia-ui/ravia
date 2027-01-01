using Ravia.Three.Tests.Rendering;
using Ravia.Video;
using Xunit;

namespace Ravia.Three.Video.Tests.Rendering;

public sealed class DynamicRenderTests
{
    [Fact]
    public void ManualVideoAdvancesOncePerRenderWithoutSchedulingTicks()
    {
        using var rig = new ThreeTestRig(32, 32, frameLoop: FrameLoop.Never);
        var video = new VideoTexture(RaviaVideo.CreateSyntheticFactory(), "synthetic://nv12");
        var scene = new Scene { Background = video };
        var camera = new PerspectiveCamera();
        rig.Renderer.Render(scene, camera);
        rig.Frame();
        rig.Renderer.Render(scene, camera);
        video.Play();
        long prior = video.FrameVersion;
        rig.Renderer.ManualVideoDelta = .2f;
        rig.Renderer.Render(scene, camera);
        Assert.Equal(prior + 1, video.FrameVersion);
        double position = video.Player.PositionSeconds;
        Assert.True(rig.Renderer.RenderLast());
        Assert.Equal(position, video.Player.PositionSeconds);
        Assert.Equal(prior + 1, video.FrameVersion);
        Assert.False(rig.Viewport.WantsAnimationTick);
        video.Dispose();
    }

    [Fact]
    public void Video_PublishesOnlyNewFramesAndSleepsWhenPaused()
    {
        var video = new VideoTexture(RaviaVideo.CreateSyntheticFactory(), "synthetic://nv12");
        try
        {
            using var rig = new ThreeTestRig(32, 32);
            var material = new MeshBasicMaterial { Map = video };
            (Scene scene, Camera camera, _) = TextureSceneHelper.Plane(material);
            rig.RenderWarm(scene, camera);
            Assert.Equal(1L, video.FrameVersion);
            Assert.Equal(0L, video.ZeroCopyImportCount);
            Assert.Equal(0, rig.Renderer.Info.Render.Errors);
            Assert.Equal(320 * 180 * 4L, rig.Renderer.Info.Memory.TextureBytes);
            Assert.NotEqual(rig.Harness.Pixel(4, 10), rig.Harness.Pixel(28, 10));
            rig.Renderer.SetAnimationLoop(null);
            Assert.False(rig.Viewport.WantsAnimationTick);
            rig.Frame();
            Assert.Equal(1L, video.FrameVersion);
            video.Play();
            Assert.True(rig.Viewport.WantsAnimationTick);
            rig.Viewport.Tick(.2f);
            rig.Frame();
            Assert.True(video.FrameVersion > 1);
            video.Pause();
            Assert.False(rig.Viewport.WantsAnimationTick);
            long last = video.FrameVersion;
            rig.Frame();
            Assert.Equal(last, video.FrameVersion);
            video.Seek(3);
            rig.Frame();
            Assert.True(video.FrameVersion > last);
            rig.Renderer.PurgeTextures();
            rig.Frame();
            Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
            Assert.True(video.Player.PositionSeconds >= 3);
            material.Map = null;
            rig.Frame();
            Assert.False(rig.Viewport.WantsAnimationTick);
        }
        finally
        {
            video.Dispose();
        }
    }

    [Fact]
    public void PausedFileRetainsGpuImageAndReopensOnlyOnDemand()
    {
        var video = new VideoTexture(RaviaVideo.CreateSyntheticFactory(), "synthetic://nv12", releasePausedFile: true);
        try
        {
            using var rig = new ThreeTestRig(32, 32);
            var material = new MeshBasicMaterial { Map = video };
            (Scene scene, Camera camera, _) = TextureSceneHelper.Plane(material);
            video.Play();
            rig.RenderWarm(scene, camera);
            rig.Renderer.SetAnimationLoop(null);
            video.Pause();
            Assert.True(video.FileClosed);
            Assert.Equal(VideoPlaybackState.Paused, video.State);
            long frames = video.FrameVersion;
            video.Muted = video.Loop = true;
            rig.Frame();
            Assert.True(video.FileClosed);
            Assert.False(rig.Viewport.WantsAnimationTick);
            Assert.Equal(frames, video.FrameVersion);
            Assert.NotEqual(rig.Harness.Pixel(4, 10), rig.Harness.Pixel(28, 10));

            video.Seek(3);
            Assert.False(video.FileClosed);
            rig.Frame();
            Assert.True(video.FileClosed);
            Assert.Equal(++frames, video.FrameVersion);
            // Simulate losing the decoder clock along with the closed file.
            video.Player.Seek(0);
            rig.Renderer.PurgeTextures();
            rig.Frame();
            Assert.True(video.FileClosed);
            Assert.Equal(++frames, video.FrameVersion);
            Assert.Equal(3, video.Player.PositionSeconds);
            material.Map = null;
            rig.Frame();
            video.Seek(5);
            Assert.True(video.FileClosed);
            material.Map = video;
            rig.Frame();
            Assert.True(video.FileClosed);
            Assert.Equal(5, video.Player.PositionSeconds);
            video.Play();
            Assert.False(video.FileClosed);
            Assert.True(rig.Viewport.WantsAnimationTick);
            rig.Viewport.Tick(.2f);
            rig.Frame();
            Assert.True(video.Player.PositionSeconds > 5);
            double saved = video.Player.PositionSeconds;
            material.Map = null;
            rig.Frame();
            Assert.True(video.FileClosed);
            Assert.False(rig.Viewport.WantsAnimationTick);
            video.Player.Seek(0);
            material.Map = video;
            rig.Frame();
            Assert.False(video.FileClosed);
            Assert.Equal(saved, video.Player.PositionSeconds);
            Assert.True(rig.Viewport.WantsAnimationTick);
            video.Pause();
            Assert.True(video.FileClosed);
            Assert.Equal(0, rig.Renderer.Info.Render.Errors);
        }
        finally
        {
            video.Dispose();
        }
    }

    [Fact]
    public void SeekDuringCanvasDrawCannotCloseTheFileOnAnOlderFrame()
    {
        var video = new VideoTexture(RaviaVideo.CreateSyntheticFactory(), "synthetic://nv12", releasePausedFile: true);
        var canvas = new CanvasTexture(16, 16, (ref CanvasDrawContext _) => video.Seek(5));
        try
        {
            using var rig = new ThreeTestRig(32, 32);
            var material = new MeshBasicMaterial { Map = video };
            (Scene scene, Camera camera, _) = TextureSceneHelper.Plane(material);
            video.Play();
            rig.RenderWarm(scene, camera);
            video.Pause();
            video.Seek(2);
            scene.Background = video;
            material.Map = canvas;
            long frames = video.FrameVersion;
            rig.Frame();
            Assert.Equal(frames + 1, video.FrameVersion);
            Assert.False(video.FileClosed);
            rig.Frame();
            Assert.Equal(frames + 2, video.FrameVersion);
            Assert.True(video.FileClosed);
            Assert.Equal(5, video.Player.PositionSeconds);
        }
        finally
        {
            video.Dispose();
            canvas.Dispose();
        }
    }

    [Fact]
    public void DirtyCanvasAndSyntheticVideoAllocateNothingWhenWarm()
    {
        var canvas = new CanvasTexture(16, 16, static (ref CanvasDrawContext c) =>
            c.FillRect(0, 0, 16, 16, ColorToken.FromRgba(255, 0, 0)));
        var video = new VideoTexture(RaviaVideo.CreateSyntheticFactory(), "synthetic://nv12") { Loop = true };
        try
        {
            using var rig = new ThreeTestRig(32, 32);
            (Scene scene, Camera camera, _) = TextureSceneHelper.Plane(new MeshBasicMaterial { Map = video, AlphaMap = canvas });
            rig.RenderWarm(scene, camera);
            video.Play();
            for (int i = 0; i < 10; ++i)
            {
                canvas.NeedsUpdate = true;
                rig.Renderer.TickVideo(.1f);
                rig.Renderer.Render(scene, camera);
            }
            long start = video.FrameVersion;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 120; ++i)
            {
                canvas.NeedsUpdate = true;
                rig.Renderer.TickVideo(.1f);
                rig.Renderer.Render(scene, camera);
            }
            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, delta);
            Assert.True(video.FrameVersion > start);
            Assert.Equal(2, rig.Renderer.Info.Memory.Textures);
        }
        finally
        {
            video.Dispose();
        }
    }

    [Fact]
    public void FailedFirstVideoAttachmentDoesNotKeepThePlayerOrScratch()
    {
        using var rig = new ThreeTestRig();
        rig.RenderWarm(new Scene(), new PerspectiveCamera());
        var video = new VideoTexture(RaviaVideo.CreateSyntheticFactory(), "synthetic://nv12");
        video.Play();
        var bad = new CanvasTexture(16, 16, (ref CanvasDrawContext _) => throw new InvalidOperationException("abort"));
        var scene = new Scene { Background = video };
        scene.Add(new Mesh(new BoxGeometry(), new MeshBasicMaterial { Map = bad }));
        Assert.Throws<InvalidOperationException>(() => rig.Renderer.Render(scene, new PerspectiveCamera()));
        Assert.False(rig.Renderer.WantsVideoTick);
        Assert.Equal(0, rig.Renderer.Tracker.WorkBytes);
        rig.Renderer.PurgeTextures();
        Assert.Equal(0, rig.Renderer.Info.Memory.TextureWorkBytes);
        bad.Dispose();
        video.Dispose();
    }

    [Fact]
    public void EndOfStreamAndStaleWakeAfterRemovalDoNotScheduleVideo()
    {
        using var rig = new ThreeTestRig();
        var video = new VideoTexture(RaviaVideo.CreateSyntheticFactory(), "synthetic://nv12");
        var scene = new Scene { Background = video };
        rig.RenderWarm(scene, new PerspectiveCamera());
        rig.Renderer.SetAnimationLoop(null);
        video.Play();
        video.Seek(video.Player.DurationSeconds - .01);
        rig.Viewport.Tick(.1f);
        rig.Frame();
        Assert.Equal(VideoPlaybackState.Ended, video.State);
        Assert.False(rig.Viewport.WantsAnimationTick);
        scene.Background = null;
        rig.Frame();
        _ = rig.Harness.Controller.StepIfDirty();
        _ = rig.Harness.Controller.StepIfDirty();
        long submitted = rig.Renderer.SubmitCount;
        long prior = video.FrameVersion;
        ((IVideoInvalidationHost)video).RequestVideoRedraw();
        _ = rig.Harness.Controller.StepIfDirty();
        Assert.Equal(submitted, rig.Renderer.SubmitCount);
        Assert.False(rig.Viewport.WantsAnimationTick);
        Assert.Equal(prior, video.FrameVersion);
        video.Dispose();
    }

    [Fact]
    public void VideoExclusiveUntilRemoved()
    {
        var video = new VideoTexture(RaviaVideo.CreateSyntheticFactory(), "synthetic://nv12");
        try
        {
            using var first = new ThreeTestRig(32, 32);
            using var second = new ThreeTestRig(32, 32);
            var material = new MeshBasicMaterial { Map = video };
            (Scene scene, Camera camera, _) = TextureSceneHelper.Plane(material);
            first.RenderWarm(scene, camera);
            second.RenderWarm(scene, camera);
            Assert.Equal(1, second.Renderer.Info.Render.Errors);
            Assert.Equal(0, second.Renderer.Info.Memory.Textures);
            material.Map = null;
            first.Frame();
            material.Map = video;
            video.Seek(2);
            second.Frame();
            Assert.Equal(1, second.Renderer.Info.Memory.Textures);
            Assert.Equal(0, second.Renderer.Info.Render.Errors);
            Assert.Equal(2, video.Player.PositionSeconds);
            video.GenerateMipmaps = true;
            second.Frame();
            Assert.Equal(1, second.Renderer.Info.Render.Errors);
        }
        finally
        {
            video.Dispose();
        }
    }
}
