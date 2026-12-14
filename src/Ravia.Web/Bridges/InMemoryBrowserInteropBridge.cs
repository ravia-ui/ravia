using System.Globalization;
using Ravia.Bridge;

namespace Ravia.Web.Bridges;

/// <summary>
/// Deterministic in-memory <see cref="IBrowserInteropBridge"/> for headless tests and <c>--self-check</c>,
/// simulating all browser APIs (storage, WebCrypto/IndexedDB secure store, OIDC PKCE popup/redirect &amp; COOP,
/// WebAuthn, File System Access API, geolocation <see cref="Span{T}"/> pull, wakelock visibility,
/// notifications, deep links, connectivity profiles, permissions, haptics, sensors, and active listener hygiene).
/// </summary>
public sealed partial class InMemoryBrowserInteropBridge : IBrowserInteropBridge
{
    private const string TabSessionKey = "ravia.sec.__tab";
    private const string SecurePrefix = "ravia.sec.";
    private const int MaxTabKeyRingEntries = 8;

    private readonly Dictionary<string, string> _storage = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _sessionStorage = new(StringComparer.Ordinal);
    private readonly List<string> _idbTabKeyRing = new();
    private readonly Dictionary<string, string> _idbPersistentSecrets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _virtualFileBytes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _releasedVirtualFiles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _activeNotifications = new(StringComparer.Ordinal);
    private readonly Dictionary<int, double[]> _geoFixes = new();
    private readonly Dictionary<int, Action<int, int>> _geoWatches = new();
    private readonly Dictionary<int, Action<int, double, double, double>> _sensorStreams = new();
    private readonly List<Action<bool, int, bool>> _connectivityObservers = new();
    private readonly List<Action> _pageLifecycleObservers = new();
    private readonly List<Action<string, int>> _popStateObservers = new();
    private readonly Dictionary<string, List<Action<string>>> _broadcastObservers = new(StringComparer.Ordinal);
    private readonly List<(string? Channel, Action<string, string?> Callback)> _deepLinkObservers = new();
    private readonly List<string> _history = new() { "/" };
    private readonly List<(string Channel, string Message)> _broadcastMessages = new();
    private readonly List<(string FileName, int ByteCount, string MimeType)> _downloads = new();
    private readonly List<string> _printedJobs = new();
    private readonly List<string> _openedUrls = new();
    private readonly List<string> _navigatedUrls = new();
    private readonly List<int> _cancelledOperationIds = new();
    private readonly List<int> _vibratedPatterns = new();
    private readonly Dictionary<string, string> _permissionStates = new(StringComparer.OrdinalIgnoreCase);

    private Action? _onAfterEvent;
    private Action<bool>? _wakelockCallback;
    private string? _inMemorySessionKeyId;
    private string? _idbMasterKeyId;
    private string? _clipboard;
    private string _origin = "https://app.ravia.example";
    private int _historyIndex;
    private int _nextWatchId;
    private int _nextTabKeySeq;
    private int _nextVirtualHandleId;
    private bool _beforeUnloadAttached;
    private int _beforeUnloadAttachCount;
    private int _beforeUnloadDetachCount;
    private int _historyGoCount;
    private bool _online = true;
    private ConnectionProfiles _connectionProfiles = ConnectionProfiles.Unknown;
    private bool _isConstrainedConnection;
    private bool _webAuthnAvailable = true;
    private string _webAuthnAuthOutcome = "succeeded";
    private string _shareOutcome = "presented";
    private string[] _pickerResult = Array.Empty<string>();
    private string? _savePickerResult;
    private string? _lastVapidKey;
    private bool _pushSubscribed;
    private bool _wakelockHeld;
    private int _wakelockRequestCount;
    private int _wakelockReleaseCount;
    private int _wakelockReacquireCount;
    private bool _isPageHidden;
    private bool _localStorageAvailable = true;
    private int _localStorageQuotaBytes = int.MaxValue;
    private bool _sessionStorageAvailable = true;
    private bool _secureCryptoAvailable = true;
    private bool _indexedDbAvailable = true;
    private bool _simulateSecureStoreQuotaExceeded;
    private bool _opfsAvailable = true;
    private bool _canSaveFile;
    private bool _supportsDirectoryPicker = true;
    private bool _geolocationSupported = true;
    private bool _wakelockSupported = true;
    private bool _notificationsSupported = true;
    private bool _vibrationSupported = true;
    private bool _crossOriginIsolated;
    private string _notificationPermission = "default";
    private string _notificationRequestOutcome = "granted";
    private string _mediaPermissionOutcome = "granted";
    private string _motionPermissionOutcome = "granted";
    private string _oauthPopupOutcome = "cancelled";
    private bool _oauthPopupBlocked;
    private string _currentPositionOutcome = "ok:52.2297|21.0122|100|12.5|45|1.2|1700000000000|0";
    private int _supportedSensorMask = (1 << (int)SensorKind.Accelerometer) | (1 << (int)SensorKind.Gyroscope) | (1 << (int)SensorKind.Compass) | (1 << (int)SensorKind.Orientation);
    private BrowserAppInfoSnapshot _appInfoSnapshot = new("app.ravia.example", "Ravia Web App", true, false);
    private BrowserDeviceInfoSnapshot _deviceInfoSnapshot = new("macOS", false, "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 Chrome/134.0.0.0 Safari/537.36", "Google Inc.", 0, 1440, false);

    /// <summary>True when the JS <c>beforeunload</c> listener is currently attached.</summary>
    public bool IsBeforeUnloadAttached => _beforeUnloadAttached;

    /// <summary>Count of transitions attaching <c>beforeunload</c>.</summary>
    public int BeforeUnloadAttachCount => _beforeUnloadAttachCount;

    /// <summary>Count of transitions detaching <c>beforeunload</c>.</summary>
    public int BeforeUnloadDetachCount => _beforeUnloadDetachCount;

    /// <summary>Count of <c>history.go(delta)</c> invocations.</summary>
    public int HistoryGoCount => _historyGoCount;

    /// <summary>Recorded <c>window.print()</c> job names.</summary>
    public IReadOnlyList<string> PrintedJobs => _printedJobs;

    /// <summary>Recorded Blob downloads.</summary>
    public IReadOnlyList<(string FileName, int ByteCount, string MimeType)> Downloads => _downloads;

    /// <summary>Recorded BroadcastChannel messages.</summary>
    public IReadOnlyList<(string Channel, string Message)> BroadcastMessages => _broadcastMessages;

    /// <summary>Recorded launched URLs.</summary>
    public IReadOnlyList<string> OpenedUrls => _openedUrls;

    /// <summary>Recorded same-tab navigation URLs triggered by <see cref="NavigateSameTab"/>.</summary>
    public IReadOnlyList<string> NavigatedUrls => _navigatedUrls;

    /// <summary>Recorded operation IDs cancelled via <see cref="CancelPendingOperation"/>.</summary>
    public IReadOnlyList<int> CancelledOperationIds => _cancelledOperationIds;

    /// <summary>Recorded vibration pattern codes triggered via <see cref="Vibrate"/>.</summary>
    public IReadOnlyList<int> VibratedPatterns => _vibratedPatterns;

    /// <summary>Released virtual file handle paths.</summary>
    public IReadOnlyCollection<string> ReleasedVirtualFiles => _releasedVirtualFiles;

    /// <summary>Last VAPID public key passed to <see cref="PushSubscribeAsync"/>.</summary>
    public string? LastVapidKey => _lastVapidKey;

    /// <summary>True when a browser push subscription is active.</summary>
    public bool IsPushSubscribed => _pushSubscribed;

    /// <summary>Count of active connectivity observers (for 0% idle CPU assertions).</summary>
    public int ActiveConnectivityObserverCount => _connectivityObservers.Count;

    /// <summary>Count of active geolocation watches (for 0% idle CPU assertions).</summary>
    public int ActiveGeolocationWatchCount => _geoWatches.Count;

    /// <summary>Count of active sensor streams (for 0% idle CPU assertions).</summary>
    public int ActiveSensorStreamCount => _sensorStreams.Count;

    /// <summary>Count of active deep-link observers (for 0% idle CPU assertions).</summary>
    public int ActiveDeepLinkObserverCount => _deepLinkObservers.Count;

    /// <summary>Count of active page lifecycle save listeners.</summary>
    public int ActivePageLifecycleListenerCount => _pageLifecycleObservers.Count;

    /// <summary>Count of active <c>popstate</c> observers.</summary>
    public int ActivePopStateObserverCount => _popStateObservers.Count;

    /// <summary>Count of active <c>BroadcastChannel</c> message observers across all channel names.</summary>
    public int ActiveBroadcastObserverCount
    {
        get
        {
            int total = 0;
            foreach (List<Action<string>> list in _broadcastObservers.Values)
            {
                total += list.Count;
            }

            return total;
        }
    }

    /// <summary>Number of wake-lock acquire requests issued.</summary>
    public int WakelockRequestCount => _wakelockRequestCount;

    /// <summary>Number of wake-lock releases issued.</summary>
    public int WakelockReleaseCount => _wakelockReleaseCount;

    /// <summary>Number of automatic wake-lock re-acquires triggered on visibility restore.</summary>
    public int WakelockReacquireCount => _wakelockReacquireCount;

    /// <summary>True while the simulated browser wake lock sentinel is held.</summary>
    public bool IsWakelockHeld => _wakelockHeld;

    /// <summary>Number of retained IndexedDB tab keys in the 8-entry pruning ring.</summary>
    public int IndexedDbTabKeyCount => _idbTabKeyRing.Count;

    /// <summary>Simulated browser origin (defaults to <c>https://app.ravia.example</c>).</summary>
    public string Origin { get => _origin; set => _origin = value; }

    /// <summary>Simulated network online status.</summary>
    public bool Online { get => _online; set => _online = value; }

    /// <summary>Simulated <c>navigator.connection</c> transport profiles.</summary>
    public ConnectionProfiles SimulatedConnectionProfiles { get => _connectionProfiles; set => _connectionProfiles = value; }

    /// <summary>Simulated constrained/save-data network hint.</summary>
    public bool SimulatedConstrainedConnection { get => _isConstrainedConnection; set => _isConstrainedConnection = value; }

    /// <summary>Controls simulated WebAuthn availability.</summary>
    public bool WebAuthnAvailable { get => _webAuthnAvailable; set => _webAuthnAvailable = value; }

    /// <summary>Controls simulated WebAuthn outcome (<c>"succeeded"</c>, <c>"cancelled"</c>, <c>"failed"</c>, <c>"unavailable"</c>).</summary>
    public string WebAuthnOutcome { get => _webAuthnAuthOutcome; set => _webAuthnAuthOutcome = value; }

    /// <summary>Controls simulated share outcome (<c>"presented"</c>, <c>"cancelled"</c>, <c>"unavailable"</c>, or error).</summary>
    public string ShareOutcome { get => _shareOutcome; set => _shareOutcome = value; }

    /// <summary>Controls simulated file picker return paths.</summary>
    public string[] PickerResult { get => _pickerResult; set => _pickerResult = value; }

    /// <summary>Controls simulated save-file picker return path (when <see cref="CanSaveFile"/> is <c>true</c>).</summary>
    public string? SavePickerResult { get => _savePickerResult; set => _savePickerResult = value; }

    /// <summary>Controls whether <see cref="IFileDialog.CanSave"/> reports supported (defaults to <c>false</c> for Wave3A compatibility).</summary>
    public bool CanSaveFile { get => _canSaveFile; set => _canSaveFile = value; }

    /// <summary>Controls whether directory picker is supported.</summary>
    public bool SupportsDirectoryPicker { get => _supportsDirectoryPicker; set => _supportsDirectoryPicker = value; }

    /// <summary>Controls whether <c>localStorage</c> is accessible.</summary>
    public bool LocalStorageAvailable { get => _localStorageAvailable; set => _localStorageAvailable = value; }

    /// <summary>Optional byte cap simulating <c>localStorage</c> <c>QuotaExceededError</c>.</summary>
    public int LocalStorageQuotaBytes { get => _localStorageQuotaBytes; set => _localStorageQuotaBytes = value; }

    /// <summary>Controls whether <c>sessionStorage</c> is accessible.</summary>
    public bool SessionStorageAvailable { get => _sessionStorageAvailable; set => _sessionStorageAvailable = value; }

    /// <summary>Controls whether WebCrypto (<c>crypto.subtle</c>) is available.</summary>
    public bool SecureCryptoAvailable { get => _secureCryptoAvailable; set => _secureCryptoAvailable = value; }

    /// <summary>Controls whether IndexedDB is accessible (false simulates blocked private-mode IDB).</summary>
    public bool IndexedDbAvailable { get => _indexedDbAvailable; set => _indexedDbAvailable = value; }

    /// <summary>When <c>true</c>, simulates a quota error on secure store writes.</summary>
    public bool SimulateSecureStoreQuotaExceeded { get => _simulateSecureStoreQuotaExceeded; set => _simulateSecureStoreQuotaExceeded = value; }

    /// <summary>Controls simulated OPFS availability.</summary>
    public bool OpfsAvailable { get => _opfsAvailable; set => _opfsAvailable = value; }

    /// <summary>Controls simulated geolocation availability.</summary>
    public bool GeolocationSupported { get => _geolocationSupported; set => _geolocationSupported = value; }

    /// <summary>Controls simulated Wake Lock API availability.</summary>
    public bool WakelockSupported { get => _wakelockSupported; set => _wakelockSupported = value; }

    /// <summary>Controls simulated Notifications API availability.</summary>
    public bool NotificationsSupported { get => _notificationsSupported; set => _notificationsSupported = value; }

    /// <summary>Controls simulated Vibration API availability.</summary>
    public bool VibrationSupported { get => _vibrationSupported; set => _vibrationSupported = value; }

    /// <summary>Simulates <c>window.crossOriginIsolated</c> (<c>COOP: same-origin</c>) mode for OAuth popups.</summary>
    public bool CrossOriginIsolated { get => _crossOriginIsolated; set => _crossOriginIsolated = value; }

    /// <summary>Simulated <c>Notification.permission</c> state.</summary>
    public string NotificationPermission { get => _notificationPermission; set => _notificationPermission = value; }

    /// <summary>Simulated <c>Notification.requestPermission()</c> return value.</summary>
    public string NotificationRequestOutcome { get => _notificationRequestOutcome; set => _notificationRequestOutcome = value; }

    /// <summary>Simulated camera/mic media permission prompt outcome.</summary>
    public string MediaPermissionOutcome { get => _mediaPermissionOutcome; set => _mediaPermissionOutcome = value; }

    /// <summary>Simulated iOS Safari motion/orientation permission outcome.</summary>
    public string MotionPermissionOutcome { get => _motionPermissionOutcome; set => _motionPermissionOutcome = value; }

    /// <summary>Simulated OAuth popup return string (e.g. <c>"ok:https://..."</c>, <c>"cancelled"</c>, <c>"timeout"</c>).</summary>
    public string OAuthPopupOutcome { get => _oauthPopupOutcome; set => _oauthPopupOutcome = value; }

    /// <summary>When <c>true</c>, simulates browser popup blocker returning <c>"popup_blocked"</c>.</summary>
    public bool OAuthPopupBlocked { get => _oauthPopupBlocked; set => _oauthPopupBlocked = value; }

    /// <summary>Simulated single-shot geolocation outcome string.</summary>
    public string CurrentPositionOutcome { get => _currentPositionOutcome; set => _currentPositionOutcome = value; }

    /// <summary>Bitmask of supported <see cref="SensorKind"/> values.</summary>
    public int SupportedSensorMask { get => _supportedSensorMask; set => _supportedSensorMask = value; }

    /// <summary>Simulated <see cref="BrowserAppInfoSnapshot"/>.</summary>
    public BrowserAppInfoSnapshot AppInfoSnapshot { get => _appInfoSnapshot; set => _appInfoSnapshot = value; }

    /// <summary>Simulated <see cref="BrowserDeviceInfoSnapshot"/>.</summary>
    public BrowserDeviceInfoSnapshot DeviceInfoSnapshot { get => _deviceInfoSnapshot; set => _deviceInfoSnapshot = value; }

    /// <summary>Optional async override hook for testing cancellable in-flight operations.</summary>
    public Func<int, ValueTask<string>>? CustomOAuthPopupHandler { get; set; }

    /// <summary>Optional async override hook for testing cancellable in-flight WebAuthn operations.</summary>
    public Func<int, ValueTask<string>>? CustomWebAuthnHandler { get; set; }

    /// <summary>Optional async override hook for testing cancellable in-flight geolocation queries.</summary>
    public Func<int, ValueTask<string>>? CustomGeolocationHandler { get; set; }

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <inheritdoc />
    public void CancelPendingOperation(int operationId) => _cancelledOperationIds.Add(operationId);

    /// <inheritdoc />
    public void SetAfterEventCallback(Action? onAfterEvent) => _onAfterEvent = onAfterEvent;

    /// <summary>Sets the simulated <c>navigator.permissions.query</c> state for <paramref name="permissionName"/>.</summary>
    public void SetPermissionState(string permissionName, string state) => _permissionStates[permissionName] = state;

    /// <summary>Seeds virtual file bytes for <paramref name="virtualPath"/> so <see cref="ReadVirtualFileAsync"/> returns them.</summary>
    public void SeedVirtualFile(string virtualPath, byte[] bytes) => _virtualFileBytes[virtualPath] = bytes;

    /// <summary>Reads virtual file bytes previously written via <see cref="WriteVirtualFileAsync"/>.</summary>
    public byte[]? GetVirtualFileBytes(string virtualPath) =>
        _virtualFileBytes.TryGetValue(virtualPath, out byte[]? data) ? data : null;

    /// <summary>Sets the current full location URL (origin + path/query/hash).</summary>
    public void SimulateLocationHref(string fullUrl)
    {
        if (Uri.TryCreate(fullUrl, UriKind.Absolute, out Uri? parsed))
        {
            _origin = parsed.GetLeftPart(UriPartial.Authority);
            string rel = parsed.PathAndQuery + parsed.Fragment;
            HistoryReplaceState(rel, string.Empty, _historyIndex);
        }
        else
        {
            HistoryReplaceState(fullUrl, string.Empty, _historyIndex);
        }
    }

    /// <summary>Simulates a tab reload (<c>F5</c> or same-tab OAuth redirect): clears in-memory JS state while keeping <c>sessionStorage</c>, <c>localStorage</c>, and IndexedDB.</summary>
    public void SimulateTabReload()
    {
        _inMemorySessionKeyId = null;
        _wakelockHeld = false;
    }

    /// <summary>Simulates closing the tab and opening a new tab: clears in-memory JS state and <c>sessionStorage</c>, while keeping <c>localStorage</c> and IndexedDB.</summary>
    public void SimulateTabClose()
    {
        _inMemorySessionKeyId = null;
        _sessionStorage.Clear();
        _wakelockHeld = false;
    }

    /// <summary>Simulates a browser <c>pagehide</c> or <c>visibilitychange</c> (<c>hidden</c>) flush event.</summary>
    public void SimulatePageHide()
    {
        for (int i = 0; i < _pageLifecycleObservers.Count; i++)
        {
            _pageLifecycleObservers[i]();
        }
    }

    /// <summary>Simulates a browser <c>visibilitychange</c> transition (<c>hidden</c> vs <c>visible</c>).</summary>
    public void SimulateVisibilityChange(bool hidden)
    {
        _isPageHidden = hidden;
        if (hidden)
        {
            SimulatePageHide();
            if (_wakelockHeld)
            {
                _wakelockHeld = false;
                _wakelockCallback?.Invoke(false);
                _onAfterEvent?.Invoke();
            }
        }
        else if (_wakelockCallback is not null && _wakelockSupported)
        {
            _wakelockHeld = true;
            _wakelockReacquireCount++;
            _wakelockCallback.Invoke(true);
            _onAfterEvent?.Invoke();
        }
    }

    /// <summary>Simulates a connectivity state change and notifies all registered observers.</summary>
    public void SimulateConnectivityChange(bool isOnline, ConnectionProfiles profiles, bool isConstrained = false)
    {
        _online = isOnline;
        _connectionProfiles = isOnline ? profiles : ConnectionProfiles.None;
        _isConstrainedConnection = isOnline && isConstrained;
        int mask = (int)_connectionProfiles;
        for (int i = 0; i < _connectivityObservers.Count; i++)
        {
            _connectivityObservers[i](isOnline, mask, _isConstrainedConnection);
        }

        _onAfterEvent?.Invoke();
    }

    /// <summary>Pushes a zero-GC geolocation reading to all active watches.</summary>
    public void SimulateGeolocationWatchFix(in GeolocationReading reading)
    {
        double tsMs = reading.TimestampUtc == default ? 0.0 : reading.TimestampUtc.ToUnixTimeMilliseconds();
        foreach (KeyValuePair<int, Action<int, int>> kv in _geoWatches)
        {
            if (!_geoFixes.TryGetValue(kv.Key, out double[]? buf))
            {
                buf = new double[8];
                _geoFixes[kv.Key] = buf;
            }

            buf[0] = reading.Latitude;
            buf[1] = reading.Longitude;
            buf[2] = reading.Altitude ?? double.NaN;
            buf[3] = reading.AccuracyMeters ?? double.NaN;
            buf[4] = reading.CourseDegrees ?? double.NaN;
            buf[5] = reading.SpeedMetersPerSecond ?? double.NaN;
            buf[6] = tsMs;
            buf[7] = reading.IsFromMockProvider ? 1.0 : 0.0;
            kv.Value(kv.Key, 0);
        }

        _onAfterEvent?.Invoke();
    }

    /// <summary>Pushes a geolocation watch error code (<c>1..3</c>) to all active watches.</summary>
    public void SimulateGeolocationWatchError(int errorCode)
    {
        foreach (KeyValuePair<int, Action<int, int>> kv in _geoWatches)
        {
            kv.Value(kv.Key, errorCode);
        }

        _onAfterEvent?.Invoke();
    }

    /// <summary>Pushes a zero-GC 4-arg sensor sample to an actively monitored sensor stream.</summary>
    public void SimulateSensorSample(SensorKind kind, double v1, double v2, double v3)
    {
        if (_sensorStreams.TryGetValue((int)kind, out Action<int, double, double, double>? cb))
        {
            cb((int)kind, v1, v2, v3);
            _onAfterEvent?.Invoke();
        }
    }

    /// <summary>Simulates a browser <c>popstate</c> navigation event delivered to registered <see cref="BrowserHistoryBridge"/> observers.</summary>
    public void SimulatePopState(string targetUrl, int targetIndex)
    {
        for (int i = 0; i < _popStateObservers.Count; i++)
        {
            _popStateObservers[i](targetUrl, targetIndex);
        }

        _onAfterEvent?.Invoke();
    }

    /// <summary>Simulates an incoming <c>BroadcastChannel</c> peer message delivered to observers of <paramref name="channelName"/>.</summary>
    public void SimulateBroadcastMessage(string channelName, string message)
    {
        if (_broadcastObservers.TryGetValue(channelName, out List<Action<string>>? list))
        {
            for (int i = 0; i < list.Count; i++)
            {
                list[i](message);
            }

            _onAfterEvent?.Invoke();
        }
    }

    /// <summary>Simulates a runtime deep link (<c>popstate</c>/<c>hashchange</c>/<c>BroadcastChannel</c>).</summary>
    public void SimulateDeepLink(string url, string? source = null)
    {
        for (int i = 0; i < _deepLinkObservers.Count; i++)
        {
            _deepLinkObservers[i].Callback(url, source);
        }

        _onAfterEvent?.Invoke();
    }

    /// <inheritdoc />
    public bool PrintDocument(string jobName, string? textContent, bool landscape)
    {
        _ = textContent;
        _ = landscape;
        _printedJobs.Add(jobName);
        return true;
    }

    /// <inheritdoc />
    public void ClipboardWriteText(string text) => _clipboard = text;

    /// <inheritdoc />
    public string? ClipboardReadText() => _clipboard;

    /// <inheritdoc />
    public bool OpenUrl(string url)
    {
        _openedUrls.Add(url);
        return true;
    }

    /// <inheritdoc />
    public ValueTask<string> ShareAsync(string? text, string? url)
    {
        _ = text;
        _ = url;
        return ValueTask.FromResult(_shareOutcome);
    }

    /// <inheritdoc />
    public bool DownloadBlob(string fileName, ReadOnlySpan<byte> content, string mimeType)
    {
        _downloads.Add((fileName, content.Length, mimeType));
        return true;
    }

    /// <inheritdoc />
    public bool IsVibrationSupported() => _vibrationSupported;

    /// <inheritdoc />
    public bool Vibrate(int patternKind)
    {
        if (!_vibrationSupported || !IsSupported)
        {
            return false;
        }

        _vibratedPatterns.Add(patternKind);
        return true;
    }

    /// <inheritdoc />
    public ValueTask<string[]> OpenFilePickerAsync(bool allowMultiple, string? accept)
    {
        _ = allowMultiple;
        _ = accept;
        return ValueTask.FromResult(_pickerResult);
    }

    /// <inheritdoc />
    public ValueTask<string[]> OpenFilePickerExAsync(
        int operationId,
        bool allowMultiple,
        bool chooseDirectories,
        bool chooseFiles,
        string? accept)
    {
        _ = operationId;
        _ = allowMultiple;
        _ = chooseDirectories;
        _ = chooseFiles;
        _ = accept;
        return ValueTask.FromResult(_pickerResult);
    }

    /// <inheritdoc />
    public ValueTask<string?> SaveFilePickerAsync(
        int operationId,
        string? defaultFileName,
        string? accept,
        bool allowBlobFallback)
    {
        _ = operationId;
        _ = accept;
        if (!_canSaveFile)
        {
            return ValueTask.FromResult<string?>(null);
        }

        if (_savePickerResult is not null)
        {
            return ValueTask.FromResult<string?>(_savePickerResult);
        }

        if (allowBlobFallback && !string.IsNullOrWhiteSpace(defaultFileName))
        {
            string id = (++_nextVirtualHandleId).ToString(CultureInfo.InvariantCulture);
            return ValueTask.FromResult<string?>($"ravia-file://blob-save/{id}/{defaultFileName}");
        }

        return ValueTask.FromResult<string?>(null);
    }

    /// <inheritdoc />
    public ValueTask<byte[]?> ReadVirtualFileAsync(string virtualPath) =>
        ValueTask.FromResult(_virtualFileBytes.TryGetValue(virtualPath, out byte[]? data) ? data : null);

    /// <inheritdoc />
    public ValueTask<bool> WriteVirtualFileAsync(string virtualPath, ReadOnlyMemory<byte> content, string mimeType)
    {
        _virtualFileBytes[virtualPath] = content.ToArray();
        if (virtualPath.StartsWith("ravia-file://blob-save/", StringComparison.Ordinal))
        {
            int slash = virtualPath.LastIndexOf('/');
            string name = slash >= 0 && slash + 1 < virtualPath.Length ? virtualPath[(slash + 1)..] : "download.bin";
            _downloads.Add((name, content.Length, mimeType));
        }

        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    public void ReleaseVirtualFile(string virtualPath)
    {
        _ = _releasedVirtualFiles.Add(virtualPath);
        _ = _virtualFileBytes.Remove(virtualPath);
    }
}
