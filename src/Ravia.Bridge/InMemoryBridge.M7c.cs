namespace Ravia.Bridge;

/// <summary>Deterministic in-memory <see cref="ILauncher"/> test double.</summary>
public sealed class InMemoryLauncher : ILauncher
{
    private readonly List<Uri> _openedUris = new();
    private readonly List<string> _openedFiles = new();
    private readonly HashSet<string> _unsupportedSchemes = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <summary>URIs opened via <see cref="OpenAsync"/>.</summary>
    public IReadOnlyList<Uri> OpenedUris => _openedUris;

    /// <summary>File paths opened via <see cref="OpenFileAsync"/>.</summary>
    public IReadOnlyList<string> OpenedFiles => _openedFiles;

    /// <summary>Marks a URI scheme as unopenable so <see cref="CanOpenAsync"/> returns <c>false</c>.</summary>
    public void RejectScheme(string scheme)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        _unsupportedSchemes.Add(scheme);
    }

    /// <inheritdoc />
    public ValueTask<bool> CanOpenAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        if (!IsSupported || uri is null || !uri.IsAbsoluteUri || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(false);
        }

        return ValueTask.FromResult(!_unsupportedSchemes.Contains(uri.Scheme));
    }

    /// <inheritdoc />
    public ValueTask<LauncherResult> OpenAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.Unavailable, "Launcher disabled."));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.Cancelled));
        }

        if (uri is null || !uri.IsAbsoluteUri)
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.InvalidUri, "Absolute URI required."));
        }

        if (_unsupportedSchemes.Contains(uri.Scheme))
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.CannotOpen, $"Scheme '{uri.Scheme}' is not supported."));
        }

        _openedUris.Add(uri);
        return ValueTask.FromResult(LauncherResult.Opened);
    }

    /// <inheritdoc />
    public ValueTask<LauncherResult> OpenFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.Unavailable, "Launcher disabled."));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.Cancelled));
        }

        if (string.IsNullOrWhiteSpace(filePath))
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.InvalidUri, "File path is required."));
        }

        _openedFiles.Add(filePath);
        return ValueTask.FromResult(LauncherResult.Opened);
    }
}

/// <summary>Deterministic in-memory <see cref="IPreferences"/> test double.</summary>
public sealed class InMemoryPreferences : IPreferences
{
    private readonly Dictionary<(string Suite, string Key), object> _values = new();
    private readonly Lock _lock = new();

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public bool ContainsKey(string key, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        lock (_lock)
        {
            return _values.ContainsKey((sharedName ?? string.Empty, key));
        }
    }

    /// <inheritdoc />
    public void Remove(string key, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        lock (_lock)
        {
            _values.Remove((sharedName ?? string.Empty, key));
        }
    }

    /// <inheritdoc />
    public void Clear(string? sharedName = null)
    {
        string suite = sharedName ?? string.Empty;
        lock (_lock)
        {
            List<(string Suite, string Key)>? toRemove = null;
            foreach ((string Suite, string Key) k in _values.Keys)
            {
                if (string.Equals(k.Suite, suite, StringComparison.Ordinal))
                {
                    toRemove ??= new List<(string, string)>();
                    toRemove.Add(k);
                }
            }

            if (toRemove is not null)
            {
                for (int i = 0; i < toRemove.Count; i++)
                {
                    _values.Remove(toRemove[i]);
                }
            }
        }
    }

    /// <inheritdoc />
    public string? GetString(string key, string? defaultValue = null, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        lock (_lock)
        {
            return _values.TryGetValue((sharedName ?? string.Empty, key), out object? v) && v is string s ? s : defaultValue;
        }
    }

    /// <inheritdoc />
    public void SetString(string key, string value, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(value);
        lock (_lock)
        {
            _values[(sharedName ?? string.Empty, key)] = value;
        }
    }

    /// <inheritdoc />
    public bool GetBool(string key, bool defaultValue = false, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        lock (_lock)
        {
            return _values.TryGetValue((sharedName ?? string.Empty, key), out object? v) && v is bool b ? b : defaultValue;
        }
    }

    /// <inheritdoc />
    public void SetBool(string key, bool value, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        lock (_lock)
        {
            _values[(sharedName ?? string.Empty, key)] = value;
        }
    }

    /// <inheritdoc />
    public int GetInt(string key, int defaultValue = 0, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        lock (_lock)
        {
            return _values.TryGetValue((sharedName ?? string.Empty, key), out object? v) && v is int n ? n : defaultValue;
        }
    }

    /// <inheritdoc />
    public void SetInt(string key, int value, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        lock (_lock)
        {
            _values[(sharedName ?? string.Empty, key)] = value;
        }
    }

    /// <inheritdoc />
    public double GetDouble(string key, double defaultValue = 0.0, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        lock (_lock)
        {
            return _values.TryGetValue((sharedName ?? string.Empty, key), out object? v) && v is double d ? d : defaultValue;
        }
    }

    /// <inheritdoc />
    public void SetDouble(string key, double value, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        lock (_lock)
        {
            _values[(sharedName ?? string.Empty, key)] = value;
        }
    }
}

/// <summary>Deterministic, zero-GC in-memory <see cref="IConnectivity"/> test double.</summary>
public sealed class InMemoryConnectivity : IConnectivity
{
    private ConnectivityState _state = new(NetworkAccess.Internet, ConnectionProfiles.WiFi);

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <inheritdoc />
    public ConnectivityState CurrentState => _state;

    /// <inheritdoc />
    public event Action<ConnectivityState>? ConnectivityChanged;

    /// <summary>Updates <see cref="CurrentState"/> and notifies subscribers when changed.</summary>
    public void SetState(ConnectivityState state)
    {
        if (state == _state)
        {
            return;
        }

        _state = state;
        ConnectivityChanged?.Invoke(state);
    }
}

/// <summary>Deterministic in-memory <see cref="IAppInfo"/> test double.</summary>
public sealed class InMemoryAppInfo : IAppInfo
{
    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <inheritdoc />
    public string PackageName { get; set; } = "dev.ravia.inmemory";

    /// <inheritdoc />
    public string Name { get; set; } = "Ravia InMemory";

    /// <inheritdoc />
    public string VersionString { get; set; } = "1.0.0";

    /// <inheritdoc />
    public string BuildString { get; set; } = "1";

    /// <inheritdoc />
    public AppThemePreference RequestedTheme { get; set; } = AppThemePreference.Light;

    /// <inheritdoc />
    public AppLayoutDirection RequestedLayoutDirection { get; set; } = AppLayoutDirection.LeftToRight;

    /// <summary>Number of times <see cref="ShowSettingsUI"/> was called.</summary>
    public int ShowSettingsCallCount { get; private set; }

    /// <inheritdoc />
    public void ShowSettingsUI() => ShowSettingsCallCount++;
}

/// <summary>Deterministic in-memory <see cref="IDeviceInfo"/> test double.</summary>
public sealed class InMemoryDeviceInfo : IDeviceInfo
{
    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <inheritdoc />
    public string Model { get; set; } = "RaviaSim";

    /// <inheritdoc />
    public string Manufacturer { get; set; } = "Ravia";

    /// <inheritdoc />
    public string Name { get; set; } = "InMemory Device";

    /// <inheritdoc />
    public string VersionString { get; set; } = "1.0";

    /// <inheritdoc />
    public DevicePlatformKind Platform { get; set; } = DevicePlatformKind.MacOS;

    /// <inheritdoc />
    public DeviceIdiomKind Idiom { get; set; } = DeviceIdiomKind.Desktop;

    /// <inheritdoc />
    public DeviceTypeKind DeviceType { get; set; } = DeviceTypeKind.Virtual;

    /// <inheritdoc />
    public bool IsLowPowerModeEnabled { get; set; }
}

/// <summary>Deterministic in-memory <see cref="IPermissions"/> test double.</summary>
public sealed class InMemoryPermissions : IPermissions
{
    private readonly Dictionary<AppPermission, AppPermissionStatus> _statuses = new();
    private readonly Dictionary<AppPermission, AppPermissionStatus> _requestResults = new();
    private readonly HashSet<AppPermission> _rationales = new();

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <summary>Configures the status returned by <see cref="CheckStatusAsync"/>.</summary>
    public void SetStatus(AppPermission permission, AppPermissionStatus status) => _statuses[permission] = status;

    /// <summary>Configures the status returned by <see cref="RequestAsync"/>.</summary>
    public void SetRequestResult(AppPermission permission, AppPermissionStatus status) => _requestResults[permission] = status;

    /// <summary>Configures whether <see cref="ShouldShowRationale"/> returns <c>true</c> for <paramref name="permission"/>.</summary>
    public void SetRationale(AppPermission permission, bool shouldShow)
    {
        if (shouldShow)
        {
            _rationales.Add(permission);
        }
        else
        {
            _rationales.Remove(permission);
        }
    }

    /// <inheritdoc />
    public ValueTask<AppPermissionStatus> CheckStatusAsync(AppPermission permission, CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(AppPermissionStatus.Unavailable);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(AppPermissionStatus.Denied);
        }

        return ValueTask.FromResult(_statuses.TryGetValue(permission, out AppPermissionStatus s) ? s : AppPermissionStatus.Denied);
    }

    /// <inheritdoc />
    public ValueTask<AppPermissionStatus> RequestAsync(AppPermission permission, CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(AppPermissionStatus.Unavailable);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(AppPermissionStatus.Denied);
        }

        AppPermissionStatus result = _requestResults.TryGetValue(permission, out AppPermissionStatus configured)
            ? configured
            : AppPermissionStatus.Granted;
        _statuses[permission] = result;
        return ValueTask.FromResult(result);
    }

    /// <inheritdoc />
    public bool ShouldShowRationale(AppPermission permission) => _rationales.Contains(permission);
}

/// <summary>Deterministic in-memory <see cref="IGeolocation"/> test double.</summary>
public sealed class InMemoryGeolocation : IGeolocation
{
    private readonly Queue<GeolocationResult> _results = new();

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <inheritdoc />
    public bool IsListening { get; private set; }

    /// <summary>Cached last-known location returned by <see cref="GetLastKnownLocationAsync"/>.</summary>
    public GeolocationReading? LastKnownLocation { get; set; }

    /// <summary>Most recent request passed to <see cref="GetLocationAsync"/>.</summary>
    public GeolocationRequest? LastRequest { get; private set; }

    /// <inheritdoc />
    public event Action<GeolocationReading>? LocationChanged;

    /// <summary>Enqueues the next result for <see cref="GetLocationAsync"/>.</summary>
    public void EnqueueResult(GeolocationResult result) => _results.Enqueue(result);

    /// <summary>Simulates a live coordinate fix when <see cref="IsListening"/> is <c>true</c>.</summary>
    public void SimulateLocation(GeolocationReading reading)
    {
        LastKnownLocation = reading;
        if (IsListening)
        {
            LocationChanged?.Invoke(reading);
        }
    }

    /// <inheritdoc />
    public ValueTask<GeolocationResult> GetLastKnownLocationAsync(CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Unavailable));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Cancelled));
        }

        return ValueTask.FromResult(LastKnownLocation.HasValue
            ? new GeolocationResult(GeolocationStatus.Ok, LastKnownLocation.Value)
            : new GeolocationResult(GeolocationStatus.Timeout, ErrorMessage: "No cached location."));
    }

    /// <inheritdoc />
    public ValueTask<GeolocationResult> GetLocationAsync(
        GeolocationRequest request = default,
        CancellationToken cancellationToken = default)
    {
        LastRequest = request;
        if (!IsSupported)
        {
            return ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Unavailable));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Cancelled));
        }

        if (_results.Count > 0)
        {
            GeolocationResult next = _results.Dequeue();
            if (next.IsOk)
            {
                LastKnownLocation = next.Reading;
            }

            return ValueTask.FromResult(next);
        }

        return ValueTask.FromResult(LastKnownLocation.HasValue
            ? new GeolocationResult(GeolocationStatus.Ok, LastKnownLocation.Value)
            : new GeolocationResult(GeolocationStatus.Timeout, ErrorMessage: "No location enqueued."));
    }

    /// <inheritdoc />
    public ValueTask<bool> StartListeningAsync(
        GeolocationListeningRequest request = default,
        CancellationToken cancellationToken = default)
    {
        _ = request;
        if (!IsSupported || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(false);
        }

        IsListening = true;
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    public void StopListening() => IsListening = false;
}

/// <summary>Deterministic, zero-GC in-memory <see cref="ISensors"/> test double.</summary>
public sealed class InMemorySensors : ISensors
{
    private uint _supportedMask = 0x3Fu;
    private uint _monitoringMask;

    /// <inheritdoc />
    public bool IsSupported => _supportedMask != 0;

    /// <inheritdoc />
    public event Action<SensorReading>? ReadingChanged;

    /// <summary>Configures whether a specific sensor <paramref name="kind"/> is reported as supported.</summary>
    public void SetSensorSupported(SensorKind kind, bool supported)
    {
        uint bit = 1u << (int)kind;
        if (supported)
        {
            _supportedMask |= bit;
        }
        else
        {
            _supportedMask &= ~bit;
            _monitoringMask &= ~bit;
        }
    }

    /// <inheritdoc />
    public bool IsSensorSupported(SensorKind kind) => (_supportedMask & (1u << (int)kind)) != 0;

    /// <inheritdoc />
    public bool IsMonitoring(SensorKind kind) => (_monitoringMask & (1u << (int)kind)) != 0;

    /// <inheritdoc />
    public bool Start(SensorKind kind, SensorSpeed speed = SensorSpeed.UI)
    {
        _ = speed;
        if (!IsSensorSupported(kind))
        {
            return false;
        }

        _monitoringMask |= 1u << (int)kind;
        return true;
    }

    /// <inheritdoc />
    public void Stop(SensorKind kind) => _monitoringMask &= ~(1u << (int)kind);

    /// <summary>Simulates a hardware sensor reading (delivered only while actively monitoring <paramref name="reading"/>.Kind).</summary>
    public void SimulateReading(in SensorReading reading)
    {
        if (IsMonitoring(reading.Kind))
        {
            ReadingChanged?.Invoke(reading);
        }
    }
}

/// <summary>Deterministic, thread-safe, ref-counted in-memory <see cref="IWakelock"/> test double.</summary>
public sealed class InMemoryWakelock : IWakelock
{
    private int _refCount;

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <inheritdoc />
    public bool IsActive => Volatile.Read(ref _refCount) > 0;

    /// <summary>Current active reference count.</summary>
    public int ReferenceCount => Volatile.Read(ref _refCount);

    /// <inheritdoc />
    public void Acquire()
    {
        if (!IsSupported)
        {
            return;
        }

        Interlocked.Increment(ref _refCount);
    }

    /// <inheritdoc />
    public void Release()
    {
        while (true)
        {
            int current = Volatile.Read(ref _refCount);
            if (current <= 0)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _refCount, current - 1, current) == current)
            {
                return;
            }
        }
    }

    /// <inheritdoc />
    public IDisposable AcquireScope()
    {
        Acquire();
        return new WakelockScope(this);
    }
}

/// <summary>Deterministic in-memory <see cref="IBiometrics"/> test double.</summary>
public sealed class InMemoryBiometrics : IBiometrics
{
    private readonly Queue<BiometricAuthResult> _results = new();
    private readonly List<BiometricAuthRequest> _history = new();

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <summary>Capability returned by <see cref="GetCapabilityAsync"/>.</summary>
    public BiometricCapability Capability { get; set; } = new(
        BiometricAvailability.Available,
        BiometricKind.TouchId,
        SupportsDeviceCredentialFallback: true);

    /// <summary>All valid authentication requests recorded so far.</summary>
    public IReadOnlyList<BiometricAuthRequest> History => _history;

    /// <summary>Enqueues the next result returned by <see cref="AuthenticateAsync"/>.</summary>
    public void EnqueueResult(BiometricAuthResult result) => _results.Enqueue(result);

    /// <inheritdoc />
    public ValueTask<BiometricCapability> GetCapabilityAsync(CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(new BiometricCapability(
                BiometricAvailability.Unavailable,
                BiometricKind.None,
                SupportsDeviceCredentialFallback: false));
        }

        return ValueTask.FromResult(Capability);
    }

    /// <inheritdoc />
    public ValueTask<BiometricAuthResult> AuthenticateAsync(
        BiometricAuthRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(new BiometricAuthResult(BiometricAuthStatus.Unavailable));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new BiometricAuthResult(BiometricAuthStatus.UserCancelled));
        }

        if (!request.IsValid)
        {
            return ValueTask.FromResult(new BiometricAuthResult(BiometricAuthStatus.InvalidRequest, "Authentication reason is required."));
        }

        _history.Add(request);
        if (_results.Count > 0)
        {
            return ValueTask.FromResult(_results.Dequeue());
        }

        return ValueTask.FromResult(Capability.IsAvailable
            ? BiometricAuthResult.Succeeded
            : new BiometricAuthResult(BiometricAuthStatus.Unavailable));
    }
}

public sealed partial class InMemoryRaviaBridge
{
    /// <summary>Strongly typed in-memory launcher double.</summary>
    public InMemoryLauncher Launcher { get; } = new();

    /// <summary>Strongly typed in-memory preferences double.</summary>
    public InMemoryPreferences Preferences { get; } = new();

    /// <summary>Strongly typed in-memory connectivity double.</summary>
    public InMemoryConnectivity Connectivity { get; } = new();

    /// <summary>Strongly typed in-memory app info double.</summary>
    public InMemoryAppInfo AppInfo { get; } = new();

    /// <summary>Strongly typed in-memory device info double.</summary>
    public InMemoryDeviceInfo DeviceInfo { get; } = new();

    /// <summary>Strongly typed in-memory permissions double.</summary>
    public InMemoryPermissions Permissions { get; } = new();

    /// <summary>Strongly typed in-memory geolocation double.</summary>
    public InMemoryGeolocation Geolocation { get; } = new();

    /// <summary>Strongly typed in-memory sensors double.</summary>
    public InMemorySensors Sensors { get; } = new();

    /// <summary>Strongly typed in-memory wakelock double.</summary>
    public InMemoryWakelock Wakelock { get; } = new();

    /// <summary>Strongly typed in-memory biometrics double.</summary>
    public InMemoryBiometrics Biometrics { get; } = new();

    ILauncher IRaviaBridge.Launcher => _services.Launcher;
    IPreferences IRaviaBridge.Preferences => _services.Preferences;
    IConnectivity IRaviaBridge.Connectivity => _services.Connectivity;
    IAppInfo IRaviaBridge.AppInfo => _services.AppInfo;
    IDeviceInfo IRaviaBridge.DeviceInfo => _services.DeviceInfo;
    IPermissions IRaviaBridge.Permissions => _services.Permissions;
    IGeolocation IRaviaBridge.Geolocation => _services.Geolocation;
    ISensors IRaviaBridge.Sensors => _services.Sensors;
    IWakelock IRaviaBridge.Wakelock => _services.Wakelock;
    IBiometrics IRaviaBridge.Biometrics => _services.Biometrics;

    partial void InitializeLaneDW2()
    {
        _services.RegisterOrUpdateDefault<ILauncher>(Launcher);
        _services.RegisterOrUpdateDefault<IPreferences>(Preferences);
        _services.RegisterOrUpdateDefault<IConnectivity>(Connectivity);
        _services.RegisterOrUpdateDefault<IAppInfo>(AppInfo);
        _services.RegisterOrUpdateDefault<IDeviceInfo>(DeviceInfo);
        _services.RegisterOrUpdateDefault<IPermissions>(Permissions);
        _services.RegisterOrUpdateDefault<IGeolocation>(Geolocation);
        _services.RegisterOrUpdateDefault<ISensors>(Sensors);
        _services.RegisterOrUpdateDefault<IWakelock>(Wakelock);
        _services.RegisterOrUpdateDefault<IBiometrics>(Biometrics);
        _services.RegisterOrUpdateDefault<IWindowManager>(Windows);
        _services.RegisterOrUpdateDefault<IAccessibilityAnnouncer>(AccessibilityAnnouncer);
    }
}
