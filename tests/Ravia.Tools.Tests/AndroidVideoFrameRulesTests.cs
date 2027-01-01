using Ravia.Tests;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Rules that keep decoder frames without CPU-readable planes away from <c>Image.GetPlanes()</c>, which aborts the process
/// for them, and the plane layout of the frames converted on the GPU instead. Linked from <c>Ravia.Video.Android</c>.
/// </summary>
public sealed class AndroidVideoFrameRulesTests
{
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
