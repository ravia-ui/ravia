using Ravia.Navigation;

namespace Ravia.Web.Bridges;

/// <summary>Browser <see cref="IWebPushService"/> backed by <c>PushManager</c> VAPID subscriptions.</summary>
public sealed class BrowserWebPushService : IWebPushService
{
    private readonly IBrowserNavigationInterop _interop;

    /// <summary>Creates a <see cref="BrowserWebPushService"/> backed by <paramref name="interop"/>.</summary>
    public BrowserWebPushService(IBrowserNavigationInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public async ValueTask<WebPushSubscriptionResult> SubscribeAsync(string vapidPublicKey, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new WebPushSubscriptionResult(false, ErrorMessage: "Cancelled.");
        }

        if (string.IsNullOrWhiteSpace(vapidPublicKey))
        {
            return new WebPushSubscriptionResult(false, ErrorMessage: "VAPID public key is required.");
        }

        string raw = await _interop.PushSubscribeAsync(vapidPublicKey).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new WebPushSubscriptionResult(false, ErrorMessage: "Browser PushManager subscription declined or unavailable.");
        }

        string[] parts = raw.Split('|');
        string endpoint = parts.Length > 0 ? parts[0] : string.Empty;
        string p256dh = parts.Length > 1 ? parts[1] : string.Empty;
        string auth = parts.Length > 2 ? parts[2] : string.Empty;
        return new WebPushSubscriptionResult(true, endpoint, p256dh, auth);
    }

    /// <inheritdoc />
    public ValueTask<bool> UnsubscribeAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(false);
        }

        return _interop.PushUnsubscribeAsync();
    }
}

/// <summary>
/// Browser <see cref="IBrowserHistory"/> supporting <c>pushState</c>, <c>replaceState</c> URL scrubbing,
/// and loop-safe guarded <c>popstate</c> restoration when a <see cref="BeforeUnloadGuardBridge"/> is dirty.
/// </summary>
public sealed class BrowserHistoryBridge : IBrowserHistory, IDisposable
{
    private readonly Lock _lock = new();
    private readonly IBrowserNavigationInterop _interop;
    private readonly Action<string, int> _onPopStateCallback;
    private Action<string>? _locationHandlers;
    private IDisposable? _popStateRegistration;
    private string _currentUrl;
    private int _currentIndex;
    private bool _suppressNextPopState;
    private Func<bool>? _canLeavePredicate;
    private bool _disposed;

    /// <summary>Creates a <see cref="BrowserHistoryBridge"/> backed by <paramref name="interop"/>.</summary>
    public BrowserHistoryBridge(IBrowserNavigationInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _onPopStateCallback = OnInteropPopState;
        _currentUrl = interop.HistoryGetCurrentUrl();
    }

    /// <inheritdoc />
    public string CurrentUrl => _currentUrl;

    /// <inheritdoc />
    public int CurrentIndex => _currentIndex;

    /// <inheritdoc />
    public event Action<string>? LocationChanged
    {
        add
        {
            if (value is null)
            {
                return;
            }

            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                _locationHandlers += value;
                EnsurePopStateAttachedLocked();
            }
        }
        remove
        {
            if (value is null)
            {
                return;
            }

            IDisposable? toDispose;
            lock (_lock)
            {
                _locationHandlers -= value;
                toDispose = DetachPopStateIfUnusedLocked();
            }

            toDispose?.Dispose();
        }
    }

    /// <summary>Attaches a synchronous leave-guard check invoked on browser <c>popstate</c>.</summary>
    public void SetCanLeavePredicate(Func<bool>? predicate)
    {
        IDisposable? toDispose = null;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _canLeavePredicate = predicate;
            if (predicate is not null)
            {
                EnsurePopStateAttachedLocked();
            }
            else
            {
                toDispose = DetachPopStateIfUnusedLocked();
            }
        }

        toDispose?.Dispose();
    }

    /// <inheritdoc />
    public void PushState(string url, string? title = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        _currentIndex++;
        _currentUrl = url;
        _interop.HistoryPushState(url, title ?? string.Empty, _currentIndex);
    }

    /// <inheritdoc />
    public void ReplaceState(string url, string? title = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        _currentUrl = url;
        _interop.HistoryReplaceState(url, title ?? string.Empty, _currentIndex);
    }

    /// <inheritdoc />
    public void Back() => _interop.HistoryGo(-1);

    /// <summary>
    /// Handles a browser <c>popstate</c> notification from JS.
    /// If the active leave guard blocks deactivation, restores the tracked history index cleanly
    /// without re-entry loops.
    /// </summary>
    /// <returns><c>true</c> if navigation was accepted; <c>false</c> if suppressed and restored.</returns>
    public bool HandlePopState(string targetUrl, int targetIndex)
    {
        if (_suppressNextPopState)
        {
            _suppressNextPopState = false;
            return false;
        }

        if (_canLeavePredicate is not null && !_canLeavePredicate())
        {
            int delta = _currentIndex - targetIndex;
            if (delta != 0)
            {
                _suppressNextPopState = true;
                _interop.HistoryGo(delta);
            }

            return false;
        }

        _currentUrl = targetUrl;
        _currentIndex = targetIndex;
        Action<string>? handlers;
        lock (_lock)
        {
            handlers = _locationHandlers;
        }

        handlers?.Invoke(targetUrl);
        return true;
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
            _locationHandlers = null;
            _canLeavePredicate = null;
            toDispose = _popStateRegistration;
            _popStateRegistration = null;
        }

        toDispose?.Dispose();
    }

    private void OnInteropPopState(string url, int index) => _ = HandlePopState(url, index);

    private void EnsurePopStateAttachedLocked()
    {
        _popStateRegistration ??= _interop.RegisterPopStateObserver(_onPopStateCallback);
    }

    private IDisposable? DetachPopStateIfUnusedLocked()
    {
        if (_locationHandlers is null && _canLeavePredicate is null && _popStateRegistration is not null)
        {
            IDisposable reg = _popStateRegistration;
            _popStateRegistration = null;
            return reg;
        }

        return null;
    }
}

/// <summary>Cross-tab messaging bridge backed by browser <c>BroadcastChannel</c>.</summary>
public sealed class BrowserBroadcastChannel : IBroadcastChannel
{
    private readonly Lock _lock = new();
    private readonly IBrowserNavigationInterop _interop;
    private readonly Action<string> _onMessageCallback;
    private Action<string>? _handlers;
    private IDisposable? _observerRegistration;
    private bool _disposed;

    /// <summary>Creates a <see cref="BrowserBroadcastChannel"/> for <paramref name="channelName"/>.</summary>
    public BrowserBroadcastChannel(IBrowserNavigationInterop interop, string channelName = "ravia-sync")
    {
        ArgumentNullException.ThrowIfNull(interop);
        ArgumentException.ThrowIfNullOrWhiteSpace(channelName);
        _interop = interop;
        ChannelName = channelName;
        _onMessageCallback = ReceiveFromPeer;
    }

    /// <inheritdoc />
    public string ChannelName { get; }

    /// <inheritdoc />
    public event Action<string>? MessageReceived
    {
        add
        {
            if (value is null)
            {
                return;
            }

            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                bool wasEmpty = _handlers is null;
                _handlers += value;
                if (wasEmpty && _handlers is not null && _observerRegistration is null)
                {
                    _observerRegistration = _interop.RegisterBroadcastObserver(ChannelName, _onMessageCallback);
                }
            }
        }
        remove
        {
            if (value is null)
            {
                return;
            }

            IDisposable? toDispose = null;
            lock (_lock)
            {
                _handlers -= value;
                if (_handlers is null && _observerRegistration is not null)
                {
                    toDispose = _observerRegistration;
                    _observerRegistration = null;
                }
            }

            toDispose?.Dispose();
        }
    }

    /// <inheritdoc />
    public void PostMessage(string message)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(message);
        _interop.BroadcastPost(ChannelName, message);
    }

    /// <summary>Delivers an incoming message posted by a sibling browser tab.</summary>
    public void ReceiveFromPeer(string message)
    {
        Action<string>? snapshot;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            snapshot = _handlers;
        }

        snapshot?.Invoke(message);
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
            _handlers = null;
            toDispose = _observerRegistration;
            _observerRegistration = null;
        }

        toDispose?.Dispose();
        _interop.BroadcastClose(ChannelName);
    }
}

/// <summary>Browser <see cref="IBrowserFileDownload"/> delegating to <c>Blob</c> + <c>URL.createObjectURL</c>.</summary>
public sealed class BrowserFileDownloadBridge : IBrowserFileDownload
{
    private readonly IBrowserCoreInterop _interop;

    /// <summary>Creates a <see cref="BrowserFileDownloadBridge"/> backed by <paramref name="interop"/>.</summary>
    public BrowserFileDownloadBridge(IBrowserCoreInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
    }

    /// <inheritdoc />
    public ValueTask<bool> DownloadAsync(
        string fileName,
        ReadOnlyMemory<byte> content,
        string mimeType = "application/octet-stream",
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || string.IsNullOrWhiteSpace(fileName))
        {
            return ValueTask.FromResult(false);
        }

        bool ok = _interop.DownloadBlob(fileName, content.Span, mimeType);
        return ValueTask.FromResult(ok);
    }
}

/// <summary>
/// <c>bfcache</c>-safe <c>beforeunload</c> guard synchronizing both <see cref="NavigationController.CanDeactivateNow"/>,
/// standalone root <see cref="ICanDeactivate"/> components, and explicit guards into JS.
/// Attaches <c>window.addEventListener('beforeunload', ...)</c> strictly while dirty and removes it
/// immediately when clean so browser back/forward cache (<c>bfcache</c>) remains enabled.
/// </summary>
public sealed class BeforeUnloadGuardBridge : IDisposable
{
    private readonly IBrowserNavigationInterop _interop;
    private readonly List<ICanDeactivate> _explicitGuards = new(4);
    private bool _isDirtyAttached;
    private bool _disposed;

    /// <summary>Creates a <see cref="BeforeUnloadGuardBridge"/> backed by <paramref name="interop"/>.</summary>
    public BeforeUnloadGuardBridge(IBrowserNavigationInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
    }

    /// <summary>True while the browser <c>beforeunload</c> listener is currently attached.</summary>
    public bool IsGuardAttached => _isDirtyAttached;

    /// <summary>Registers an explicit <see cref="ICanDeactivate"/> guard outside a <see cref="NavigationController"/>.</summary>
    public void RegisterGuard(ICanDeactivate guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        if (!_explicitGuards.Contains(guard))
        {
            _explicitGuards.Add(guard);
        }
    }

    /// <summary>Unregisters a previously registered explicit <see cref="ICanDeactivate"/> guard.</summary>
    public void UnregisterGuard(ICanDeactivate guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        _ = _explicitGuards.Remove(guard);
    }

    /// <summary>
    /// Evaluates active guards and pushes only dirty-state transitions to JS (0 B GC in steady state).
    /// </summary>
    public bool Sync(NavigationController? navigationController = null, RaviaComponent? rootComponent = null)
    {
        if (_disposed)
        {
            return false;
        }

        bool dirty = false;
        if (navigationController is not null && !navigationController.CanDeactivateNow)
        {
            dirty = true;
        }
        else if (rootComponent is ICanDeactivate rootGuard && !rootGuard.CanDeactivateNow)
        {
            dirty = true;
        }
        else
        {
            for (int i = 0; i < _explicitGuards.Count; i++)
            {
                if (!_explicitGuards[i].CanDeactivateNow)
                {
                    dirty = true;
                    break;
                }
            }
        }

        if (dirty != _isDirtyAttached)
        {
            _isDirtyAttached = dirty;
            _interop.SetBeforeUnloadAttached(dirty);
        }

        return _isDirtyAttached;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            if (_isDirtyAttached)
            {
                _isDirtyAttached = false;
                _interop.SetBeforeUnloadAttached(false);
            }

            _explicitGuards.Clear();
        }
    }
}
