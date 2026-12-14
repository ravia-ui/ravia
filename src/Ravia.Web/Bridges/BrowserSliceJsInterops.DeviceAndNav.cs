using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Ravia.Web.Bridges;

/// <summary>Trim-isolated <c>[JSImport]</c> implementation of <see cref="IBrowserDeviceInterop"/>.</summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserDeviceJsInterop : IBrowserDeviceInterop
{
    private readonly List<Action<bool, int, bool>> _connectivityObservers = new();
    private readonly Dictionary<int, Action<int, int>> _geoWatches = new();
    private readonly Dictionary<int, Action<int, double, double, double>> _sensorStreams = new();
    private readonly double[] _sensorSampleBuf = new double[3];
    private Action? _onAfterEvent;
    private Action<bool>? _wakelockCallback;
    private bool _connectivityAttached;
    private bool _geoCallbackAttached;
    private bool _sensorCallbackAttached;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public void CancelPendingOperation(int operationId) => BrowserBridgesModule.CancelPendingOp(operationId);

    /// <inheritdoc />
    public void SetAfterEventCallback(Action? onAfterEvent) => _onAfterEvent = onAfterEvent;

    /// <inheritdoc />
    public bool IsOnline() => IsOnlineJs();

    /// <inheritdoc />
    public void GetConnectivityInfo(out int profileMask, out bool isConstrained)
    {
        int bits = GetConnectivityBitsJs();
        profileMask = bits & 0xFFFF;
        isConstrained = (bits & (1 << 16)) != 0;
    }

    /// <inheritdoc />
    public IDisposable RegisterConnectivityObserver(Action<bool, int, bool> onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        _connectivityObservers.Add(onChanged);
        if (!_connectivityAttached)
        {
            _connectivityAttached = true;
            SetConnectivityCallbackJs(OnConnectivityChanged);
        }

        return new UnsubscribeAction(() =>
        {
            _ = _connectivityObservers.Remove(onChanged);
            if (_connectivityObservers.Count == 0 && _connectivityAttached)
            {
                _connectivityAttached = false;
                ClearConnectivityCallbackJs();
            }
        });
    }

    /// <inheritdoc />
    public bool IsGeolocationSupported() => IsGeolocationSupportedJs();

    /// <inheritdoc />
    public async ValueTask<string> GetCurrentPositionAsync(int operationId, bool highAccuracy, int timeoutMs, int maxAgeMs) =>
        await GetCurrentPositionJs(operationId, highAccuracy, timeoutMs, maxAgeMs).ConfigureAwait(false);

    /// <inheritdoc />
    public int StartGeolocationWatch(bool highAccuracy, int timeoutMs, Action<int, int> onFixOrError)
    {
        ArgumentNullException.ThrowIfNull(onFixOrError);
        if (!_geoCallbackAttached)
        {
            _geoCallbackAttached = true;
            SetGeolocationCallbackJs(OnGeolocationWatchEvent);
        }

        int watchId = StartGeolocationWatchJs(highAccuracy, timeoutMs);
        if (watchId != 0)
        {
            _geoWatches[watchId] = onFixOrError;
        }
        else if (_geoWatches.Count == 0 && _geoCallbackAttached)
        {
            _geoCallbackAttached = false;
            ClearGeolocationCallbackJs();
        }

        return watchId;
    }

    /// <inheritdoc />
    public bool ReadGeolocationFix(int watchId, Span<double> destination) =>
        destination.Length >= 8 && ReadGeolocationFixJs(watchId, destination.Slice(0, 8));

    /// <inheritdoc />
    public void StopGeolocationWatch(int watchId)
    {
        _ = _geoWatches.Remove(watchId);
        StopGeolocationWatchJs(watchId);
        if (_geoWatches.Count == 0 && _geoCallbackAttached)
        {
            _geoCallbackAttached = false;
            ClearGeolocationCallbackJs();
        }
    }

    /// <inheritdoc />
    public bool IsWakelockSupported() => IsWakelockSupportedJs();

    /// <inheritdoc />
    public void RequestWakelock(Action<bool>? onStateChanged)
    {
        _wakelockCallback = onStateChanged;
        RequestWakelockJs(OnWakelockStateChanged);
    }

    /// <inheritdoc />
    public void ReleaseWakelock()
    {
        _wakelockCallback = null;
        ReleaseWakelockJs();
    }

    /// <inheritdoc />
    public bool IsNotificationsSupported() => IsNotificationsSupportedJs();

    /// <inheritdoc />
    public string GetNotificationPermission() => GetNotificationPermissionJs();

    /// <inheritdoc />
    public async ValueTask<string> RequestNotificationPermissionAsync() =>
        await RequestNotificationPermissionJs().ConfigureAwait(false);

    /// <inheritdoc />
    public string ShowNotification(string id, string title, string body, bool silent) =>
        ShowNotificationJs(id, title, body, silent);

    /// <inheritdoc />
    public bool CancelNotification(string id) => CancelNotificationJs(id);

    /// <inheritdoc />
    public BrowserAppInfoSnapshot GetAppInfoSnapshot() =>
        BrowserSnapshotParser.ParseAppInfoRaw(GetAppInfoRawJs());

    /// <inheritdoc />
    public BrowserDeviceInfoSnapshot GetDeviceInfoSnapshot() =>
        BrowserSnapshotParser.ParseDeviceInfoRaw(GetDeviceInfoRawJs());

    /// <inheritdoc />
    public async ValueTask<string> QueryPermissionAsync(string permissionName) =>
        await QueryPermissionJs(permissionName).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<string> RequestMediaPermissionAsync(bool audio, bool video) =>
        await RequestMediaPermissionJs(audio, video).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<string> RequestMotionSensorPermissionAsync() =>
        await RequestMotionSensorPermissionJs().ConfigureAwait(false);

    /// <inheritdoc />
    public bool IsSensorApiSupported(int sensorKind) => IsSensorApiSupportedJs(sensorKind);

    /// <inheritdoc />
    public bool StartSensorStream(int sensorKind, int minIntervalMs, Action<int, double, double, double> onSample)
    {
        ArgumentNullException.ThrowIfNull(onSample);
        if (!_sensorCallbackAttached)
        {
            _sensorCallbackAttached = true;
            SetSensorCallbackJs(OnSensorSampleReady);
        }

        if (!StartSensorStreamJs(sensorKind, minIntervalMs))
        {
            if (_sensorStreams.Count == 0 && _sensorCallbackAttached)
            {
                _sensorCallbackAttached = false;
                ClearSensorCallbackJs();
            }

            return false;
        }

        _sensorStreams[sensorKind] = onSample;
        return true;
    }

    /// <inheritdoc />
    public void StopSensorStream(int sensorKind)
    {
        _ = _sensorStreams.Remove(sensorKind);
        StopSensorStreamJs(sensorKind);
        if (_sensorStreams.Count == 0 && _sensorCallbackAttached)
        {
            _sensorCallbackAttached = false;
            ClearSensorCallbackJs();
        }
    }

    private void OnConnectivityChanged(bool isOnline, int profileMask, bool isConstrained)
    {
        for (int i = 0; i < _connectivityObservers.Count; i++)
        {
            _connectivityObservers[i](isOnline, profileMask, isConstrained);
        }

        _onAfterEvent?.Invoke();
    }

    private void OnGeolocationWatchEvent(int watchId, int errorCode)
    {
        if (_geoWatches.TryGetValue(watchId, out Action<int, int>? cb))
        {
            cb(watchId, errorCode);
            _onAfterEvent?.Invoke();
        }
    }

    private void OnWakelockStateChanged(bool held)
    {
        _wakelockCallback?.Invoke(held);
        _onAfterEvent?.Invoke();
    }

    private void OnSensorSampleReady(int sensorKind)
    {
        if (_sensorStreams.TryGetValue(sensorKind, out Action<int, double, double, double>? cb) &&
            ReadSensorSampleJs(sensorKind, _sensorSampleBuf))
        {
            cb(sensorKind, _sensorSampleBuf[0], _sensorSampleBuf[1], _sensorSampleBuf[2]);
            _onAfterEvent?.Invoke();
        }
    }

    [JSImport("isOnline", BrowserBridgesModule.ModuleName)]
    private static partial bool IsOnlineJs();

    [JSImport("getConnectivityBits", BrowserBridgesModule.ModuleName)]
    private static partial int GetConnectivityBitsJs();

    [JSImport("setConnectivityCallback", BrowserBridgesModule.ModuleName)]
    private static partial void SetConnectivityCallbackJs([JSMarshalAs<JSType.Function<JSType.Boolean, JSType.Number, JSType.Boolean>>] Action<bool, int, bool> onChanged);

    [JSImport("clearConnectivityCallback", BrowserBridgesModule.ModuleName)]
    private static partial void ClearConnectivityCallbackJs();

    [JSImport("isGeolocationSupported", BrowserBridgesModule.ModuleName)]
    private static partial bool IsGeolocationSupportedJs();

    [JSImport("getCurrentPositionAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> GetCurrentPositionJs(int operationId, bool highAccuracy, int timeoutMs, int maxAgeMs);

    [JSImport("setGeolocationCallback", BrowserBridgesModule.ModuleName)]
    private static partial void SetGeolocationCallbackJs([JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>] Action<int, int> onFixOrError);

    [JSImport("startGeolocationWatch", BrowserBridgesModule.ModuleName)]
    private static partial int StartGeolocationWatchJs(bool highAccuracy, int timeoutMs);

    [JSImport("readGeolocationFix", BrowserBridgesModule.ModuleName)]
    private static partial bool ReadGeolocationFixJs(int watchId, [JSMarshalAs<JSType.MemoryView>] Span<double> dest);

    [JSImport("stopGeolocationWatch", BrowserBridgesModule.ModuleName)]
    private static partial void StopGeolocationWatchJs(int watchId);

    [JSImport("clearGeolocationCallback", BrowserBridgesModule.ModuleName)]
    private static partial void ClearGeolocationCallbackJs();

    [JSImport("isWakelockSupported", BrowserBridgesModule.ModuleName)]
    private static partial bool IsWakelockSupportedJs();

    [JSImport("requestWakelock", BrowserBridgesModule.ModuleName)]
    private static partial void RequestWakelockJs([JSMarshalAs<JSType.Function<JSType.Boolean>>] Action<bool> onStateChanged);

    [JSImport("releaseWakelock", BrowserBridgesModule.ModuleName)]
    private static partial void ReleaseWakelockJs();

    [JSImport("isNotificationsSupported", BrowserBridgesModule.ModuleName)]
    private static partial bool IsNotificationsSupportedJs();

    [JSImport("getNotificationPermission", BrowserBridgesModule.ModuleName)]
    private static partial string GetNotificationPermissionJs();

    [JSImport("requestNotificationPermissionAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> RequestNotificationPermissionJs();

    [JSImport("showNotification", BrowserBridgesModule.ModuleName)]
    private static partial string ShowNotificationJs(string id, string title, string body, bool silent);

    [JSImport("cancelNotification", BrowserBridgesModule.ModuleName)]
    private static partial bool CancelNotificationJs(string id);

    [JSImport("getAppInfoRaw", BrowserBridgesModule.ModuleName)]
    private static partial string GetAppInfoRawJs();

    [JSImport("getDeviceInfoRaw", BrowserBridgesModule.ModuleName)]
    private static partial string GetDeviceInfoRawJs();

    [JSImport("queryPermissionAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> QueryPermissionJs(string permissionName);

    [JSImport("requestMediaPermissionAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> RequestMediaPermissionJs(bool audio, bool video);

    [JSImport("requestMotionSensorPermissionAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> RequestMotionSensorPermissionJs();

    [JSImport("isSensorApiSupported", BrowserBridgesModule.ModuleName)]
    private static partial bool IsSensorApiSupportedJs(int sensorKind);

    [JSImport("setSensorCallback", BrowserBridgesModule.ModuleName)]
    private static partial void SetSensorCallbackJs([JSMarshalAs<JSType.Function<JSType.Number>>] Action<int> onSampleReady);

    [JSImport("readSensorSample", BrowserBridgesModule.ModuleName)]
    private static partial bool ReadSensorSampleJs(int sensorKind, [JSMarshalAs<JSType.MemoryView>] Span<double> dest);

    [JSImport("startSensorStream", BrowserBridgesModule.ModuleName)]
    private static partial bool StartSensorStreamJs(int sensorKind, int minIntervalMs);

    [JSImport("stopSensorStream", BrowserBridgesModule.ModuleName)]
    private static partial void StopSensorStreamJs(int sensorKind);

    [JSImport("clearSensorCallback", BrowserBridgesModule.ModuleName)]
    private static partial void ClearSensorCallbackJs();
}

/// <summary>Trim-isolated <c>[JSImport]</c> implementation of <see cref="IBrowserNavigationInterop"/>.</summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserNavigationJsInterop : IBrowserNavigationInterop
{
    private readonly List<Action<string, int>> _popStateObservers = new();
    private readonly Dictionary<string, List<Action<string>>> _broadcastObservers = new(StringComparer.Ordinal);
    private readonly List<Action<string, string?>> _deepLinkObservers = new();
    private Action? _onAfterEvent;
    private Action<bool>? _onOnlineFallback;
    private bool _popStateAttached;
    private bool _broadcastCallbackAttached;
    private bool _deepLinkAttached;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public void CancelPendingOperation(int operationId) => BrowserBridgesModule.CancelPendingOp(operationId);

    /// <inheritdoc />
    public void SetAfterEventCallback(Action? onAfterEvent) => _onAfterEvent = onAfterEvent;

    /// <inheritdoc />
    public async ValueTask<string> PushSubscribeAsync(string vapidPublicKey) =>
        await PushSubscribeJs(vapidPublicKey).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<bool> PushUnsubscribeAsync() =>
        await PushUnsubscribeJs().ConfigureAwait(false);

    /// <inheritdoc />
    public void HistoryPushState(string url, string title, int index) => HistoryPushStateJs(url, title, index);

    /// <inheritdoc />
    public void HistoryReplaceState(string url, string title, int index) => HistoryReplaceStateJs(url, title, index);

    /// <inheritdoc />
    public void HistoryGo(int delta) => HistoryGoJs(delta);

    /// <inheritdoc />
    public string HistoryGetCurrentUrl() => HistoryGetCurrentUrlJs();

    /// <inheritdoc />
    public string GetFullLocationHref() => GetFullLocationHrefJs();

    /// <inheritdoc />
    public void SetBeforeUnloadAttached(bool attached) => SetBeforeUnloadAttachedJs(attached);

    /// <inheritdoc />
    public void BroadcastPost(string channelName, string message) => BroadcastPostJs(channelName, message);

    /// <inheritdoc />
    public void BroadcastClose(string channelName) => BroadcastCloseJs(channelName);

    /// <inheritdoc />
    public IDisposable RegisterPopStateObserver(Action<string, int> onPopState)
    {
        ArgumentNullException.ThrowIfNull(onPopState);
        _popStateObservers.Add(onPopState);
        if (!_popStateAttached)
        {
            _popStateAttached = true;
            SetPopStateCallbackJs(OnPopState);
        }

        return new UnsubscribeAction(() =>
        {
            _ = _popStateObservers.Remove(onPopState);
            if (_popStateObservers.Count == 0 && _popStateAttached)
            {
                _popStateAttached = false;
                ClearPopStateCallbackJs();
            }
        });
    }

    /// <inheritdoc />
    public IDisposable RegisterBroadcastObserver(string channelName, Action<string> onMessage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channelName);
        ArgumentNullException.ThrowIfNull(onMessage);
        if (!_broadcastObservers.TryGetValue(channelName, out List<Action<string>>? list))
        {
            list = new List<Action<string>>();
            _broadcastObservers[channelName] = list;
        }

        list.Add(onMessage);
        if (!_broadcastCallbackAttached)
        {
            _broadcastCallbackAttached = true;
            SetBroadcastCallbackJs(OnBroadcastMessage);
        }

        BroadcastListenJs(channelName);
        return new UnsubscribeAction(() =>
        {
            if (_broadcastObservers.TryGetValue(channelName, out List<Action<string>>? existing))
            {
                _ = existing.Remove(onMessage);
                if (existing.Count == 0)
                {
                    _ = _broadcastObservers.Remove(channelName);
                    BroadcastCloseJs(channelName);
                }
            }

            if (_broadcastObservers.Count == 0 && _broadcastCallbackAttached)
            {
                _broadcastCallbackAttached = false;
                ClearBroadcastCallbackJs();
            }
        });
    }

    /// <inheritdoc />
    public IDisposable RegisterDeepLinkObserver(string? broadcastChannelName, Action<string, string?> onUrl)
    {
        ArgumentNullException.ThrowIfNull(onUrl);
        _deepLinkObservers.Add(onUrl);
        if (!_deepLinkAttached)
        {
            _deepLinkAttached = true;
            SetDeepLinkCallbackJs(broadcastChannelName ?? string.Empty, OnDeepLinkUrl);
        }

        return new UnsubscribeAction(() =>
        {
            _ = _deepLinkObservers.Remove(onUrl);
            if (_deepLinkObservers.Count == 0 && _deepLinkAttached)
            {
                _deepLinkAttached = false;
                ClearDeepLinkCallbackJs();
            }
        });
    }

    internal void SetOnlineFallbackCallback(Action<bool> onOnline)
    {
        _onOnlineFallback = onOnline;
        SetOnlineCallbackJs(OnOnlineFallback);
    }

    private void OnPopState(string url, int index)
    {
        for (int i = 0; i < _popStateObservers.Count; i++)
        {
            _popStateObservers[i](url, index);
        }

        _onAfterEvent?.Invoke();
    }

    private void OnBroadcastMessage(string channelName, string message)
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

    private void OnOnlineFallback(bool isOnline) => _onOnlineFallback?.Invoke(isOnline);

    private void OnDeepLinkUrl(string url, string source)
    {
        string? normalizedSource = string.IsNullOrEmpty(source) ? null : source;
        for (int i = 0; i < _deepLinkObservers.Count; i++)
        {
            _deepLinkObservers[i](url, normalizedSource);
        }

        _onAfterEvent?.Invoke();
    }

    [JSImport("pushSubscribeAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> PushSubscribeJs(string vapidPublicKey);

    [JSImport("pushUnsubscribeAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<bool> PushUnsubscribeJs();

    [JSImport("historyPushState", BrowserBridgesModule.ModuleName)]
    private static partial void HistoryPushStateJs(string url, string title, int index);

    [JSImport("historyReplaceState", BrowserBridgesModule.ModuleName)]
    private static partial void HistoryReplaceStateJs(string url, string title, int index);

    [JSImport("historyGo", BrowserBridgesModule.ModuleName)]
    private static partial void HistoryGoJs(int delta);

    [JSImport("historyGetCurrentUrl", BrowserBridgesModule.ModuleName)]
    private static partial string HistoryGetCurrentUrlJs();

    [JSImport("getFullLocationHref", BrowserBridgesModule.ModuleName)]
    private static partial string GetFullLocationHrefJs();

    [JSImport("setBeforeUnloadAttached", BrowserBridgesModule.ModuleName)]
    private static partial void SetBeforeUnloadAttachedJs(bool attached);

    [JSImport("broadcastPost", BrowserBridgesModule.ModuleName)]
    private static partial void BroadcastPostJs(string channelName, string message);

    [JSImport("broadcastClose", BrowserBridgesModule.ModuleName)]
    private static partial void BroadcastCloseJs(string channelName);

    [JSImport("broadcastListen", BrowserBridgesModule.ModuleName)]
    private static partial void BroadcastListenJs(string channelName);

    [JSImport("setPopStateCallback", BrowserBridgesModule.ModuleName)]
    private static partial void SetPopStateCallbackJs([JSMarshalAs<JSType.Function<JSType.String, JSType.Number>>] Action<string, int> onPopState);

    [JSImport("clearPopStateCallback", BrowserBridgesModule.ModuleName)]
    private static partial void ClearPopStateCallbackJs();

    [JSImport("setBroadcastCallback", BrowserBridgesModule.ModuleName)]
    private static partial void SetBroadcastCallbackJs([JSMarshalAs<JSType.Function<JSType.String, JSType.String>>] Action<string, string> onBroadcast);

    [JSImport("clearBroadcastCallback", BrowserBridgesModule.ModuleName)]
    private static partial void ClearBroadcastCallbackJs();

    [JSImport("setOnlineCallback", BrowserBridgesModule.ModuleName)]
    private static partial void SetOnlineCallbackJs([JSMarshalAs<JSType.Function<JSType.Boolean>>] Action<bool> onOnline);

    [JSImport("setDeepLinkCallback", BrowserBridgesModule.ModuleName)]
    private static partial void SetDeepLinkCallbackJs(
        string broadcastChannelName,
        [JSMarshalAs<JSType.Function<JSType.String, JSType.String>>] Action<string, string> onUrl);

    [JSImport("clearDeepLinkCallback", BrowserBridgesModule.ModuleName)]
    private static partial void ClearDeepLinkCallbackJs();
}

/// <summary>Pure C# parser converting unit-separator-delimited JS raw probe strings into typed snapshot structs.</summary>
public static class BrowserSnapshotParser
{
    /// <summary>Parses <c>hostname\x1Ftitle\x1Fdark\x1Frtl</c> into a <see cref="BrowserAppInfoSnapshot"/>.</summary>
    public static BrowserAppInfoSnapshot ParseAppInfoRaw(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return new BrowserAppInfoSnapshot(string.Empty, string.Empty, false, false);
        }

        string[] parts = raw.Split('\x1F');
        string host = parts.Length > 0 ? parts[0] : string.Empty;
        string title = parts.Length > 1 ? parts[1] : string.Empty;
        bool dark = parts.Length > 2 && string.Equals(parts[2], "1", StringComparison.Ordinal);
        bool rtl = parts.Length > 3 && string.Equals(parts[3], "1", StringComparison.Ordinal);
        return new BrowserAppInfoSnapshot(host, title, dark, rtl);
    }

    /// <summary>Parses <c>platform\x1Fmobile\x1Fua\x1Fvendor\x1Ftouch\x1Fwidth\x1Fwebdriver</c> into a <see cref="BrowserDeviceInfoSnapshot"/>.</summary>
    public static BrowserDeviceInfoSnapshot ParseDeviceInfoRaw(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return new BrowserDeviceInfoSnapshot(string.Empty, false, string.Empty, string.Empty, 0, 0, false);
        }

        string[] parts = raw.Split('\x1F');
        string platform = parts.Length > 0 ? parts[0] : string.Empty;
        bool mobile = parts.Length > 1 && string.Equals(parts[1], "1", StringComparison.Ordinal);
        string ua = parts.Length > 2 ? parts[2] : string.Empty;
        string vendor = parts.Length > 3 ? parts[3] : string.Empty;
        int touch = parts.Length > 4 && int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int t) ? t : 0;
        int width = parts.Length > 5 && int.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) ? w : 0;
        bool webdriver = parts.Length > 6 && string.Equals(parts[6], "1", StringComparison.Ordinal);
        return new BrowserDeviceInfoSnapshot(platform, mobile, ua, vendor, touch, width, webdriver);
    }
}

internal sealed class UnsubscribeAction(Action onDispose) : IDisposable
{
    private Action? _onDispose = onDispose;

    public void Dispose() => Interlocked.Exchange(ref _onDispose, null)?.Invoke();
}
