using Ravia.Tests;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>Lane D Wave 3a — Must-Fail #8 (audio rows): Swift ABI parity, Now Playing layout, package boundaries and 0 B hot paths.</summary>
public sealed partial class LaneDW3aBoundaryAbiAndZeroGcTests
{
    [Fact]
    public void PackageBoundaries_AudioAdapters_PlatformApisOnly_CoreAudioHostFree()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string src = Path.Combine(root, "src");
        string[] audioProjects = Directory.GetFiles(src, "Ravia.Audio*.csproj", SearchOption.AllDirectories);
        Assert.Equal(4, audioProjects.Length);
        foreach (string csproj in audioProjects)
        {
            string text = File.ReadAllText(csproj);
            Assert.DoesNotContain("PackageReference", text, StringComparison.Ordinal);
            Assert.DoesNotMatch("(?i)Include=\"[^\"]*(AndroidX|Media3|ExoPlayer|Microsoft\\.Maui\\.Controls)", text);
            Assert.DoesNotContain("<UseMaui>true</UseMaui>", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.WebView", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.Camera", text, StringComparison.Ordinal);
        }

        // No Kotlin/Java side-car for audio: the Android adapter is C# over built-in platform APIs.
        Assert.False(Directory.Exists(Path.Combine(src, "Ravia.Audio.Android", "native")));

        string core = File.ReadAllText(Path.Combine(src, "Ravia.Audio", "Ravia.Audio.csproj"));
        Assert.DoesNotContain("Ravia.Host", core, StringComparison.Ordinal);

        // Ravia core and the desktop host never reference the new optional packages. Giving the WebView test suite access to
        // internals is no reference, so exactly that line is left out.
        const string WebViewTestFriend = "<InternalsVisibleTo Include=\"Ravia.WebView.Tests\" />";
        foreach (string project in new[] { "Ravia/Ravia.csproj", "Ravia.Host/Ravia.Host.csproj", "Ravia.Bridge/Ravia.Bridge.csproj" })
        {
            string text = File.ReadAllText(Path.Combine(src, project)).Replace(WebViewTestFriend, "", StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.Audio", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.WebView", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.Camera", text, StringComparison.Ordinal);
        }

        // The Android sources use no AndroidX / Media3 namespaces.
        foreach (string file in Directory.EnumerateFiles(Path.Combine(src, "Ravia.Audio.Android"), "*.cs"))
        {
            Assert.DoesNotMatch("(?i)(AndroidX|Media3|ExoPlayer)\\.[A-Za-z]", File.ReadAllText(file));
        }
    }
}
