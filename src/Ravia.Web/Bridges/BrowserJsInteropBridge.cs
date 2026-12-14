using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using Ravia.Bridge;

namespace Ravia.Web.Bridges;

/// <summary>
/// Composite browser <c>[JSImport]</c> implementation of <see cref="IBrowserInteropBridge"/> targeting
/// <c>wwwroot/ravia-bridges.js</c> by delegating to the 6 trim-isolated slice adapters.
/// Guarded with <see cref="SupportedOSPlatformAttribute"/>(<c>"browser"</c>) so desktop and mobile
/// NativeAOT builds emit zero <c>CA1416</c> warnings.
/// </summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed class BrowserJsInteropBridge : IBrowserInteropBridge
{
    private readonly BrowserCoreJsInterop _core = new();
    private readonly BrowserStorageJsInterop _storage = new();
    private readonly BrowserAuthJsInterop _auth = new();
    private readonly BrowserFileJsInterop _file = new();
    private readonly BrowserDeviceJsInterop _device = new();
    private readonly BrowserNavigationJsInterop _nav = new();

    private BrowserConnectivity? _connectivity;
    private Action? _onAfterEvent;

    /// <summary>Loads the <c>ravia-bridges.js</c> ES module on browser WASM hosts.</summary>
    public static Task EnsureModuleLoadedAsync(string moduleUrl = "../_content/Ravia.Web/ravia-bridges.js") =>
        BrowserBridgesModule.EnsureLoadedAsync(moduleUrl);

    /// <summary>
    /// Connects demand-frame <paramref name="onAfterEvent"/> wakeup callbacks and browser <c>online</c>/<c>offline</c>
    /// sync across all registered browser bridges (<c>popstate</c> and <c>BroadcastChannel</c> are registered per-capability
    /// on <see cref="BrowserHistoryBridge"/> and <see cref="BrowserBroadcastChannel"/> to prevent duplicate delivery).
    /// </summary>
    public void AttachBridges(RaviaBridgeServices services, Action? onAfterEvent = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        _connectivity = services.TryGetService<IConnectivity>(out IConnectivity? conn) ? conn as BrowserConnectivity : null;
        SetAfterEventCallback(onAfterEvent);
        _nav.SetOnlineFallbackCallback(OnOnlineChanged);
    }

    /// <inheritdoc />
    public void SetAfterEventCallback(Action? onAfterEvent)
    {
        _onAfterEvent = onAfterEvent;
        _device.SetAfterEventCallback(onAfterEvent);
        _nav.SetAfterEventCallback(onAfterEvent);
    }

    private void OnOnlineChanged(bool online)
    {
        _connectivity?.NotifyOnlineChanged(online);
        _onAfterEvent?.Invoke();
    }

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public void CancelPendingOperation(int operationId) => BrowserBridgesModule.CancelPendingOp(operationId);

    /// <inheritdoc />
    public bool PrintDocument(string jobName, string? textContent, bool landscape) => _core.PrintDocument(jobName, textContent, landscape);

    /// <inheritdoc />
    public void ClipboardWriteText(string text) => _core.ClipboardWriteText(text);

    /// <inheritdoc />
    public string? ClipboardReadText() => _core.ClipboardReadText();

    /// <inheritdoc />
    public bool OpenUrl(string url) => _core.OpenUrl(url);

    /// <inheritdoc />
    public ValueTask<string> ShareAsync(string? text, string? url) => _core.ShareAsync(text, url);

    /// <inheritdoc />
    public bool DownloadBlob(string fileName, ReadOnlySpan<byte> content, string mimeType) => _core.DownloadBlob(fileName, content, mimeType);

    /// <inheritdoc />
    public bool IsVibrationSupported() => _core.IsVibrationSupported();

    /// <inheritdoc />
    public bool Vibrate(int patternKind) => _core.Vibrate(patternKind);

    /// <inheritdoc />
    public bool IsLocalStorageAvailable() => _storage.IsLocalStorageAvailable();

    /// <inheritdoc />
    public string? StorageGetItem(string key) => _storage.StorageGetItem(key);

    /// <inheritdoc />
    public void StorageSetItem(string key, string value) => _storage.StorageSetItem(key, value);

    /// <inheritdoc />
    public bool TryStorageSetItem(string key, string value) => _storage.TryStorageSetItem(key, value);

    /// <inheritdoc />
    public void StorageRemoveItem(string key) => _storage.StorageRemoveItem(key);

    /// <inheritdoc />
    public void StorageClearPrefix(string prefix) => _storage.StorageClearPrefix(prefix);

    /// <inheritdoc />
    public bool IsSessionStorageAvailable() => _storage.IsSessionStorageAvailable();

    /// <inheritdoc />
    public string? SessionStorageGetItem(string key) => _storage.SessionStorageGetItem(key);

    /// <inheritdoc />
    public bool TrySessionStorageSetItem(string key, string value) => _storage.TrySessionStorageSetItem(key, value);

    /// <inheritdoc />
    public void SessionStorageRemoveItem(string key) => _storage.SessionStorageRemoveItem(key);

    /// <inheritdoc />
    public bool IsSecureCryptoAvailable() => _storage.IsSecureCryptoAvailable();

    /// <inheritdoc />
    public ValueTask<string> SecureStoreGetAsync(string mode, string service, string account) => _storage.SecureStoreGetAsync(mode, service, account);

    /// <inheritdoc />
    public ValueTask<string> SecureStoreSetAsync(string mode, string service, string account, string secret) => _storage.SecureStoreSetAsync(mode, service, account, secret);

    /// <inheritdoc />
    public ValueTask<string> SecureStoreRemoveAsync(string mode, string service, string account) => _storage.SecureStoreRemoveAsync(mode, service, account);

    /// <inheritdoc />
    public IDisposable RegisterPageLifecycleSave(Action onPageHideOrHidden) => _storage.RegisterPageLifecycleSave(onPageHideOrHidden);

    /// <inheritdoc />
    public bool IsOpfsAvailable() => _storage.IsOpfsAvailable();

    /// <inheritdoc />
    public ValueTask<bool> IsWebAuthnAvailableAsync() => _auth.IsWebAuthnAvailableAsync();

    /// <inheritdoc />
    public ValueTask<string> AuthenticateWebAuthnAsync(string reason) => _auth.AuthenticateWebAuthnAsync(reason);

    /// <inheritdoc />
    public ValueTask<string> AuthenticateWebAuthnExAsync(
        int operationId,
        string reason,
        string? rpId,
        string? rpName,
        string? challengeBase64Url,
        string? allowCredentialIdsCsv,
        bool allowDeviceFallback,
        bool allowLocalEnrollment) =>
        _auth.AuthenticateWebAuthnExAsync(operationId, reason, rpId, rpName, challengeBase64Url, allowCredentialIdsCsv, allowDeviceFallback, allowLocalEnrollment);

    /// <inheritdoc />
    public ValueTask<string> StartOAuthPopupAsync(int operationId, string authorizeUrl, string expectedCallbackOrigin, string callbackPathPrefix, int timeoutMs) =>
        _auth.StartOAuthPopupAsync(operationId, authorizeUrl, expectedCallbackOrigin, callbackPathPrefix, timeoutMs);

    /// <inheritdoc />
    public void NavigateSameTab(string url) => _auth.NavigateSameTab(url);

    /// <inheritdoc />
    public bool CanSaveFile => _file.CanSaveFile;

    /// <inheritdoc />
    public bool SupportsDirectoryPicker => _file.SupportsDirectoryPicker;

    /// <inheritdoc />
    public ValueTask<string[]> OpenFilePickerAsync(bool allowMultiple, string? accept) => _file.OpenFilePickerAsync(allowMultiple, accept);

    /// <inheritdoc />
    public ValueTask<string[]> OpenFilePickerExAsync(int operationId, bool allowMultiple, bool chooseDirectories, bool chooseFiles, string? accept) =>
        _file.OpenFilePickerExAsync(operationId, allowMultiple, chooseDirectories, chooseFiles, accept);

    /// <inheritdoc />
    public ValueTask<string?> SaveFilePickerAsync(int operationId, string? defaultFileName, string? accept, bool allowBlobFallback) =>
        _file.SaveFilePickerAsync(operationId, defaultFileName, accept, allowBlobFallback);

    /// <inheritdoc />
    public ValueTask<byte[]?> ReadVirtualFileAsync(string virtualPath) => _file.ReadVirtualFileAsync(virtualPath);

    /// <inheritdoc />
    public ValueTask<bool> WriteVirtualFileAsync(string virtualPath, ReadOnlyMemory<byte> content, string mimeType) =>
        _file.WriteVirtualFileAsync(virtualPath, content, mimeType);

    /// <inheritdoc />
    public void ReleaseVirtualFile(string virtualPath) => _file.ReleaseVirtualFile(virtualPath);

    /// <inheritdoc />
    public bool IsOnline() => _device.IsOnline();

    /// <inheritdoc />
    public void GetConnectivityInfo(out int profileMask, out bool isConstrained) => _device.GetConnectivityInfo(out profileMask, out isConstrained);

    /// <inheritdoc />
    public IDisposable RegisterConnectivityObserver(Action<bool, int, bool> onChanged) => _device.RegisterConnectivityObserver(onChanged);

    /// <inheritdoc />
    public bool IsGeolocationSupported() => _device.IsGeolocationSupported();

    /// <inheritdoc />
    public ValueTask<string> GetCurrentPositionAsync(int operationId, bool highAccuracy, int timeoutMs, int maxAgeMs) =>
        _device.GetCurrentPositionAsync(operationId, highAccuracy, timeoutMs, maxAgeMs);

    /// <inheritdoc />
    public int StartGeolocationWatch(bool highAccuracy, int timeoutMs, Action<int, int> onFixOrError) =>
        _device.StartGeolocationWatch(highAccuracy, timeoutMs, onFixOrError);

    /// <inheritdoc />
    public bool ReadGeolocationFix(int watchId, Span<double> destination) => _device.ReadGeolocationFix(watchId, destination);

    /// <inheritdoc />
    public void StopGeolocationWatch(int watchId) => _device.StopGeolocationWatch(watchId);

    /// <inheritdoc />
    public bool IsWakelockSupported() => _device.IsWakelockSupported();

    /// <inheritdoc />
    public void RequestWakelock(Action<bool>? onStateChanged) => _device.RequestWakelock(onStateChanged);

    /// <inheritdoc />
    public void ReleaseWakelock() => _device.ReleaseWakelock();

    /// <inheritdoc />
    public bool IsNotificationsSupported() => _device.IsNotificationsSupported();

    /// <inheritdoc />
    public string GetNotificationPermission() => _device.GetNotificationPermission();

    /// <inheritdoc />
    public ValueTask<string> RequestNotificationPermissionAsync() => _device.RequestNotificationPermissionAsync();

    /// <inheritdoc />
    public string ShowNotification(string id, string title, string body, bool silent) => _device.ShowNotification(id, title, body, silent);

    /// <inheritdoc />
    public bool CancelNotification(string id) => _device.CancelNotification(id);

    /// <inheritdoc />
    public BrowserAppInfoSnapshot GetAppInfoSnapshot() => _device.GetAppInfoSnapshot();

    /// <inheritdoc />
    public BrowserDeviceInfoSnapshot GetDeviceInfoSnapshot() => _device.GetDeviceInfoSnapshot();

    /// <inheritdoc />
    public ValueTask<string> QueryPermissionAsync(string permissionName) => _device.QueryPermissionAsync(permissionName);

    /// <inheritdoc />
    public ValueTask<string> RequestMediaPermissionAsync(bool audio, bool video) => _device.RequestMediaPermissionAsync(audio, video);

    /// <inheritdoc />
    public ValueTask<string> RequestMotionSensorPermissionAsync() => _device.RequestMotionSensorPermissionAsync();

    /// <inheritdoc />
    public bool IsSensorApiSupported(int sensorKind) => _device.IsSensorApiSupported(sensorKind);

    /// <inheritdoc />
    public bool StartSensorStream(int sensorKind, int minIntervalMs, Action<int, double, double, double> onSample) =>
        _device.StartSensorStream(sensorKind, minIntervalMs, onSample);

    /// <inheritdoc />
    public void StopSensorStream(int sensorKind) => _device.StopSensorStream(sensorKind);

    /// <inheritdoc />
    public ValueTask<string> PushSubscribeAsync(string vapidPublicKey) => _nav.PushSubscribeAsync(vapidPublicKey);

    /// <inheritdoc />
    public ValueTask<bool> PushUnsubscribeAsync() => _nav.PushUnsubscribeAsync();

    /// <inheritdoc />
    public void HistoryPushState(string url, string title, int index) => _nav.HistoryPushState(url, title, index);

    /// <inheritdoc />
    public void HistoryReplaceState(string url, string title, int index) => _nav.HistoryReplaceState(url, title, index);

    /// <inheritdoc />
    public void HistoryGo(int delta) => _nav.HistoryGo(delta);

    /// <inheritdoc />
    public string HistoryGetCurrentUrl() => _nav.HistoryGetCurrentUrl();

    /// <inheritdoc />
    public string GetFullLocationHref() => _nav.GetFullLocationHref();

    /// <inheritdoc />
    public void SetBeforeUnloadAttached(bool attached) => _nav.SetBeforeUnloadAttached(attached);

    /// <inheritdoc />
    public void BroadcastPost(string channelName, string message) => _nav.BroadcastPost(channelName, message);

    /// <inheritdoc />
    public void BroadcastClose(string channelName) => _nav.BroadcastClose(channelName);

    /// <inheritdoc />
    public IDisposable RegisterPopStateObserver(Action<string, int> onPopState) => _nav.RegisterPopStateObserver(onPopState);

    /// <inheritdoc />
    public IDisposable RegisterBroadcastObserver(string channelName, Action<string> onMessage) => _nav.RegisterBroadcastObserver(channelName, onMessage);

    /// <inheritdoc />
    public IDisposable RegisterDeepLinkObserver(string? broadcastChannelName, Action<string, string?> onUrl) =>
        _nav.RegisterDeepLinkObserver(broadcastChannelName, onUrl);
}
