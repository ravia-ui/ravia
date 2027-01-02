using System.Text.RegularExpressions;
using Ravia.Camera.Apple;
using Ravia.Tests;
using Xunit;
using static Ravia.Tests.LaneDW3aBoundaryAbiAndZeroGcTestsSupport;

namespace Ravia.Camera.Tests;

/// <summary>Lane D Wave 3a — Must-Fail #8 (camera rows): Swift / Kotlin ABI parity and camera package boundaries.</summary>
public sealed class LaneDW3aBoundaryAbiAndZeroGcTests
{
    /// <summary>Test-only Swift export used by the plugin pipeline tests; never imported by the adapter.</summary>
    private const string AppleCameraStreamTestExport = "ravia_camera_apple_stream_test";

    [Fact]
    public void AppleCamera_SwiftCdeclExports_MatchCSharpEntryPoints()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string swiftDir = Path.Combine(root, "src", "Ravia.Camera.Apple", "native", "Sources", "RaviaCameraApple");
        var exported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(swiftDir, "*.swift"))
        {
            foreach (Match m in CdeclRegex().Matches(File.ReadAllText(file)))
            {
                _ = exported.Add(m.Groups[1].Value);
            }
        }

        Assert.True(exported.Remove(AppleCameraStreamTestExport));
        string cs = File.ReadAllText(Path.Combine(root, "src", "Ravia.Camera.Apple", "AppleCameraNativeMethods.cs"));
        var imported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Match m in EntryPointRegex().Matches(cs))
        {
            _ = imported.Add(m.Groups[1].Value);
        }

        Assert.Contains("ravia_camera_apple_capture_photo", exported);
        Assert.Contains("ravia_camera_apple_start_recording", exported);
        Assert.Contains("ravia_camera_apple_copy_devices", exported);
        Assert.Equal(exported, imported);
        Assert.Equal(exported, new SortedSet<string>(AppleCameraNativeMethods.EntryPoints, StringComparer.Ordinal));
        Assert.Equal("RaviaCameraApple", AppleCameraNativeMethods.LibraryName);
    }

    [Fact]
    public void ManagedOnlyBuild_SkipsAppleXcframeworkAndPinsDesktopTfm()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string appleCsproj = File.ReadAllText(Path.Combine(root, "src", "Ravia.Camera.Apple", "Ravia.Camera.Apple.csproj"));
        string appleTargets = File.ReadAllText(Path.Combine(root, "src", "Ravia.Camera.Apple", "buildTransitive", "Ravia.Camera.Apple.targets"));
        string testsCsproj = File.ReadAllText(Path.Combine(root, "tests", "Ravia.Camera.Tests", "Ravia.Camera.Tests.csproj"));

        Assert.Contains("RaviaSkipAppleNativeBuild", appleCsproj, StringComparison.Ordinal);
        Assert.Contains("'$(RaviaNativeMode)' == 'ManagedOnly'", appleCsproj, StringComparison.Ordinal);
        Assert.Contains("'$(RaviaPackCameraNative)' != 'true'", appleCsproj, StringComparison.Ordinal);
        Assert.Contains("'$(RaviaNativeMode)' != 'ManagedOnly'", appleTargets, StringComparison.Ordinal);
        Assert.Contains("Ravia.Camera.Apple.csproj\" SetTargetFramework=\"TargetFramework=net11.0\"", testsCsproj, StringComparison.Ordinal);
    }
}
