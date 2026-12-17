using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Three.Interop;
using Ravia.Video;
using Xunit;

namespace Ravia.Three.Tests.Textures;

public sealed class DynamicTextureTests
{
    [Fact]
    public void DynamicWireLayout()
    {
        Assert.Equal(32, Unsafe.SizeOf<DynamicRequest>());
        Assert.Equal(32, Unsafe.SizeOf<VideoFrameMeta>());
        Assert.Equal(280, Unsafe.SizeOf<FramePacket>());
        Assert.Equal(1024, Unsafe.SizeOf<ThemePalette>());
        string[] fields = [nameof(DynamicRequest.Slot), nameof(DynamicRequest.Serial), nameof(DynamicRequest.Epoch),
            nameof(DynamicRequest.Flags), nameof(DynamicRequest.Width), nameof(DynamicRequest.Height),
            nameof(DynamicRequest.Ordinal), nameof(DynamicRequest.StatusBits)];
        for (int i = 0; i < fields.Length; i++) Assert.Equal(i * 4, Marshal.OffsetOf<DynamicRequest>(fields[i]).ToInt32());
    }

    [Fact]
    public void CanvasStartsDirtyAndClonesIndependently()
    {
        static void Draw(ref CanvasDrawContext c) => c.FillRect(0, 0, 32, 16, ColorToken.FromRgba(255, 0, 0));
        Assert.Throws<ArgumentNullException>(() => new CanvasTexture(32, 16, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CanvasTexture(-1, 16, Draw));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CanvasTexture(32, 4097, Draw));
        var canvas = new CanvasTexture(32, 16, Draw);
        Assert.Equal(1, canvas.Version);
        canvas.SetSize(32, 16);
        Assert.Equal(1, canvas.Version);
        canvas.SetPalette(ThemePalettes.Light);
        CanvasTexture copy = canvas.Clone();
        Assert.NotSame(copy.Source, canvas.Source);
        Assert.Same(canvas.Draw, copy.Draw);
        Assert.Equal(ThemePalettes.Light.GetColor(ThemeColorId.AppBackground), copy.Palette.GetColor(ThemeColorId.AppBackground));
        copy.SetSize(64, 32);
        Assert.Equal((32, 16), (canvas.Width, canvas.Height));
        Assert.Equal((64, 32), (copy.Width, copy.Height));
        using var arena = new CanvasTextureBridge();
        Assert.True(arena.Record(canvas, out FramePacket packet, out bool path));
        Assert.False(path);
        Assert.Equal(1u, packet.NodeCount);
        Assert.Equal(1u, packet.CanvasCommandCount);
        canvas.Dispose();
        Assert.Throws<ObjectDisposedException>(() => canvas.SetSize(32, 16));
    }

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
