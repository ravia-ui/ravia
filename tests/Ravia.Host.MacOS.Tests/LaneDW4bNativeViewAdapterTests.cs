using Ravia.Tests;
using Xunit;
using static Ravia.Tests.LaneDW4bNativeViewAdapterTestsSupport;

namespace Ravia.Host.MacOS.Tests;

/// <summary>
/// Lane D Wave 4b (<c>M11e.2</c> / <c>D4b</c>): Must-Fail matrix (#1–#8) for
/// <see cref="NativeViewAdapter{TProps}"/>, <see cref="NativeView{TProps}"/>,
/// <see cref="INativeViewRegistry"/>, platform host contracts, opaque swapchain (<c>D10b</c>),
/// and 0 B steady-state GC.
/// </summary>
public sealed class LaneDW4bNativeViewAdapterTests
{
    private sealed class DummyMacOsAdapter(nint handle) : MacOsNativeViewAdapter<TestNativeProps>(retainOnCreate: false, releaseOnDispose: false)
    {
        public int PropsUpdates { get; private set; }
        public int DisposeCalls { get; private set; }

        protected override nint CreateNsView() => handle;

        protected override void OnPropsUpdated(in TestNativeProps previous, in TestNativeProps next, bool isInitial) =>
            PropsUpdates++;

        protected override void DisposeNativeView() => DisposeCalls++;
    }

    // ---- MF-8: Opaque swapchain (D10b), macOS responder hardening, MacOsNativeViewAdapter & LOC gate ---------------

    [Fact]
    public void MF8_OpaqueSwapchain_MacOsResponderHardening_AndModularityLocGate()
    {
        // D10b: Pages with only <NativeView> keep VisibleTrueUnderlayCount == 0 and opaque swapchain.
        using var fx = new NativeViewFixture();
        using var adapter = new InMemoryNativeViewAdapter<TestNativeProps>();
        fx.Host.Adapter = adapter;
        _ = fx.StepDirty();

        Assert.Equal(0, fx.Backend.VisibleTrueUnderlayCount);
        Assert.Equal(0, fx.Renderer.TransparentTrueRequests);
        Assert.False(fx.Renderer.TransparentSwapchainEnabled);

        // MacOsNativeViewAdapter basic handle & disposal contract.
        using var macAdapter = new DummyMacOsAdapter(0x5555);
        Assert.Equal(0x5555, macAdapter.NativeViewHandle);
        Assert.True(macAdapter.IsCreated);
        macAdapter.Dispose();
        Assert.Equal(1, macAdapter.DisposeCalls);
        Assert.Equal(0, macAdapter.NativeViewHandle);

        // macOS responder hardening & SmokeCheck overlay wiring contracts.
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string macOverlaySrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.MacOS", "MacOsWindowBackend.NativeOverlay.cs"));
        int detachIdx = macOverlaySrc.IndexOf("private bool DetachOverlay(uint hostId)", StringComparison.Ordinal);
        int descendantBeforeReleaseIdx = macOverlaySrc.IndexOf("detachedOwnedFocus", detachIdx, StringComparison.Ordinal);
        int releaseEntryIdx = macOverlaySrc.IndexOf("ReleaseOverlayEntry(in entry);", detachIdx, StringComparison.Ordinal);
        Assert.True(detachIdx >= 0 && descendantBeforeReleaseIdx > detachIdx && descendantBeforeReleaseIdx < releaseEntryIdx);

        int focusAtIdx = macOverlaySrc.IndexOf("private void FocusOverlayAt(float x, float y)", StringComparison.Ordinal);
        int focusDescendantIdx = macOverlaySrc.IndexOf("_selIsDescendantOf", focusAtIdx, StringComparison.Ordinal);
        int makeFirstRespIdx = macOverlaySrc.IndexOf("_selMakeFirstResponder", focusAtIdx, StringComparison.Ordinal);
        Assert.True(focusAtIdx >= 0 && focusDescendantIdx > focusAtIdx && focusDescendantIdx < makeFirstRespIdx);

        string macHostSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.MacOS", "MacOsWindowBackend.NativeHost.cs"));
        Assert.Contains("if (overlayView != 0)", macHostSrc, StringComparison.Ordinal);
        Assert.Contains("if (surface is INativeHostLayerSurface { Layer: NativeHostLayer.InteractiveOverlay })", macHostSrc, StringComparison.Ordinal);

        string smokeCheckSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host", "RaviaApp.SmokeCheck.Provider.cs"));
        Assert.Contains("backend.AttachNativeOverlayController(controller);", smokeCheckSrc, StringComparison.Ordinal);

        // Non-test file LOC <= 1,000 gate across every new/modified Lane D4b file.
        string[] nonTestFiles =
        [
            "src/Ravia.Bridge/NativeHostLayering.cs",
            "src/Ravia/NativeHost/ComponentHost.NativeViewWakeup.cs",
            "src/Ravia/NativeHost/NativeViewAdapter.cs",
            "src/Ravia/NativeHost/NativeView.cs",
            "src/Ravia/NativeHost/NativeViewRegistry.cs",
            "src/Ravia.Host.MacOS/MacOsNativeViewAdapter.cs",
            "src/Ravia.Host.MacOS/MacOsWindowBackend.NativeHost.cs",
            "src/Ravia.Host.MacOS/MacOsWindowBackend.NativeOverlay.cs",
            "src/Ravia.Host/RaviaApp.SmokeCheck.Provider.cs",
            "src/Ravia.Host.iOS/IosNativeHostBackend.Overlay.cs",
            "src/Ravia.Host.iOS/IosNativeViewAdapter.cs",
            "src/Ravia.Host.Android.Core/IAndroidHostHooks.cs",
            "src/Ravia.Host.Android.Core/AndroidNativeHostBackend.cs",
            "src/Ravia.Host.Android.Core/AndroidNativeHostBackend.Overlay.cs",
            "src/Ravia.Host.Android.Core/AndroidNativeViewAdapter.cs",
            "samples/Ravia.Samples.M8c2a/MacOsNativeControlAdapter.cs",
            "samples/Ravia.Samples.M8c2a/NativeViewLab.ravia",
            "samples/Ravia.Samples.M8c2a/NativeViewLab.ravia.cs",
            "samples/Ravia.Samples.M2c.iOS/IosNativeShowcaseAdapter.cs",
            "samples/Ravia.Samples.M2c.Android/AndroidNativeShowcaseAdapter.cs",
        ];

        foreach (string relPath in nonTestFiles)
        {
            string fullPath = Path.Combine(root, relPath);
            Assert.True(File.Exists(fullPath), $"Expected file '{relPath}' to exist.");
            int lineCount = File.ReadAllLines(fullPath).Length;
            Assert.True(lineCount <= 1000, $"File '{relPath}' has {lineCount} lines (exceeds 1,000 LOC limit).");
        }
    }
}
