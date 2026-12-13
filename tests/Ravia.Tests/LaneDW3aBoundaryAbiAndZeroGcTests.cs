using System.Text.RegularExpressions;
using Ravia.Host;
using Ravia.WebView.Apple;
using Xunit;

namespace Ravia.Tests;

/// <summary>Lane D Wave 3a — Must-Fail #8 (WebView rows): Swift ABI parity, package boundaries and 0 B GC seam paths.</summary>
public sealed partial class LaneDW3aBoundaryAbiAndZeroGcTests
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

    [Fact]
    public void ZeroGc_WebViewSteadyStateRerender_120Frames()
    {
        using var fx = new WebViewFixture();
        fx.Web.Source = "https://a.example/";
        for (int i = 0; i < 8; i++)
        {
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, delta);
        Assert.Single(fx.Service.Instances);
        Assert.True(fx.Backend.SyncCount >= 120);
    }

    [Fact]
    public void ZeroGc_OcclusionRouterAndFrameMath_120Frames()
    {
        using var fx = new WebViewFixture();
        fx.Web.Source = "https://a.example/";
        _ = fx.Loop.StepIfDirty();
        var entries = new OverlayOcclusionEntry[NativeOverlayOcclusion.MaxEntries];
        var blockers = new OverlayRect[NativeOverlayOcclusion.MaxBlockers];
        NativeHostPlacement placement = LaneDW3aTestSupport.Placement(10.4f, 20f, 300f, 200f, 0f, 0f, 200f, 150f);
        var snap = default(OverlayInputSnapshot);
        _ = snap.TryAddBlocker(new OverlayRect(50, 50, 20, 20));
        _ = snap.TryAddOverlay(new OverlayRect(0, 0, 200, 200), 1, false);
        var state = default(OverlayRouterState);
        float sink = 0f;

        Run(1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Run(120);
        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, delta);
        Assert.NotEqual(0f, sink);

        void Run(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                int count = NativeOverlayOcclusion.Compute(fx.Arena, entries, blockers, out int blockerCount, out int mask);
                sink += count + blockerCount + mask + NativeOverlayOcclusion.IndexOfHost(entries.AsSpan(0, count), 1u);
                NativeOverlayFrameMath.Compute(in placement, 600f, containerFlipped: i % 2 == 0, 2f, out OverlayFrames f);
                NativeOverlayFrameMath.ComputePixels(in placement, 2.625f, out OverlayPixelFrames px);
                sink += f.ClipX + px.ClipLeft;
                OverlayRoute down = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Down, i % 200, 10, 1));
                _ = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Drag, (i * 7) % 300, 10, 1));
                _ = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Up, 5, 10, 0));
                _ = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Key, firstResponderInOverlay: true));
                _ = OverlayInputRouter.OnSnapshotChanged(ref state, in snap);
                sink += (int)down.Target;
            }
        }
    }

    [GeneratedRegex("@_cdecl\\(\"([a-z0-9_]+)\"\\)")]
    private static partial Regex CdeclRegex();

    [GeneratedRegex("EntryPoint = \"([a-z0-9_]+)\"")]
    private static partial Regex EntryPointRegex();
}
