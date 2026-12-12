using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Ravia.Bridge;

namespace Ravia.Web.Bridges;

/// <summary>
/// Browser <c>[JSImport]</c> implementation of <see cref="IBrowserInteropBridge"/> targeting
/// <c>wwwroot/ravia-bridges.js</c>. Guarded with <see cref="SupportedOSPlatformAttribute"/>(<c>"browser"</c>)
/// so desktop and mobile NativeAOT builds emit zero <c>CA1416</c> warnings.
/// </summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserJsInteropBridge : IBrowserInteropBridge
{
    private const string ModuleName = "ravia-bridges";
    private byte[] _downloadScratch = new byte[4096];
    private BrowserHistoryBridge? _historyBridge;
    private BrowserBroadcastChannel? _broadcastChannel;
    private BrowserConnectivity? _connectivity;
    private Action? _onAfterEvent;

    /// <summary>Loads the <c>ravia-bridges.js</c> ES module on browser WASM hosts.</summary>
    public static Task EnsureModuleLoadedAsync(string moduleUrl = "../_content/Ravia.Web/ravia-bridges.js") =>
        JSHost.ImportAsync(ModuleName, moduleUrl);

    /// <summary>
    /// Connects browser <c>popstate</c>, <c>BroadcastChannel.onmessage</c>, and <c>online</c>/<c>offline</c>
    /// JS listeners to the registered browser bridges in <paramref name="services"/>.
    /// </summary>
    public void AttachBridges(RaviaBridgeServices services, Action? onAfterEvent = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        _historyBridge = services.TryGetService<BrowserHistoryBridge>(out BrowserHistoryBridge? hist) ? hist : null;
        _broadcastChannel = services.TryGetService<IBroadcastChannel>(out IBroadcastChannel? bc) ? bc as BrowserBroadcastChannel : null;
        _connectivity = services.TryGetService<IConnectivity>(out IConnectivity? conn) ? conn as BrowserConnectivity : null;
        _onAfterEvent = onAfterEvent;
        SetBridgeCallbacksJs(OnPopState, OnBroadcastMessage, OnOnlineChanged);
        if (_broadcastChannel is not null)
        {
            BroadcastListenJs(_broadcastChannel.ChannelName);
        }
    }

    private void OnPopState(string url, int index)
    {
        _historyBridge?.HandlePopState(url, index);
        _onAfterEvent?.Invoke();
    }

    private void OnBroadcastMessage(string channelName, string message)
    {
        if (_broadcastChannel is not null && string.Equals(_broadcastChannel.ChannelName, channelName, StringComparison.Ordinal))
        {
            _broadcastChannel.ReceiveFromPeer(message);
            _onAfterEvent?.Invoke();
        }
    }

    private void OnOnlineChanged(bool online)
    {
        _connectivity?.NotifyOnlineChanged(online);
        _onAfterEvent?.Invoke();
    }

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public bool PrintDocument(string jobName, string? textContent, bool landscape) =>
        PrintDocumentJs(jobName, textContent ?? string.Empty, landscape);

    /// <inheritdoc />
    public void ClipboardWriteText(string text) => ClipboardWriteJs(text);

    /// <inheritdoc />
    public string? ClipboardReadText() => ClipboardReadJs();

    /// <inheritdoc />
    public string? StorageGetItem(string key) => StorageGetJs(key);

    /// <inheritdoc />
    public void StorageSetItem(string key, string value) => StorageSetJs(key, value);

    /// <inheritdoc />
    public void StorageRemoveItem(string key) => StorageRemoveJs(key);

    /// <inheritdoc />
    public void StorageClearPrefix(string prefix) => StorageClearPrefixJs(prefix);

    /// <inheritdoc />
    public bool IsOnline() => IsOnlineJs();

    /// <inheritdoc />
    public bool OpenUrl(string url) => OpenUrlJs(url);

    /// <inheritdoc />
    public async ValueTask<string> ShareAsync(string? text, string? url) =>
        await ShareJs(text ?? string.Empty, url ?? string.Empty).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<string[]> OpenFilePickerAsync(bool allowMultiple, string? accept)
    {
        string raw = await OpenFilePickerJs(allowMultiple, accept ?? string.Empty).ConfigureAwait(false);
        return string.IsNullOrEmpty(raw) ? Array.Empty<string>() : raw.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <inheritdoc />
    public bool DownloadBlob(string fileName, ReadOnlySpan<byte> content, string mimeType)
    {
        if (_downloadScratch.Length < content.Length)
        {
            _downloadScratch = new byte[Math.Max(content.Length, _downloadScratch.Length * 2)];
        }

        Span<byte> slice = _downloadScratch.AsSpan(0, content.Length);
        content.CopyTo(slice);
        return DownloadBlobJs(fileName, slice, mimeType);
    }

    /// <inheritdoc />
    public async ValueTask<bool> IsWebAuthnAvailableAsync() =>
        await IsWebAuthnAvailableJs().ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<string> AuthenticateWebAuthnAsync(string reason) =>
        await AuthenticateWebAuthnJs(reason).ConfigureAwait(false);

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
    public void SetBeforeUnloadAttached(bool attached) => SetBeforeUnloadAttachedJs(attached);

    /// <inheritdoc />
    public void BroadcastPost(string channelName, string message) => BroadcastPostJs(channelName, message);

    /// <inheritdoc />
    public void BroadcastClose(string channelName) => BroadcastCloseJs(channelName);

    [JSImport("printDocument", ModuleName)]
    private static partial bool PrintDocumentJs(string jobName, string textContent, bool landscape);

    [JSImport("clipboardWrite", ModuleName)]
    private static partial void ClipboardWriteJs(string text);

    [JSImport("clipboardRead", ModuleName)]
    private static partial string? ClipboardReadJs();

    [JSImport("storageGet", ModuleName)]
    private static partial string? StorageGetJs(string key);

    [JSImport("storageSet", ModuleName)]
    private static partial void StorageSetJs(string key, string value);

    [JSImport("storageRemove", ModuleName)]
    private static partial void StorageRemoveJs(string key);

    [JSImport("storageClearPrefix", ModuleName)]
    private static partial void StorageClearPrefixJs(string prefix);

    [JSImport("isOnline", ModuleName)]
    private static partial bool IsOnlineJs();

    [JSImport("openUrl", ModuleName)]
    private static partial bool OpenUrlJs(string url);

    [JSImport("shareAsync", ModuleName)]
    private static partial Task<string> ShareJs(string text, string url);

    [JSImport("openFilePickerAsync", ModuleName)]
    private static partial Task<string> OpenFilePickerJs(bool allowMultiple, string accept);

    [JSImport("downloadBlob", ModuleName)]
    private static partial bool DownloadBlobJs(string fileName, [JSMarshalAs<JSType.MemoryView>] Span<byte> bytes, string mimeType);

    [JSImport("isWebAuthnAvailableAsync", ModuleName)]
    private static partial Task<bool> IsWebAuthnAvailableJs();

    [JSImport("authenticateWebAuthnAsync", ModuleName)]
    private static partial Task<string> AuthenticateWebAuthnJs(string reason);

    [JSImport("pushSubscribeAsync", ModuleName)]
    private static partial Task<string> PushSubscribeJs(string vapidPublicKey);

    [JSImport("pushUnsubscribeAsync", ModuleName)]
    private static partial Task<bool> PushUnsubscribeJs();

    [JSImport("historyPushState", ModuleName)]
    private static partial void HistoryPushStateJs(string url, string title, int index);

    [JSImport("historyReplaceState", ModuleName)]
    private static partial void HistoryReplaceStateJs(string url, string title, int index);

    [JSImport("historyGo", ModuleName)]
    private static partial void HistoryGoJs(int delta);

    [JSImport("historyGetCurrentUrl", ModuleName)]
    private static partial string HistoryGetCurrentUrlJs();

    [JSImport("setBeforeUnloadAttached", ModuleName)]
    private static partial void SetBeforeUnloadAttachedJs(bool attached);

    [JSImport("broadcastPost", ModuleName)]
    private static partial void BroadcastPostJs(string channelName, string message);

    [JSImport("setBridgeCallbacks", ModuleName)]
    private static partial void SetBridgeCallbacksJs(
        [JSMarshalAs<JSType.Function<JSType.String, JSType.Number>>] Action<string, int> onPopState,
        [JSMarshalAs<JSType.Function<JSType.String, JSType.String>>] Action<string, string> onBroadcast,
        [JSMarshalAs<JSType.Function<JSType.Boolean>>] Action<bool> onOnline);

    [JSImport("broadcastListen", ModuleName)]
    private static partial void BroadcastListenJs(string channelName);

    [JSImport("broadcastClose", ModuleName)]
    private static partial void BroadcastCloseJs(string channelName);
}

/// <summary>
/// Deterministic in-memory <see cref="IBrowserInteropBridge"/> for headless tests and <c>--self-check</c>,
/// tracking <c>beforeunload</c> listener attach/detach counts (<c>bfcache</c> verification), history stack,
/// <c>BroadcastChannel</c> messages, <c>localStorage</c>, clipboard, print, download, and WebAuthn.
/// </summary>
public sealed class InMemoryBrowserInteropBridge : IBrowserInteropBridge
{
    private readonly Dictionary<string, string> _storage = new(StringComparer.Ordinal);
    private readonly List<string> _history = new() { "/" };
    private readonly List<(string Channel, string Message)> _broadcastMessages = new();
    private readonly List<(string FileName, int ByteCount, string MimeType)> _downloads = new();
    private readonly List<string> _printedJobs = new();
    private readonly List<string> _openedUrls = new();

    private string? _clipboard;
    private int _historyIndex;
    private bool _beforeUnloadAttached;
    private int _beforeUnloadAttachCount;
    private int _beforeUnloadDetachCount;
    private int _historyGoCount;
    private bool _online = true;
    private bool _webAuthnAvailable = true;
    private string _webAuthnAuthOutcome = "succeeded";
    private string _shareOutcome = "presented";
    private string[] _pickerResult = Array.Empty<string>();
    private string? _lastVapidKey;
    private bool _pushSubscribed;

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

    /// <summary>Last VAPID public key passed to <see cref="PushSubscribeAsync"/>.</summary>
    public string? LastVapidKey => _lastVapidKey;

    /// <summary>True when a browser push subscription is active.</summary>
    public bool IsPushSubscribed => _pushSubscribed;

    /// <summary>Simulated network online status.</summary>
    public bool Online
    {
        get => _online;
        set => _online = value;
    }

    /// <summary>Controls simulated WebAuthn availability.</summary>
    public bool WebAuthnAvailable
    {
        get => _webAuthnAvailable;
        set => _webAuthnAvailable = value;
    }

    /// <summary>Controls simulated WebAuthn outcome (<c>"succeeded"</c>, <c>"cancelled"</c>, <c>"failed"</c>).</summary>
    public string WebAuthnOutcome
    {
        get => _webAuthnAuthOutcome;
        set => _webAuthnAuthOutcome = value;
    }

    /// <summary>Controls simulated file picker return paths.</summary>
    public string[] PickerResult
    {
        get => _pickerResult;
        set => _pickerResult = value;
    }

    /// <inheritdoc />
    public bool IsSupported => true;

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
    public string? StorageGetItem(string key) =>
        _storage.TryGetValue(key, out string? val) ? val : null;

    /// <inheritdoc />
    public void StorageSetItem(string key, string value) => _storage[key] = value;

    /// <inheritdoc />
    public void StorageRemoveItem(string key) => _storage.Remove(key);

    /// <inheritdoc />
    public void StorageClearPrefix(string prefix)
    {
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
            _storage.Remove(toRemove[i]);
        }
    }

    /// <inheritdoc />
    public bool IsOnline() => _online;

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
    public ValueTask<string[]> OpenFilePickerAsync(bool allowMultiple, string? accept)
    {
        _ = allowMultiple;
        _ = accept;
        return ValueTask.FromResult(_pickerResult);
    }

    /// <inheritdoc />
    public bool DownloadBlob(string fileName, ReadOnlySpan<byte> content, string mimeType)
    {
        _downloads.Add((fileName, content.Length, mimeType));
        return true;
    }

    /// <inheritdoc />
    public ValueTask<bool> IsWebAuthnAvailableAsync() => ValueTask.FromResult(_webAuthnAvailable);

    /// <inheritdoc />
    public ValueTask<string> AuthenticateWebAuthnAsync(string reason)
    {
        _ = reason;
        return ValueTask.FromResult(_webAuthnAvailable ? _webAuthnAuthOutcome : "unavailable");
    }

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
    public void BroadcastPost(string channelName, string message) =>
        _broadcastMessages.Add((channelName, message));

    /// <inheritdoc />
    public void BroadcastClose(string channelName)
    {
        _ = channelName;
    }
}
