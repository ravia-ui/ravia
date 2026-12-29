using Ravia.Bridge;
using Xunit;

namespace Ravia.Runtime.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class Wave2BEdgeCaseCoverageTests
{
    [Fact]
    public async Task UnsupportedBridge_AllM7cAndM8c1Singletons_ReturnGracefulFallbacks()
    {
        var uri = new Uri("https://ravia.dev");

        Assert.False(UnsupportedLauncher.Instance.IsSupported);
        Assert.False(await UnsupportedLauncher.Instance.CanOpenAsync(uri));
        Assert.Equal(LauncherStatus.Unavailable, (await UnsupportedLauncher.Instance.OpenAsync(uri)).Status);
        Assert.Equal(LauncherStatus.Unavailable, (await UnsupportedLauncher.Instance.OpenFileAsync("/tmp/a.txt")).Status);

        Assert.False(UnsupportedPreferences.Instance.IsSupported);
        Assert.False(UnsupportedPreferences.Instance.ContainsKey("k"));
        UnsupportedPreferences.Instance.SetString("k", "v");
        UnsupportedPreferences.Instance.SetBool("k", true);
        UnsupportedPreferences.Instance.SetInt("k", 7);
        UnsupportedPreferences.Instance.SetDouble("k", 3.5);
        Assert.Equal("def", UnsupportedPreferences.Instance.GetString("k", "def"));
        Assert.True(UnsupportedPreferences.Instance.GetBool("k", true));
        Assert.Equal(9, UnsupportedPreferences.Instance.GetInt("k", 9));
        Assert.Equal(2.5, UnsupportedPreferences.Instance.GetDouble("k", 2.5));
        UnsupportedPreferences.Instance.Remove("k");
        UnsupportedPreferences.Instance.Clear();

        Assert.False(UnsupportedConnectivity.Instance.IsSupported);
        Assert.Equal(NetworkAccess.Unknown, UnsupportedConnectivity.Instance.CurrentState.Access);
        Action<ConnectivityState> connCb = static _ => { };
        UnsupportedConnectivity.Instance.ConnectivityChanged += connCb;
        UnsupportedConnectivity.Instance.ConnectivityChanged -= connCb;

        Assert.False(UnsupportedAppInfo.Instance.IsSupported);
        Assert.Equal(string.Empty, UnsupportedAppInfo.Instance.PackageName);
        Assert.Equal(string.Empty, UnsupportedAppInfo.Instance.Name);
        Assert.Equal(string.Empty, UnsupportedAppInfo.Instance.VersionString);
        Assert.Equal(string.Empty, UnsupportedAppInfo.Instance.BuildString);
        Assert.Equal(AppThemePreference.Unspecified, UnsupportedAppInfo.Instance.RequestedTheme);
        Assert.Equal(AppLayoutDirection.LeftToRight, UnsupportedAppInfo.Instance.RequestedLayoutDirection);
        UnsupportedAppInfo.Instance.ShowSettingsUI();

        Assert.False(UnsupportedDeviceInfo.Instance.IsSupported);
        Assert.Equal(string.Empty, UnsupportedDeviceInfo.Instance.Model);
        Assert.Equal(string.Empty, UnsupportedDeviceInfo.Instance.Manufacturer);
        Assert.Equal(string.Empty, UnsupportedDeviceInfo.Instance.Name);
        Assert.Equal(string.Empty, UnsupportedDeviceInfo.Instance.VersionString);
        Assert.Equal(DevicePlatformKind.Unknown, UnsupportedDeviceInfo.Instance.Platform);
        Assert.Equal(DeviceIdiomKind.Unknown, UnsupportedDeviceInfo.Instance.Idiom);
        Assert.Equal(DeviceTypeKind.Unknown, UnsupportedDeviceInfo.Instance.DeviceType);

        Assert.False(UnsupportedPermissions.Instance.IsSupported);
        Assert.Equal(AppPermissionStatus.Unavailable, await UnsupportedPermissions.Instance.CheckStatusAsync(AppPermission.Camera));
        Assert.Equal(AppPermissionStatus.Unavailable, await UnsupportedPermissions.Instance.RequestAsync(AppPermission.Camera));
        Assert.False(UnsupportedPermissions.Instance.ShouldShowRationale(AppPermission.Camera));

        Assert.False(UnsupportedGeolocation.Instance.IsSupported);
        Assert.False(UnsupportedGeolocation.Instance.IsListening);
        Assert.Equal(GeolocationStatus.Unavailable, (await UnsupportedGeolocation.Instance.GetLastKnownLocationAsync()).Status);
        Assert.Equal(GeolocationStatus.Unavailable, (await UnsupportedGeolocation.Instance.GetLocationAsync()).Status);
        Assert.False(await UnsupportedGeolocation.Instance.StartListeningAsync());
        UnsupportedGeolocation.Instance.StopListening();
        Action<GeolocationReading> locCb = static _ => { };
        UnsupportedGeolocation.Instance.LocationChanged += locCb;
        UnsupportedGeolocation.Instance.LocationChanged -= locCb;

        Assert.False(UnsupportedSensors.Instance.IsSupported);
        Assert.False(UnsupportedSensors.Instance.IsSensorSupported(SensorKind.Accelerometer));
        Assert.False(UnsupportedSensors.Instance.IsMonitoring(SensorKind.Accelerometer));
        Assert.False(UnsupportedSensors.Instance.Start(SensorKind.Accelerometer));
        UnsupportedSensors.Instance.Stop(SensorKind.Accelerometer);
        Action<SensorReading> sensCb = static _ => { };
        UnsupportedSensors.Instance.ReadingChanged += sensCb;
        UnsupportedSensors.Instance.ReadingChanged -= sensCb;

        Assert.False(UnsupportedWakelock.Instance.IsSupported);
        Assert.False(UnsupportedWakelock.Instance.IsActive);
        UnsupportedWakelock.Instance.Acquire();
        UnsupportedWakelock.Instance.Release();
        using (UnsupportedWakelock.Instance.AcquireScope())
        {
            Assert.False(UnsupportedWakelock.Instance.IsActive);
        }

        Assert.False(UnsupportedBiometrics.Instance.IsSupported);
        Assert.Equal(BiometricAvailability.Unavailable, (await UnsupportedBiometrics.Instance.GetCapabilityAsync()).Availability);
        Assert.Equal(BiometricAuthStatus.Unavailable, (await UnsupportedBiometrics.Instance.AuthenticateAsync(new BiometricAuthRequest("Unlock"))).Status);

        Assert.False(UnsupportedWindowManager.Instance.IsSupported);
        Assert.Equal(WindowShutdownMode.OnLastWindowClose, UnsupportedWindowManager.Instance.ShutdownMode);
        Assert.Null(UnsupportedWindowManager.Instance.MainWindow);
        Assert.Empty(UnsupportedWindowManager.Instance.Windows);
        Assert.False(UnsupportedWindowManager.Instance.TryGetWindow(new WindowId(1), out IRaviaWindow? missingUnsupported));
        Assert.Null(missingUnsupported);
        Assert.Null(await UnsupportedWindowManager.Instance.OpenWindowAsync(new WindowCreateOptions(), static () => new object()));
        Action<IRaviaWindow> winCb = static _ => { };
        UnsupportedWindowManager.Instance.WindowOpened += winCb;
        UnsupportedWindowManager.Instance.WindowOpened -= winCb;
        UnsupportedWindowManager.Instance.WindowClosed += winCb;
        UnsupportedWindowManager.Instance.WindowClosed -= winCb;

        Assert.False(UnsupportedAccessibilityAnnouncer.Instance.IsSupported);
        UnsupportedAccessibilityAnnouncer.Instance.Announce("hello", AccessibilityAnnouncementPriority.Assertive);
    }

    [Fact]
    public async Task InMemoryBridge_M7c_EdgeCases_UnsupportedCancelledAndEvents()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var launcher = new InMemoryLauncher();
        launcher.RejectScheme("ftp");
        Assert.False(await launcher.CanOpenAsync(new Uri("ftp://example.com")));
        Assert.Equal(LauncherStatus.CannotOpen, (await launcher.OpenAsync(new Uri("ftp://example.com"))).Status);
        Assert.Equal(LauncherStatus.InvalidUri, (await launcher.OpenAsync(new Uri("/relative", UriKind.Relative))).Status);
        Assert.Equal(LauncherStatus.Cancelled, (await launcher.OpenAsync(new Uri("https://ravia.dev"), cts.Token)).Status);
        Assert.Equal(LauncherStatus.InvalidUri, (await launcher.OpenFileAsync("   ")).Status);
        Assert.Equal(LauncherStatus.Cancelled, (await launcher.OpenFileAsync("/tmp/a.txt", cts.Token)).Status);
        Assert.Equal(LauncherStatus.Opened, (await launcher.OpenFileAsync("/tmp/a.txt")).Status);
        Assert.Single(launcher.OpenedFiles);
        launcher.IsSupported = false;
        Assert.False(await launcher.CanOpenAsync(new Uri("https://ravia.dev")));
        Assert.Equal(LauncherStatus.Unavailable, (await launcher.OpenAsync(new Uri("https://ravia.dev"))).Status);
        Assert.Equal(LauncherStatus.Unavailable, (await launcher.OpenFileAsync("/tmp/a.txt")).Status);

        var prefs = new InMemoryPreferences();
        prefs.SetString("s", "hello", "suiteA");
        prefs.SetBool("b", true, "suiteA");
        prefs.SetInt("i", 42, "suiteA");
        prefs.SetDouble("d", 1.25, "suiteA");
        prefs.SetString("other", "keep", "suiteB");
        Assert.True(prefs.ContainsKey("s", "suiteA"));
        Assert.Equal("hello", prefs.GetString("s", null, "suiteA"));
        Assert.True(prefs.GetBool("b", false, "suiteA"));
        Assert.Equal(42, prefs.GetInt("i", 0, "suiteA"));
        Assert.Equal(1.25, prefs.GetDouble("d", 0.0, "suiteA"));
        prefs.Remove("i", "suiteA");
        Assert.Equal(-1, prefs.GetInt("i", -1, "suiteA"));
        prefs.Clear("suiteA");
        Assert.False(prefs.ContainsKey("s", "suiteA"));
        Assert.True(prefs.ContainsKey("other", "suiteB"));

        var conn = new InMemoryConnectivity();
        int connEvents = 0;
        conn.ConnectivityChanged += _ => connEvents++;
        conn.SetState(conn.CurrentState);
        Assert.Equal(0, connEvents);
        conn.SetState(new ConnectivityState(NetworkAccess.None, ConnectionProfiles.None));
        Assert.Equal(1, connEvents);

        var appInfo = new InMemoryAppInfo();
        appInfo.ShowSettingsUI();
        Assert.Equal(1, appInfo.ShowSettingsCallCount);
        Assert.Equal("dev.ravia.inmemory", appInfo.PackageName);

        var deviceInfo = new InMemoryDeviceInfo();
        Assert.Equal(DevicePlatformKind.MacOS, deviceInfo.Platform);
        Assert.Equal(DeviceIdiomKind.Desktop, deviceInfo.Idiom);
        Assert.Equal(DeviceTypeKind.Virtual, deviceInfo.DeviceType);

        var perms = new InMemoryPermissions();
        perms.SetRationale(AppPermission.LocationWhenInUse, true);
        Assert.True(perms.ShouldShowRationale(AppPermission.LocationWhenInUse));
        perms.SetRationale(AppPermission.LocationWhenInUse, false);
        Assert.False(perms.ShouldShowRationale(AppPermission.LocationWhenInUse));
        Assert.Equal(AppPermissionStatus.Denied, await perms.CheckStatusAsync(AppPermission.Camera, cts.Token));
        Assert.Equal(AppPermissionStatus.Denied, await perms.RequestAsync(AppPermission.Camera, cts.Token));
        perms.SetRequestResult(AppPermission.Camera, AppPermissionStatus.Restricted);
        Assert.Equal(AppPermissionStatus.Restricted, await perms.RequestAsync(AppPermission.Camera));
        perms.IsSupported = false;
        Assert.Equal(AppPermissionStatus.Unavailable, await perms.CheckStatusAsync(AppPermission.Camera));
        Assert.Equal(AppPermissionStatus.Unavailable, await perms.RequestAsync(AppPermission.Camera));

        var geo = new InMemoryGeolocation();
        var reading = new GeolocationReading(52.23, 21.01, 5.0, 100.0, 0.0, 0.0, DateTimeOffset.UtcNow);
        Assert.Equal(GeolocationStatus.Timeout, (await geo.GetLastKnownLocationAsync()).Status);
        Assert.Equal(GeolocationStatus.Timeout, (await geo.GetLocationAsync()).Status);
        Assert.Equal(GeolocationStatus.Cancelled, (await geo.GetLastKnownLocationAsync(cts.Token)).Status);
        Assert.Equal(GeolocationStatus.Cancelled, (await geo.GetLocationAsync(default, cts.Token)).Status);
        Assert.False(await geo.StartListeningAsync(default, cts.Token));
        geo.SimulateLocation(reading);
        Assert.Equal(GeolocationStatus.Ok, (await geo.GetLastKnownLocationAsync()).Status);
        Assert.Equal(GeolocationStatus.Ok, (await geo.GetLocationAsync()).Status);
        int locEvents = 0;
        geo.LocationChanged += _ => locEvents++;
        Assert.True(await geo.StartListeningAsync());
        geo.SimulateLocation(reading);
        Assert.Equal(1, locEvents);
        geo.StopListening();
        geo.EnqueueResult(new GeolocationResult(GeolocationStatus.Ok, reading));
        Assert.Equal(GeolocationStatus.Ok, (await geo.GetLocationAsync()).Status);
        geo.IsSupported = false;
        Assert.Equal(GeolocationStatus.Unavailable, (await geo.GetLastKnownLocationAsync()).Status);
        Assert.Equal(GeolocationStatus.Unavailable, (await geo.GetLocationAsync()).Status);
        Assert.False(await geo.StartListeningAsync());

        var sensors = new InMemorySensors();
        int sensorEvents = 0;
        sensors.ReadingChanged += _ => sensorEvents++;
        sensors.SimulateReading(new SensorReading(SensorKind.Gyroscope, 1f, 2f, 3f, 0f, 1L));
        Assert.Equal(0, sensorEvents);
        Assert.True(sensors.Start(SensorKind.Gyroscope));
        sensors.SimulateReading(new SensorReading(SensorKind.Gyroscope, 1f, 2f, 3f, 0f, 1L));
        Assert.Equal(1, sensorEvents);
        sensors.SetSensorSupported(SensorKind.Gyroscope, false);
        Assert.False(sensors.IsMonitoring(SensorKind.Gyroscope));
        Assert.False(sensors.Start(SensorKind.Gyroscope));
        sensors.SetSensorSupported(SensorKind.Gyroscope, true);
        sensors.Stop(SensorKind.Gyroscope);

        var wakelock = new InMemoryWakelock();
        wakelock.Release(); // unmatched release is safe no-op
        Assert.Equal(0, wakelock.ReferenceCount);
        wakelock.IsSupported = false;
        wakelock.Acquire();
        Assert.False(wakelock.IsActive);
        wakelock.IsSupported = true;
        using (wakelock.AcquireScope())
        {
            Assert.Equal(1, wakelock.ReferenceCount);
        }

        Assert.False(wakelock.IsActive);

        var bio = new InMemoryBiometrics();
        Assert.Equal(BiometricAuthStatus.UserCancelled, (await bio.AuthenticateAsync(new BiometricAuthRequest("Unlock"), cts.Token)).Status);
        Assert.Equal(BiometricAuthStatus.InvalidRequest, (await bio.AuthenticateAsync(new BiometricAuthRequest("   "))).Status);
        bio.Capability = new BiometricCapability(BiometricAvailability.NotEnrolled, BiometricKind.None, false);
        Assert.Equal(BiometricAuthStatus.Unavailable, (await bio.AuthenticateAsync(new BiometricAuthRequest("Unlock"))).Status);
        bio.IsSupported = false;
        Assert.Equal(BiometricAvailability.Unavailable, (await bio.GetCapabilityAsync()).Availability);
        Assert.Equal(BiometricAuthStatus.Unavailable, (await bio.AuthenticateAsync(new BiometricAuthRequest("Unlock"))).Status);
    }

    [Fact]
    public async Task InMemoryWindowManager_AndWindow_EdgeCases_BoundsConstraintsEventsAndGuards()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var mgr = new InMemoryWindowManager();
        Assert.True(await mgr.RequestQuitAsync());
        Assert.True(mgr.HasExited);

        // OpenWindowAsync when unsupported or cancelled returns null.
        mgr.IsSupported = false;
        Assert.Null(await mgr.OpenWindowAsync(new WindowCreateOptions(), static () => new object()));
        mgr.IsSupported = true;
        Assert.Null(await mgr.OpenWindowAsync(new WindowCreateOptions(), static () => new object(), cts.Token));

        // OpenWindowAsync when empty creates MainWindow automatically.
        IRaviaWindow? first = await mgr.OpenWindowAsync(
            new WindowCreateOptions(
                Title: "First",
                LogicalWidth: 100f,
                LogicalHeight: 900f,
                MinLogicalWidth: 300f,
                MinLogicalHeight: 200f,
                MaxLogicalWidth: 900f,
                MaxLogicalHeight: 700f,
                TitleBarStyle: WindowTitleBarStyle.InsetCustom,
                EnableFileDrop: true,
                CloseOnUnhandledEscape: false),
            static () => "payload");
        var main = Assert.IsType<InMemoryRaviaWindow>(first);
        Assert.Same(main, mgr.MainWindow);
        Assert.Equal("payload", main.Content);
        Assert.Equal(300f, main.LogicalBounds.Width);
        Assert.Equal(700f, main.LogicalBounds.Height);
        Assert.Equal(28f, main.TitleBarInsetHeight);
        Assert.True(mgr.TryGetWindow(main.Id, out IRaviaWindow? found));
        Assert.Same(main, found);
        Assert.False(mgr.TryGetWindow(new WindowId(999), out IRaviaWindow? missingWindow));
        Assert.Null(missingWindow);

        // Mutations, constraints, presentation states, focus, drag, file drop, Escape false.
        var states = new List<WindowState>();
        main.StateChanged += states.Add;
        main.SetTitle("Renamed");
        Assert.Equal("Renamed", main.Title);
        main.SetPosition(50f, 60f);
        Assert.Equal(50f, main.LogicalBounds.X);
        Assert.Equal(60f, main.LogicalBounds.Y);
        main.SetSize(1200f, 100f);
        Assert.Equal(900f, main.LogicalBounds.Width);
        Assert.Equal(200f, main.LogicalBounds.Height);
        main.SetConstraints(new WindowConstraints(MinWidth: 400f, MinHeight: 250f, MaxWidth: 800f, MaxHeight: 600f));
        Assert.Equal(800f, main.LogicalBounds.Width);
        Assert.Equal(250f, main.LogicalBounds.Height);
        main.Minimize();
        main.Minimize(); // idempotent
        main.Maximize();
        main.SetFullscreen(true);
        Assert.Equal(0f, main.TitleBarInsetHeight);
        main.SetFullscreen(false);
        Assert.Equal(28f, main.TitleBarInsetHeight);
        main.Restore();
        Assert.Equal(new[] { WindowState.Minimized, WindowState.Maximized, WindowState.Fullscreen, WindowState.Normal }, states);
        main.Focus();
        main.BeginDrag();
        Assert.Equal(1, main.FocusCount);
        Assert.Equal(1, main.BeginDragCount);
        Assert.False(await main.SimulateUnhandledEscapeAsync());

        int drops = 0;
        main.FileDropped += _ => drops++;
        main.SimulateFileDrop(new FileDropEvent(FileDropPhase.Drop, 10f, 10f, ["/tmp/file.txt"]));
        Assert.Equal(1, drops);

        // Re-entrant async guard on single window + coordinated close re-entrancy.
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var asyncGuard = new DelegateWindowCloseGuard(static () => false, _ => new ValueTask<bool>(gate.Task));
        var child = Assert.IsType<InMemoryRaviaWindow>(await mgr.OpenWindowAsync(
            new WindowCreateOptions(Title: "Child", CloseGuard: asyncGuard, CloseOnUnhandledEscape: true),
            static () => new object()));
        ValueTask<bool> pendingClose = child.CloseAsync();
        Assert.False(await child.CloseAsync()); // re-entrant while in-flight
        gate.SetResult(false);
        Assert.False(await pendingClose);
        Assert.False(child.IsClosed);

        // Force close main under OnMainWindowClose tears down child and marks HasExited.
        mgr.ShutdownMode = WindowShutdownMode.OnMainWindowClose;
        Assert.True(await main.CloseAsync(force: true));
        Assert.True(main.IsClosed);
        Assert.True(child.IsClosed);
        Assert.True(mgr.HasExited);
        Assert.True(await main.CloseAsync()); // already closed

        // Closed window mutations are no-ops.
        main.SetTitle("Ignored");
        main.SetPosition(1f, 2f);
        main.SetSize(1f, 2f);
        main.SetConstraints(default);
        main.Focus();
        main.BeginDrag();
        main.SimulateFileDrop(new FileDropEvent(FileDropPhase.Drop, 0f, 0f, ["/tmp/ignored.txt"]));
        Assert.Equal("Renamed", main.Title);
        Assert.Equal(1, drops);

        var announcer = new InMemoryAccessibilityAnnouncer();
        announcer.Announce("   ");
        Assert.Empty(announcer.Announcements);
        announcer.Announce("Saved", AccessibilityAnnouncementPriority.Polite);
        Assert.Single(announcer.Announcements);
        announcer.IsSupported = false;
        announcer.Announce("Ignored");
        Assert.Single(announcer.Announcements);
        announcer.Clear();
        Assert.Empty(announcer.Announcements);
    }

    [Fact]
    public void AccessibilityMetadataTable_M8c1_ResizeRebasePruneRollbackReleaseAndClear()
    {
        var table = new AccessibilityMetadataTable();
        var compA = new ComponentId(10);
        var compB = new ComponentId(20);

        // NoneIndex / empty-table guards.
        table.SetStateAndHeadingLevel(compA, 1u, ElementNode.NoneIndex, AccessibilityStates.Disabled, 2, 1u);
        table.SetStateAndHeadingLevel(compA, 1u, 1u, AccessibilityStates.None, 0, 1u);
        table.SetTableInfo(compA, 1u, ElementNode.NoneIndex, new AccessibilityTableCellInfo(0, 0, 1, 1, 2, 2), 1u);
        table.SetFocusScope(compA, 1u, ElementNode.NoneIndex, FocusScopeMode.Directional2D, 1u);
        table.SetFocusScope(compA, 1u, 1u, FocusScopeMode.None, 1u);
        Assert.False(table.IsNodeDisabled(ElementNode.NoneIndex));
        Assert.False(table.IsNodeDisabled(1u));
        Assert.False(table.TryGetV2MetadataForNode(ElementNode.NoneIndex, out _, out _, out _, out _));
        Assert.False(table.TryGetFocusScopeForNode(ElementNode.NoneIndex, out _));
        table.UnregisterPredictiveBack(0);
        table.UnregisterPredictiveBack(99);
        Assert.False(table.HasActivePredictiveBackHandler());
        Assert.False(table.TryGetTopPredictiveBackHandler(out _, out _));

        // Force array growth beyond InitialV2Capacity (16) for both V2 and FocusScope slots.
        for (uint i = 1; i <= 18; i++)
        {
            table.SetStateAndHeadingLevel(compA, i, i, AccessibilityStates.Disabled | AccessibilityStates.Modal, (byte)(i + 5), 1u);
            table.SetFocusScope(compA, i, i + 100u, FocusScopeMode.Trap | FocusScopeMode.Directional2D, 1u);
        }

        Assert.True(table.IsNodeDisabled(18u));
        Assert.False(table.IsNodeDisabled(999u));
        Assert.True(table.TryGetV2MetadataForNode(18u, out AccessibilityStates states, out byte heading, out _, out _));
        Assert.Equal((byte)6, heading); // clamped to 6
        Assert.True((states & AccessibilityStates.Modal) != 0);
        Assert.True(table.TryGetFocusScopeForNode(118u, out FocusScopeMode mode));
        Assert.Equal(FocusScopeMode.Trap | FocusScopeMode.Directional2D, mode);
        Assert.False(table.TryGetFocusScopeForNode(999u, out _));

        // Reset existing V2 slot to None/0.
        table.SetStateAndHeadingLevel(compA, 1u, 1u, AccessibilityStates.None, 0, 1u);
        Assert.False(table.TryGetV2MetadataForNode(1u, out _, out _, out _, out _));

        // Table info + PredictiveBack resize (>4 entries), disabled skip, and middle removal.
        table.SetTableInfo(compB, 50u, 50u, new AccessibilityTableCellInfo(1, 2, 1, 1, 4, 4), 1u);
        Assert.True(table.TryGetV2MetadataForNode(50u, out _, out _, out bool hasTable, out AccessibilityTableCellInfo cell));
        Assert.True(hasTable);
        Assert.Equal(2, cell.ColumnIndex);

        var h1 = new StubPredictiveBack(true);
        var h2 = new StubPredictiveBack(false);
        var h3 = new StubPredictiveBack(true);
        var h4 = new StubPredictiveBack(true);
        var h5 = new StubPredictiveBack(false);
        int id1 = table.RegisterPredictiveBack(compA, h1);
        int id2 = table.RegisterPredictiveBack(compA, h2);
        int id3 = table.RegisterPredictiveBack(compB, h3);
        int id4 = table.RegisterPredictiveBack(compB, h4);
        int id5 = table.RegisterPredictiveBack(compB, h5);
        Assert.Equal(5, table.PredictiveBackCount);
        Assert.True(table.HasActivePredictiveBackHandler());
        Assert.True(table.TryGetTopPredictiveBackHandler(out ComponentId topOwner, out IPredictiveBackHandler? topHandler));
        Assert.Equal(compB, topOwner);
        Assert.Same(h4, topHandler);
        table.UnregisterPredictiveBack(id2); // middle removal
        table.UnregisterPredictiveBack(9999); // unknown id
        Assert.Equal(4, table.PredictiveBackCount);
        _ = (id1, id3, id4, id5);

        // Rebase (in-bounds & out-of-bounds -> NoneIndex).
        table.RebaseForComponent(compA, 10L, 2u);
        Assert.True(table.IsNodeDisabled(28u));
        Assert.True(table.TryGetFocusScopeForNode(128u, out _));
        table.RebaseForComponent(compA, -1000L, 2u); // underflow clamps to NoneIndex

        // RollbackNodesFrom (frame 0 no-op, then frame 2 rollback).
        table.RollbackNodesFrom(0u, 0u);
        table.SetStateAndHeadingLevel(compB, 60u, 60u, AccessibilityStates.Expanded, 0, 2u);
        table.SetFocusScope(compB, 60u, 60u, FocusScopeMode.Directional2D, 2u);
        table.RollbackNodesFrom(55u, 2u);
        Assert.False(table.TryGetV2MetadataForNode(60u, out _, out _, out _, out _));
        Assert.False(table.TryGetFocusScopeForNode(60u, out _));

        // PruneUnvisited (frame 0 no-op, then frame 3 prunes stale frame-1/2 slots while keeping predictive back).
        table.PruneUnvisited(0u);
        table.PruneUnvisited(3u);
        Assert.Equal(0, table.FocusScopeCount);
        Assert.Equal(4, table.PredictiveBackCount);

        // ReleaseForComponent cleans owned predictive back + slots; Clear empties everything.
        table.SetStateAndHeadingLevel(compB, 70u, 70u, AccessibilityStates.Selected, 3, 3u);
        table.SetFocusScope(compB, 70u, 70u, FocusScopeMode.Trap, 3u);
        table.ReleaseForComponent(compB);
        Assert.Equal(1, table.PredictiveBackCount);
        Assert.Equal(0, table.FocusScopeCount);
        table.Clear();
        Assert.Equal(0, table.PredictiveBackCount);
    }


    private sealed class StubPredictiveBack(bool active) : IPredictiveBackHandler
    {
        public bool CanHandlePredictiveBack => active;
        public void OnPredictiveBackStarted(in PredictiveBackEvent e) { }
        public void OnPredictiveBackProgressed(in PredictiveBackEvent e) { }
        public void OnPredictiveBackCancelled() { }
        public bool OnPredictiveBackCommitted() => active;
    }

}
