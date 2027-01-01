using Ravia.Tests;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Lane D Wave 4b (<c>M11e.2</c> / <c>D4b</c>): Must-Fail matrix (#1–#8) for
/// <see cref="NativeViewAdapter{TProps}"/>, <see cref="NativeView{TProps}"/>,
/// <see cref="INativeViewRegistry"/>, platform host contracts, opaque swapchain (<c>D10b</c>),
/// and 0 B steady-state GC.
/// </summary>
public sealed class LaneDW4bNativeViewAdapterTests
{
    // ---- MF-6: iOS UIViewController child containment & EndEditing(true) contract ----------------------------------

    [Fact]
    public void MF6_IosViewControllerContainment_AndEndEditingContracts()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();

        string layeringSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Bridge", "NativeHostLayering.cs"));
        Assert.Contains("nint NativeViewControllerHandle => 0;", layeringSrc, StringComparison.Ordinal);

        string iosOverlaySrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.iOS", "IosNativeHostBackend.Overlay.cs"));
        Assert.Contains("NativeViewControllerHandle", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("_metalView.NextResponder", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("_metalView.Window?.RootViewController", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("parentVc.AddChildViewController(childVc);", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("childVc.DidMoveToParentViewController(parentVc);", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("childVc.WillMoveToParentViewController(null);", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("childVc.RemoveFromParentViewController();", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("childVc?.View", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("EndEditing(true)", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("DetachOverlayViewsAndController(in entry);", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("DetachOverlayViewsAndController(in _overlays[i]);", iosOverlaySrc, StringComparison.Ordinal);

        // Deferred Add-to-App RaviaView parent-VC retry must run in OnNativeHostsSynced, TryUpdateOverlay, AND ApplyOverlay.
        int retryOccurrences = CountOccurrences(iosOverlaySrc, "EnsureChildViewControllerAttached(ref entry);");
        Assert.True(retryOccurrences >= 3, $"Expected deferred containment retry in OnNativeHostsSynced, TryUpdateOverlay, and ApplyOverlay, found {retryOccurrences}.");
        // Finding #1: Deferred 0-handle InteractiveOverlay must be consumed without falling through to true underlay.
        Assert.Contains("if (viewHandle == 0 && viewControllerHandle == 0)", iosOverlaySrc, StringComparison.Ordinal);

        string iosAdapterSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.iOS", "IosNativeViewAdapter.cs"));
        Assert.Contains("public static IosNativeViewContent FromView(UIView view)", iosAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("public static IosNativeViewContent FromViewController(UIViewController viewController)", iosAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("public static IosNativeViewContent FromViewHandle(nint viewHandle)", iosAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("public static IosNativeViewContent FromViewControllerHandle(nint viewControllerHandle)", iosAdapterSrc, StringComparison.Ordinal);
        Assert.Contains(".Handle.Handle", iosAdapterSrc, StringComparison.Ordinal);
    }

    // ---- MF-7: Android Context resolution, lifecycle state-machine & zero-AndroidX gate ----------------------------

    [Fact]
    public void MF7_AndroidContextResolution_LifecycleStateMachine_AndZeroAndroidXGate()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();

        foreach (string project in new[] { "Ravia.Host.Android", "Ravia.Host.Android.Core", "Ravia.Video.Android" })
        {
            string androidCsproj = File.ReadAllText(Path.Combine(root, "src", project, project + ".csproj"));
            Assert.DoesNotContain("Include=\"Xamarin.AndroidX", androidCsproj, StringComparison.Ordinal);
            Assert.DoesNotContain("Include=\"Microsoft.Maui.Controls", androidCsproj, StringComparison.Ordinal);
            Assert.DoesNotContain("<UseMaui>true</UseMaui>", androidCsproj, StringComparison.Ordinal);
        }

        string hooksSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.Android.Core", "IAndroidHostHooks.cs"));
        Assert.Contains("bool IsStarted => CurrentActivity is { IsDestroyed: false, IsFinishing: false };", hooksSrc, StringComparison.Ordinal);
        Assert.Contains("bool IsResumed => IsStarted;", hooksSrc, StringComparison.Ordinal);
        Assert.Contains("_isStarted = true;", hooksSrc, StringComparison.Ordinal);
        Assert.Contains("_isResumed = true;", hooksSrc, StringComparison.Ordinal);
        Assert.Contains("_isResumed = false;", hooksSrc, StringComparison.Ordinal);
        Assert.Contains("_isStarted = false;", hooksSrc, StringComparison.Ordinal);

        string androidBackendSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.Android.Core", "AndroidNativeHostBackend.cs"));
        Assert.Contains("public interface IAndroidContextNativeHostSurface : IAndroidNativeHostSurface", androidBackendSrc, StringComparison.Ordinal);
        Assert.Contains("View? ResolveNativeView(", androidBackendSrc, StringComparison.Ordinal);

        string androidOverlaySrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.Android.Core", "AndroidNativeHostBackend.Overlay.cs"));
        Assert.Contains("surface is IAndroidContextNativeHostSurface contextSurface", androidOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("contextSurface.ResolveNativeView(rootContext)", androidOverlaySrc, StringComparison.Ordinal);

        string androidAdapterSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.Android.Core", "AndroidNativeViewAdapter.cs"));
        Assert.DoesNotContain("using AndroidX", androidAdapterSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("using Xamarin.AndroidX", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("protected AndroidNativeViewAdapter(IAndroidHostHooks? hooks = null)", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("protected AndroidNativeViewAdapter(Context? context, IAndroidHostHooks? hooks = null)", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("IAndroidContextNativeHostSurface", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("EmitStarted();", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("EmitResumed();", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("EmitPaused();", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("EmitStopped();", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("EmitDestroyed();", androidAdapterSrc, StringComparison.Ordinal);

        // Verify OnNativeDetached does NOT emit terminal Destroyed (preserves re-attach after Hidden toggle).
        int detachStart = androidAdapterSrc.IndexOf("protected override void OnNativeDetached()", StringComparison.Ordinal);
        int detachEnd = androidAdapterSrc.IndexOf("protected override void OnBeforeDisposeNativeView()", StringComparison.Ordinal);
        Assert.True(detachStart >= 0 && detachEnd > detachStart);
        string detachBody = androidAdapterSrc[detachStart..detachEnd];
        Assert.Contains("EmitPaused();", detachBody, StringComparison.Ordinal);
        Assert.Contains("EmitStopped();", detachBody, StringComparison.Ordinal);
        Assert.DoesNotContain("EmitDestroyed();", detachBody, StringComparison.Ordinal);
    }

    private static int CountOccurrences(string source, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = source.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }
}
