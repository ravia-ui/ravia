using System.Diagnostics.CodeAnalysis;

namespace Ravia.Bridge;

/// <summary>Allocation-free fallback <see cref="ILauncher"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedLauncher : ILauncher
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedLauncher Instance { get; } = new();

    private UnsupportedLauncher()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public ValueTask<bool> CanOpenAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        _ = uri;
        _ = cancellationToken;
        return ValueTask.FromResult(false);
    }

    /// <inheritdoc />
    public ValueTask<LauncherResult> OpenAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        _ = uri;
        _ = cancellationToken;
        return ValueTask.FromResult(new LauncherResult(LauncherStatus.Unavailable, "URI launching is not available on this host."));
    }

    /// <inheritdoc />
    public ValueTask<LauncherResult> OpenFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        _ = filePath;
        _ = cancellationToken;
        return ValueTask.FromResult(new LauncherResult(LauncherStatus.Unavailable, "File launching is not available on this host."));
    }
}

/// <summary>Allocation-free fallback <see cref="IPreferences"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedPreferences : IPreferences
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedPreferences Instance { get; } = new();

    private UnsupportedPreferences()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public bool ContainsKey(string key, string? sharedName = null) => false;

    /// <inheritdoc />
    public void Remove(string key, string? sharedName = null) { }

    /// <inheritdoc />
    public void Clear(string? sharedName = null) { }

    /// <inheritdoc />
    public string? GetString(string key, string? defaultValue = null, string? sharedName = null) => defaultValue;

    /// <inheritdoc />
    public void SetString(string key, string value, string? sharedName = null) { }

    /// <inheritdoc />
    public bool GetBool(string key, bool defaultValue = false, string? sharedName = null) => defaultValue;

    /// <inheritdoc />
    public void SetBool(string key, bool value, string? sharedName = null) { }

    /// <inheritdoc />
    public int GetInt(string key, int defaultValue = 0, string? sharedName = null) => defaultValue;

    /// <inheritdoc />
    public void SetInt(string key, int value, string? sharedName = null) { }

    /// <inheritdoc />
    public double GetDouble(string key, double defaultValue = 0.0, string? sharedName = null) => defaultValue;

    /// <inheritdoc />
    public void SetDouble(string key, double value, string? sharedName = null) { }
}

/// <summary>Allocation-free fallback <see cref="IConnectivity"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedConnectivity : IConnectivity
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedConnectivity Instance { get; } = new();

    private UnsupportedConnectivity()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public ConnectivityState CurrentState => new(NetworkAccess.Unknown, ConnectionProfiles.None);

    /// <inheritdoc />
    public event Action<ConnectivityState>? ConnectivityChanged
    {
        add { }
        remove { }
    }
}

/// <summary>Allocation-free fallback <see cref="IAppInfo"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedAppInfo : IAppInfo
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedAppInfo Instance { get; } = new();

    private UnsupportedAppInfo()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public string PackageName => string.Empty;

    /// <inheritdoc />
    public string Name => string.Empty;

    /// <inheritdoc />
    public string VersionString => string.Empty;

    /// <inheritdoc />
    public string BuildString => string.Empty;

    /// <inheritdoc />
    public AppThemePreference RequestedTheme => AppThemePreference.Unspecified;

    /// <inheritdoc />
    public AppLayoutDirection RequestedLayoutDirection => AppLayoutDirection.LeftToRight;

    /// <inheritdoc />
    public void ShowSettingsUI() { }
}

/// <summary>Allocation-free fallback <see cref="IDeviceInfo"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedDeviceInfo : IDeviceInfo
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedDeviceInfo Instance { get; } = new();

    private UnsupportedDeviceInfo()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public string Model => string.Empty;

    /// <inheritdoc />
    public string Manufacturer => string.Empty;

    /// <inheritdoc />
    public string Name => string.Empty;

    /// <inheritdoc />
    public string VersionString => string.Empty;

    /// <inheritdoc />
    public DevicePlatformKind Platform => DevicePlatformKind.Unknown;

    /// <inheritdoc />
    public DeviceIdiomKind Idiom => DeviceIdiomKind.Unknown;

    /// <inheritdoc />
    public DeviceTypeKind DeviceType => DeviceTypeKind.Unknown;
}

/// <summary>Allocation-free fallback <see cref="IPermissions"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedPermissions : IPermissions
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedPermissions Instance { get; } = new();

    private UnsupportedPermissions()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public ValueTask<AppPermissionStatus> CheckStatusAsync(AppPermission permission, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(AppPermissionStatus.Unavailable);

    /// <inheritdoc />
    public ValueTask<AppPermissionStatus> RequestAsync(AppPermission permission, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(AppPermissionStatus.Unavailable);

    /// <inheritdoc />
    public bool ShouldShowRationale(AppPermission permission) => false;
}

/// <summary>Allocation-free fallback <see cref="IGeolocation"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedGeolocation : IGeolocation
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedGeolocation Instance { get; } = new();

    private UnsupportedGeolocation()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public bool IsListening => false;

    /// <inheritdoc />
    public ValueTask<GeolocationResult> GetLastKnownLocationAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Unavailable, ErrorMessage: "Geolocation is not available on this host."));

    /// <inheritdoc />
    public ValueTask<GeolocationResult> GetLocationAsync(GeolocationRequest request = default, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Unavailable, ErrorMessage: "Geolocation is not available on this host."));

    /// <inheritdoc />
    public ValueTask<bool> StartListeningAsync(GeolocationListeningRequest request = default, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(false);

    /// <inheritdoc />
    public void StopListening() { }

    /// <inheritdoc />
    public event Action<GeolocationReading>? LocationChanged
    {
        add { }
        remove { }
    }
}

/// <summary>Allocation-free fallback <see cref="ISensors"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedSensors : ISensors
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedSensors Instance { get; } = new();

    private UnsupportedSensors()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public bool IsSensorSupported(SensorKind kind) => false;

    /// <inheritdoc />
    public bool IsMonitoring(SensorKind kind) => false;

    /// <inheritdoc />
    public bool Start(SensorKind kind, SensorSpeed speed = SensorSpeed.UI) => false;

    /// <inheritdoc />
    public void Stop(SensorKind kind) { }

    /// <inheritdoc />
    public event Action<SensorReading>? ReadingChanged
    {
        add { }
        remove { }
    }
}

/// <summary>Allocation-free fallback <see cref="IWakelock"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedWakelock : IWakelock
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedWakelock Instance { get; } = new();

    private UnsupportedWakelock()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public bool IsActive => false;

    /// <inheritdoc />
    public void Acquire() { }

    /// <inheritdoc />
    public void Release() { }

    /// <inheritdoc />
    public IDisposable AcquireScope() => NoOpScope.Instance;

    private sealed class NoOpScope : IDisposable
    {
        internal static readonly NoOpScope Instance = new();
        public void Dispose() { }
    }
}

/// <summary>Allocation-free fallback <see cref="IBiometrics"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedBiometrics : IBiometrics
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedBiometrics Instance { get; } = new();

    private UnsupportedBiometrics()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public ValueTask<BiometricCapability> GetCapabilityAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new BiometricCapability(
            BiometricAvailability.Unavailable,
            BiometricKind.None,
            SupportsDeviceCredentialFallback: false,
            DiagnosticMessage: "Biometrics are not available on this host."));

    /// <inheritdoc />
    public ValueTask<BiometricAuthResult> AuthenticateAsync(BiometricAuthRequest request, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new BiometricAuthResult(
            BiometricAuthStatus.Unavailable,
            "Biometrics are not available on this host."));
}

/// <summary>Allocation-free fallback <see cref="IWindowManager"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedWindowManager : IWindowManager
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedWindowManager Instance { get; } = new();

    private UnsupportedWindowManager()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public WindowShutdownMode ShutdownMode => WindowShutdownMode.OnLastWindowClose;

    /// <inheritdoc />
    public IRaviaWindow? MainWindow => null;

    /// <inheritdoc />
    public IReadOnlyList<IRaviaWindow> Windows => Array.Empty<IRaviaWindow>();

    /// <inheritdoc />
    public bool TryGetWindow(WindowId id, [MaybeNullWhen(false)] out IRaviaWindow window)
    {
        window = null;
        return false;
    }

    /// <inheritdoc />
    public ValueTask<IRaviaWindow?> OpenWindowAsync(
        WindowCreateOptions options,
        Func<object> contentFactory,
        CancellationToken cancellationToken = default)
    {
        _ = options;
        _ = contentFactory;
        _ = cancellationToken;
        return ValueTask.FromResult<IRaviaWindow?>(null);
    }

    /// <inheritdoc />
    public event Action<IRaviaWindow>? WindowOpened
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public event Action<IRaviaWindow>? WindowClosed
    {
        add { }
        remove { }
    }
}

/// <summary>Allocation-free fallback <see cref="IAccessibilityAnnouncer"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedAccessibilityAnnouncer : IAccessibilityAnnouncer
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedAccessibilityAnnouncer Instance { get; } = new();

    private UnsupportedAccessibilityAnnouncer()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public void Announce(string message, AccessibilityAnnouncementPriority priority = AccessibilityAnnouncementPriority.Polite) { }
}
