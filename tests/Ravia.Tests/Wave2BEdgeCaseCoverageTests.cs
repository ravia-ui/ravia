using Ravia.Bridge;
using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Targeted Wave 2B edge-case and fallback-contract tests across M7c/M8c.1 bridges,
/// <see cref="AccessibilityMetadataTable"/> v2 table lifecycle, <see cref="MacOsBridgeBuilderExtensions"/>,
/// and default host/scene interface contracts.
/// </summary>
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

    [Fact]
    public void MacOsBridgeBuilderExtensions_ApplyToHost_RegistersAll11CapabilitiesOnMacOs()
    {
        var builder = RaviaAppBuilder.Create()
            .UseMacOsLauncher()
            .UseMacOsPreferences()
            .UseMacOsConnectivity()
            .UseMacOsAppInfo()
            .UseMacOsDeviceInfo()
            .UseMacOsPermissions()
            .UseMacOsGeolocation()
            .UseMacOsSensors()
            .UseMacOsWakelock()
            .UseMacOsBiometrics()
            .UseMacOsAccessibilityAnnouncer()
            .UseRoot<MinimalBoxComponent>();

        RaviaAppConfiguration config = builder.BuildConfiguration();
        using var services = new RaviaBridgeServices();
        var hostContext = new MinimalBridgeHostContext();
        using var externalTextures = new ExternalTextureHost(static action =>
        {
            action();
            return true;
        });
        var disposables = new List<IDisposable>();

        _ = config.ApplyToHost(hostContext, services, externalTextures, disposables);

        if (OperatingSystem.IsMacOS())
        {
            Assert.True(services.TryGetService<ILauncher>(out ILauncher? sLauncher));
            Assert.True(services.TryGetService<IPreferences>(out IPreferences? sPrefs));
            Assert.True(services.TryGetService<IConnectivity>(out IConnectivity? sConn));
            Assert.True(services.TryGetService<IAppInfo>(out IAppInfo? sAppInfo));
            Assert.True(services.TryGetService<IDeviceInfo>(out IDeviceInfo? sDevInfo));
            Assert.True(services.TryGetService<IPermissions>(out IPermissions? sPerms));
            Assert.True(services.TryGetService<IGeolocation>(out IGeolocation? sGeo));
            Assert.True(services.TryGetService<ISensors>(out ISensors? sSensors));
            Assert.True(services.TryGetService<IWakelock>(out IWakelock? sWake));
            Assert.True(services.TryGetService<IBiometrics>(out IBiometrics? sBio));
            Assert.True(services.TryGetService<IAccessibilityAnnouncer>(out IAccessibilityAnnouncer? sAnn));
            Assert.NotNull(sLauncher);
            Assert.NotNull(sPrefs);
            Assert.NotNull(sConn);
            Assert.NotNull(sAppInfo);
            Assert.NotNull(sDevInfo);
            Assert.NotNull(sPerms);
            Assert.NotNull(sGeo);
            Assert.NotNull(sSensors);
            Assert.NotNull(sWake);
            Assert.NotNull(sBio);
            Assert.NotNull(sAnn);
        }

        for (int i = 0; i < disposables.Count; i++)
        {
            disposables[i].Dispose();
        }
    }

    [Fact]
    public void NativeWindowBackend_AndRaviaScene_DefaultInterfaceMethods_AreSafeNoOps()
    {
        using var backendImpl = new MinimalWindowBackend();
        INativeWindowBackend backend = backendImpl;

        Assert.Null(backend.NativeHostBackend);
        backend.SetInteractiveCallbacks(null, static (_, _) => true, null, null, null);
        backend.SetImeTarget(null);
        backend.DiscardImeMarkedText();
        backend.SetAccessibilityTarget(null);
        backend.NotifyAccessibilityChanged(AccessibilityNotificationKind.LayoutChanged);
        bool ran = false;
        backend.PostMainThreadAction(() => ran = true);
        Assert.True(ran);
        backend.SetLifecycleCallbacks(null, null);
        backend.SetCursor(CursorStyle.Pointer);
        backend.SetExtendedInputCallbacks(null, null, null, null, null);
        Assert.Equal(AccessibilityPreferences.Default, backend.CurrentAccessibilityPreferences);
        backend.SetAccessibilityPreferencesCallback(null);
        backend.SetFileDropCallback(null);
        Assert.Equal(0f, backend.TitleBarInsetHeight);
        Assert.Equal(WindowState.Normal, backend.WindowState);
        Assert.Equal(new WindowBounds(0f, 0f, 800f, 600f), backend.LogicalBounds);
        backend.SetTitle("T");
        backend.SetPosition(1f, 2f);
        backend.SetConstraints(default);
        backend.Minimize();
        backend.Maximize();
        backend.Restore();
        backend.SetFullscreen(true);
        backend.Focus();
        backend.BeginDrag();

        using var arena = new FrameArena();
        IRaviaScene scene = new MinimalScene();
        SceneInvalidation inv = default;

        Assert.True(scene.EnableThemeToggleKey);
        Assert.False(scene.HasPendingUpdates);
        Assert.False(scene.HasActiveAnimations);
        Assert.False(scene.HasActiveColorAnimations);
        scene.OnThemePaletteSwapped();
        scene.UnmountScene();
        Assert.False(scene.HasGpuViewports);
        Assert.False(scene.HasPendingViewportRedraws);
        Assert.False(scene.HasActiveViewportAnimations);
        Assert.False(scene.HasVideos);
        Assert.False(scene.HasPendingVideoRedraws);
        Assert.False(scene.HasVideosNeedingPrepare);
        Assert.False(scene.HasActiveVideoPlayback);
        Assert.False(scene.HasNativeHosts);
        Assert.False(scene.HasVisibleNativeHosts);
        Assert.False(scene.HasRawPointerMoveCapture);
        Assert.False(scene.HasPendingEdgePan);
        Assert.False(scene.HasActiveEdgePan);
        Assert.False(scene.HasPendingHorizontalPan);
        Assert.False(scene.HasActiveHorizontalPan);
        Assert.False(scene.HasPendingEagerPan);
        Assert.False(scene.HasActivePan);
        Assert.False(scene.HasPendingDrag);
        Assert.False(scene.HasActiveDrag);
        Assert.Equal(-1f, scene.NextGestureTimerDelaySeconds);
        Assert.False(scene.CanHandleBack(arena));
        Assert.False(scene.OnBack(arena, ref inv));
        Assert.Equal(0, scene.PendingImageDecodeCount);
        Assert.False(scene.NeedsInitialLayoutSettle(arena));
        Assert.False(scene.HasPendingPostLayoutSettle);
        Assert.False(scene.HasLayoutSettleWaiters);
        Assert.False(scene.HasAnyFlipLayoutTargets);
        Assert.False(scene.HasCurrentFrameFlipLayoutTargets);
        scene.ApplyPostLayoutFlip(arena);
        scene.ApplyPostLayoutHero(arena);
        scene.RestorePostLayoutHero(arena);
        scene.OnAccessibilityPreferencesChanged(AccessibilityPreferences.Default, ref inv);
        scene.ConfigureFocusRingMode(default);
        scene.SetUseNativeTextInputOverlayForCapture(false, ref inv);
        Assert.False(scene.OnKeyDown(KeyCode.Enter, KeyModifiers.None, ref inv, arena));
        Assert.False(scene.OnKeyDown(KeyCode.Enter, KeyModifiers.None, ref inv, arena, isRepeat: true));
        Assert.False(scene.OnKeyUp(KeyCode.Enter, KeyModifiers.None, ref inv, arena));
        Assert.False(scene.OnModifiersChanged(KeyModifiers.None, ref inv));
        Assert.False(scene.HasMatchingShortcut(KeyCode.Enter, KeyModifiers.None, false, arena));
        Assert.False(scene.OnPinchEvent(default, arena, ref inv));
        Assert.False(scene.TickGestureTimers(arena, 0.016f, ref inv));
        Assert.Equal(CursorStyle.Default, scene.ResolveCursor(arena, 0f, 0f));
        Assert.False(scene.OnTextInput("a"u8, arena, ref inv));
        Assert.False(scene.TryGetImeCaretRect(out _, out _, out _, out _));
        Assert.False(scene.TryGetImeSelectionUtf16(out _, out _));
        Assert.False(scene.TryGetImeMarkedRangeUtf16(out _, out _));
        Assert.False(scene.TryCopyImeSubstringUtf8(0, 1, Span<byte>.Empty, out _, out _, out _));
        Assert.False(scene.OnImeSetMarkedText("a"u8, 0, 0, 0, 0, ref inv));
        Assert.False(scene.OnImeCommitText("a"u8, 0, 0, ref inv));
        Assert.False(scene.OnImeUnmarkText(ref inv));
        scene.SetDiscardImeHandler(null);
        scene.AttachPlatformServices(null, null);
        scene.AttachPlatformServices(null, null, null);
        scene.AttachBridge(null);
        scene.AttachViewportManager(null);
        Assert.False(scene.TickGpuViewports(0.016f));
        scene.PrepareGpuViewports(arena);
        scene.RestoreViewportDirtyAfterFailedRedraw();
        scene.PurgeGpuViewports(false);
        scene.NotifyGpuDeviceLost();
        scene.AttachVideoManager(null);
        scene.AttachNativeHostManager(null);
        Assert.False(scene.TickVideos(0.016f));
        scene.PrepareVideos(arena);
        scene.RestoreVideoDirtyAfterFailedRedraw();
        scene.PurgeVideos(false);
        scene.NotifyVideoDeviceLost();
        Assert.False(scene.SyncNativeHosts(arena));
        scene.HideNativeHosts();
        Assert.Equal(1, scene.BuildAccessibilityTree(arena, 1u).Nodes.Length);
        scene.GetFocusedAccessibilityTarget(out uint fComp, out uint fKey);
        Assert.Equal(0u, fComp);
        Assert.Equal(0u, fKey);
        Assert.False(scene.OnAccessibilityPress(0u, 0u, 0, arena, ref inv));
        Assert.False(scene.OnAccessibilityAdjust(0u, 0u, 0, true, arena, ref inv));
        Assert.False(scene.OnAccessibilityFocus(0u, 0u, arena, ref inv));
        Assert.False(scene.OnAccessibilitySetValue(0u, 0u, "x", arena, ref inv));
        Assert.False(scene.OnAccessibilitySetSelectedTextRange(0u, 0u, 0, 0, arena, ref inv));
        Assert.False(scene.OnPointerEvent(default, arena, ref inv));
        scene.OnWindowResignKey(ref inv);
        Assert.False(scene.OnTouchFling(0f, 0f, 0f, 0f, arena, ref inv));
        Assert.False(scene.OnTouchDownStopScrollMomentum(0f, 0f, arena, ref inv));
        scene.OnLifecycleChanged(default, ref inv);
        scene.OnMemoryPressure(default, ref inv);
        scene.TrimImageCache(false);
        scene.SetUseNativeTextInputOverlay(false);
        scene.SetSuppressNativeOverlayActivation(false, ref inv);
        scene.SetActiveNativeOverlayTarget(0u, 0u, ref inv);
        scene.SetScrollPhysicsProfile(default);
        Assert.False(scene.TryGetNativeTextInputOverlaySpec(default, out _));
        Assert.False(scene.TryGetNativeTextInputOverlaySpec(default, out _, out _));
        Assert.False(scene.IsCustomMobileTextInputTarget(0u, 0u));
        Assert.False(scene.TryGetFocusedTextInputTextAndPlaceholder(out _, out _));
        Assert.False(scene.OnNativeOverlayEdit(0u, 0u, "x"u8, 0, 0, out _, ref inv));
        Assert.False(scene.OnNativeOverlaySelectionChanged(0u, 0u, 0, 0, ref inv));
        Assert.False(scene.OnNativeOverlayBlur(0u, 0u, ref inv));
        Assert.False(scene.OnNativeOverlaySubmit(0u, 0u, ref inv));
        Assert.False(scene.TickAnimations(0.016f, ref inv));
        scene.OnAfterRender(arena);
        scene.AttachWakeup(null);
        scene.DetachWakeup();
        Assert.False(scene.OnPredictiveBack(new PredictiveBackEvent(PredictiveBackPhase.Started, 0f, 0f, 0f, PredictiveBackEdge.Left), arena, ref inv));
        Assert.False(scene.HasInteractiveHitAt(arena, 0f, 0f));
    }

    [Fact]
    public void CustomScrollView_WithOffScreenVirtualizeGrid_InsideDisplayNone_SettlesToZeroIdleFrames()
    {
        using RaviaTestHost<DisplayNoneSliverHost> host = RaviaTestHost.Create(
            new DisplayNoneSliverHost(),
            new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 680f });
        _ = host.PumpAndSettle();
        Assert.True(host.Controller.TotalPresentedFrames <= 4, $"Expected hidden DisplayNone sliver host to settle quickly, rendered {host.Controller.TotalPresentedFrames} frames.");
        Assert.False(host.Controller.IsDirty);
        Assert.Equal(FrameStepKind.Idle, host.Controller.StepIfDirty().Kind);
    }

    [Fact]
    public async Task TimeSelector_ColonAndAmPm_AlignOnExactValueBoxCenterline_AndSupportManualDigitEntryZeroGc()
    {
        // 1. Verify exact vertical alignment (top, height, and centerline) of Hour, ":", Min, and AM/PM
        //    at both Pointer and Touch modalities + 0 VisualLinter issues.
        using RaviaTestHost<TimeSelectorManualHost> host = RaviaTestHost.Create(
            new TimeSelectorManualHost { Selected = new TimeOnly(14, 30), Use24Hour = false },
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 320f });
        _ = host.PumpAndSettle();

        foreach ((float w, float h, InputModality mod) in new[]
                 {
                     (600f, 320f, InputModality.Pointer),
                     (390f, 320f, InputModality.Touch),
                 })
        {
            await host.SetViewportAsync(w, h, modality: mod);
            _ = host.PumpAndSettle();

            UiElementRef? hourBox = await host.FindByAriaLabelAsync("Hour");
            UiElementRef? minBox = await host.FindByAriaLabelAsync("Minute");
            UiElementRef? colon = await host.FindByTextAsync(":");
            UiElementRef? period = await host.FindByAriaLabelAsync("Toggle AM or PM");

            Assert.NotNull(hourBox);
            Assert.NotNull(minBox);
            Assert.NotNull(colon);
            Assert.NotNull(period);

            float hourCenterY = hourBox.Bounds.Y + (hourBox.Bounds.Height * 0.5f);
            float minCenterY = minBox.Bounds.Y + (minBox.Bounds.Height * 0.5f);
            float colonCenterY = colon.Bounds.Y + (colon.Bounds.Height * 0.5f);
            float periodCenterY = period.Bounds.Y + (period.Bounds.Height * 0.5f);

            Assert.InRange(MathF.Abs(hourBox.Bounds.Y - minBox.Bounds.Y), 0f, 0.5f);
            Assert.InRange(MathF.Abs(hourBox.Bounds.Y - period.Bounds.Y), 0f, 0.5f);
            Assert.InRange(MathF.Abs(hourBox.Bounds.Height - period.Bounds.Height), 0f, 0.5f);
            Assert.InRange(MathF.Abs(hourCenterY - minCenterY), 0f, 0.5f);
            Assert.InRange(MathF.Abs(hourCenterY - colonCenterY), 0f, 1.0f);
            Assert.InRange(MathF.Abs(hourCenterY - periodCenterY), 0f, 0.5f);

            VisualLintReport lint = host.RunVisualLint();
            Assert.False(lint.HasViolations, $"TimeSelector lint failed ({mod}):\n{lint.FormatSummary()}");
        }

        // 2. Double-click Hour -> enters manual edit mode ("__"), type '1' ("1_"), Backspace ("__"), type '1','1' -> 11:30 PM (23:30).
        await host.SetViewportAsync(600f, 320f, modality: InputModality.Pointer);
        _ = host.PumpAndSettle();

        UiElementRef? hourEl = await host.FindByAriaLabelAsync("Hour");
        UiElementRef? minEl = await host.FindByAriaLabelAsync("Minute");
        Assert.NotNull(hourEl);
        Assert.NotNull(minEl);
        float hx = hourEl.Bounds.X + (hourEl.Bounds.Width * 0.5f);
        float hy = hourEl.Bounds.Y + (hourEl.Bounds.Height * 0.5f);
        float mx = minEl.Bounds.X + (minEl.Bounds.Width * 0.5f);
        float my = minEl.Bounds.Y + (minEl.Bounds.Height * 0.5f);

        DoubleClickAt(host, hx, hy);
        Assert.True(host.Root.SelectorRef!.IsEditingManually);
        Assert.NotNull(await host.FindByTextAsync("__"));

        _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.NotNull(await host.FindByTextAsync("1_"));

        _ = host.Controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.NotNull(await host.FindByTextAsync("__"));

        _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.False(host.Root.SelectorRef.IsEditingManually);
        Assert.Equal(new TimeOnly(23, 30), host.Root.Selected); // 11:30 PM preserved

        // 'A' switches to AM (11:30 AM), 'P' switches back to PM (11:30 PM).
        _ = host.Controller.HandleKeyDown(KeyCode.A, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(11, 30), host.Root.Selected);
        _ = host.Controller.HandleKeyDown(KeyCode.P, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(23, 30), host.Root.Selected);

        // Single-click Minute -> type '4','5' -> 23:45; type '7' -> immediate auto-commit 23:07.
        ClickAt(host, mx, my);
        _ = host.Controller.HandleKeyDown(KeyCode.Digit4, KeyModifiers.None);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Digit5, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(23, 45), host.Root.Selected);

        _ = host.Controller.HandleKeyDown(KeyCode.Digit7, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(23, 7), host.Root.Selected);

        // 1-digit entry committed via Enter ('2' + Enter -> 23:02) and via Blur ('3' + click Hour -> 23:03).
        _ = host.Controller.HandleKeyDown(KeyCode.Digit2, KeyModifiers.None);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Enter, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(23, 2), host.Root.Selected);

        _ = host.Controller.HandleKeyDown(KeyCode.Digit3, KeyModifiers.None);
        _ = host.PumpAndSettle();
        ClickAt(host, hx, hy);
        Assert.Equal(new TimeOnly(23, 3), host.Root.Selected);

        // Escape cancels pending manual entry without altering value.
        DoubleClickAt(host, hx, hy);
        _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.False(host.Root.SelectorRef.IsEditingManually);
        Assert.Equal(new TimeOnly(23, 3), host.Root.Selected);

        // 3. 24-hour mode + steady-state 0 B GC across manual double-click & digit entry.
        host.Root.Use24Hour = true;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();

        UiElementRef? hour24El = await host.FindByAriaLabelAsync("Hour");
        Assert.NotNull(hour24El);
        float h24x = hour24El.Bounds.X + (hour24El.Bounds.Width * 0.5f);
        float h24y = hour24El.Bounds.Y + (hour24El.Bounds.Height * 0.5f);

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            DoubleClickAt(host, h24x, h24y);
            _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
            _ = host.PumpAndSettle();
            _ = host.Controller.HandleKeyDown(KeyCode.Digit8, KeyModifiers.None);
            _ = host.PumpAndSettle();
            DoubleClickAt(host, h24x, h24y);
            _ = host.Controller.HandleKeyDown(KeyCode.Digit0, KeyModifiers.None);
            _ = host.PumpAndSettle();
            _ = host.Controller.HandleKeyDown(KeyCode.Digit9, KeyModifiers.None);
            _ = host.PumpAndSettle();
        }, warmupIterations: 2, measuredIterations: 8, label: "TimeSelector_ManualEntryZeroGc");

        Assert.Equal(new TimeOnly(9, 3), host.Root.Selected);
    }

    private static void ClickAt(RaviaTestHost host, float x, float y)
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, clickCount: 1));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, clickCount: 1));
        _ = host.PumpAndSettle();
    }

    private static void DoubleClickAt(RaviaTestHost host, float x, float y)
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, clickCount: 1));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, clickCount: 1));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, clickCount: 2));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, clickCount: 2));
        _ = host.PumpAndSettle();
    }

    private sealed class TimeSelectorManualHost : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<TimeOnly> s_onChanged = static (o, v) =>
        {
            var self = (TimeSelectorManualHost)o;
            self.Selected = v;
            self.StateHasChanged();
        };

        public TimeOnly Selected { get; set; } = new(14, 30);
        public bool Use24Hour { get; set; }
        public TimeSelector? SelectorRef { get; private set; }
        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);
            if (!b.TryGetChild(selfId, 1u, 0u, out TimeSelector? selector, out ComponentId selId))
            {
                selector = new TimeSelector();
                selId = b.MountChild(selfId, 1u, 0u, selector);
            }

            SelectorRef = selector;
            selector.Value = Selected;
            selector.Use24Hour = Use24Hour;
            selector.ValueChanged = new RaviaCallback<TimeOnly>(this, s_onChanged);
            b.RenderChild(selector, selId, paramsChanged: true, forceRender: false);
            b.CloseBox();
        }
    }

    private sealed class DisplayNoneSliverHost : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style hidden = Style.Default with { Flags = StyleFlags.DisplayNone };
            _ = b.OpenBox(in hidden);
            if (!b.TryGetChild(selfId, 1u, 0u, out LaneCW2SliverScrollTests.SliverShowcaseHost? inner, out ComponentId innerId))
            {
                inner = new LaneCW2SliverScrollTests.SliverShowcaseHost();
                innerId = b.MountChild(selfId, 1u, 0u, inner);
            }

            b.RenderChild(inner, innerId, paramsChanged: false, forceRender: false);
            b.CloseBox();
        }
    }

    private sealed class StubPredictiveBack(bool active) : IPredictiveBackHandler
    {
        public bool CanHandlePredictiveBack => active;
        public void OnPredictiveBackStarted(in PredictiveBackEvent e) { }
        public void OnPredictiveBackProgressed(in PredictiveBackEvent e) { }
        public void OnPredictiveBackCancelled() { }
        public bool OnPredictiveBackCommitted() => active;
    }

    private sealed class MinimalBoxComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenBox(Style.Default, selfId.Value, 1);
            b.CloseBox();
        }
    }

    private sealed class MinimalBridgeHostContext : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "Wave2B";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height)
        {
            width = 800f;
            height = 600f;
        }
    }

    private sealed class MinimalWindowBackend : INativeWindowBackend
    {
        public nint NativeSurfaceHandle => 0;
        public RaviaSurfaceKind SurfaceKind => default;
        public ViewportMetrics CurrentMetrics => ViewportMetrics.FromLogical(800f, 600f, 1f);
        public bool ShouldClose => false;
        public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown) { }
        public void SetInputCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode, KeyModifiers>? onKeyDown, Action<PointerInputEvent>? onPointer, Action? onWindowResignKey = null) { }
        public void PostWakeup() { }
        public void WaitAndPumpEvents(double? timeoutSeconds) { }
        public void RequestClose() { }
        public AutoreleasePoolScope EnterAutoreleasePool() => new(0);
        public void Dispose() { }
    }

    private sealed class MinimalScene : IRaviaScene
    {
        public ThemePalette InitialPalette => default;
        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation) => false;
        public void Render(ref FrameBuilder b, ViewportMetrics viewport) { }
    }
}
