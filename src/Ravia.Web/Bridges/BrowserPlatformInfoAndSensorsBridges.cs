using System.Diagnostics;
using Ravia.Bridge;

namespace Ravia.Web.Bridges;

/// <summary>Configuration options for <see cref="BrowserAppInfo"/>.</summary>
/// <param name="PackageName">Optional application identifier (defaults to browser origin hostname).</param>
/// <param name="Name">Optional application display name (defaults to <c>document.title</c>).</param>
/// <param name="VersionString">Marketing version string.</param>
/// <param name="BuildString">Build number string.</param>
public readonly record struct BrowserAppInfoOptions(
    string? PackageName = null,
    string? Name = null,
    string VersionString = "1.0.0",
    string BuildString = "0");

/// <summary>Browser <see cref="IAppInfo"/> reading origin, title, color-scheme preference, and RTL direction.</summary>
public sealed class BrowserAppInfo : IAppInfo
{
    private readonly IBrowserDeviceInterop _interop;
    private readonly BrowserAppInfoOptions _options;

    /// <summary>Creates a <see cref="BrowserAppInfo"/> backed by <paramref name="interop"/>.</summary>
    public BrowserAppInfo(IBrowserDeviceInterop interop, BrowserAppInfoOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _options = options;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public string PackageName =>
        !string.IsNullOrWhiteSpace(_options.PackageName)
            ? _options.PackageName
            : FallbackNonEmpty(_interop.GetAppInfoSnapshot().Hostname, "ravia.web");

    /// <inheritdoc />
    public string Name =>
        !string.IsNullOrWhiteSpace(_options.Name)
            ? _options.Name
            : FallbackNonEmpty(_interop.GetAppInfoSnapshot().DocumentTitle, "Ravia Web App");

    /// <inheritdoc />
    public string VersionString => string.IsNullOrWhiteSpace(_options.VersionString) ? "1.0.0" : _options.VersionString;

    /// <inheritdoc />
    public string BuildString => string.IsNullOrWhiteSpace(_options.BuildString) ? "0" : _options.BuildString;

    /// <inheritdoc />
    public AppThemePreference RequestedTheme =>
        !_interop.IsSupported
            ? AppThemePreference.Unspecified
            : _interop.GetAppInfoSnapshot().PrefersDarkTheme
                ? AppThemePreference.Dark
                : AppThemePreference.Light;

    /// <inheritdoc />
    public AppLayoutDirection RequestedLayoutDirection =>
        _interop.IsSupported && _interop.GetAppInfoSnapshot().IsRightToLeft
            ? AppLayoutDirection.RightToLeft
            : AppLayoutDirection.LeftToRight;

    /// <inheritdoc />
    public void ShowSettingsUI()
    {
        // Browsers forbid programmatically opening browser/OS settings screens.
    }

    private static string FallbackNonEmpty(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;
}

/// <summary>Browser <see cref="IDeviceInfo"/> classifying Client Hints and <c>navigator.userAgent</c> purely in C#.</summary>
public sealed class BrowserDeviceInfo : IDeviceInfo
{
    private readonly IBrowserDeviceInterop _interop;

    /// <summary>Creates a <see cref="BrowserDeviceInfo"/> backed by <paramref name="interop"/>.</summary>
    public BrowserDeviceInfo(IBrowserDeviceInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public string Model => ClassifyModel(_interop.GetDeviceInfoSnapshot().UserAgent);

    /// <inheritdoc />
    public string Manufacturer
    {
        get
        {
            string vendor = _interop.GetDeviceInfoSnapshot().Vendor;
            return string.IsNullOrWhiteSpace(vendor) ? "Web" : vendor;
        }
    }

    /// <inheritdoc />
    public string Name => "Web Browser";

    /// <inheritdoc />
    public string VersionString => ParseEngineVersion(_interop.GetDeviceInfoSnapshot().UserAgent);

    /// <inheritdoc />
    public DevicePlatformKind Platform => ClassifyPlatform(_interop.GetDeviceInfoSnapshot());

    /// <inheritdoc />
    public DeviceIdiomKind Idiom => ClassifyIdiom(_interop.GetDeviceInfoSnapshot());

    /// <inheritdoc />
    public DeviceTypeKind DeviceType =>
        _interop.GetDeviceInfoSnapshot().IsWebDriver ? DeviceTypeKind.Virtual : DeviceTypeKind.Physical;

    /// <summary>Classifies the host OS family from Client Hints and <c>userAgent</c> in C#.</summary>
    public static DevicePlatformKind ClassifyPlatform(BrowserDeviceInfoSnapshot snap)
    {
        string hint = snap.PlatformHint ?? string.Empty;
        string ua = snap.UserAgent ?? string.Empty;
        if (hint.Contains("iOS", StringComparison.OrdinalIgnoreCase) ||
            ua.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ||
            ua.Contains("iPad", StringComparison.OrdinalIgnoreCase) ||
            (hint.Contains("Mac", StringComparison.OrdinalIgnoreCase) && snap.MaxTouchPoints > 1))
        {
            return DevicePlatformKind.iOS;
        }

        if (hint.Contains("Android", StringComparison.OrdinalIgnoreCase) || ua.Contains("Android", StringComparison.OrdinalIgnoreCase))
        {
            return DevicePlatformKind.Android;
        }

        if (hint.Contains("Mac", StringComparison.OrdinalIgnoreCase) || ua.Contains("Macintosh", StringComparison.OrdinalIgnoreCase))
        {
            return DevicePlatformKind.MacOS;
        }

        if (hint.Contains("Win", StringComparison.OrdinalIgnoreCase) || ua.Contains("Windows", StringComparison.OrdinalIgnoreCase))
        {
            return DevicePlatformKind.Windows;
        }

        if (hint.Contains("Linux", StringComparison.OrdinalIgnoreCase) ||
            hint.Contains("Chrome OS", StringComparison.OrdinalIgnoreCase) ||
            ua.Contains("Linux", StringComparison.OrdinalIgnoreCase) ||
            ua.Contains("CrOS", StringComparison.OrdinalIgnoreCase))
        {
            return DevicePlatformKind.Linux;
        }

        return DevicePlatformKind.Unknown;
    }

    /// <summary>Classifies hardware form factor from Client Hints, touch points, and screen width in C#.</summary>
    public static DeviceIdiomKind ClassifyIdiom(BrowserDeviceInfoSnapshot snap)
    {
        string ua = snap.UserAgent ?? string.Empty;
        if (ua.Contains("TV", StringComparison.OrdinalIgnoreCase) || ua.Contains("SmartTV", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceIdiomKind.TV;
        }

        if (ua.Contains("iPad", StringComparison.OrdinalIgnoreCase) ||
            (snap.MaxTouchPoints > 1 && snap.ScreenWidth >= 768 && snap.ScreenWidth <= 1366 && !snap.IsMobileHint))
        {
            return DeviceIdiomKind.Tablet;
        }

        if (snap.IsMobileHint || ua.Contains("Mobile", StringComparison.OrdinalIgnoreCase) || ua.Contains("iPhone", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceIdiomKind.Phone;
        }

        return DeviceIdiomKind.Desktop;
    }

    private static string ClassifyModel(string? userAgent)
    {
        string ua = userAgent ?? string.Empty;
        if (ua.Contains("Firefox/", StringComparison.OrdinalIgnoreCase))
        {
            return "Browser (Gecko)";
        }

        if (ua.Contains("Chrome/", StringComparison.OrdinalIgnoreCase) || ua.Contains("Edg/", StringComparison.OrdinalIgnoreCase))
        {
            return "Browser (Chromium)";
        }

        if (ua.Contains("Safari/", StringComparison.OrdinalIgnoreCase))
        {
            return "Browser (WebKit)";
        }

        return "Browser";
    }

    private static string ParseEngineVersion(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return "0.0";
        }

        ReadOnlySpan<string> tokens = ["Chrome/", "Firefox/", "Version/", "Edg/"];
        for (int i = 0; i < tokens.Length; i++)
        {
            int idx = userAgent.IndexOf(tokens[i], StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                int start = idx + tokens[i].Length;
                int end = start;
                while (end < userAgent.Length && (char.IsDigit(userAgent[end]) || userAgent[end] == '.'))
                {
                    end++;
                }

                if (end > start)
                {
                    return userAgent[start..end];
                }
            }
        }

        return "0.0";
    }
}

/// <summary>
/// Browser <see cref="IPermissions"/> implementing all 9 <see cref="AppPermission"/> values via
/// <c>navigator.permissions.query</c>, <c>Notification.permission</c>, WebAuthn capability,
/// and short-lived <c>getUserMedia</c> prompts (immediately stopping tracks).
/// </summary>
public sealed class BrowserPermissions : IPermissions
{
    private readonly IBrowserDeviceInterop _interop;
    private readonly IBrowserAuthInterop? _authInterop;

    /// <summary>Creates a <see cref="BrowserPermissions"/> backed by <paramref name="interop"/>.</summary>
    public BrowserPermissions(IBrowserDeviceInterop interop, IBrowserAuthInterop? authInterop = null)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _authInterop = authInterop ?? interop as IBrowserAuthInterop;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public async ValueTask<AppPermissionStatus> CheckStatusAsync(
        AppPermission permission,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || !_interop.IsSupported)
        {
            return AppPermissionStatus.Unavailable;
        }

        switch (permission)
        {
            case AppPermission.Camera:
                return MapQueryState(await _interop.QueryPermissionAsync("camera").ConfigureAwait(false));
            case AppPermission.Microphone:
                return MapQueryState(await _interop.QueryPermissionAsync("microphone").ConfigureAwait(false));
            case AppPermission.LocationWhenInUse:
                return MapQueryState(await _interop.QueryPermissionAsync("geolocation").ConfigureAwait(false));
            case AppPermission.Notifications:
                return MapNotificationState(_interop.GetNotificationPermission());
            case AppPermission.Biometrics:
                if (_authInterop is null)
                {
                    return AppPermissionStatus.Unavailable;
                }

                return await _authInterop.IsWebAuthnAvailableAsync().ConfigureAwait(false)
                    ? AppPermissionStatus.Granted
                    : AppPermissionStatus.Unavailable;
            case AppPermission.LocationAlways:
            case AppPermission.Photos:
            case AppPermission.Contacts:
            case AppPermission.Bluetooth:
            default:
                return AppPermissionStatus.Unavailable;
        }
    }

    /// <inheritdoc />
    public async ValueTask<AppPermissionStatus> RequestAsync(
        AppPermission permission,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || !_interop.IsSupported)
        {
            return AppPermissionStatus.Unavailable;
        }

        switch (permission)
        {
            case AppPermission.Notifications:
                return MapNotificationState(await _interop.RequestNotificationPermissionAsync().ConfigureAwait(false));
            case AppPermission.Camera:
                return MapQueryState(await _interop.RequestMediaPermissionAsync(audio: false, video: true).ConfigureAwait(false));
            case AppPermission.Microphone:
                return MapQueryState(await _interop.RequestMediaPermissionAsync(audio: true, video: false).ConfigureAwait(false));
            case AppPermission.LocationWhenInUse:
                if (!_interop.IsGeolocationSupported())
                {
                    return AppPermissionStatus.Unavailable;
                }

                int opId = BrowserOperationIds.Next();
                using (CancellationTokenRegistration reg = cancellationToken.UnsafeRegister(
                    static state =>
                    {
                        (IBrowserDeviceInterop interop, int id) = ((IBrowserDeviceInterop, int))state!;
                        interop.CancelPendingOperation(id);
                    },
                    (_interop, opId)))
                {
                    string raw = await _interop.GetCurrentPositionAsync(opId, highAccuracy: false, timeoutMs: 5_000, maxAgeMs: 60_000).ConfigureAwait(false);
                    if (raw.StartsWith("ok:", StringComparison.Ordinal))
                    {
                        return AppPermissionStatus.Granted;
                    }

                    return raw switch
                    {
                        "denied" => AppPermissionStatus.Denied,
                        "disabled" => AppPermissionStatus.Disabled,
                        "unavailable" => AppPermissionStatus.Unavailable,
                        _ => AppPermissionStatus.Unknown,
                    };
                }
            case AppPermission.Biometrics:
                return await CheckStatusAsync(AppPermission.Biometrics, cancellationToken).ConfigureAwait(false);
            case AppPermission.LocationAlways:
            case AppPermission.Photos:
            case AppPermission.Contacts:
            case AppPermission.Bluetooth:
            default:
                return AppPermissionStatus.Unavailable;
        }
    }

    /// <summary>
    /// Requests iOS Safari <c>DeviceMotionEvent</c>/<c>DeviceOrientationEvent.requestPermission()</c>
    /// when exposed by the browser (returns <see cref="AppPermissionStatus.Granted"/> on browsers that do not require it).
    /// </summary>
    public async ValueTask<AppPermissionStatus> RequestMotionSensorsAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || !_interop.IsSupported)
        {
            return AppPermissionStatus.Unavailable;
        }

        return MapQueryState(await _interop.RequestMotionSensorPermissionAsync().ConfigureAwait(false));
    }

    /// <inheritdoc />
    public bool ShouldShowRationale(AppPermission permission)
    {
        _ = permission;
        return false;
    }

    private static AppPermissionStatus MapQueryState(string state) =>
        state switch
        {
            "granted" => AppPermissionStatus.Granted,
            "denied" => AppPermissionStatus.Denied,
            "prompt" => AppPermissionStatus.Unknown,
            "disabled" => AppPermissionStatus.Disabled,
            _ => AppPermissionStatus.Unavailable,
        };

    private static AppPermissionStatus MapNotificationState(string state) =>
        state switch
        {
            "granted" => AppPermissionStatus.Granted,
            "denied" => AppPermissionStatus.Denied,
            "default" => AppPermissionStatus.Unknown,
            _ => AppPermissionStatus.Unavailable,
        };
}

/// <summary>Zero-GC browser <see cref="IHaptics"/> backed by <c>navigator.vibrate</c>.</summary>
public sealed class BrowserHaptics : IHaptics
{
    private readonly IBrowserCoreInterop _interop;

    /// <summary>Creates a <see cref="BrowserHaptics"/> backed by <paramref name="interop"/>.</summary>
    public BrowserHaptics(IBrowserCoreInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported && _interop.IsVibrationSupported();

    /// <inheritdoc />
    public bool Trigger(HapticFeedbackKind kind) => _interop.Vibrate((int)kind);
}

/// <summary>
/// On-demand browser <see cref="ISensors"/> backed by <c>devicemotion</c> and <c>deviceorientation</c>
/// with 4-arg primitive callbacks, pure C# Euler-to-quaternion conversion at 0 B GC, and 0% idle CPU when stopped.
/// </summary>
public sealed class BrowserSensors : ISensors, IDisposable
{
    private const int SensorCount = 6;
    private readonly Lock _lock = new();
    private readonly IBrowserDeviceInterop _interop;
    private readonly Action<int, double, double, double> _onSampleCallback;
    private readonly long[] _minIntervalTicks = new long[SensorCount];
    private readonly long[] _lastSampleTicks = new long[SensorCount];
    private int _activeMask;
    private bool _disposed;

    /// <summary>Creates a <see cref="BrowserSensors"/> backed by <paramref name="interop"/>.</summary>
    public BrowserSensors(IBrowserDeviceInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _onSampleCallback = OnSample;
    }

    /// <inheritdoc />
    public bool IsSupported =>
        _interop.IsSupported &&
        (_interop.IsSensorApiSupported((int)SensorKind.Accelerometer) ||
         _interop.IsSensorApiSupported((int)SensorKind.Gyroscope) ||
         _interop.IsSensorApiSupported((int)SensorKind.Compass) ||
         _interop.IsSensorApiSupported((int)SensorKind.Orientation));

    /// <inheritdoc />
    public event Action<SensorReading>? ReadingChanged;

    /// <summary>Requests iOS Safari motion/orientation sensor permission from a user gesture when required.</summary>
    public async ValueTask<bool> RequestPermissionAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || !_interop.IsSupported)
        {
            return false;
        }

        string status = await _interop.RequestMotionSensorPermissionAsync().ConfigureAwait(false);
        return string.Equals(status, "granted", StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public bool IsSensorSupported(SensorKind kind) =>
        _interop.IsSupported &&
        kind is SensorKind.Accelerometer or SensorKind.Gyroscope or SensorKind.Compass or SensorKind.Orientation &&
        _interop.IsSensorApiSupported((int)kind);

    /// <inheritdoc />
    public bool IsMonitoring(SensorKind kind)
    {
        int idx = (int)kind;
        return idx is >= 0 and < SensorCount && (Volatile.Read(ref _activeMask) & (1 << idx)) != 0;
    }

    /// <inheritdoc />
    public bool Start(SensorKind kind, SensorSpeed speed = SensorSpeed.UI)
    {
        int idx = (int)kind;
        if (idx is < 0 or >= SensorCount || !IsSensorSupported(kind))
        {
            return false;
        }

        int minMs = SpeedToIntervalMs(speed);
        lock (_lock)
        {
            if (_disposed)
            {
                return false;
            }

            if ((_activeMask & (1 << idx)) != 0)
            {
                _minIntervalTicks[idx] = (long)(minMs * (Stopwatch.Frequency / 1000.0));
                return true;
            }

            _minIntervalTicks[idx] = (long)(minMs * (Stopwatch.Frequency / 1000.0));
            _lastSampleTicks[idx] = 0;
            if (!_interop.StartSensorStream(idx, minMs, _onSampleCallback))
            {
                return false;
            }

            Volatile.Write(ref _activeMask, _activeMask | (1 << idx));
            return true;
        }
    }

    /// <inheritdoc />
    public void Stop(SensorKind kind)
    {
        int idx = (int)kind;
        if (idx is < 0 or >= SensorCount)
        {
            return;
        }

        bool wasActive;
        lock (_lock)
        {
            wasActive = (_activeMask & (1 << idx)) != 0;
            if (wasActive)
            {
                Volatile.Write(ref _activeMask, _activeMask & ~(1 << idx));
            }
        }

        if (wasActive)
        {
            _interop.StopSensorStream(idx);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        int mask;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            mask = _activeMask;
            Volatile.Write(ref _activeMask, 0);
            ReadingChanged = null;
        }

        for (int i = 0; i < SensorCount; i++)
        {
            if ((mask & (1 << i)) != 0)
            {
                _interop.StopSensorStream(i);
            }
        }
    }

    /// <summary>
    /// Converts W3C <c>DeviceOrientation</c> Euler angles in degrees (<paramref name="alphaDeg"/> Z,
    /// <paramref name="betaDeg"/> X', <paramref name="gammaDeg"/> Y'') into a normalized unit quaternion with 0 B GC.
    /// </summary>
    public static void EulerDegreesToQuaternion(
        double alphaDeg,
        double betaDeg,
        double gammaDeg,
        out float x,
        out float y,
        out float z,
        out float w)
    {
        const double DegToRad = Math.PI / 180.0;
        double halfZ = alphaDeg * DegToRad * 0.5;
        double halfX = betaDeg * DegToRad * 0.5;
        double halfY = gammaDeg * DegToRad * 0.5;

        double cz = Math.Cos(halfZ);
        double sz = Math.Sin(halfZ);
        double cx = Math.Cos(halfX);
        double sx = Math.Sin(halfX);
        double cy = Math.Cos(halfY);
        double sy = Math.Sin(halfY);

        double qw = (cx * cy * cz) - (sx * sy * sz);
        double qx = (sx * cy * cz) - (cx * sy * sz);
        double qy = (cx * sy * cz) + (sx * cy * sz);
        double qz = (cx * cy * sz) + (sx * sy * cz);

        double invLen = 1.0 / Math.Sqrt((qx * qx) + (qy * qy) + (qz * qz) + (qw * qw));
        x = (float)(qx * invLen);
        y = (float)(qy * invLen);
        z = (float)(qz * invLen);
        w = (float)(qw * invLen);
    }

    private void OnSample(int rawKind, double v1, double v2, double v3)
    {
        if (rawKind is < 0 or >= SensorCount || (Volatile.Read(ref _activeMask) & (1 << rawKind)) == 0)
        {
            return;
        }

        long now = Stopwatch.GetTimestamp();
        long minTicks = _minIntervalTicks[rawKind];
        long last = _lastSampleTicks[rawKind];
        if (last != 0 && minTicks > 0 && now - last < minTicks)
        {
            return;
        }

        _lastSampleTicks[rawKind] = now;
        SensorKind kind = (SensorKind)rawKind;
        SensorReading reading;
        if (kind == SensorKind.Orientation)
        {
            EulerDegreesToQuaternion(v1, v2, v3, out float qx, out float qy, out float qz, out float qw);
            reading = new SensorReading(kind, qx, qy, qz, qw, 0.0, now);
        }
        else if (kind == SensorKind.Compass)
        {
            reading = new SensorReading(kind, 0f, 0f, 0f, 0f, v1, now);
        }
        else
        {
            reading = new SensorReading(kind, (float)v1, (float)v2, (float)v3, 0f, 0.0, now);
        }

        ReadingChanged?.Invoke(reading);
    }

    private static int SpeedToIntervalMs(SensorSpeed speed) =>
        speed switch
        {
            SensorSpeed.Fastest => 0,
            SensorSpeed.Game => 20,
            SensorSpeed.UI => 50,
            _ => 50,
        };
}
