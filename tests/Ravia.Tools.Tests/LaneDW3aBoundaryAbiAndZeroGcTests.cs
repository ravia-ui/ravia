using Ravia.Tests;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>Lane D Wave 3a — Must-Fail #8 (WebView rows): Swift ABI parity, package boundaries and 0 B GC seam paths.</summary>
public sealed partial class LaneDW3aBoundaryAbiAndZeroGcTests
{
    [Fact]
    public void PackageBoundaries_AndroidXOnlyInWebViewAndroid_NoMauiControls_CoreWebViewHostFree()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string src = Path.Combine(root, "src");
        foreach (string csproj in Directory.EnumerateFiles(src, "*.csproj", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(csproj);
            string name = Path.GetFileNameWithoutExtension(csproj);
            Assert.DoesNotContain("Include=\"Microsoft.Maui.Controls", text, StringComparison.Ordinal);
            Assert.DoesNotContain("<UseMaui>true</UseMaui>", text, StringComparison.Ordinal);
            if (name != "Ravia.WebView.Android")
            {
                Assert.DoesNotContain("Include=\"Xamarin.AndroidX.WebKit", text, StringComparison.Ordinal);
            }
        }

        string webViewCore = File.ReadAllText(Path.Combine(src, "Ravia.WebView", "Ravia.WebView.csproj"));
        Assert.DoesNotContain("Ravia.Host", webViewCore, StringComparison.Ordinal);
        Assert.DoesNotContain("PackageReference", webViewCore, StringComparison.Ordinal);

        string android = File.ReadAllText(Path.Combine(src, "Ravia.WebView.Android", "Ravia.WebView.Android.csproj"));
        Assert.Contains("Xamarin.AndroidX.WebKit", android, StringComparison.Ordinal);
        Assert.DoesNotContain("Media3", android, StringComparison.Ordinal);
        Assert.DoesNotContain("Camera", android, StringComparison.Ordinal);

        string props = File.ReadAllText(Path.Combine(root, "Directory.Packages.props"));
        Assert.Matches("<PackageVersion Include=\"Xamarin.AndroidX.WebKit\" Version=\"[0-9.]+\" />", props);
    }
}
