using Ravia.Host.Android;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Rules that keep decoder frames without CPU-readable planes away from <c>Image.GetPlanes()</c>, which aborts the process
/// for them, and the plane layout of the frames converted on the GPU instead. Linked from <c>Ravia.Video.Android</c>.
/// </summary>
public sealed class AndroidVideoFrameRulesTests
{
    [Theory]
    [InlineData(0x23u, true)] // YUV_420_888
    [InlineData(0x3231_5659u, true)] // YV12
    [InlineData(0x11u, true)] // NV21
    [InlineData(0x7FA3_0C06u, false)] // Qualcomm compressed NV12 (UBWC), the format behind the SM-S936B crash
    [InlineData(0x7FA3_0C04u, false)] // Qualcomm linear NV12
    [InlineData(0x22u, false)] // PRIVATE
    [InlineData(0x1u, false)] // RGBA_8888
    [InlineData(0u, false)]
    public void OnlyPublicYuvFormats_AreTrustedWithoutAProbe(uint format, bool trusted) =>
        Assert.Equal(trusted, AndroidVideoFrameRules.IsPublicYuvFormat(format));

    [Theory]
    [InlineData(true, 0x23u, 0x3ul, VideoFramePath.Planes)]
    [InlineData(true, 0x7FA3_0C06u, 0x103ul, VideoFramePath.Convert)]
    [InlineData(true, 0x7FA3_0C06u, 0x3ul, VideoFramePath.Unusable)] // importing it for GPU sampling would be undefined
    [InlineData(false, 0u, 0ul, VideoFramePath.Unusable)] // the lookup failed
    [InlineData(false, 0x23u, 0x103ul, VideoFramePath.Unusable)]
    internal void Path_ReachesGetPlanes_OnlyForAnInspectedPublicFormat(bool inspected, uint format, ulong usage, VideoFramePath path) =>
        Assert.Equal(path, AndroidVideoFrameRules.PathOf(inspected, format, usage));

    [Theory]
    [InlineData(320, 180, 80, 270, 90)]
    [InlineData(1920, 1080, 480, 1620, 540)]
    [InlineData(322, 182, 81, 273, 91)] // width not divisible by four: rows are padded
    [InlineData(5, 3, 2, 5, 2)] // odd size: the last chroma pair covers one column and one row
    [InlineData(1, 1, 1, 2, 1)]
    public void Layout_HoldsEveryLumaAndChromaByte(int width, int height, int textureWidth, int textureHeight, int uvRows)
    {
        Assert.True(PackedNv12Layout.TryCreate(width, height, 16384, out PackedNv12Layout layout));

        Assert.Equal(new PackedNv12Layout(textureWidth, textureHeight, uvRows), layout);
        Assert.Equal(textureWidth * 4, layout.Stride);
        Assert.True(layout.Stride >= width);
        Assert.True(layout.Stride >= (width + 1) / 2 * 2);
        Assert.Equal(layout.Stride * height, layout.LumaBytes);
        Assert.Equal(layout.Stride * ((height + 1) / 2), layout.ChromaBytes);
        Assert.Equal(textureWidth * textureHeight * 4, layout.LumaBytes + layout.ChromaBytes);
    }

    [Theory]
    [InlineData(0, 180)]
    [InlineData(320, 0)]
    [InlineData(-1, 180)]
    [InlineData(4097, 16)]
    [InlineData(16, 4097)]
    [InlineData(16, 2732)] // 2,732 luma + 1,366 chroma rows do not fit
    [InlineData(int.MaxValue, int.MaxValue)]
    public void Layout_RejectsEmptyAndOversizedFrames(int width, int height)
    {
        Assert.False(PackedNv12Layout.TryCreate(width, height, 4096, out PackedNv12Layout layout));
        Assert.Equal(default, layout);
    }

    [Fact]
    public void Layout_AcceptsTheLargestFrameThatFits() =>
        Assert.True(PackedNv12Layout.TryCreate(4096, 2730, 4096, out _));

    [Fact]
    public void Layout_AllocatesNothing()
    {
        _ = PackedNv12Layout.TryCreate(1920, 1080, 16384, out _);
        long before = GC.GetAllocatedBytesForCurrentThread();
        long bytes = 0;
        for (int i = 0; i < 100; i++)
        {
            _ = PackedNv12Layout.TryCreate(1920, 1080 + i, 16384, out PackedNv12Layout layout);
            bytes += layout.LumaBytes + layout.ChromaBytes;
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(bytes > 0);
    }

    [Fact]
    public void Player_SendsOnlyPublicFormatsToGetPlanes()
    {
        string player = ReadPlayer();
        const string guard = """
                        if (TrySubmitUnreadableFrame(backend, handle, image, width, height, out bool submitted))
                        {
                            return submitted;
                        }

                        planes = image.GetPlanes();
            """;
        const string route = """
                        if (path == VideoFramePath.Planes)
                        {
                            return false;
                        }
            """;

        Assert.Contains(guard, player, StringComparison.Ordinal);
        Assert.Contains("PathOf(inspected, frame.Format, frame.Usage)", player, StringComparison.Ordinal);
        Assert.Contains(route, player, StringComparison.Ordinal);
        Assert.Equal(player.IndexOf("GetPlanes();", StringComparison.Ordinal), player.LastIndexOf("GetPlanes();", StringComparison.Ordinal));
    }

    [Fact]
    public void FailedPlayer_IsNotRestartedByAPlaybackRate()
    {
        string player = ReadPlayer();
        string rate = player[player.IndexOf("private void ApplyPlaybackRate()", StringComparison.Ordinal)..];

        Assert.InRange(rate.IndexOf("_conversionFailed", StringComparison.Ordinal), 0, rate.IndexOf("_mediaPlayer.PlaybackParams", StringComparison.Ordinal));
    }

    private static string ReadPlayer() =>
        File.ReadAllText(Path.Combine(LaneDW3aTestSupport.LocateRepoRoot(), "src", "Ravia.Video.Android", "AndroidMediaVideoPlayer.cs"))
            .ReplaceLineEndings("\n");
}
