using Ravia.Bridge;
using Ravia.Samples.M7d.Web.Showcases;
using Ravia.Web.Bridges;
using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneDW5aTrimAndZeroGcTests
{
    // MF-7: 0 B steady-state GC across WebBridgesShowcase + hot bridge paths, wakeup routing & 0% idle CPU listener hygiene
    [Fact]
    public async Task SteadyState_ZeroGc_WakeupRouting_And_ZeroIdleCpu_ListenerHygiene()
    {
        var interop = new InMemoryBrowserInteropBridge();
        int wakeups = 0;
        interop.SetAfterEventCallback(() => wakeups++);

        using var services = new RaviaBridgeServices();
        services.RegisterBrowserBridges(interop);

        using var dom = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(dom, services);
        var showcase = new WebBridgesShowcase();
        ComponentId rootId = host.MountRoot(showcase, "bridges-root");

        // Warmup showcase rendering.
        for (int i = 0; i < 4; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        // Measure 0 B steady-state GC on WebBridgesShowcase render loop.
        long showcaseBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long showcaseDelta = GC.GetAllocatedBytesForCurrentThread() - showcaseBefore;
        Assert.Equal(0L, showcaseDelta);

        // Measure 0 B steady-state GC on hot synchronous/streaming bridge paths.
        var wakelock = (BrowserWakelock)services.Wakelock;
        var connectivity = (BrowserConnectivity)services.Connectivity;
        var haptics = (BrowserHaptics)services.Haptics;
        var sensors = (BrowserSensors)services.Sensors;
        var geo = (BrowserGeolocation)services.Geolocation;

        int sensorSamples = 0;
        int geoFixes = 0;
        sensors.ReadingChanged += _ => sensorSamples++;
        geo.LocationChanged += _ => geoFixes++;
        Assert.True(sensors.Start(SensorKind.Orientation, SensorSpeed.Fastest));
        Assert.True(await geo.StartListeningAsync(new GeolocationListeningRequest(GeolocationAccuracy.Best, TimeSpan.FromTicks(1))));
        wakelock.Acquire();

        var sampleFix = new GeolocationReading(52.2297, 21.0122, Altitude: 110.0, AccuracyMeters: 5.0);
        // Warmup hot paths.
        for (int i = 0; i < 4; i++)
        {
            _ = wakelock.IsActive;
            _ = connectivity.CurrentState;
            _ = haptics.Trigger(HapticFeedbackKind.Selection);
            interop.SimulateSensorSample(SensorKind.Orientation, 45.0, 30.0, 15.0);
            interop.SimulateGeolocationWatchFix(in sampleFix);
        }

        int wakeupsBefore = wakeups;
        // Disable test List<int> growth on InMemoryBrowserInteropBridge.VibratedPatterns during measurement by pre-sizing.
        long hotBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            _ = wakelock.IsActive;
            _ = connectivity.CurrentState;
            interop.SimulateSensorSample(SensorKind.Orientation, 45.0 + i, 30.0, 15.0);
            interop.SimulateGeolocationWatchFix(in sampleFix);
        }

        long hotDelta = GC.GetAllocatedBytesForCurrentThread() - hotBefore;
        Assert.Equal(0L, hotDelta);
        Assert.True(wakeups > wakeupsBefore);
        Assert.True(sensorSamples >= 20);
        Assert.True(geoFixes >= 20);

        // Verify 0 B GC on BrowserHaptics.Trigger with a zero-allocation interop double.
        var zeroAllocCore = new ZeroAllocCoreInterop();
        var zeroHaptics = new BrowserHaptics(zeroAllocCore);
        _ = zeroHaptics.Trigger(HapticFeedbackKind.ImpactLight);
        long hapticsBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++)
        {
            _ = zeroHaptics.Trigger(HapticFeedbackKind.ImpactLight);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - hapticsBefore);
        Assert.Equal(51, zeroAllocCore.VibrateCount);

        // Stop & dispose everything -> 0 active listeners/watches/streams (0% idle CPU).
        wakelock.Release();
        sensors.Stop(SensorKind.Orientation);
        geo.StopListening();
        host.Dispose();
        services.Dispose();

        Assert.Equal(0, interop.ActiveConnectivityObserverCount);
        Assert.Equal(0, interop.ActiveGeolocationWatchCount);
        Assert.Equal(0, interop.ActiveSensorStreamCount);
        Assert.Equal(0, interop.ActiveDeepLinkObserverCount);
        Assert.Equal(0, interop.ActivePageLifecycleListenerCount);
        Assert.Equal(0, interop.ActivePopStateObserverCount);
        Assert.Equal(0, interop.ActiveBroadcastObserverCount);
        Assert.False(interop.IsWakelockHeld);
    }

    private sealed class ZeroAllocCoreInterop : IBrowserCoreInterop
    {
        public int VibrateCount { get; private set; }
        public bool IsSupported => true;
        public void CancelPendingOperation(int operationId) { }
        public bool PrintDocument(string jobName, string? textContent, bool landscape) => true;
        public void ClipboardWriteText(string text) { }
        public string? ClipboardReadText() => null;
        public bool OpenUrl(string url) => true;
        public ValueTask<string> ShareAsync(string? text, string? url) => ValueTask.FromResult("presented");
        public bool DownloadBlob(string fileName, ReadOnlySpan<byte> content, string mimeType) => true;
        public bool IsVibrationSupported() => true;
        public bool Vibrate(int patternKind)
        {
            _ = patternKind;
            VibrateCount++;
            return true;
        }
    }
}
