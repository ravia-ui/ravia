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
/// Low-level abstraction over browser JS bridge primitives (<c>ravia-bridges.js</c>),
/// implemented by <see cref="BrowserJsInteropBridge"/> (<c>[SupportedOSPlatform("browser")]</c> <c>[JSImport]</c>)
/// and <see cref="InMemoryBrowserInteropBridge"/> (deterministic tests).
/// </summary>
public interface IBrowserInteropBridge
{
    /// <summary>True when running in a supported browser or simulated browser test environment.</summary>
    bool IsSupported { get; }

    /// <summary>Triggers <c>window.print()</c> and returns <c>true</c> if invoked.</summary>
    bool PrintDocument(string jobName, string? textContent, bool landscape);

    /// <summary>Writes UTF-8 text to the browser clipboard.</summary>
    void ClipboardWriteText(string text);

    /// <summary>Reads cached/synchronous clipboard text.</summary>
    string? ClipboardReadText();

    /// <summary>Reads a value from <c>window.localStorage</c>.</summary>
    string? StorageGetItem(string key);

    /// <summary>Writes a value to <c>window.localStorage</c>.</summary>
    void StorageSetItem(string key, string value);

    /// <summary>Removes a key from <c>window.localStorage</c>.</summary>
    void StorageRemoveItem(string key);

    /// <summary>Clears keys starting with <paramref name="prefix"/> from <c>window.localStorage</c>.</summary>
    void StorageClearPrefix(string prefix);

    /// <summary>Returns <c>navigator.onLine</c>.</summary>
    bool IsOnline();

    /// <summary>Opens an external URL via <c>window.open</c>.</summary>
    bool OpenUrl(string url);

    /// <summary>Invokes <c>navigator.share</c> (or fallback) and returns status string (<c>"presented"</c>, <c>"cancelled"</c>, <c>"unavailable"</c>).</summary>
    ValueTask<string> ShareAsync(string? text, string? url);

    /// <summary>Opens a browser file picker (<c>&lt;input type="file"&gt;</c>) and returns selected file names.</summary>
    ValueTask<string[]> OpenFilePickerAsync(bool allowMultiple, string? accept);

    /// <summary>Triggers a browser <c>Blob</c> download.</summary>
    bool DownloadBlob(string fileName, ReadOnlySpan<byte> content, string mimeType);

    /// <summary>Checks WebAuthn platform authenticator availability (<c>PublicKeyCredential.isUserVerifyingPlatformAuthenticatorAvailable</c>).</summary>
    ValueTask<bool> IsWebAuthnAvailableAsync();

    /// <summary>Prompts WebAuthn assertion/credential authentication.</summary>
    ValueTask<string> AuthenticateWebAuthnAsync(string reason);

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

    /// <summary>Reads current browser location path.</summary>
    string HistoryGetCurrentUrl();

    /// <summary>
    /// Attaches (<c>true</c>) or detaches (<c>false</c>) the <c>window.beforeunload</c> listener.
    /// Must only be attached while dirty so the browser <c>bfcache</c> stays intact when clean.
    /// </summary>
    void SetBeforeUnloadAttached(bool attached);

    /// <summary>Posts a message on a named <c>BroadcastChannel</c>.</summary>
    void BroadcastPost(string channelName, string message);

    /// <summary>Closes a named <c>BroadcastChannel</c>.</summary>
    void BroadcastClose(string channelName);
}
