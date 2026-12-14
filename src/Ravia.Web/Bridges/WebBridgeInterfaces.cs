namespace Ravia.Web.Bridges;

/// <summary>Result returned by <see cref="IWebPushService.SubscribeAsync"/>.</summary>
/// <param name="Succeeded">True when the browser PushManager returned a valid subscription.</param>
/// <param name="Endpoint">Push service endpoint URL.</param>
/// <param name="P256dh">Base64url-encoded client ECDH public key.</param>
/// <param name="Auth">Base64url-encoded authentication secret.</param>
/// <param name="ErrorMessage">Optional diagnostic error message when <paramref name="Succeeded"/> is <c>false</c>.</param>
public readonly record struct WebPushSubscriptionResult(
    bool Succeeded,
    string? Endpoint = null,
    string? P256dh = null,
    string? Auth = null,
    string? ErrorMessage = null);

/// <summary>Browser Web Push (<c>PushManager</c> VAPID) capability.</summary>
public interface IWebPushService
{
    /// <summary>True when browser <c>PushManager</c> and Service Worker notifications are supported.</summary>
    bool IsSupported { get; }

    /// <summary>Subscribes the browser to push notifications using the application's Base64url VAPID public key.</summary>
    ValueTask<WebPushSubscriptionResult> SubscribeAsync(string vapidPublicKey, CancellationToken cancellationToken = default);

    /// <summary>Unsubscribes any active browser push subscription, returning <c>true</c> on success.</summary>
    ValueTask<bool> UnsubscribeAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Browser History API bridge (<c>history.pushState</c>, <c>history.replaceState</c> URL scrubbing,
/// and loop-safe <c>popstate</c> interception).
/// </summary>
public interface IBrowserHistory
{
    /// <summary>Current normalized browser path/URL.</summary>
    string CurrentUrl { get; }

    /// <summary>Monotonic history index used for loop-safe guarded <c>popstate</c> restoration.</summary>
    int CurrentIndex { get; }

    /// <summary>Pushes a new browser history entry.</summary>
    void PushState(string url, string? title = null);

    /// <summary>Replaces the active browser history entry in place (e.g., OAuth token URL scrubbing).</summary>
    void ReplaceState(string url, string? title = null);

    /// <summary>Moves browser history backward by one entry.</summary>
    void Back();

    /// <summary>Raised when a browser <c>popstate</c> navigation occurs and is not suppressed by a guard.</summary>
    event Action<string>? LocationChanged;
}

/// <summary>Cross-tab messaging bridge backed by browser <c>BroadcastChannel</c>.</summary>
public interface IBroadcastChannel : IDisposable
{
    /// <summary>Channel name shared across same-origin browser tabs.</summary>
    string ChannelName { get; }

    /// <summary>Posts a message to all other same-origin tabs subscribed to <see cref="ChannelName"/>.</summary>
    void PostMessage(string message);

    /// <summary>Raised when another tab posts a message on <see cref="ChannelName"/>.</summary>
    event Action<string>? MessageReceived;
}

/// <summary>Triggers browser file downloads via <c>Blob</c> + <c>URL.createObjectURL</c> without <c>IJSRuntime</c>.</summary>
public interface IBrowserFileDownload
{
    /// <summary>Downloads <paramref name="content"/> as a file named <paramref name="fileName"/> with <paramref name="mimeType"/>.</summary>
    ValueTask<bool> DownloadAsync(
        string fileName,
        ReadOnlyMemory<byte> content,
        string mimeType = "application/octet-stream",
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Bounded browser file-handle store backing virtual <c>ravia-file://</c> paths returned by
/// <see cref="BrowserFileDialog"/> without exposing sandboxed OS filesystem paths.
/// </summary>
public interface IBrowserFileHandleStore : IDisposable
{
    /// <summary>Number of virtual browser file handles currently retained.</summary>
    int RetainedHandleCount { get; }

    /// <summary>Maximum number of virtual handles retained before FIFO eviction releases the oldest handle.</summary>
    int MaxRetainedHandles { get; }

    /// <summary>Reads the full byte content of a virtual file handle previously returned by <see cref="Ravia.Bridge.IFileDialog.OpenAsync"/>.</summary>
    ValueTask<byte[]?> ReadBytesAsync(string virtualPath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes <paramref name="content"/> to a virtual save handle previously returned by <see cref="Ravia.Bridge.IFileDialog.SaveAsync"/>
    /// (writing via <c>FileSystemFileHandle.createWritable()</c> or triggering a <c>Blob</c> download fallback).
    /// </summary>
    ValueTask<bool> WriteBytesAsync(
        string virtualPath,
        ReadOnlyMemory<byte> content,
        string mimeType = "application/octet-stream",
        CancellationToken cancellationToken = default);

    /// <summary>Releases a single retained virtual handle and frees its JS reference.</summary>
    bool Release(string virtualPath);

    /// <summary>Releases all retained virtual handles and frees their JS references.</summary>
    void ReleaseAll();
}

/// <summary>
/// Pure C# snapshot of browser application metadata parsed from primitive/string <c>[JSImport]</c> probes.
/// </summary>
/// <param name="Hostname">Current origin hostname (e.g. <c>app.ravia.dev</c> or <c>localhost</c>).</param>
/// <param name="DocumentTitle">Current <c>document.title</c>.</param>
/// <param name="PrefersDarkTheme">True when <c>matchMedia('(prefers-color-scheme: dark)').matches</c> is true.</param>
/// <param name="IsRightToLeft">True when the document reading direction is right-to-left.</param>
public readonly record struct BrowserAppInfoSnapshot(
    string Hostname,
    string DocumentTitle,
    bool PrefersDarkTheme,
    bool IsRightToLeft);

/// <summary>
/// Pure C# snapshot of raw browser user-agent and Client Hints metadata parsed in C# by <see cref="BrowserDeviceInfo"/>.
/// </summary>
/// <param name="PlatformHint"><c>navigator.userAgentData.platform</c> or <c>navigator.platform</c>.</param>
/// <param name="IsMobileHint"><c>navigator.userAgentData.mobile</c> hint when available.</param>
/// <param name="UserAgent">Raw <c>navigator.userAgent</c> string.</param>
/// <param name="Vendor">Raw <c>navigator.vendor</c> string.</param>
/// <param name="MaxTouchPoints"><c>navigator.maxTouchPoints</c>.</param>
/// <param name="ScreenWidth">Logical screen width in CSS pixels.</param>
/// <param name="IsWebDriver">True when <c>navigator.webdriver</c> is true.</param>
public readonly record struct BrowserDeviceInfoSnapshot(
    string PlatformHint,
    bool IsMobileHint,
    string UserAgent,
    string Vendor,
    int MaxTouchPoints,
    int ScreenWidth,
    bool IsWebDriver);

/// <summary>Shared base contract for all trim-isolated browser interop capability slices.</summary>
public interface IBrowserInteropBase
{
    /// <summary>True when running in a supported browser or simulated browser test environment.</summary>
    bool IsSupported { get; }

    /// <summary>Cancels an in-flight async JS operation previously started with <paramref name="operationId"/>.</summary>
    void CancelPendingOperation(int operationId);

    /// <summary>Sets an optional demand-frame wakeup callback invoked after async browser events complete.</summary>
    void SetAfterEventCallback(Action? onAfterEvent) { _ = onAfterEvent; }
}

/// <summary>Core browser interop slice (print, clipboard, launcher, share, downloads, haptics).</summary>
public interface IBrowserCoreInterop : IBrowserInteropBase
{
    /// <summary>Triggers <c>window.print()</c> and returns <c>true</c> if invoked.</summary>
    bool PrintDocument(string jobName, string? textContent, bool landscape);

    /// <summary>Writes UTF-8 text to the browser clipboard.</summary>
    void ClipboardWriteText(string text);

    /// <summary>Reads cached/synchronous clipboard text.</summary>
    string? ClipboardReadText();

    /// <summary>Opens an external URL via <c>window.open</c> (or anchor click for <c>mailto:</c>/<c>tel:</c>).</summary>
    bool OpenUrl(string url);

    /// <summary>Invokes <c>navigator.share</c> and returns status (<c>"presented"</c>, <c>"cancelled"</c>, <c>"unavailable"</c>, or error).</summary>
    ValueTask<string> ShareAsync(string? text, string? url);

    /// <summary>Triggers a browser <c>Blob</c> download.</summary>
    bool DownloadBlob(string fileName, ReadOnlySpan<byte> content, string mimeType);

    /// <summary>True when <c>navigator.vibrate</c> is available on the active browser.</summary>
    bool IsVibrationSupported();

    /// <summary>Fires a zero-GC tactile vibration pattern by <see cref="Ravia.Bridge.HapticFeedbackKind"/> code.</summary>
    bool Vibrate(int patternKind);
}

/// <summary>Storage and persistence browser interop slice (<c>localStorage</c>, <c>sessionStorage</c>, WebCrypto secure store, OPFS, lifecycle save).</summary>
public interface IBrowserStorageInterop : IBrowserInteropBase
{
    /// <summary>True when <c>window.localStorage</c> is accessible and writable.</summary>
    bool IsLocalStorageAvailable();

    /// <summary>Reads a value from <c>window.localStorage</c>.</summary>
    string? StorageGetItem(string key);

    /// <summary>Writes a value to <c>window.localStorage</c>.</summary>
    void StorageSetItem(string key, string value);

    /// <summary>Writes a value to <c>window.localStorage</c>, returning <c>false</c> on quota or private-mode security error.</summary>
    bool TryStorageSetItem(string key, string value);

    /// <summary>Removes a key from <c>window.localStorage</c>.</summary>
    void StorageRemoveItem(string key);

    /// <summary>Clears keys starting with <paramref name="prefix"/> from <c>window.localStorage</c>.</summary>
    void StorageClearPrefix(string prefix);

    /// <summary>True when <c>window.sessionStorage</c> is accessible and writable.</summary>
    bool IsSessionStorageAvailable();

    /// <summary>Reads a value from <c>window.sessionStorage</c>.</summary>
    string? SessionStorageGetItem(string key);

    /// <summary>Writes a value to <c>window.sessionStorage</c>, returning <c>false</c> on quota or security error.</summary>
    bool TrySessionStorageSetItem(string key, string value);

    /// <summary>Removes a key from <c>window.sessionStorage</c>.</summary>
    void SessionStorageRemoveItem(string key);

    /// <summary>True when WebCrypto (<c>crypto.subtle</c>) is available in a secure context.</summary>
    bool IsSecureCryptoAvailable();

    /// <summary>
    /// Reads and decrypts a secret from browser secure storage.
    /// Returns status-prefixed string: <c>"ok:" + value</c>, <c>"not_found"</c>, <c>"unavailable"</c>, <c>"access_denied"</c>, or <c>"error:" + msg</c>.
    /// </summary>
    ValueTask<string> SecureStoreGetAsync(string mode, string service, string account);

    /// <summary>
    /// Encrypts and writes a secret to browser secure storage.
    /// Returns <c>"ok"</c>, <c>"unavailable"</c>, <c>"access_denied"</c>, or <c>"error:" + msg</c>.
    /// </summary>
    ValueTask<string> SecureStoreSetAsync(string mode, string service, string account, string secret);

    /// <summary>
    /// Removes a secret from browser secure storage.
    /// Returns <c>"ok"</c>, <c>"not_found"</c>, <c>"unavailable"</c>, <c>"access_denied"</c>, or <c>"error:" + msg</c>.
    /// </summary>
    ValueTask<string> SecureStoreRemoveAsync(string mode, string service, string account);

    /// <summary>
    /// Registers a <c>bfcache</c>-safe <c>pagehide</c> / <c>visibilitychange</c> (<c>hidden</c>) callback for synchronous state flush.
    /// Dispose the returned handle to detach the listener cleanly.
    /// </summary>
    IDisposable RegisterPageLifecycleSave(Action onPageHideOrHidden);

    /// <summary>True when Origin Private File System (<c>navigator.storage.getDirectory</c>) is exposed.</summary>
    bool IsOpfsAvailable();
}

/// <summary>Authentication browser interop slice (OIDC PKCE popup/redirect, WebAuthn).</summary>
public interface IBrowserAuthInterop : IBrowserInteropBase
{
    /// <summary>Checks WebAuthn platform authenticator availability (<c>PublicKeyCredential.isUserVerifyingPlatformAuthenticatorAvailable</c>).</summary>
    ValueTask<bool> IsWebAuthnAvailableAsync();

    /// <summary>Prompts WebAuthn assertion/credential authentication using default options.</summary>
    ValueTask<string> AuthenticateWebAuthnAsync(string reason);

    /// <summary>Prompts WebAuthn assertion/enrollment with explicit RP, challenge, credential IDs, and cancellable <paramref name="operationId"/>.</summary>
    ValueTask<string> AuthenticateWebAuthnExAsync(
        int operationId,
        string reason,
        string? rpId,
        string? rpName,
        string? challengeBase64Url,
        string? allowCredentialIdsCsv,
        bool allowDeviceFallback,
        bool allowLocalEnrollment);

    /// <summary>
    /// Opens an OIDC PKCE popup with strict origin check and <c>COOP</c>-safe <c>BroadcastChannel</c> listener.
    /// Returns <c>"ok:" + callbackUrl</c>, <c>"cancelled"</c>, <c>"timeout"</c>, <c>"popup_blocked"</c>, or <c>"error:" + msg</c>.
    /// </summary>
    ValueTask<string> StartOAuthPopupAsync(
        int operationId,
        string authorizeUrl,
        string expectedCallbackOrigin,
        string callbackPathPrefix,
        int timeoutMs);

    /// <summary>Navigates the current tab to <paramref name="url"/> for same-tab OAuth redirect flows.</summary>
    void NavigateSameTab(string url);

    /// <summary>Returns the full current <c>window.location.href</c> including origin, path, query, and fragment.</summary>
    string GetFullLocationHref();

    /// <summary>Replaces the active browser history URL in place (used for OAuth token scrubbing).</summary>
    void HistoryReplaceState(string url, string title, int index);

    /// <summary>Reads a value from <c>window.sessionStorage</c> (used for pending redirect OAuth state).</summary>
    string? SessionStorageGetItem(string key);

    /// <summary>Writes a value to <c>window.sessionStorage</c> (used for pending redirect OAuth state).</summary>
    bool TrySessionStorageSetItem(string key, string value);

    /// <summary>Removes a value from <c>window.sessionStorage</c> (used for pending redirect OAuth state).</summary>
    void SessionStorageRemoveItem(string key);
}

/// <summary>File picker and virtual handle browser interop slice (File System Access API + fallbacks).</summary>
public interface IBrowserFileInterop : IBrowserInteropBase
{
    /// <summary>True when <see cref="SaveFilePickerAsync"/> is supported by this browser/interop configuration.</summary>
    bool CanSaveFile { get; }

    /// <summary>True when directory selection (<c>showDirectoryPicker</c> / <c>webkitdirectory</c>) is supported.</summary>
    bool SupportsDirectoryPicker { get; }

    /// <summary>Opens a browser file picker (<c>&lt;input type="file"&gt;</c>) and returns selected file names/paths.</summary>
    ValueTask<string[]> OpenFilePickerAsync(bool allowMultiple, string? accept);

    /// <summary>
    /// Opens a File System Access API picker (falling back to retained <c>&lt;input type="file"&gt;</c>)
    /// with cancellable <paramref name="operationId"/>, returning virtual <c>ravia-file://</c> paths.
    /// </summary>
    ValueTask<string[]> OpenFilePickerExAsync(
        int operationId,
        bool allowMultiple,
        bool chooseDirectories,
        bool chooseFiles,
        string? accept);

    /// <summary>
    /// Opens a save file picker (<c>showSaveFilePicker</c> or virtual Blob-save handle when <paramref name="allowBlobFallback"/> is true)
    /// with cancellable <paramref name="operationId"/>, returning a virtual <c>ravia-file://</c> path or <c>null</c> if cancelled.
    /// </summary>
    ValueTask<string?> SaveFilePickerAsync(
        int operationId,
        string? defaultFileName,
        string? accept,
        bool allowBlobFallback);

    /// <summary>Reads bytes from a retained virtual open handle.</summary>
    ValueTask<byte[]?> ReadVirtualFileAsync(string virtualPath);

    /// <summary>Writes bytes to a retained virtual save handle (FSA writable stream or Blob download).</summary>
    ValueTask<bool> WriteVirtualFileAsync(string virtualPath, ReadOnlyMemory<byte> content, string mimeType);

    /// <summary>Releases a retained virtual file handle in JS.</summary>
    void ReleaseVirtualFile(string virtualPath);
}

/// <summary>Device, connectivity, geolocation, wakelock, notifications, permissions, and sensors browser interop slice.</summary>
public interface IBrowserDeviceInterop : IBrowserInteropBase
{
    /// <summary>Returns <c>navigator.onLine</c>.</summary>
    bool IsOnline();

    /// <summary>Reads <c>navigator.connection</c> transport profile bitmask and constrained/save-data hint (0 B GC).</summary>
    void GetConnectivityInfo(out int profileMask, out bool isConstrained);

    /// <summary>
    /// Registers an on-demand connectivity change observer (<c>online</c>/<c>offline</c>/<c>navigator.connection.change</c>)
    /// with 3-arg primitive callback <c>(isOnline, profileMask, isConstrained)</c>. Dispose to detach.
    /// </summary>
    IDisposable RegisterConnectivityObserver(Action<bool, int, bool> onChanged);

    /// <summary>True when <c>navigator.geolocation</c> is available.</summary>
    bool IsGeolocationSupported();

    /// <summary>
    /// Requests a single geolocation fix with cancellable <paramref name="operationId"/>.
    /// Returns status-prefixed string: <c>"ok:" + pipe-delimited 8 doubles</c>, <c>"denied"</c>, <c>"disabled"</c>, <c>"timeout"</c>, <c>"cancelled"</c>, <c>"unavailable"</c>, or <c>"error:" + msg</c>.
    /// </summary>
    ValueTask<string> GetCurrentPositionAsync(int operationId, bool highAccuracy, int timeoutMs, int maxAgeMs);

    /// <summary>
    /// Starts a <c>navigator.geolocation.watchPosition</c> watch notifying C# via 2-arg <c>(watchId, errorCode)</c>
    /// where <c>errorCode == 0</c> signals a new fix readable via <see cref="ReadGeolocationFix"/> at 0 B GC.
    /// </summary>
    int StartGeolocationWatch(bool highAccuracy, int timeoutMs, Action<int, int> onFixOrError);

    /// <summary>
    /// Synchronously copies the latest 8 <see cref="double"/> geolocation fields
    /// (<c>[lat, lon, altOrNaN, accOrNaN, courseOrNaN, speedOrNaN, timestampMs, isMock]</c>) into <paramref name="destination"/> at 0 B GC.
    /// </summary>
    bool ReadGeolocationFix(int watchId, Span<double> destination);

    /// <summary>Stops an active geolocation watch via <c>navigator.geolocation.clearWatch</c>.</summary>
    void StopGeolocationWatch(int watchId);

    /// <summary>True when Screen Wake Lock API (<c>navigator.wakeLock</c>) is available.</summary>
    bool IsWakelockSupported();

    /// <summary>Requests a screen wake lock and attaches <c>visibilitychange</c> re-acquire while held.</summary>
    void RequestWakelock(Action<bool>? onStateChanged);

    /// <summary>Releases the screen wake lock and detaches <c>visibilitychange</c> re-acquire.</summary>
    void ReleaseWakelock();

    /// <summary>True when the browser <c>Notification</c> API is available.</summary>
    bool IsNotificationsSupported();

    /// <summary>Returns current <c>Notification.permission</c> (<c>"granted"</c>, <c>"denied"</c>, <c>"default"</c>, or <c>"unavailable"</c>).</summary>
    string GetNotificationPermission();

    /// <summary>Invokes <c>Notification.requestPermission()</c>.</summary>
    ValueTask<string> RequestNotificationPermissionAsync();

    /// <summary>Displays or replaces a browser local notification by <paramref name="id"/>.</summary>
    string ShowNotification(string id, string title, string body, bool silent);

    /// <summary>Closes an active browser local notification by <paramref name="id"/>.</summary>
    bool CancelNotification(string id);

    /// <summary>Returns a C# snapshot of browser application metadata parsed from primitive/string JS probes.</summary>
    BrowserAppInfoSnapshot GetAppInfoSnapshot();

    /// <summary>Returns a C# snapshot of raw browser user-agent and Client Hints metadata.</summary>
    BrowserDeviceInfoSnapshot GetDeviceInfoSnapshot();

    /// <summary>Queries <c>navigator.permissions.query</c> for <paramref name="permissionName"/> (<c>"granted"</c>, <c>"denied"</c>, <c>"prompt"</c>, <c>"unavailable"</c>).</summary>
    ValueTask<string> QueryPermissionAsync(string permissionName);

    /// <summary>Prompts for camera/microphone via <c>getUserMedia</c> and immediately stops all tracks.</summary>
    ValueTask<string> RequestMediaPermissionAsync(bool audio, bool video);

    /// <summary>Requests iOS Safari <c>DeviceMotionEvent</c>/<c>DeviceOrientationEvent.requestPermission()</c> when exposed.</summary>
    ValueTask<string> RequestMotionSensorPermissionAsync();

    /// <summary>True when the browser exposes the sensor API backing <paramref name="sensorKind"/>.</summary>
    bool IsSensorApiSupported(int sensorKind);

    /// <summary>
    /// Starts an on-demand motion/orientation stream invoking 4-arg primitive callback <c>(kind, v1, v2, v3)</c> at 0 B GC.
    /// </summary>
    bool StartSensorStream(int sensorKind, int minIntervalMs, Action<int, double, double, double> onSample);

    /// <summary>Stops an active motion/orientation sensor stream and detaches browser event listeners when none remain.</summary>
    void StopSensorStream(int sensorKind);
}

/// <summary>Navigation, history, Web Push, BroadcastChannel, beforeunload, and deep-link browser interop slice.</summary>
public interface IBrowserNavigationInterop : IBrowserInteropBase
{
    /// <summary>Subscribes to browser <c>PushManager</c> with a VAPID public key (returns pipe-delimited <c>endpoint|p256dh|auth</c> or empty).</summary>
    ValueTask<string> PushSubscribeAsync(string vapidPublicKey);

    /// <summary>Unsubscribes from browser <c>PushManager</c>.</summary>
    ValueTask<bool> PushUnsubscribeAsync();

    /// <summary>Pushes a new browser history state.</summary>
    void HistoryPushState(string url, string title, int index);

    /// <summary>Replaces the active browser history state.</summary>
    void HistoryReplaceState(string url, string title, int index);

    /// <summary>Navigates browser history by <paramref name="delta"/>.</summary>
    void HistoryGo(int delta);

    /// <summary>Reads current browser location path/search/hash.</summary>
    string HistoryGetCurrentUrl();

    /// <summary>Reads the full <c>window.location.href</c> including origin.</summary>
    string GetFullLocationHref();

    /// <summary>
    /// Attaches (<c>true</c>) or detaches (<c>false</c>) the <c>window.beforeunload</c> listener.
    /// Must only be attached while dirty so the browser <c>bfcache</c> stays intact when clean.
    /// </summary>
    void SetBeforeUnloadAttached(bool attached);

    /// <summary>Posts a message on a named <c>BroadcastChannel</c>.</summary>
    void BroadcastPost(string channelName, string message);

    /// <summary>Closes a named <c>BroadcastChannel</c>.</summary>
    void BroadcastClose(string channelName);

    /// <summary>
    /// Registers an on-demand <c>popstate</c> observer for standalone <see cref="BrowserHistoryBridge"/> instances.
    /// Dispose the returned handle to detach cleanly.
    /// </summary>
    IDisposable RegisterPopStateObserver(Action<string, int> onPopState);

    /// <summary>
    /// Registers an on-demand <c>BroadcastChannel</c> message observer for <paramref name="channelName"/>.
    /// Dispose the returned handle to detach cleanly.
    /// </summary>
    IDisposable RegisterBroadcastObserver(string channelName, Action<string> onMessage);

    /// <summary>
    /// Registers an on-demand deep-link observer listening to <c>popstate</c>, <c>hashchange</c>,
    /// and optional same-origin <c>BroadcastChannel</c> forwarding. Dispose to detach cleanly.
    /// </summary>
    IDisposable RegisterDeepLinkObserver(string? broadcastChannelName, Action<string, string?> onUrl);
}

/// <summary>
/// Composite low-level abstraction over browser JS bridge primitives (<c>ravia-bridges.js</c>),
/// implemented by <see cref="BrowserJsInteropBridge"/> (<c>[SupportedOSPlatform("browser")]</c> <c>[JSImport]</c>)
/// and <see cref="InMemoryBrowserInteropBridge"/> (deterministic tests).
/// </summary>
public interface IBrowserInteropBridge :
    IBrowserCoreInterop,
    IBrowserStorageInterop,
    IBrowserAuthInterop,
    IBrowserFileInterop,
    IBrowserDeviceInterop,
    IBrowserNavigationInterop
{
}
