using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Ravia.Bridge;

namespace Ravia.Web.Bridges;

/// <summary>
/// On-demand browser <see cref="IGeolocation"/> backed by <c>navigator.geolocation</c>.
/// Continuous watches use a 2-arg primitive wakeup pulling 8 <see cref="double"/> fields via
/// <see cref="Span{T}"/> <c>MemoryView</c> at 0 B GC, and GPS stays inactive (0% idle CPU) until started.
/// </summary>
public sealed class BrowserGeolocation : IGeolocation, IDisposable
{
    private readonly Lock _lock = new();
    private readonly IBrowserDeviceInterop _interop;
    private readonly double[] _fixBuffer = new double[8];
    private readonly Action<int, int> _onWatchCallback;
    private GeolocationReading? _lastKnown;
    private int _activeWatchId;
    private long _minIntervalTicks;
    private long _lastEmittedTicks;
    private bool _disposed;

    /// <summary>Creates a <see cref="BrowserGeolocation"/> backed by <paramref name="interop"/>.</summary>
    public BrowserGeolocation(IBrowserDeviceInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _onWatchCallback = OnWatchEvent;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported && _interop.IsGeolocationSupported();

    /// <inheritdoc />
    public bool IsListening => Volatile.Read(ref _activeWatchId) != 0;

    /// <inheritdoc />
    public event Action<GeolocationReading>? LocationChanged;

    /// <inheritdoc />
    public ValueTask<GeolocationResult> GetLastKnownLocationAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Cancelled));
        }

        if (!IsSupported)
        {
            return ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Unavailable));
        }

        GeolocationReading? cached;
        lock (_lock)
        {
            cached = _lastKnown;
        }

        if (cached.HasValue)
        {
            return ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Ok, cached.Value));
        }

        return QueryPositionAsync(highAccuracy: false, timeoutMs: 2_000, maxAgeMs: 300_000, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<GeolocationResult> GetLocationAsync(
        GeolocationRequest request = default,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Cancelled));
        }

        if (!IsSupported)
        {
            return ValueTask.FromResult(new GeolocationResult(GeolocationStatus.Unavailable));
        }

        bool highAccuracy = request.Accuracy >= GeolocationAccuracy.High;
        int timeoutMs = (int)Math.Clamp(request.EffectiveTimeout.TotalMilliseconds, 500, 120_000);
        return QueryPositionAsync(highAccuracy, timeoutMs, maxAgeMs: 0, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> StartListeningAsync(
        GeolocationListeningRequest request = default,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || !IsSupported)
        {
            return ValueTask.FromResult(false);
        }

        lock (_lock)
        {
            if (_disposed)
            {
                return ValueTask.FromResult(false);
            }

            if (_activeWatchId != 0)
            {
                return ValueTask.FromResult(true);
            }

            bool highAccuracy = request.Accuracy >= GeolocationAccuracy.High;
            _minIntervalTicks = (long)(request.EffectiveMinimumTime.TotalSeconds * Stopwatch.Frequency);
            _lastEmittedTicks = 0;
            int id = _interop.StartGeolocationWatch(highAccuracy, timeoutMs: 30_000, _onWatchCallback);
            if (id == 0)
            {
                return ValueTask.FromResult(false);
            }

            Volatile.Write(ref _activeWatchId, id);
            return ValueTask.FromResult(true);
        }
    }

    /// <inheritdoc />
    public void StopListening()
    {
        int watchId;
        lock (_lock)
        {
            watchId = _activeWatchId;
            Volatile.Write(ref _activeWatchId, 0);
        }

        if (watchId != 0)
        {
            _interop.StopGeolocationWatch(watchId);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            LocationChanged = null;
        }

        StopListening();
    }

    private async ValueTask<GeolocationResult> QueryPositionAsync(
        bool highAccuracy,
        int timeoutMs,
        int maxAgeMs,
        CancellationToken cancellationToken)
    {
        int opId = BrowserOperationIds.Next();
        using CancellationTokenRegistration cancelReg = cancellationToken.UnsafeRegister(
            static state =>
            {
                (IBrowserDeviceInterop interop, int id) = ((IBrowserDeviceInterop, int))state!;
                interop.CancelPendingOperation(id);
            },
            (_interop, opId));

        string raw = await _interop.GetCurrentPositionAsync(opId, highAccuracy, timeoutMs, maxAgeMs).ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested || string.Equals(raw, "cancelled", StringComparison.Ordinal))
        {
            return new GeolocationResult(GeolocationStatus.Cancelled);
        }

        if (raw.StartsWith("ok:", StringComparison.Ordinal) && TryParseReading(raw.AsSpan(3), out GeolocationReading reading))
        {
            lock (_lock)
            {
                _lastKnown = reading;
            }

            return new GeolocationResult(GeolocationStatus.Ok, reading);
        }

        return raw switch
        {
            "denied" => new GeolocationResult(GeolocationStatus.PermissionDenied),
            "disabled" => new GeolocationResult(GeolocationStatus.Disabled),
            "timeout" => new GeolocationResult(GeolocationStatus.Timeout),
            "unavailable" => new GeolocationResult(GeolocationStatus.Unavailable),
            _ => new GeolocationResult(
                GeolocationStatus.Error,
                ErrorMessage: raw.StartsWith("error:", StringComparison.Ordinal) ? raw[6..] : raw),
        };
    }

    private void OnWatchEvent(int watchId, int errorCode)
    {
        if (errorCode != 0 || Volatile.Read(ref _activeWatchId) != watchId)
        {
            return;
        }

        long now = Stopwatch.GetTimestamp();
        if (_lastEmittedTicks != 0 && _minIntervalTicks > 0 && now - _lastEmittedTicks < _minIntervalTicks)
        {
            return;
        }

        if (!_interop.ReadGeolocationFix(watchId, _fixBuffer))
        {
            return;
        }

        _lastEmittedTicks = now;
        GeolocationReading reading = ReadingFromBuffer(_fixBuffer);
        _lastKnown = reading;
        LocationChanged?.Invoke(reading);
    }

    private static GeolocationReading ReadingFromBuffer(ReadOnlySpan<double> buf)
    {
        double tsMs = buf[6];
        DateTimeOffset ts = !double.IsNaN(tsMs) && tsMs > 0.0
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)tsMs)
            : default;
        return new GeolocationReading(
            Latitude: buf[0],
            Longitude: buf[1],
            Altitude: double.IsNaN(buf[2]) ? null : buf[2],
            AccuracyMeters: double.IsNaN(buf[3]) ? null : buf[3],
            CourseDegrees: double.IsNaN(buf[4]) ? null : buf[4],
            SpeedMetersPerSecond: double.IsNaN(buf[5]) ? null : buf[5],
            TimestampUtc: ts,
            IsFromMockProvider: buf[7] >= 0.5);
    }

    private static bool TryParseReading(ReadOnlySpan<char> payload, out GeolocationReading reading)
    {
        Span<double> values = stackalloc double[8];
        values.Fill(double.NaN);
        int idx = 0;
        while (!payload.IsEmpty && idx < 8)
        {
            int sep = payload.IndexOf('|');
            ReadOnlySpan<char> part = sep >= 0 ? payload[..sep] : payload;
            payload = sep >= 0 ? payload[(sep + 1)..] : ReadOnlySpan<char>.Empty;
            if (!part.IsEmpty && double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            {
                values[idx] = v;
            }

            idx++;
        }

        if (idx < 2 || double.IsNaN(values[0]) || double.IsNaN(values[1]))
        {
            reading = default;
            return false;
        }

        if (double.IsNaN(values[7]))
        {
            values[7] = 0.0;
        }

        reading = ReadingFromBuffer(values);
        return true;
    }
}

/// <summary>
/// Ref-counted browser <see cref="IWakelock"/> backed by Screen Wake Lock API (<c>navigator.wakeLock.request('screen')</c>)
/// with automatic <c>visibilitychange</c> re-acquire while held, in-flight release race protection, and 0 B GC <see cref="IsActive"/>.
/// </summary>
public sealed class BrowserWakelock : IWakelock, IDisposable
{
    private readonly Lock _lock = new();
    private readonly IBrowserDeviceInterop _interop;
    private readonly Action<bool> _onSentinelStateChanged;
    private int _refCount;
    private bool _sentinelHeld;
    private bool _disposed;

    /// <summary>Creates a <see cref="BrowserWakelock"/> backed by <paramref name="interop"/>.</summary>
    public BrowserWakelock(IBrowserDeviceInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _onSentinelStateChanged = OnSentinelStateChanged;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported && _interop.IsWakelockSupported();

    /// <inheritdoc />
    public bool IsActive => Volatile.Read(ref _refCount) > 0;

    /// <summary>True while the underlying browser <c>WakeLockSentinel</c> is currently held (0 B GC).</summary>
    public bool IsSentinelHeld => Volatile.Read(ref _sentinelHeld);

    /// <inheritdoc />
    public void Acquire()
    {
        bool shouldRequest;
        lock (_lock)
        {
            if (_disposed || !IsSupported)
            {
                return;
            }

            int next = _refCount + 1;
            Volatile.Write(ref _refCount, next);
            shouldRequest = next == 1;
        }

        if (shouldRequest)
        {
            _interop.RequestWakelock(_onSentinelStateChanged);
        }
    }

    /// <inheritdoc />
    public void Release()
    {
        bool shouldRelease = false;
        lock (_lock)
        {
            if (_refCount <= 0)
            {
                return;
            }

            int next = _refCount - 1;
            Volatile.Write(ref _refCount, next);
            if (next == 0)
            {
                Volatile.Write(ref _sentinelHeld, false);
                shouldRelease = true;
            }
        }

        if (shouldRelease)
        {
            _interop.ReleaseWakelock();
        }
    }

    /// <inheritdoc />
    public IDisposable AcquireScope()
    {
        Acquire();
        return new WakelockScope(this);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        bool shouldRelease;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            shouldRelease = _refCount > 0;
            Volatile.Write(ref _refCount, 0);
            Volatile.Write(ref _sentinelHeld, false);
        }

        if (shouldRelease)
        {
            _interop.ReleaseWakelock();
        }
    }

    private void OnSentinelStateChanged(bool held) =>
        Volatile.Write(ref _sentinelHeld, held && Volatile.Read(ref _refCount) > 0);
}

/// <summary>Browser <see cref="INotifications"/> backed by the browser <c>Notification</c> API alongside <see cref="IWebPushService"/>.</summary>
public sealed class BrowserNotifications : INotifications
{
    private readonly IBrowserDeviceInterop _interop;

    /// <summary>Creates a <see cref="BrowserNotifications"/> backed by <paramref name="interop"/>.</summary>
    public BrowserNotifications(IBrowserDeviceInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported && _interop.IsNotificationsSupported();

    /// <inheritdoc />
    public async ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return NotificationPermissionStatus.Denied;
        }

        if (!IsSupported)
        {
            return NotificationPermissionStatus.Unavailable;
        }

        string current = _interop.GetNotificationPermission();
        if (string.Equals(current, "granted", StringComparison.Ordinal))
        {
            return NotificationPermissionStatus.Granted;
        }

        if (string.Equals(current, "denied", StringComparison.Ordinal))
        {
            return NotificationPermissionStatus.Denied;
        }

        if (string.Equals(current, "unavailable", StringComparison.Ordinal))
        {
            return NotificationPermissionStatus.Unavailable;
        }

        string requested = await _interop.RequestNotificationPermissionAsync().ConfigureAwait(false);
        return requested switch
        {
            "granted" => NotificationPermissionStatus.Granted,
            "denied" => NotificationPermissionStatus.Denied,
            "default" => NotificationPermissionStatus.NotDetermined,
            _ => NotificationPermissionStatus.Unavailable,
        };
    }

    /// <inheritdoc />
    public ValueTask<NotificationResult> ShowAsync(
        NotificationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.Error, "Cancelled."));
        }

        if (string.IsNullOrWhiteSpace(request.Id) || string.IsNullOrWhiteSpace(request.Title))
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.InvalidRequest, "Notification Id and Title are required."));
        }

        if (!IsSupported)
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.Unavailable));
        }

        string outcome = _interop.ShowNotification(request.Id, request.Title, request.Body ?? string.Empty, !request.PlaySound);
        NotificationResult result = outcome switch
        {
            "delivered" => new NotificationResult(NotificationStatus.Delivered),
            "denied" => new NotificationResult(NotificationStatus.PermissionDenied, "Notification permission not granted."),
            "unavailable" => new NotificationResult(NotificationStatus.Unavailable),
            _ => new NotificationResult(NotificationStatus.Error, outcome),
        };
        return ValueTask.FromResult(result);
    }

    /// <inheritdoc />
    public ValueTask<bool> CancelAsync(string id, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || string.IsNullOrWhiteSpace(id) || !IsSupported)
        {
            return ValueTask.FromResult(false);
        }

        return ValueTask.FromResult(_interop.CancelNotification(id));
    }
}

/// <summary>
/// Browser <see cref="IDeepLinkService"/> observing initial <c>window.location</c>, runtime
/// <c>popstate</c>/<c>hashchange</c>, and optional same-origin <c>BroadcastChannel</c> forwarding.
/// Automatically scrubs OAuth callback tokens via <see cref="BrowserOAuthUrlScrubber"/> before latching
/// <see cref="InitialUri"/> or <see cref="LatestUri"/>.
/// </summary>
public sealed class BrowserDeepLinkService : IDeepLinkService, IDisposable
{
    private readonly Lock _lock = new();
    private readonly IBrowserNavigationInterop _interop;
    private readonly string? _broadcastChannelName;
    private readonly List<Action<DeepLinkEvent>> _subscribers = new();
    private readonly Action<string, string?> _onIncomingCallback;
    private IDisposable? _observerRegistration;
    private Uri? _initialUri;
    private Uri? _latestUri;
    private bool _initialConsumed;
    private bool _disposed;

    /// <summary>Creates a <see cref="BrowserDeepLinkService"/> backed by <paramref name="interop"/>.</summary>
    public BrowserDeepLinkService(IBrowserNavigationInterop interop, string? broadcastChannelName = "ravia-deeplink")
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _broadcastChannelName = string.IsNullOrWhiteSpace(broadcastChannelName) ? null : broadcastChannelName;
        _onIncomingCallback = OnIncomingUrl;

        string initialHref = interop.GetFullLocationHref();
        if (TryNormalizeScrubbedUri(initialHref, out Uri? scrubbed))
        {
            _initialUri = scrubbed;
            _latestUri = scrubbed;
        }
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public Uri? InitialUri
    {
        get
        {
            lock (_lock)
            {
                return _initialConsumed ? null : _initialUri;
            }
        }
    }

    /// <inheritdoc />
    public Uri? LatestUri
    {
        get
        {
            lock (_lock)
            {
                return _latestUri;
            }
        }
    }

    /// <inheritdoc />
    public bool TryConsumeInitialUri([MaybeNullWhen(false)] out Uri uri)
    {
        lock (_lock)
        {
            if (!_initialConsumed && _initialUri is not null)
            {
                uri = _initialUri;
                _initialConsumed = true;
                return true;
            }
        }

        uri = null;
        return false;
    }

    /// <inheritdoc />
    public IDisposable Subscribe(Action<DeepLinkEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_lock)
        {
            if (_disposed)
            {
                return NoOpDisposable.Instance;
            }

            bool wasEmpty = _subscribers.Count == 0;
            _subscribers.Add(handler);
            if (wasEmpty && _observerRegistration is null)
            {
                _observerRegistration = _interop.RegisterDeepLinkObserver(_broadcastChannelName, _onIncomingCallback);
            }
        }

        return new Subscription(this, handler);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        IDisposable? toDispose;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _subscribers.Clear();
            toDispose = _observerRegistration;
            _observerRegistration = null;
        }

        toDispose?.Dispose();
    }

    private void OnIncomingUrl(string rawUrl, string? source)
    {
        if (!TryNormalizeScrubbedUri(rawUrl, out Uri? uri))
        {
            return;
        }

        Action<DeepLinkEvent>[] snapshot;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _latestUri = uri;
            if (_subscribers.Count == 0)
            {
                return;
            }

            snapshot = _subscribers.ToArray();
        }

        var ev = new DeepLinkEvent(uri, source, IsInitialLaunch: false);
        for (int i = 0; i < snapshot.Length; i++)
        {
            snapshot[i](ev);
        }
    }

    private void Unsubscribe(Action<DeepLinkEvent> handler)
    {
        IDisposable? toDispose = null;
        lock (_lock)
        {
            _ = _subscribers.Remove(handler);
            if (_subscribers.Count == 0 && _observerRegistration is not null)
            {
                toDispose = _observerRegistration;
                _observerRegistration = null;
            }
        }

        toDispose?.Dispose();
    }

    private static bool TryNormalizeScrubbedUri(string? rawUrl, [MaybeNullWhen(false)] out Uri uri)
    {
        if (BrowserOAuthUrlScrubber.TryScrubSensitiveParams(rawUrl, out string? scrubbed, out _) &&
            Uri.TryCreate(scrubbed, UriKind.Absolute, out Uri? parsed))
        {
            uri = parsed;
            return true;
        }

        uri = null;
        return false;
    }

    private sealed class Subscription(BrowserDeepLinkService owner, Action<DeepLinkEvent> handler) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.Unsubscribe(handler);
            }
        }
    }

    private sealed class NoOpDisposable : IDisposable
    {
        internal static readonly NoOpDisposable Instance = new();
        public void Dispose() { }
    }
}
