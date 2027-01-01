using Ravia.Video;
using Xunit;

namespace Ravia.Three.Video.Tests.Textures;

public sealed class DynamicTextureTests
{
    [Fact]
    public void VideoPlayerControlsAndBackendLifetime()
    {
        var factory = RaviaVideo.CreateSyntheticFactory();
        Assert.Throws<ArgumentNullException>(() => new VideoTexture(null!, "x"));
        Assert.Throws<ArgumentException>(() => new VideoTexture(factory, " "));
        var video = new VideoTexture(factory, "synthetic://nv12") { Loop = true, Muted = true };
        try
        {
            Assert.False(video.WantsTick);
            Assert.False(video.GenerateMipmaps);
            Assert.Equal(ColorSpace.SRGB, video.ColorSpace);
            Assert.Equal(ThreeConstants.LinearFilter, video.MinFilter);
            video.Play();
            Assert.True(video.WantsTick);
            Assert.True(video.Tick(.2f));
            Assert.True(video.Player.PositionSeconds > 0);
            video.Pause();
            Assert.False(video.WantsTick);
            Assert.False(video.Tick(.2f));
            Assert.Throws<ArgumentOutOfRangeException>(() => video.Seek(double.NaN));
            video.Seek(3);
            Assert.Equal(3, video.Player.PositionSeconds);
            var clone = video.Clone();
            Assert.True(clone.Loop);
            Assert.True(clone.Muted);
            Assert.NotSame(video.Player, clone.Player);
            Assert.Equal(0, clone.Player.PositionSeconds);
            clone.Dispose();

            var backend = video.Backend;
            var stale = new VideoHandle(1, 1);
            Assert.False(backend.TryImportAndroidHardwareBuffer(stale, 0));
            Assert.False(backend.TryImportApplePixelBuffer(stale, 0, default));
            Assert.False(backend.TrySubmitVideoYuvPlanes(stale, default, [], [], 0, 0));
            Assert.False(backend.CreateVideo().IsValid);
        }
        finally
        {
            video.Dispose();
        }
        video.Dispose();
        Assert.Throws<ObjectDisposedException>(video.Play);
        Assert.Throws<ObjectDisposedException>(video.Pause);
        Assert.Throws<ObjectDisposedException>(() => video.Seek(1));
    }
}
