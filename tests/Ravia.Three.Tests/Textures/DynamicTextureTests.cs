using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Three.Interop;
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
}
