using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Ravia.Bridge;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW2CoreBridgesTests
{
    [Fact]
    public async Task CoreBridges_All12NewCapabilities_ResolveViaIRaviaBridgeAndIServiceProvider()
    {
        using var bridge = new InMemoryRaviaBridge();
        IRaviaBridge iface = bridge;

        Assert.Same(bridge.Launcher, iface.Launcher);
        Assert.Same(bridge.Preferences, iface.Preferences);
        Assert.Same(bridge.Connectivity, iface.Connectivity);
        Assert.Same(bridge.AppInfo, iface.AppInfo);
        Assert.Same(bridge.DeviceInfo, iface.DeviceInfo);
        Assert.Same(bridge.Permissions, iface.Permissions);
        Assert.Same(bridge.Geolocation, iface.Geolocation);
        Assert.Same(bridge.Sensors, iface.Sensors);
        Assert.Same(bridge.Wakelock, iface.Wakelock);
        Assert.Same(bridge.Biometrics, iface.Biometrics);
        Assert.Same(bridge.Windows, iface.Windows);
        Assert.Same(bridge.AccessibilityAnnouncer, iface.AccessibilityAnnouncer);

        IServiceProvider sp = bridge;
        Assert.Same(bridge.Launcher, iface.GetService<ILauncher>());
        Assert.Same(bridge.Preferences, iface.GetService<IPreferences>());
        Assert.Same(bridge.Connectivity, iface.GetService<IConnectivity>());
        Assert.Same(bridge.AppInfo, iface.GetService<IAppInfo>());
        Assert.Same(bridge.DeviceInfo, iface.GetService<IDeviceInfo>());
        Assert.Same(bridge.Permissions, iface.GetService<IPermissions>());
        Assert.Same(bridge.Geolocation, iface.GetService<IGeolocation>());
        Assert.Same(bridge.Sensors, iface.GetService<ISensors>());
        Assert.Same(bridge.Wakelock, iface.GetService<IWakelock>());
        Assert.Same(bridge.Biometrics, iface.GetService<IBiometrics>());
        Assert.Same(bridge.Windows, iface.GetService<IWindowManager>());
        Assert.Same(bridge.AccessibilityAnnouncer, iface.GetService<IAccessibilityAnnouncer>());

        Assert.Same(bridge.Launcher, sp.GetService(typeof(ILauncher)));
        Assert.Same(bridge.Preferences, sp.GetService(typeof(IPreferences)));
        Assert.Same(bridge.Connectivity, sp.GetService(typeof(IConnectivity)));
        Assert.Same(bridge.AppInfo, sp.GetService(typeof(IAppInfo)));
        Assert.Same(bridge.DeviceInfo, sp.GetService(typeof(IDeviceInfo)));
        Assert.Same(bridge.Permissions, sp.GetService(typeof(IPermissions)));
        Assert.Same(bridge.Geolocation, sp.GetService(typeof(IGeolocation)));
        Assert.Same(bridge.Sensors, sp.GetService(typeof(ISensors)));
        Assert.Same(bridge.Wakelock, sp.GetService(typeof(IWakelock)));
        Assert.Same(bridge.Biometrics, sp.GetService(typeof(IBiometrics)));
        Assert.Same(bridge.Windows, sp.GetService(typeof(IWindowManager)));
        Assert.Same(bridge.AccessibilityAnnouncer, sp.GetService(typeof(IAccessibilityAnnouncer)));

        // Unsupported defaults on empty RaviaBridgeServices resolve safely with IsSupported == false.
        using var empty = new RaviaBridgeServices();
        Assert.False(empty.Launcher.IsSupported);
        Assert.False(empty.Preferences.IsSupported);
        Assert.False(empty.Connectivity.IsSupported);
        Assert.False(empty.AppInfo.IsSupported);
        Assert.False(empty.DeviceInfo.IsSupported);
        Assert.False(empty.Permissions.IsSupported);
        Assert.False(empty.Geolocation.IsSupported);
        Assert.False(empty.Sensors.IsSupported);
        Assert.False(empty.Wakelock.IsSupported);
        Assert.False(empty.Biometrics.IsSupported);
        Assert.False(empty.Windows.IsSupported);
        Assert.False(empty.AccessibilityAnnouncer.IsSupported);
        Assert.Equal(LauncherStatus.Unavailable, (await empty.Launcher.OpenAsync(new Uri("https://ravia-ui.dev"))).Status);
        Assert.Equal(BiometricAuthStatus.Unavailable, (await empty.Biometrics.AuthenticateAsync(new BiometricAuthRequest("Unlock"))).Status);
        Assert.Equal(AppPermissionStatus.Unavailable, await empty.Permissions.CheckStatusAsync(AppPermission.Biometrics));
        Assert.Equal(GeolocationStatus.Unavailable, (await empty.Geolocation.GetLocationAsync()).Status);
        Assert.False(empty.Sensors.Start(SensorKind.Accelerometer));
    }

    [Fact]
    public void BridgeRegistry_LazyFactoriesDeferUntilFirstAccess_ReplaceOverrides_AndDisposeTearsDownInReverseOrder()
    {
        var disposeOrder = new List<string>();
        int launcherCalls = 0;
        int prefsCalls = 0;
        int unmaterializedCalls = 0;
        var nonOwned = new TrackedDisposableBridge("non-owned", disposeOrder);

        var services = new RaviaBridgeServices();
        services.RegisterOrUpdateDefault<ILauncher>(() =>
        {
            launcherCalls++;
            return new TrackedLauncher("launcher-default", disposeOrder);
        });
        services.RegisterOrUpdateDefault<IPreferences>(() =>
        {
            prefsCalls++;
            return new TrackedPreferences("prefs-1", disposeOrder);
        });
        services.RegisterOrUpdateDefault<IBiometrics>(() =>
        {
            unmaterializedCalls++;
            return new TrackedBiometrics("bio-unmaterialized", disposeOrder);
        });
        services.RegisterOrUpdateDefault<IWindowManager>(nonOwned, ownsLifetime: false);

        // Zero factories executed prior to first read.
        Assert.Equal(0, launcherCalls);
        Assert.Equal(0, prefsCalls);
        Assert.Equal(0, unmaterializedCalls);

        // Override launcher before it was ever materialized.
        var customLauncher = new TrackedLauncher("launcher-override", disposeOrder);
        services.ReplaceService<ILauncher>(customLauncher);
        Assert.Same(customLauncher, services.Launcher);
        Assert.Equal(0, launcherCalls);

        // First access materializes preferences once and caches the instance.
        IPreferences p1 = services.Preferences;
        IPreferences p2 = services.Preferences;
        Assert.Same(p1, p2);
        Assert.Equal(1, prefsCalls);

        // Accessing non-owned window manager does not transfer disposal ownership.
        Assert.Same(nonOwned, services.Windows);

        // Biometrics factory was never accessed; dispose must NOT materialize it, must dispose owned materialized
        // services in reverse registration order (ReplaceService registered launcher-override after prefs-1),
        // and must NOT dispose non-owned services.
        services.Dispose();
        Assert.Equal(0, unmaterializedCalls);
        Assert.Equal(["launcher-override", "prefs-1"], disposeOrder);
        Assert.DoesNotContain("non-owned", disposeOrder);

        // Second Dispose is idempotent.
        services.Dispose();
        Assert.Equal(["launcher-override", "prefs-1"], disposeOrder);
    }

    [Fact]
    public void Wakelock_AcquireScope_IsRefCounted_AndIdempotentOnDoubleDispose()
    {
        var wakelock = new InMemoryWakelock();
        Assert.False(wakelock.IsActive);
        Assert.Equal(0, wakelock.ReferenceCount);

        IDisposable scope1 = wakelock.AcquireScope();
        Assert.True(wakelock.IsActive);
        Assert.Equal(1, wakelock.ReferenceCount);

        IDisposable scope2 = wakelock.AcquireScope();
        Assert.True(wakelock.IsActive);
        Assert.Equal(2, wakelock.ReferenceCount);

        // Double-disposing scope1 must decrement refcount ONLY once (must not steal scope2's lock!).
        scope1.Dispose();
        Assert.True(wakelock.IsActive);
        Assert.Equal(1, wakelock.ReferenceCount);

        scope1.Dispose();
        Assert.True(wakelock.IsActive);
        Assert.Equal(1, wakelock.ReferenceCount);

        scope2.Dispose();
        Assert.False(wakelock.IsActive);
        Assert.Equal(0, wakelock.ReferenceCount);

        // Extra release on zero stays clamped at zero.
        wakelock.Release();
        Assert.Equal(0, wakelock.ReferenceCount);
    }

    [Fact]
    public async Task InMemoryCoreBridges_ExerciseAllContractsDeterministically()
    {
        using var bridge = new InMemoryRaviaBridge();

        // Launcher
        bridge.Launcher.RejectScheme("ftp");
        Assert.True(await bridge.Launcher.CanOpenAsync(new Uri("https://ravia-ui.dev")));
        Assert.False(await bridge.Launcher.CanOpenAsync(new Uri("ftp://example.com")));
        Assert.Equal(LauncherStatus.Opened, (await bridge.Launcher.OpenAsync(new Uri("https://ravia-ui.dev"))).Status);
        Assert.Equal(LauncherStatus.CannotOpen, (await bridge.Launcher.OpenAsync(new Uri("ftp://example.com"))).Status);
        Assert.Equal(LauncherStatus.Opened, (await bridge.Launcher.OpenFileAsync("/tmp/report.pdf")).Status);
        Assert.Single(bridge.Launcher.OpenedUris);
        Assert.Single(bridge.Launcher.OpenedFiles);

        // Preferences (default suite + named shared suite isolation)
        bridge.Preferences.SetString("theme", "dark");
        bridge.Preferences.SetBool("tips", true);
        bridge.Preferences.SetInt("zoom", 125);
        bridge.Preferences.SetDouble("scale", 1.5);
        bridge.Preferences.SetString("theme", "light", sharedName: "widget");
        Assert.Equal("dark", bridge.Preferences.GetString("theme"));
        Assert.Equal("light", bridge.Preferences.GetString("theme", sharedName: "widget"));
        Assert.True(bridge.Preferences.GetBool("tips"));
        Assert.Equal(125, bridge.Preferences.GetInt("zoom"));
        Assert.Equal(1.5, bridge.Preferences.GetDouble("scale"));
        bridge.Preferences.Clear();
        Assert.False(bridge.Preferences.ContainsKey("theme"));
        Assert.True(bridge.Preferences.ContainsKey("theme", sharedName: "widget"));

        // Connectivity
        ConnectivityState? lastConn = null;
        bridge.Connectivity.ConnectivityChanged += s => lastConn = s;
        bridge.Connectivity.SetState(new ConnectivityState(NetworkAccess.None, ConnectionProfiles.None));
        Assert.Equal(NetworkAccess.None, bridge.Connectivity.CurrentState.Access);
        Assert.Equal(NetworkAccess.None, lastConn?.Access);

        // AppInfo & DeviceInfo
        bridge.AppInfo.ShowSettingsUI();
        Assert.Equal(1, bridge.AppInfo.ShowSettingsCallCount);
        Assert.False(string.IsNullOrWhiteSpace(bridge.DeviceInfo.Model));

        // Permissions (including explicit AppPermission.Biometrics)
        bridge.Permissions.SetStatus(AppPermission.Biometrics, AppPermissionStatus.Denied);
        bridge.Permissions.SetRequestResult(AppPermission.Biometrics, AppPermissionStatus.Granted);
        bridge.Permissions.SetRationale(AppPermission.LocationWhenInUse, true);
        Assert.Equal(AppPermissionStatus.Denied, await bridge.Permissions.CheckStatusAsync(AppPermission.Biometrics));
        Assert.Equal(AppPermissionStatus.Granted, await bridge.Permissions.RequestAsync(AppPermission.Biometrics));
        Assert.True(bridge.Permissions.ShouldShowRationale(AppPermission.LocationWhenInUse));

        // Geolocation
        var fix = new GeolocationReading(52.2297, 21.0122, AccuracyMeters: 8.0, TimestampUtc: DateTimeOffset.UtcNow);
        bridge.Geolocation.EnqueueResult(new GeolocationResult(GeolocationStatus.Ok, fix));
        GeolocationResult geo = await bridge.Geolocation.GetLocationAsync(new GeolocationRequest(GeolocationAccuracy.High));
        Assert.True(geo.IsOk);
        Assert.Equal(52.2297, geo.Reading!.Value.Latitude, 4);
        GeolocationReading? watchedFix = null;
        bridge.Geolocation.LocationChanged += r => watchedFix = r;
        Assert.True(await bridge.Geolocation.StartListeningAsync());
        bridge.Geolocation.SimulateLocation(fix with { Latitude = 50.0647 });
        Assert.Equal(50.0647, watchedFix?.Latitude);
        bridge.Geolocation.StopListening();

        // Sensors
        SensorReading? receivedReading = null;
        bridge.Sensors.ReadingChanged += r => receivedReading = r;
        Assert.True(bridge.Sensors.Start(SensorKind.Accelerometer, SensorSpeed.UI));
        bridge.Sensors.SimulateReading(new SensorReading(SensorKind.Accelerometer, 0.1f, 9.81f, 0.0f, 0f, 1234L));
        Assert.Equal(9.81f, receivedReading?.Y);
        bridge.Sensors.Stop(SensorKind.Accelerometer);

        // Biometrics
        Assert.True((await bridge.Biometrics.GetCapabilityAsync()).IsAvailable);
        Assert.Equal(BiometricAuthStatus.InvalidRequest, (await bridge.Biometrics.AuthenticateAsync(new BiometricAuthRequest(" "))).Status);
        bridge.Biometrics.EnqueueResult(BiometricAuthResult.Succeeded);
        BiometricAuthResult auth = await bridge.Biometrics.AuthenticateAsync(new BiometricAuthRequest("Unlock vault"));
        Assert.True(auth.IsSucceeded);
        Assert.Single(bridge.Biometrics.History);
    }

    [Fact]
    public void AndroidBiometricPromptSelector_EnforcesExactFourTierContract_AcrossApi27To35()
    {
        // API < 28: Unsupported.
        AndroidBiometricPromptConfig api27 = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(27, allowDeviceCredentialFallback: true);
        Assert.False(api27.Supported);

        // API 28: No BiometricManager, mandatory SetNegativeButton, zero authenticator mask.
        AndroidBiometricPromptConfig api28 = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(28, allowDeviceCredentialFallback: true);
        Assert.True(api28.Supported);
        Assert.False(api28.UseBiometricManager);
        Assert.False(api28.UseAllowedAuthenticators);
        Assert.False(api28.UseDeviceCredentialAllowedFlag);
        Assert.True(api28.RequiresNegativeButton);
        Assert.Equal(0, api28.AllowedAuthenticatorsMask);

        // API 29: BiometricManager present; SetDeviceCredentialAllowed mutually exclusive with SetNegativeButton.
        AndroidBiometricPromptConfig api29Fallback = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(29, allowDeviceCredentialFallback: true);
        Assert.True(api29Fallback.Supported);
        Assert.True(api29Fallback.UseBiometricManager);
        Assert.False(api29Fallback.UseAllowedAuthenticators);
        Assert.True(api29Fallback.UseDeviceCredentialAllowedFlag);
        Assert.False(api29Fallback.RequiresNegativeButton);

        AndroidBiometricPromptConfig api29BioOnly = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(29, allowDeviceCredentialFallback: false);
        Assert.True(api29BioOnly.Supported);
        Assert.False(api29BioOnly.UseDeviceCredentialAllowedFlag);
        Assert.True(api29BioOnly.RequiresNegativeButton);

        // API 30: SetAllowedAuthenticators MUST NEVER combine BIOMETRIC_WEAK | DEVICE_CREDENTIAL (IllegalArgumentException on Android 11).
        AndroidBiometricPromptConfig api30Fallback = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(30, allowDeviceCredentialFallback: true);
        Assert.True(api30Fallback.Supported);
        Assert.True(api30Fallback.UseAllowedAuthenticators);
        Assert.False(api30Fallback.UseDeviceCredentialAllowedFlag);
        Assert.False(api30Fallback.RequiresNegativeButton);
        Assert.Equal(
            MobileBridgeMapping.AndroidAuthenticatorBiometricStrong | MobileBridgeMapping.AndroidAuthenticatorDeviceCredential,
            api30Fallback.AllowedAuthenticatorsMask);
        Assert.NotEqual(
            MobileBridgeMapping.AndroidAuthenticatorBiometricWeak | MobileBridgeMapping.AndroidAuthenticatorDeviceCredential,
            api30Fallback.AllowedAuthenticatorsMask);

        AndroidBiometricPromptConfig api30BioOnly = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(30, allowDeviceCredentialFallback: false);
        Assert.True(api30BioOnly.RequiresNegativeButton);
        Assert.Equal(MobileBridgeMapping.AndroidAuthenticatorBiometricStrong, api30BioOnly.AllowedAuthenticatorsMask);

        // API 31+: BIOMETRIC_STRONG | BIOMETRIC_WEAK | DEVICE_CREDENTIAL valid and omits negative button when credential allowed.
        AndroidBiometricPromptConfig api31Fallback = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(31, allowDeviceCredentialFallback: true);
        Assert.True(api31Fallback.UseAllowedAuthenticators);
        Assert.False(api31Fallback.RequiresNegativeButton);
        Assert.Equal(
            MobileBridgeMapping.AndroidAuthenticatorBiometricStrong |
            MobileBridgeMapping.AndroidAuthenticatorBiometricWeak |
            MobileBridgeMapping.AndroidAuthenticatorDeviceCredential,
            api31Fallback.AllowedAuthenticatorsMask);

        AndroidBiometricPromptConfig api35BioOnly = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(35, allowDeviceCredentialFallback: false);
        Assert.True(api35BioOnly.RequiresNegativeButton);
        Assert.Equal(
            MobileBridgeMapping.AndroidAuthenticatorBiometricStrong | MobileBridgeMapping.AndroidAuthenticatorBiometricWeak,
            api35BioOnly.AllowedAuthenticatorsMask);
    }

    [Fact]
    public void MobileProjects_HaveZeroMauiControls_ZeroAndroidX_AndIdempotentAndroidLifecycleAttachment()
    {
        string repoRoot = LocateRepoRoot();
        string[] projectPaths =
        [
            Path.Combine(repoRoot, "src", "Ravia.Bridge.MauiEssentials", "Ravia.Bridge.MauiEssentials.csproj"),
            Path.Combine(repoRoot, "src", "Ravia.Host.iOS", "Ravia.Host.iOS.csproj"),
            Path.Combine(repoRoot, "src", "Ravia.Host.Android", "Ravia.Host.Android.csproj"),
        ];

        foreach (string csproj in projectPaths)
        {
            Assert.True(File.Exists(csproj), $"Expected project file at {csproj}");
            XDocument doc = XDocument.Load(csproj);
            IEnumerable<string> refs = doc.Descendants()
                .Where(e => e.Name.LocalName is "PackageReference" or "ProjectReference" or "Reference")
                .Select(e => (string?)e.Attribute("Include") ?? string.Empty);

            foreach (string reference in refs)
            {
                Assert.DoesNotContain("Microsoft.Maui.Controls", reference, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Xamarin.AndroidX", reference, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("AndroidX.", reference, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Verify per-capability Maui.Essentials builder extensions guard Android Platform.Init idempotently via ConditionalWeakTable.
        string adaptersPath = Path.Combine(repoRoot, "src", "Ravia.Bridge.MauiEssentials", "MauiEssentialsAdapters.M6a1.cs");
        string adaptersText = File.ReadAllText(adaptersPath);
        Assert.Contains("ConditionalWeakTable<RaviaAppBuilder, object>", adaptersText, StringComparison.Ordinal);
        Assert.Contains("internal sealed class MauiEssentialsAndroidLifecyclePlugin", adaptersText, StringComparison.Ordinal);

        string builderExtPath = Path.Combine(repoRoot, "src", "Ravia.Bridge.MauiEssentials", "MauiEssentialsBuilderExtensions.cs");
        string builderExtText = File.ReadAllText(builderExtPath);
        Assert.Contains("UseMauiEssentialsBiometrics", builderExtText, StringComparison.Ordinal);
        Assert.Contains("AttachAndroidLifecycleIfNeeded(builder);", builderExtText, StringComparison.Ordinal);
    }

    [Fact]
    public void AppBuilder_ExposesFluentWindowAndMacOsBridgeExtensions()
    {
        var closeGuard = new DelegateWindowCloseGuard(static () => true);
        var builder = RaviaAppBuilder.Create()
            .UseTitle("Ravia Studio")
            .UseWindowPosition(120f, 80f)
            .UseWindowConstraints(new WindowConstraints(MinWidth: 480f, MinHeight: 320f, MaxWidth: 1600f, MaxHeight: 1000f))
            .UseTitleBarStyle(WindowTitleBarStyle.InsetCustom)
            .UseFileDrop(true)
            .UseShutdownMode(WindowShutdownMode.OnMainWindowClose)
            .UseWindowCloseGuard(closeGuard)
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
            .UseRoot<MinimalRootComponent>();

        RaviaAppConfiguration config = builder.BuildConfiguration();
        WindowOptions opts = config.ToWindowOptions();

        Assert.Equal("Ravia Studio", opts.Title);
        Assert.Equal(120f, opts.InitialX);
        Assert.Equal(80f, opts.InitialY);
        Assert.Equal(480f, opts.MinLogicalWidth);
        Assert.Equal(320f, opts.MinLogicalHeight);
        Assert.Equal(1600f, opts.MaxLogicalWidth);
        Assert.Equal(1000f, opts.MaxLogicalHeight);
        Assert.Equal(WindowTitleBarStyle.InsetCustom, opts.TitleBarStyle);
        Assert.True(opts.EnableFileDrop);
        Assert.Equal(WindowShutdownMode.OnMainWindowClose, opts.ShutdownMode);
        Assert.Same(closeGuard, opts.CloseGuard);
    }

    private sealed class MinimalRootComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenBox(Style.Default, selfId.Value, 1);
            b.CloseBox();
        }
    }

    private static string LocateRepoRoot([CallerFilePath] string callerPath = "")
    {
        DirectoryInfo? dir = Directory.GetParent(callerPath);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }

    private sealed class TrackedLauncher(string name, List<string> disposeOrder) : ILauncher, IDisposable
    {
        public bool IsSupported => true;
        public ValueTask<bool> CanOpenAsync(Uri uri, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
        public ValueTask<LauncherResult> OpenAsync(Uri uri, CancellationToken cancellationToken = default) => ValueTask.FromResult(LauncherResult.Opened);
        public ValueTask<LauncherResult> OpenFileAsync(string filePath, CancellationToken cancellationToken = default) => ValueTask.FromResult(LauncherResult.Opened);
        public void Dispose() => disposeOrder.Add(name);
    }

    private sealed class TrackedPreferences(string name, List<string> disposeOrder) : IPreferences, IDisposable
    {
        public bool IsSupported => true;
        public bool ContainsKey(string key, string? sharedName = null) => false;
        public void Remove(string key, string? sharedName = null) { }
        public void Clear(string? sharedName = null) { }
        public string? GetString(string key, string? defaultValue = null, string? sharedName = null) => defaultValue;
        public void SetString(string key, string value, string? sharedName = null) { }
        public bool GetBool(string key, bool defaultValue = false, string? sharedName = null) => defaultValue;
        public void SetBool(string key, bool value, string? sharedName = null) { }
        public int GetInt(string key, int defaultValue = 0, string? sharedName = null) => defaultValue;
        public void SetInt(string key, int value, string? sharedName = null) { }
        public double GetDouble(string key, double defaultValue = 0.0, string? sharedName = null) => defaultValue;
        public void SetDouble(string key, double value, string? sharedName = null) { }
        public void Dispose() => disposeOrder.Add(name);
    }

    private sealed class TrackedBiometrics(string name, List<string> disposeOrder) : IBiometrics, IDisposable
    {
        public bool IsSupported => true;
        public ValueTask<BiometricCapability> GetCapabilityAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new BiometricCapability(BiometricAvailability.Available, BiometricKind.TouchId, true));
        public ValueTask<BiometricAuthResult> AuthenticateAsync(BiometricAuthRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(BiometricAuthResult.Succeeded);
        public void Dispose() => disposeOrder.Add(name);
    }

    private sealed class TrackedDisposableBridge(string name, List<string> disposeOrder) : IWindowManager, IDisposable
    {
        public bool IsSupported => true;
        public WindowShutdownMode ShutdownMode { get; set; } = WindowShutdownMode.OnLastWindowClose;
        public IRaviaWindow? MainWindow => null;
        public IReadOnlyList<IRaviaWindow> Windows => Array.Empty<IRaviaWindow>();
        public event Action<IRaviaWindow>? WindowOpened { add { } remove { } }
        public event Action<IRaviaWindow>? WindowClosed { add { } remove { } }
        public bool TryGetWindow(WindowId id, out IRaviaWindow window)
        {
            window = null!;
            return false;
        }

        public ValueTask<IRaviaWindow?> OpenWindowAsync(WindowCreateOptions options, Func<object> contentFactory, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void Dispose() => disposeOrder.Add(name);
    }
}
