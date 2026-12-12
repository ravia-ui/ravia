namespace Ravia.Bridge;

/// <summary>Desired horizontal accuracy level for <see cref="IGeolocation"/> queries.</summary>
public enum GeolocationAccuracy : byte
{
    /// <summary>Platform default balanced accuracy.</summary>
    Default = 0,

    /// <summary>Lowest accuracy (~3 km, minimal power).</summary>
    Lowest = 1,

    /// <summary>Low accuracy (~1 km).</summary>
    Low = 2,

    /// <summary>Medium accuracy (~100–500 m).</summary>
    Medium = 3,

    /// <summary>High accuracy (~10–100 m).</summary>
    High = 4,

    /// <summary>Best available GPS accuracy (&lt; 10 m, highest power).</summary>
    Best = 5,
}

/// <summary>Status returned by <see cref="IGeolocation"/> queries.</summary>
public enum GeolocationStatus : byte
{
    /// <summary>Location fix obtained.</summary>
    Ok = 0,

    /// <summary>Location permission denied or restricted.</summary>
    PermissionDenied = 1,

    /// <summary>OS location services are disabled.</summary>
    Disabled = 2,

    /// <summary>No fix arrived before the configured timeout.</summary>
    Timeout = 3,

    /// <summary>Request cancelled via <see cref="CancellationToken"/>.</summary>
    Cancelled = 4,

    /// <summary>Geolocation is unavailable on this host.</summary>
    Unavailable = 5,

    /// <summary>An unexpected OS error occurred.</summary>
    Error = 6,
}

/// <summary>Configuration for a single-shot <see cref="IGeolocation.GetLocationAsync"/> request.</summary>
/// <param name="Accuracy">Desired accuracy level.</param>
/// <param name="Timeout">Maximum time to wait for a fix (defaults to 15 seconds when omitted).</param>
public readonly record struct GeolocationRequest(
    GeolocationAccuracy Accuracy = GeolocationAccuracy.Medium,
    TimeSpan? Timeout = null)
{
    /// <summary>Effective timeout duration (clamped to a positive value).</summary>
    public TimeSpan EffectiveTimeout => Timeout is { Ticks: > 0 } t ? t : TimeSpan.FromSeconds(15);
}

/// <summary>Configuration for continuous <see cref="IGeolocation.StartListeningAsync"/> updates.</summary>
/// <param name="Accuracy">Desired accuracy level.</param>
/// <param name="MinimumTime">Minimum desired interval between updates (defaults to 5 seconds when omitted).</param>
public readonly record struct GeolocationListeningRequest(
    GeolocationAccuracy Accuracy = GeolocationAccuracy.Medium,
    TimeSpan? MinimumTime = null)
{
    /// <summary>Effective minimum update interval.</summary>
    public TimeSpan EffectiveMinimumTime => MinimumTime is { Ticks: > 0 } t ? t : TimeSpan.FromSeconds(5);
}

/// <summary>Geographic coordinate sample returned by <see cref="IGeolocation"/>.</summary>
public readonly record struct GeolocationReading(
    double Latitude,
    double Longitude,
    double? Altitude = null,
    double? AccuracyMeters = null,
    double? CourseDegrees = null,
    double? SpeedMetersPerSecond = null,
    DateTimeOffset TimestampUtc = default,
    bool IsFromMockProvider = false);

/// <summary>Structured outcome of a single-shot <see cref="IGeolocation"/> request.</summary>
public readonly record struct GeolocationResult(
    GeolocationStatus Status,
    GeolocationReading? Reading = null,
    string? ErrorMessage = null)
{
    /// <summary>True when <see cref="Status"/> is <see cref="GeolocationStatus.Ok"/> and <see cref="Reading"/> has a value.</summary>
    public bool IsOk => Status == GeolocationStatus.Ok && Reading.HasValue;
}

/// <summary>
/// On-demand OS geolocation bridge (CoreLocation on Apple platforms, LocationManager / FusedLocation on Android).
/// Location hardware stays inactive (0% idle CPU / 0 battery drain) unless explicitly requested or listening.
/// </summary>
public interface IGeolocation
{
    /// <summary>True when this host supports geolocation queries.</summary>
    bool IsSupported { get; }

    /// <summary>True while continuous location updates are actively running.</summary>
    bool IsListening { get; }

    /// <summary>Returns the most recent OS-cached location without powering on GPS hardware if available.</summary>
    ValueTask<GeolocationResult> GetLastKnownLocationAsync(CancellationToken cancellationToken = default);

    /// <summary>Requests a fresh location fix according to <paramref name="request"/>.</summary>
    ValueTask<GeolocationResult> GetLocationAsync(
        GeolocationRequest request = default,
        CancellationToken cancellationToken = default);

    /// <summary>Starts continuous foreground location updates delivered via <see cref="LocationChanged"/>.</summary>
    ValueTask<bool> StartListeningAsync(
        GeolocationListeningRequest request = default,
        CancellationToken cancellationToken = default);

    /// <summary>Stops continuous location updates and releases OS location listeners.</summary>
    void StopListening();

    /// <summary>Raised when a new coordinate reading arrives while listening.</summary>
    event Action<GeolocationReading>? LocationChanged;
}
