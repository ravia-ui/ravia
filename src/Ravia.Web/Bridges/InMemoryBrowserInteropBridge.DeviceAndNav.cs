using System.Globalization;

namespace Ravia.Web.Bridges;

public sealed partial class InMemoryBrowserInteropBridge
{
    /// <inheritdoc />
    public bool IsLocalStorageAvailable() => _localStorageAvailable;

    /// <inheritdoc />
    public string? StorageGetItem(string key) =>
        _localStorageAvailable && _storage.TryGetValue(key, out string? val) ? val : null;

    /// <inheritdoc />
    public void StorageSetItem(string key, string value) => _ = TryStorageSetItem(key, value);

    /// <inheritdoc />
    public bool TryStorageSetItem(string key, string value)
    {
        if (!_localStorageAvailable || value.Length > _localStorageQuotaBytes)
        {
            return false;
        }

        _storage[key] = value;
        return true;
    }

    /// <inheritdoc />
    public void StorageRemoveItem(string key)
    {
        if (_localStorageAvailable)
        {
            _ = _storage.Remove(key);
        }
    }

    /// <inheritdoc />
    public void StorageClearPrefix(string prefix)
    {
        if (!_localStorageAvailable)
        {
            return;
        }

        var toRemove = new List<string>();
        foreach (string k in _storage.Keys)
        {
            if (k.StartsWith(prefix, StringComparison.Ordinal))
            {
                toRemove.Add(k);
            }
        }

        for (int i = 0; i < toRemove.Count; i++)
        {
            _ = _storage.Remove(toRemove[i]);
        }
    }

    /// <inheritdoc />
    public bool IsSessionStorageAvailable() => _sessionStorageAvailable;

    /// <inheritdoc />
    public string? SessionStorageGetItem(string key) =>
        _sessionStorageAvailable && _sessionStorage.TryGetValue(key, out string? val) ? val : null;

    /// <inheritdoc />
    public bool TrySessionStorageSetItem(string key, string value)
    {
        if (!_sessionStorageAvailable)
        {
            return false;
        }

        _sessionStorage[key] = value;
        return true;
    }

    /// <inheritdoc />
    public void SessionStorageRemoveItem(string key)
    {
        if (_sessionStorageAvailable)
        {
            _ = _sessionStorage.Remove(key);
        }
    }

    /// <inheritdoc />
    public bool IsSecureCryptoAvailable() => _secureCryptoAvailable;

    /// <inheritdoc />
    public ValueTask<string> SecureStoreGetAsync(string mode, string service, string account)
    {
        if (!IsSupported || !_secureCryptoAvailable)
        {
            return ValueTask.FromResult("unavailable");
        }

        string entryKey = BuildSecureKey(service, account);
        if (string.Equals(mode, "persistent", StringComparison.Ordinal))
        {
            if (!_indexedDbAvailable)
            {
                return ValueTask.FromResult("unavailable");
            }

            if (_idbMasterKeyId is null || !_idbPersistentSecrets.TryGetValue(entryKey, out string? persisted))
            {
                return ValueTask.FromResult("not_found");
            }

            return ValueTask.FromResult(UnwrapSimulatedCiphertext(persisted, _idbMasterKeyId));
        }

        if (!_sessionStorageAvailable)
        {
            return ValueTask.FromResult("unavailable");
        }

        if (!_sessionStorage.ContainsKey(entryKey))
        {
            return ValueTask.FromResult("not_found");
        }

        string keyId = EnsureSessionKeyId();
        if (!_sessionStorage.TryGetValue(entryKey, out string? stored))
        {
            return ValueTask.FromResult("not_found");
        }

        return ValueTask.FromResult(UnwrapSimulatedCiphertext(stored, keyId));
    }

    /// <inheritdoc />
    public ValueTask<string> SecureStoreSetAsync(string mode, string service, string account, string secret)
    {
        if (!IsSupported || !_secureCryptoAvailable)
        {
            return ValueTask.FromResult("unavailable");
        }

        if (_simulateSecureStoreQuotaExceeded)
        {
            return ValueTask.FromResult("error:QuotaExceededError");
        }

        string entryKey = BuildSecureKey(service, account);
        if (string.Equals(mode, "persistent", StringComparison.Ordinal))
        {
            if (!_indexedDbAvailable)
            {
                return ValueTask.FromResult("unavailable");
            }

            _idbMasterKeyId ??= "master-" + (++_nextTabKeySeq).ToString(CultureInfo.InvariantCulture);
            _idbPersistentSecrets[entryKey] = _idbMasterKeyId + ":" + secret;
            return ValueTask.FromResult("ok");
        }

        if (!_sessionStorageAvailable)
        {
            return ValueTask.FromResult("unavailable");
        }

        string keyId = EnsureSessionKeyId();
        _sessionStorage[entryKey] = keyId + ":" + secret;
        return ValueTask.FromResult("ok");
    }

    /// <inheritdoc />
    public ValueTask<string> SecureStoreRemoveAsync(string mode, string service, string account)
    {
        if (!IsSupported || !_secureCryptoAvailable)
        {
            return ValueTask.FromResult("unavailable");
        }

        string entryKey = BuildSecureKey(service, account);
        if (string.Equals(mode, "persistent", StringComparison.Ordinal))
        {
            if (!_indexedDbAvailable)
            {
                return ValueTask.FromResult("unavailable");
            }

            return ValueTask.FromResult(_idbPersistentSecrets.Remove(entryKey) ? "ok" : "not_found");
        }

        if (!_sessionStorageAvailable)
        {
            return ValueTask.FromResult("unavailable");
        }

        if (!_sessionStorage.ContainsKey(entryKey))
        {
            return ValueTask.FromResult("not_found");
        }

        return ValueTask.FromResult(_sessionStorage.Remove(entryKey) ? "ok" : "not_found");
    }

    /// <inheritdoc />
    public IDisposable RegisterPageLifecycleSave(Action onPageHideOrHidden)
    {
        ArgumentNullException.ThrowIfNull(onPageHideOrHidden);
        _pageLifecycleObservers.Add(onPageHideOrHidden);
        return new CallbackRegistration(() => _pageLifecycleObservers.Remove(onPageHideOrHidden));
    }

    /// <inheritdoc />
    public bool IsOpfsAvailable() => _opfsAvailable;

    /// <inheritdoc />
    public ValueTask<bool> IsWebAuthnAvailableAsync() => ValueTask.FromResult(_webAuthnAvailable);

    /// <inheritdoc />
    public ValueTask<string> AuthenticateWebAuthnAsync(string reason)
    {
        _ = reason;
        return ValueTask.FromResult(_webAuthnAvailable ? _webAuthnAuthOutcome : "unavailable");
    }

    /// <inheritdoc />
    public ValueTask<string> AuthenticateWebAuthnExAsync(
        int operationId,
        string reason,
        string? rpId,
        string? rpName,
        string? challengeBase64Url,
        string? allowCredentialIdsCsv,
        bool allowDeviceFallback,
        bool allowLocalEnrollment)
    {
        _ = reason;
        _ = rpId;
        _ = rpName;
        _ = challengeBase64Url;
        _ = allowCredentialIdsCsv;
        _ = allowDeviceFallback;
        _ = allowLocalEnrollment;
        if (CustomWebAuthnHandler is not null)
        {
            return CustomWebAuthnHandler(operationId);
        }

        return ValueTask.FromResult(_webAuthnAvailable ? _webAuthnAuthOutcome : "unavailable");
    }

    /// <inheritdoc />
    public ValueTask<string> StartOAuthPopupAsync(
        int operationId,
        string authorizeUrl,
        string expectedCallbackOrigin,
        string callbackPathPrefix,
        int timeoutMs)
    {
        _ = authorizeUrl;
        _ = expectedCallbackOrigin;
        _ = callbackPathPrefix;
        _ = timeoutMs;
        if (CustomOAuthPopupHandler is not null)
        {
            return CustomOAuthPopupHandler(operationId);
        }

        if (_oauthPopupBlocked)
        {
            return ValueTask.FromResult("popup_blocked");
        }

        return ValueTask.FromResult(_oauthPopupOutcome);
    }

    /// <inheritdoc />
    public void NavigateSameTab(string url) => _navigatedUrls.Add(url);

    /// <inheritdoc />
    public bool IsOnline() => _online;

    /// <inheritdoc />
    public void GetConnectivityInfo(out int profileMask, out bool isConstrained)
    {
        profileMask = _online ? (int)_connectionProfiles : 0;
        isConstrained = _online && _isConstrainedConnection;
    }

    /// <inheritdoc />
    public IDisposable RegisterConnectivityObserver(Action<bool, int, bool> onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        _connectivityObservers.Add(onChanged);
        return new CallbackRegistration(() => _connectivityObservers.Remove(onChanged));
    }

    /// <inheritdoc />
    public bool IsGeolocationSupported() => _geolocationSupported;

    /// <inheritdoc />
    public ValueTask<string> GetCurrentPositionAsync(int operationId, bool highAccuracy, int timeoutMs, int maxAgeMs)
    {
        _ = highAccuracy;
        _ = timeoutMs;
        _ = maxAgeMs;
        if (!_geolocationSupported)
        {
            return ValueTask.FromResult("unavailable");
        }

        if (CustomGeolocationHandler is not null)
        {
            return CustomGeolocationHandler(operationId);
        }

        return ValueTask.FromResult(_currentPositionOutcome);
    }

    /// <inheritdoc />
    public int StartGeolocationWatch(bool highAccuracy, int timeoutMs, Action<int, int> onFixOrError)
    {
        _ = highAccuracy;
        _ = timeoutMs;
        ArgumentNullException.ThrowIfNull(onFixOrError);
        if (!_geolocationSupported)
        {
            return 0;
        }

        int id = ++_nextWatchId;
        _geoWatches[id] = onFixOrError;
        return id;
    }

    /// <inheritdoc />
    public bool ReadGeolocationFix(int watchId, Span<double> destination)
    {
        if (destination.Length < 8 || !_geoFixes.TryGetValue(watchId, out double[]? buf))
        {
            return false;
        }

        buf.AsSpan(0, 8).CopyTo(destination);
        return true;
    }

    /// <inheritdoc />
    public void StopGeolocationWatch(int watchId)
    {
        _ = _geoWatches.Remove(watchId);
        _ = _geoFixes.Remove(watchId);
    }

    /// <inheritdoc />
    public bool IsWakelockSupported() => _wakelockSupported;

    /// <inheritdoc />
    public void RequestWakelock(Action<bool>? onStateChanged)
    {
        _wakelockRequestCount++;
        _wakelockCallback = onStateChanged;
        if (_wakelockSupported && !_isPageHidden)
        {
            _wakelockHeld = true;
            onStateChanged?.Invoke(true);
        }
    }

    /// <inheritdoc />
    public void ReleaseWakelock()
    {
        _wakelockReleaseCount++;
        _wakelockCallback = null;
        _wakelockHeld = false;
    }

    /// <inheritdoc />
    public bool IsNotificationsSupported() => _notificationsSupported;

    /// <inheritdoc />
    public string GetNotificationPermission() => _notificationsSupported ? _notificationPermission : "unavailable";

    /// <inheritdoc />
    public ValueTask<string> RequestNotificationPermissionAsync()
    {
        if (!_notificationsSupported)
        {
            return ValueTask.FromResult("unavailable");
        }

        _notificationPermission = _notificationRequestOutcome;
        return ValueTask.FromResult(_notificationPermission);
    }

    /// <inheritdoc />
    public string ShowNotification(string id, string title, string body, bool silent)
    {
        _ = body;
        _ = silent;
        if (!_notificationsSupported)
        {
            return "unavailable";
        }

        if (!string.Equals(_notificationPermission, "granted", StringComparison.Ordinal))
        {
            return "denied";
        }

        _activeNotifications[id] = title;
        return "delivered";
    }

    /// <inheritdoc />
    public bool CancelNotification(string id) => _activeNotifications.Remove(id);

    /// <inheritdoc />
    public BrowserAppInfoSnapshot GetAppInfoSnapshot() => _appInfoSnapshot;

    /// <inheritdoc />
    public BrowserDeviceInfoSnapshot GetDeviceInfoSnapshot() => _deviceInfoSnapshot;

    /// <inheritdoc />
    public ValueTask<string> QueryPermissionAsync(string permissionName) =>
        ValueTask.FromResult(_permissionStates.TryGetValue(permissionName, out string? st) ? st : "prompt");

    /// <inheritdoc />
    public ValueTask<string> RequestMediaPermissionAsync(bool audio, bool video)
    {
        if (audio)
        {
            _permissionStates["microphone"] = _mediaPermissionOutcome;
        }

        if (video)
        {
            _permissionStates["camera"] = _mediaPermissionOutcome;
        }

        return ValueTask.FromResult(_mediaPermissionOutcome);
    }

    /// <inheritdoc />
    public ValueTask<string> RequestMotionSensorPermissionAsync() => ValueTask.FromResult(_motionPermissionOutcome);

    /// <inheritdoc />
    public bool IsSensorApiSupported(int sensorKind) =>
        sensorKind >= 0 && sensorKind < 31 && (_supportedSensorMask & (1 << sensorKind)) != 0;

    /// <inheritdoc />
    public bool StartSensorStream(int sensorKind, int minIntervalMs, Action<int, double, double, double> onSample)
    {
        _ = minIntervalMs;
        ArgumentNullException.ThrowIfNull(onSample);
        if (!IsSensorApiSupported(sensorKind))
        {
            return false;
        }

        _sensorStreams[sensorKind] = onSample;
        return true;
    }

    /// <inheritdoc />
    public void StopSensorStream(int sensorKind) => _ = _sensorStreams.Remove(sensorKind);

    /// <inheritdoc />
    public ValueTask<string> PushSubscribeAsync(string vapidPublicKey)
    {
        if (string.IsNullOrWhiteSpace(vapidPublicKey))
        {
            return ValueTask.FromResult(string.Empty);
        }

        _lastVapidKey = vapidPublicKey;
        _pushSubscribed = true;
        return ValueTask.FromResult($"https://push.ravia.example/sub/{vapidPublicKey.Length}|BEl62iUYgUivxIkv69yViEuiBIa|tBHItJI5svbpez7KI4CCXg");
    }

    /// <inheritdoc />
    public ValueTask<bool> PushUnsubscribeAsync()
    {
        bool was = _pushSubscribed;
        _pushSubscribed = false;
        return ValueTask.FromResult(was);
    }

    /// <inheritdoc />
    public void HistoryPushState(string url, string title, int index)
    {
        _ = title;
        if (_historyIndex + 1 < _history.Count)
        {
            _history.RemoveRange(_historyIndex + 1, _history.Count - (_historyIndex + 1));
        }

        _history.Add(url);
        _historyIndex = index;
    }

    /// <inheritdoc />
    public void HistoryReplaceState(string url, string title, int index)
    {
        _ = title;
        if (_historyIndex >= 0 && _historyIndex < _history.Count)
        {
            _history[_historyIndex] = url;
        }
        else
        {
            _history.Add(url);
            _historyIndex = _history.Count - 1;
        }

        _ = index;
    }

    /// <inheritdoc />
    public void HistoryGo(int delta)
    {
        _historyGoCount++;
        _historyIndex = Math.Clamp(_historyIndex + delta, 0, _history.Count - 1);
    }

    /// <inheritdoc />
    public string HistoryGetCurrentUrl() =>
        _historyIndex >= 0 && _historyIndex < _history.Count ? _history[_historyIndex] : "/";

    /// <inheritdoc />
    public string GetFullLocationHref()
    {
        string rel = HistoryGetCurrentUrl();
        if (rel.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            rel.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return rel;
        }

        return rel.StartsWith('/') ? _origin + rel : _origin + "/" + rel;
    }

    /// <inheritdoc />
    public void SetBeforeUnloadAttached(bool attached)
    {
        if (_beforeUnloadAttached == attached)
        {
            return;
        }

        _beforeUnloadAttached = attached;
        if (attached)
        {
            _beforeUnloadAttachCount++;
        }
        else
        {
            _beforeUnloadDetachCount++;
        }
    }

    /// <inheritdoc />
    public void BroadcastPost(string channelName, string message) => _broadcastMessages.Add((channelName, message));

    /// <inheritdoc />
    public void BroadcastClose(string channelName) => _ = channelName;

    /// <inheritdoc />
    public IDisposable RegisterPopStateObserver(Action<string, int> onPopState)
    {
        ArgumentNullException.ThrowIfNull(onPopState);
        _popStateObservers.Add(onPopState);
        return new CallbackRegistration(() => _popStateObservers.Remove(onPopState));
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
        return new CallbackRegistration(() =>
        {
            if (_broadcastObservers.TryGetValue(channelName, out List<Action<string>>? existing))
            {
                _ = existing.Remove(onMessage);
                if (existing.Count == 0)
                {
                    _ = _broadcastObservers.Remove(channelName);
                }
            }
        });
    }

    /// <inheritdoc />
    public IDisposable RegisterDeepLinkObserver(string? broadcastChannelName, Action<string, string?> onUrl)
    {
        ArgumentNullException.ThrowIfNull(onUrl);
        var entry = (broadcastChannelName, onUrl);
        _deepLinkObservers.Add(entry);
        return new CallbackRegistration(() => _deepLinkObservers.Remove(entry));
    }

    private static string BuildSecureKey(string service, string account) =>
        SecurePrefix + Uri.EscapeDataString(service) + ":" + Uri.EscapeDataString(account);

    private static string UnwrapSimulatedCiphertext(string stored, string expectedKeyId)
    {
        int sep = stored.IndexOf(':');
        if (sep <= 0)
        {
            return "error:Corrupt ciphertext.";
        }

        string storedKeyId = stored[..sep];
        if (!string.Equals(storedKeyId, expectedKeyId, StringComparison.Ordinal))
        {
            return "error:AES-GCM decryption failed (key mismatch).";
        }

        return "ok:" + stored[(sep + 1)..];
    }

    private string EnsureSessionKeyId()
    {
        if (_indexedDbAvailable)
        {
            if (_sessionStorage.TryGetValue(TabSessionKey, out string? existingTabId) &&
                _idbTabKeyRing.Contains(existingTabId))
            {
                _ = _idbTabKeyRing.Remove(existingTabId);
                _idbTabKeyRing.Add(existingTabId);
                _inMemorySessionKeyId = existingTabId;
                return existingTabId;
            }

            WipeOrphanedSessionSecrets();
            string newTabId = "tab-" + (++_nextTabKeySeq).ToString(CultureInfo.InvariantCulture);
            _sessionStorage[TabSessionKey] = newTabId;
            _idbTabKeyRing.Add(newTabId);
            while (_idbTabKeyRing.Count > MaxTabKeyRingEntries)
            {
                _idbTabKeyRing.RemoveAt(0);
            }

            _inMemorySessionKeyId = newTabId;
            return newTabId;
        }

        if (_inMemorySessionKeyId is null)
        {
            WipeOrphanedSessionSecrets();
            _inMemorySessionKeyId = "mem-" + (++_nextTabKeySeq).ToString(CultureInfo.InvariantCulture);
        }

        return _inMemorySessionKeyId;
    }

    private void WipeOrphanedSessionSecrets()
    {
        var keys = new List<string>();
        foreach (string k in _sessionStorage.Keys)
        {
            if (k.StartsWith(SecurePrefix, StringComparison.Ordinal))
            {
                keys.Add(k);
            }
        }

        for (int i = 0; i < keys.Count; i++)
        {
            _ = _sessionStorage.Remove(keys[i]);
        }
    }

    private sealed class CallbackRegistration(Action disposeAction) : IDisposable
    {
        private Action? _disposeAction = disposeAction;

        public void Dispose() => Interlocked.Exchange(ref _disposeAction, null)?.Invoke();
    }
}
