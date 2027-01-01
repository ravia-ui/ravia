using System.Text.RegularExpressions;
using Ravia.Tests;
using Ravia.WebView.Apple;
using Xunit;
using static Ravia.Tests.LaneDW3aBoundaryAbiAndZeroGcTestsSupport;

namespace Ravia.WebView.Tests;

/// <summary>Lane D Wave 3a — Must-Fail #8 (WebView rows): Swift ABI parity, package boundaries and 0 B GC seam paths.</summary>
public sealed class LaneDW3aBoundaryAbiAndZeroGcTests
{
    [Fact]
    public void AppleWebView_SwiftCdeclExports_MatchCSharpEntryPoints()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string swiftDir = Path.Combine(root, "src", "Ravia.WebView.Apple", "native", "Sources", "RaviaWebViewApple");
        var exported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(swiftDir, "*.swift"))
        {
            foreach (Match m in CdeclRegex().Matches(File.ReadAllText(file)))
            {
                _ = exported.Add(m.Groups[1].Value);
            }
        }

        string cs = File.ReadAllText(Path.Combine(root, "src", "Ravia.WebView.Apple", "AppleWebViewNativeMethods.cs"));
        var imported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Match m in EntryPointRegex().Matches(cs))
        {
            _ = imported.Add(m.Groups[1].Value);
        }

        Assert.NotEmpty(exported);
        Assert.Equal(exported, imported);
        Assert.Equal(exported, new SortedSet<string>(AppleWebViewNativeMethods.EntryPoints, StringComparer.Ordinal));
        Assert.Equal("RaviaWebViewApple", AppleWebViewNativeMethods.LibraryName);
    }
}
