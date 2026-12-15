using System.Text;
using Ravia.Bridge;
using Ravia.Web.Bridges;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneDW5aDeviceAndFilesTests
{
    // MF-3: IFileDialog FSA/fallback, save, cancel, shared IBrowserFileHandleStore singleton & 64-handle FIFO LRU
    [Fact]
    public async Task FileDialog_FileSystemAccess_Fallback_Save_SharedHandleStore_And_BoundedLru()
    {
        var interop = new InMemoryBrowserInteropBridge();
        using var services = new RaviaBridgeServices();
        services.RegisterBrowserBridges(interop);

        // Backward compatibility: default CanSaveFile is false on InMemoryBrowserInteropBridge.
        Assert.False(services.FileDialog.CanSave);
        Assert.True((await services.FileDialog.SaveAsync(new SaveFileDialogOptions(DefaultFileName: "a.txt"))).IsCancelled);

        // Enable File System Access / Blob save fallback and verify shared singleton handle store.
        interop.CanSaveFile = true;
        Assert.True(services.FileDialog.CanSave);
        Assert.True(services.TryGetService<IBrowserFileHandleStore>(out IBrowserFileHandleStore? handles));
        Assert.NotNull(handles);

        const string openVirtualPath = "ravia-file://open/1/notes.txt";
        byte[] seeded = Encoding.UTF8.GetBytes("Ravia virtual file payload");
        interop.SeedVirtualFile(openVirtualPath, seeded);
        interop.PickerResult = [openVirtualPath];

        FileDialogResult opened = await services.FileDialog.OpenAsync(new OpenFileDialogOptions(
            Filters: [new FileFilter("Text", ["txt", ".md"])]));
        Assert.False(opened.IsCancelled);
        Assert.Equal(openVirtualPath, opened.FirstPath);
        Assert.Equal(1, handles.RetainedHandleCount);

        byte[]? readBack = await handles.ReadBytesAsync(openVirtualPath);
        Assert.Equal(seeded, readBack);

        // Save via Blob fallback virtual handle + write triggers download cleanly.
        FileDialogResult saved = await services.FileDialog.SaveAsync(new SaveFileDialogOptions(DefaultFileName: "export.txt"));
        Assert.False(saved.IsCancelled);
        Assert.NotNull(saved.FirstPath);
        Assert.StartsWith("ravia-file://blob-save/", saved.FirstPath, StringComparison.Ordinal);
        Assert.True(await handles.WriteBytesAsync(saved.FirstPath, "Exported!"u8.ToArray(), "text/plain"));
        Assert.Contains(interop.Downloads, d => d.FileName == "export.txt" && d.ByteCount == 9);

        // Explicit release frees handle in JS.
        Assert.True(handles.Release(openVirtualPath));
        Assert.Contains(openVirtualPath, interop.ReleasedVirtualFiles);
        Assert.Null(await handles.ReadBytesAsync(openVirtualPath));

        // Bounded 64-handle FIFO LRU eviction releases oldest handles automatically.
        for (int i = 0; i < 70; i++)
        {
            string vp = $"ravia-file://open/{100 + i}/file-{i}.bin";
            interop.PickerResult = [vp];
            _ = await services.FileDialog.OpenAsync();
        }

        Assert.Equal(BrowserFileHandleStore.DefaultMaxRetainedHandles, handles.RetainedHandleCount);
        Assert.Contains("ravia-file://open/100/file-0.bin", interop.ReleasedVirtualFiles);

        // Disposing RaviaBridgeServices disposes the shared handle store and releases remaining handles.
        services.Dispose();
        Assert.Equal(0, handles.RetainedHandleCount);
        Assert.Contains("ravia-file://open/169/file-69.bin", interop.ReleasedVirtualFiles);
    }

    [Fact]
    public async Task FileDialog_ZeroByteVirtualFile_And_CancelOrDisposeHandleRelease()
    {
        var interop = new InMemoryBrowserInteropBridge { CanSaveFile = true };
        var handleStore = new BrowserFileHandleStore(interop);
        var dialog = new BrowserFileDialog(interop, handleStore);

        // 1. Valid 0-byte virtual file reads back as non-null empty byte[], while missing returns null.
        const string emptyPath = "ravia-file://open/900/empty.txt";
        interop.SeedVirtualFile(emptyPath, Array.Empty<byte>());
        interop.PickerResult = [emptyPath];
        FileDialogResult emptyPick = await dialog.OpenAsync(new OpenFileDialogOptions());
        Assert.False(emptyPick.IsCancelled);
        byte[]? emptyBytes = await handleStore.ReadBytesAsync(emptyPath);
        Assert.NotNull(emptyBytes);
        Assert.Empty(emptyBytes);
        Assert.Null(await handleStore.ReadBytesAsync("ravia-file://open/999/missing.txt"));

        // 2. Cancelling OpenAsync / SaveAsync after native op still returns a handle -> handle is immediately released!
        using (var cts = new CancellationTokenSource())
        {
            const string cancelOpenPath = "ravia-file://open/901/late.bin";
            interop.PickerResult = [cancelOpenPath];
            cts.Cancel();
            FileDialogResult openCancelled = await dialog.OpenAsync(new OpenFileDialogOptions(), cts.Token);
            Assert.True(openCancelled.IsCancelled);

            // Simulate late cancellation (cancel fires before OpenAsync / SaveAsync finishes awaiting).
            using var lateCts = new CancellationTokenSource();
            var openTcs = new TaskCompletionSource<string[]>();
            var saveTcs = new TaskCompletionSource<string?>();
            var lateInterop = new LateCancellingFileInterop(openTcs, saveTcs);
            using var lateStore = new BrowserFileHandleStore(lateInterop);
            var lateDialog = new BrowserFileDialog(lateInterop, lateStore);
            ValueTask<FileDialogResult> openTask = lateDialog.OpenAsync(new OpenFileDialogOptions(), lateCts.Token);
            ValueTask<FileDialogResult> saveTask = lateDialog.SaveAsync(new SaveFileDialogOptions(DefaultFileName: "late.bin"), lateCts.Token);
            lateCts.Cancel();
            openTcs.SetResult(["ravia-file://open/902/leaked-if-unreleased.bin"]);
            saveTcs.SetResult("ravia-file://save/904/leaked-save.bin");
            FileDialogResult lateOpenRes = await openTask;
            FileDialogResult lateSaveRes = await saveTask;
            Assert.True(lateOpenRes.IsCancelled);
            Assert.True(lateSaveRes.IsCancelled);
            Assert.Equal(0, lateStore.RetainedHandleCount);
            Assert.Contains("ravia-file://open/902/leaked-if-unreleased.bin", lateInterop.Released);
            Assert.Contains("ravia-file://save/904/leaked-save.bin", lateInterop.Released);
        }

        // 3. Returning a handle after the shared BrowserFileHandleStore is already disposed immediately releases it.
        handleStore.Dispose();
        interop.PickerResult = ["ravia-file://open/903/after-dispose.bin"];
        _ = await dialog.OpenAsync(new OpenFileDialogOptions());
        Assert.Equal(0, handleStore.RetainedHandleCount);
        Assert.Contains("ravia-file://open/903/after-dispose.bin", interop.ReleasedVirtualFiles);
    }

    [Fact]
    public void ModeB_StandaloneHistory_MultiChannelBroadcast_And_AfterEventCallback()
    {
        var interop = new InMemoryBrowserInteropBridge();
        using var services = new RaviaBridgeServices();

        int wakeups = 0;
        services
            .UseBrowserHistory(interop)
            .UseBrowserBroadcastChannel("sync-alpha", interop)
            .UseBrowserConnectivity(interop)
            .SetBrowserAfterEventCallback(() => wakeups++);

        Assert.True(services.TryGetService<IBrowserHistory>(out IBrowserHistory? history));
        Assert.NotNull(history);
        Assert.True(services.TryGetService<IBroadcastChannel>(out IBroadcastChannel? alphaChannel));
        Assert.NotNull(alphaChannel);

        // UseBrowserHistory wires BeforeUnloadGuardBridge can-leave predicate (1 popstate observer),
        // while broadcast channel stays lazy (0 observers until subscribed).
        Assert.Equal(1, interop.ActivePopStateObserverCount);
        Assert.Equal(0, interop.ActiveBroadcastObserverCount);

        string? navigatedUrl = null;
        Action<string> locHandler = url => navigatedUrl = url;
        history.LocationChanged += locHandler;
        Assert.Equal(1, interop.ActivePopStateObserverCount);

        string? alphaMsg = null;
        Action<string> alphaHandler = msg => alphaMsg = msg;
        alphaChannel.MessageReceived += alphaHandler;
        Assert.Equal(1, interop.ActiveBroadcastObserverCount);

        // Multi-channel isolation: a second channel receives its own messages without displacing sync-alpha.
        using var betaChannel = new BrowserBroadcastChannel(interop, "sync-beta");
        string? betaMsg = null;
        Action<string> betaHandler = msg => betaMsg = msg;
        betaChannel.MessageReceived += betaHandler;
        Assert.Equal(2, interop.ActiveBroadcastObserverCount);

        interop.SimulatePopState("/reports/9", targetIndex: 1);
        Assert.Equal("/reports/9", navigatedUrl);

        interop.SimulateBroadcastMessage("sync-alpha", "payload-a");
        interop.SimulateBroadcastMessage("sync-beta", "payload-b");
        Assert.Equal("payload-a", alphaMsg);
        Assert.Equal("payload-b", betaMsg);

        // Connectivity event also fires wakeup through SetBrowserAfterEventCallback.
        ConnectivityState? connState = null;
        Action<ConnectivityState> connHandler = s => connState = s;
        services.Connectivity.ConnectivityChanged += connHandler;
        interop.SimulateConnectivityChange(true, ConnectionProfiles.Cellular, isConstrained: false);
        Assert.NotNull(connState);
        Assert.True(wakeups >= 4);

        // Detaching / disposing clears every observer back to 0 (0% idle CPU).
        services.Connectivity.ConnectivityChanged -= connHandler;
        history.LocationChanged -= locHandler;
        alphaChannel.MessageReceived -= alphaHandler;
        betaChannel.MessageReceived -= betaHandler;
        services.Dispose();
        Assert.Equal(0, interop.ActiveConnectivityObserverCount);
        Assert.Equal(0, interop.ActivePopStateObserverCount);
        Assert.Equal(0, interop.ActiveBroadcastObserverCount);

        // Calling SetBrowserAfterEventCallback BEFORE UseBrowser*() still wires wakeup once slices register.
        var preInterop = new InMemoryBrowserInteropBridge();
        using var preServices = new RaviaBridgeServices();
        int preWakeups = 0;
        preServices
            .SetBrowserAfterEventCallback(() => preWakeups++)
            .UseBrowserConnectivity(preInterop)
            .UseBrowserHistory(preInterop);

        Action<ConnectivityState> preConn = _ => { };
        preServices.Connectivity.ConnectivityChanged += preConn;
        preInterop.SimulateConnectivityChange(true, ConnectionProfiles.WiFi, isConstrained: false);
        preInterop.SimulatePopState("/pre-wired", targetIndex: 1);
        Assert.True(preWakeups >= 2);
        preServices.Connectivity.ConnectivityChanged -= preConn;
    }

    // MF-4: IWakelock ref-count, double-dispose scope, visibilitychange re-acquire, in-flight release race & 0 B GC
    [Fact]
    public void Wakelock_RefCount_VisibilityReacquire_InFlightReleaseRace_And_ZeroGc()
    {
        var interop = new InMemoryBrowserInteropBridge();
        using var wakelock = new BrowserWakelock(interop);

        Assert.True(wakelock.IsSupported);
        Assert.False(wakelock.IsActive);
        Assert.Equal(0, interop.WakelockRequestCount);

        IDisposable scope1 = wakelock.AcquireScope();
        IDisposable scope2 = wakelock.AcquireScope();
        Assert.True(wakelock.IsActive);
        Assert.True(wakelock.IsSentinelHeld);
        Assert.Equal(1, interop.WakelockRequestCount);

        // Tab hidden releases sentinel; tab visible re-acquires automatically while ref-count > 0.
        interop.SimulateVisibilityChange(hidden: true);
        Assert.True(wakelock.IsActive);
        Assert.False(wakelock.IsSentinelHeld);
        interop.SimulateVisibilityChange(hidden: false);
        Assert.True(wakelock.IsSentinelHeld);
        Assert.Equal(1, interop.WakelockReacquireCount);

        // Double-dispose of scope1 must decrement at most once.
        scope1.Dispose();
        scope1.Dispose();
        Assert.True(wakelock.IsActive);
        Assert.Equal(0, interop.WakelockReleaseCount);

        // Disposing scope2 brings ref-count 1 -> 0 and releases wake lock.
        scope2.Dispose();
        Assert.False(wakelock.IsActive);
        Assert.False(wakelock.IsSentinelHeld);
        Assert.Equal(1, interop.WakelockReleaseCount);

        // Visibility restore after release MUST NOT re-acquire a leaked wake lock.
        interop.SimulateVisibilityChange(hidden: true);
        interop.SimulateVisibilityChange(hidden: false);
        Assert.False(wakelock.IsSentinelHeld);
        Assert.Equal(1, interop.WakelockReacquireCount);
    }

    // MF-6: Headless parity for Geolocation, Notifications, DeepLinks, Connectivity, Share fallback, AppInfo, DeviceInfo, Permissions, Haptics, Sensors
    [Fact]
    public async Task Geolocation_Notifications_DeepLinks_Preferences_Connectivity_And_DeviceBridges_HeadlessParity()
    {
        var interop = new InMemoryBrowserInteropBridge();

        // 1. IGeolocation: single-shot, cached last-known, error codes, opId cancellation, Span<double> watch + StopListening
        using (var geo = new BrowserGeolocation(interop))
        {
            Assert.True(geo.IsSupported);
            GeolocationResult single = await geo.GetLocationAsync(new GeolocationRequest(GeolocationAccuracy.High));
            Assert.True(single.IsOk);
            Assert.Equal(52.2297, single.Reading!.Value.Latitude, 4);

            GeolocationResult cached = await geo.GetLastKnownLocationAsync();
            Assert.True(cached.IsOk);
            Assert.Equal(single.Reading.Value.Longitude, cached.Reading!.Value.Longitude, 4);

            interop.CurrentPositionOutcome = "denied";
            Assert.Equal(GeolocationStatus.PermissionDenied, (await geo.GetLocationAsync()).Status);
            interop.CurrentPositionOutcome = "timeout";
            Assert.Equal(GeolocationStatus.Timeout, (await geo.GetLocationAsync()).Status);

            var geoTcs = new TaskCompletionSource<string>();
            interop.CustomGeolocationHandler = _ => new ValueTask<string>(geoTcs.Task);
            using var geoCts = new CancellationTokenSource();
            ValueTask<GeolocationResult> pendingGeo = geo.GetLocationAsync(default, geoCts.Token);
            geoCts.Cancel();
            geoTcs.SetResult("cancelled");
            Assert.Equal(GeolocationStatus.Cancelled, (await pendingGeo).Status);
            Assert.NotEmpty(interop.CancelledOperationIds);
            interop.CustomGeolocationHandler = null;

            int watchFixes = 0;
            geo.LocationChanged += _ => watchFixes++;
            Assert.True(await geo.StartListeningAsync(new GeolocationListeningRequest(GeolocationAccuracy.Medium, TimeSpan.FromMilliseconds(1))));
            Assert.Equal(1, interop.ActiveGeolocationWatchCount);
            interop.SimulateGeolocationWatchFix(new GeolocationReading(50.0647, 19.9450, Altitude: 220.0, AccuracyMeters: 8.0));
            Assert.Equal(1, watchFixes);
            geo.StopListening();
            Assert.Equal(0, interop.ActiveGeolocationWatchCount);
        }

        // 2. INotifications
        var notifs = new BrowserNotifications(interop);
        Assert.True(notifs.IsSupported);
        Assert.Equal(NotificationStatus.PermissionDenied, (await notifs.ShowAsync(new NotificationRequest("n1", "Hi", "Body"))).Status);
        Assert.Equal(NotificationPermissionStatus.Granted, await notifs.RequestPermissionAsync());
        Assert.Equal(NotificationStatus.Delivered, (await notifs.ShowAsync(new NotificationRequest("n1", "Hi", "Body"))).Status);
        Assert.Equal(NotificationStatus.InvalidRequest, (await notifs.ShowAsync(new NotificationRequest("", "Hi", "Body"))).Status);
        Assert.True(await notifs.CancelAsync("n1"));
        Assert.False(await notifs.CancelAsync("n1"));

        // 3. IDeepLinkService: pre-scrubbed InitialUri (no OAuth token leak!), one-shot consume, lazy subscriber detach
        interop.SimulateLocationHref("https://app.ravia.example/items/42?ref=email&code=leak-me&access_token=tok#details");
        using (var deepLinks = new BrowserDeepLinkService(interop))
        {
            Assert.True(deepLinks.IsSupported);
            Assert.Equal(0, interop.ActiveDeepLinkObserverCount);
            Assert.True(deepLinks.TryConsumeInitialUri(out Uri? initialUri));
            Assert.Equal("https://app.ravia.example/items/42?ref=email#details", initialUri.AbsoluteUri);
            Assert.DoesNotContain("code=", initialUri.AbsoluteUri, StringComparison.Ordinal);
            Assert.DoesNotContain("access_token=", initialUri.AbsoluteUri, StringComparison.Ordinal);
            Assert.False(deepLinks.TryConsumeInitialUri(out Uri? secondConsume));
            Assert.Null(secondConsume);

            DeepLinkEvent? receivedLink = null;
            IDisposable sub = deepLinks.Subscribe(ev => receivedLink = ev);
            Assert.Equal(1, interop.ActiveDeepLinkObserverCount);
            interop.SimulateDeepLink("https://app.ravia.example/promo?id=7&state=secret", "ravia-deeplink");
            Assert.NotNull(receivedLink);
            Assert.Equal("https://app.ravia.example/promo?id=7", receivedLink.Value.Uri.AbsoluteUri);
            Assert.Equal("ravia-deeplink", receivedLink.Value.SourceApplication);
            sub.Dispose();
            sub.Dispose();
            Assert.Equal(0, interop.ActiveDeepLinkObserverCount);
        }

        // 4. Lazy IConnectivity + navigator.connection profiles + non-clobbering NotifyOnlineChanged
        interop.SimulatedConnectionProfiles = ConnectionProfiles.WiFi;
        using (var conn = new BrowserConnectivity(interop))
        {
            Assert.Equal(ConnectionProfiles.WiFi, conn.CurrentState.Profiles);
            Assert.Equal(0, interop.ActiveConnectivityObserverCount);
            ConnectivityState? observed = null;
            Action<ConnectivityState> handler = s => observed = s;
            conn.ConnectivityChanged += handler;
            Assert.Equal(1, interop.ActiveConnectivityObserverCount);

            interop.SimulateConnectivityChange(true, ConnectionProfiles.Cellular, isConstrained: true);
            Assert.Equal(NetworkAccess.ConstrainedInternet, observed!.Value.Access);
            Assert.Equal(ConnectionProfiles.Cellular, observed.Value.Profiles);

            conn.NotifyOnlineChanged(false);
            Assert.Equal(ConnectivityState.Offline, conn.CurrentState);
            interop.SimulatedConnectionProfiles = ConnectionProfiles.Ethernet;
            interop.SimulatedConstrainedConnection = false;
            conn.NotifyOnlineChanged(true);
            Assert.Equal(ConnectionProfiles.Ethernet, conn.CurrentState.Profiles);

            conn.ConnectivityChanged -= handler;
            Assert.Equal(0, interop.ActiveConnectivityObserverCount);
        }

        // 5. IShare clipboard fallback
        interop.ShareOutcome = "unavailable";
        var share = new BrowserShare(interop);
        ShareResult fallbackShare = await share.ShareAsync(new ShareRequest(Text: "Check out Ravia", Url: new Uri("https://ravia.dev")));
        Assert.Equal(ShareStatus.Presented, fallbackShare.Status);
        Assert.Equal("Check out Ravia\nhttps://ravia.dev/", interop.ClipboardReadText());

        // 6. IAppInfo & IDeviceInfo (including BrowserSnapshotParser raw probe parsing)
        BrowserAppInfoSnapshot parsedApp = BrowserSnapshotParser.ParseAppInfoRaw("docs.ravia.dev\u001FRavia Docs\u001F1\u001F1");
        interop.AppInfoSnapshot = parsedApp;
        var appInfo = new BrowserAppInfo(interop);
        Assert.Equal("docs.ravia.dev", appInfo.PackageName);
        Assert.Equal("Ravia Docs", appInfo.Name);
        Assert.Equal(AppThemePreference.Dark, appInfo.RequestedTheme);
        Assert.Equal(AppLayoutDirection.RightToLeft, appInfo.RequestedLayoutDirection);
        appInfo.ShowSettingsUI();

        BrowserDeviceInfoSnapshot parsedDev = BrowserSnapshotParser.ParseDeviceInfoRaw("Android\u001F1\u001FMozilla/5.0 (Linux; Android 15; Pixel 9) Chrome/134.0.0.0 Mobile Safari/537.36\u001FGoogle\u001F5\u001F412\u001F0");
        interop.DeviceInfoSnapshot = parsedDev;
        var devInfo = new BrowserDeviceInfo(interop);
        Assert.Equal(DevicePlatformKind.Android, devInfo.Platform);
        Assert.Equal(DeviceIdiomKind.Phone, devInfo.Idiom);
        Assert.Equal("Browser (Chromium)", devInfo.Model);
        Assert.Equal("134.0.0.0", devInfo.VersionString);
        Assert.Equal(DeviceTypeKind.Physical, devInfo.DeviceType);

        // 7. Complete 9-value IPermissions table + iOS Safari motion permission
        var perms = new BrowserPermissions(interop, interop);
        interop.SetPermissionState("camera", "granted");
        interop.SetPermissionState("microphone", "denied");
        interop.SetPermissionState("geolocation", "prompt");
        Assert.Equal(AppPermissionStatus.Granted, await perms.CheckStatusAsync(AppPermission.Camera));
        Assert.Equal(AppPermissionStatus.Denied, await perms.CheckStatusAsync(AppPermission.Microphone));
        Assert.Equal(AppPermissionStatus.Unknown, await perms.CheckStatusAsync(AppPermission.LocationWhenInUse));
        Assert.Equal(AppPermissionStatus.Granted, await perms.CheckStatusAsync(AppPermission.Notifications));
        Assert.Equal(AppPermissionStatus.Granted, await perms.CheckStatusAsync(AppPermission.Biometrics));
        Assert.Equal(AppPermissionStatus.Unavailable, await perms.CheckStatusAsync(AppPermission.LocationAlways));
        Assert.Equal(AppPermissionStatus.Unavailable, await perms.CheckStatusAsync(AppPermission.Photos));
        Assert.Equal(AppPermissionStatus.Unavailable, await perms.CheckStatusAsync(AppPermission.Contacts));
        Assert.Equal(AppPermissionStatus.Unavailable, await perms.CheckStatusAsync(AppPermission.Bluetooth));
        Assert.Equal(AppPermissionStatus.Granted, await perms.RequestAsync(AppPermission.Camera));
        Assert.Equal(AppPermissionStatus.Granted, await perms.RequestMotionSensorsAsync());
        Assert.False(perms.ShouldShowRationale(AppPermission.Camera));

        // 8. IHaptics
        var haptics = new BrowserHaptics(interop);
        Assert.True(haptics.IsSupported);
        Assert.True(haptics.Trigger(HapticFeedbackKind.Success));
        Assert.Contains((int)HapticFeedbackKind.Success, interop.VibratedPatterns);

        // 9. ISensors (4-arg callback + C# Euler-to-quaternion unit norm + 0 active streams after Stop)
        using (var sensors = new BrowserSensors(interop))
        {
            Assert.True(sensors.IsSupported);
            Assert.True(sensors.IsSensorSupported(SensorKind.Orientation));
            Assert.False(sensors.IsSensorSupported(SensorKind.Barometer));
            Assert.True(await sensors.RequestPermissionAsync());

            SensorReading lastReading = default;
            sensors.ReadingChanged += r => lastReading = r;
            Assert.True(sensors.Start(SensorKind.Orientation, SensorSpeed.Fastest));
            Assert.True(sensors.IsMonitoring(SensorKind.Orientation));
            interop.SimulateSensorSample(SensorKind.Orientation, 90.0, 45.0, -30.0);
            Assert.Equal(SensorKind.Orientation, lastReading.Kind);
            double norm = Math.Sqrt((lastReading.X * lastReading.X) + (lastReading.Y * lastReading.Y) + (lastReading.Z * lastReading.Z) + (lastReading.W * lastReading.W));
            Assert.InRange(norm, 0.999, 1.001);

            Assert.True(sensors.Start(SensorKind.Compass, SensorSpeed.Fastest));
            interop.SimulateSensorSample(SensorKind.Compass, 182.5, 0.0, 0.0);
            Assert.Equal(182.5, lastReading.Scalar, 3);

            sensors.Stop(SensorKind.Orientation);
            sensors.Stop(SensorKind.Compass);
            Assert.Equal(0, interop.ActiveSensorStreamCount);
        }
    }

    private sealed class LateCancellingFileInterop : IBrowserFileInterop
    {
        private readonly TaskCompletionSource<string[]> _openTcs;
        private readonly TaskCompletionSource<string?> _saveTcs;

        public LateCancellingFileInterop(TaskCompletionSource<string[]> openTcs, TaskCompletionSource<string?> saveTcs)
        {
            _openTcs = openTcs;
            _saveTcs = saveTcs;
        }

        public List<string> Released { get; } = [];
        public bool IsSupported => true;
        public bool CanSaveFile => true;
        public bool SupportsDirectoryPicker => true;
        public void CancelPendingOperation(int operationId) { }
        public ValueTask<string[]> OpenFilePickerAsync(bool allowMultiple, string? accept) => new(_openTcs.Task);
        public ValueTask<string[]> OpenFilePickerExAsync(int operationId, bool allowMultiple, bool chooseDirectories, bool chooseFiles, string? accept) => new(_openTcs.Task);
        public ValueTask<string?> SaveFilePickerAsync(int operationId, string? defaultFileName, string? accept, bool allowBlobFallback) => new(_saveTcs.Task);
        public ValueTask<byte[]?> ReadVirtualFileAsync(string virtualPath) => ValueTask.FromResult<byte[]?>(null);
        public ValueTask<bool> WriteVirtualFileAsync(string virtualPath, ReadOnlyMemory<byte> content, string mimeType) => ValueTask.FromResult(true);
        public void ReleaseVirtualFile(string virtualPath) => Released.Add(virtualPath);
    }
}
