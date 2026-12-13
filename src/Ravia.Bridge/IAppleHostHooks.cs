using System.Diagnostics.CodeAnalysis;

namespace Ravia.Bridge;

/// <summary>Apple host platform variant exposed by <see cref="IAppleHostHooks"/>.</summary>
public enum AppleHostPlatform : byte
{
    /// <summary>macOS AppKit host (<c>NSApplication</c>/<c>NSWindow</c>).</summary>
    MacOS = 0,

    /// <summary>iOS UIKit host (<c>UIApplication</c>/<c>UIWindow</c>).</summary>
    iOS = 1,
}

/// <summary>
/// Platform-neutral projection of an Apple <c>NSUserActivity</c> delivered via
/// <c>continueUserActivity</c> (Universal Links and Handoff).
/// </summary>
/// <param name="ActivityType">Apple activity type string (e.g., <c>"NSUserActivityTypeBrowsingWeb"</c>).</param>
/// <param name="WebpageUrl">Optional Universal Link / webpage URL.</param>
/// <param name="Title">Optional user activity title.</param>
public readonly record struct AppleUserActivity(
    string ActivityType,
    Uri? WebpageUrl = null,
    string? Title = null)
{
    /// <summary>Standard Apple activity type constant for Universal Links (<c>NSUserActivityTypeBrowsingWeb</c>).</summary>
    public const string BrowsingWebActivityType = "NSUserActivityTypeBrowsingWeb";

    /// <summary>True when this activity represents a Universal Link with a valid absolute <see cref="WebpageUrl"/>.</summary>
    public bool IsBrowsingWeb =>
        string.Equals(ActivityType, BrowsingWebActivityType, StringComparison.Ordinal) &&
        WebpageUrl is { IsAbsoluteUri: true };
}

/// <summary>
/// Callback receiver for Apple Push Notification service (APNs) registration and payload delivery
/// registered via <see cref="IAppleHostHooks.RegisterRemoteNotificationHandler"/>.
/// </summary>
public interface IAppleRemoteNotificationHandler
{
    /// <summary>Invoked when APNs assigns a binary device token.</summary>
    void DidRegisterForRemoteNotifications(ReadOnlySpan<byte> deviceToken) { }

    /// <summary>Invoked when APNs registration fails.</summary>
    void DidFailToRegisterForRemoteNotifications(string errorMessage) { }

    /// <summary>Invoked when a remote notification payload (serialized JSON) arrives.</summary>
    void DidReceiveRemoteNotification(string payloadJson) { }
}

/// <summary>
/// Result of creating an Apple security-scoped bookmark via
/// <see cref="IAppleHostHooks.TryCreateSecurityScopedBookmark"/>.
/// </summary>
/// <param name="Succeeded">True when bookmark creation succeeded.</param>
/// <param name="BookmarkData">Opaque Apple bookmark bytes (empty on failure).</param>
/// <param name="ErrorMessage">Optional diagnostic error message on failure.</param>
public readonly record struct AppleBookmarkResult(
    bool Succeeded,
    byte[] BookmarkData,
    string? ErrorMessage = null)
{
    /// <summary>Creates a failed bookmark creation result.</summary>
    public static AppleBookmarkResult Failure(string? errorMessage = null) =>
        new(false, Array.Empty<byte>(), errorMessage);
}

/// <summary>
/// Result of resolving an Apple security-scoped bookmark via
/// <see cref="IAppleHostHooks.TryResolveSecurityScopedBookmark"/>.
/// </summary>
/// <param name="Succeeded">True when the bookmark resolved to a valid URL path.</param>
/// <param name="Path">Resolved filesystem path, or <c>null</c> on failure.</param>
/// <param name="IsStale">True when macOS/iOS flagged the bookmark as stale and recommends recreating it.</param>
/// <param name="ErrorMessage">Optional diagnostic error message on failure.</param>
public readonly record struct AppleResolvedBookmarkResult(
    bool Succeeded,
    string? Path = null,
    bool IsStale = false,
    string? ErrorMessage = null)
{
    /// <summary>Creates a failed bookmark resolution result.</summary>
    public static AppleResolvedBookmarkResult Failure(string? errorMessage = null) =>
        new(false, null, false, errorMessage);
}

/// <summary>
/// Typed Apple OS host extension hooks (shared across macOS <c>net11.0</c> and iOS <c>net11.0-ios</c>
/// with zero AppKit/UIKit compile-time dependencies in <c>Ravia.Bridge</c>) exposed via
/// <see cref="IBridgeHostContext.TryGetHostExtension{TExtension}"/> so apps and native plugins never fork
/// <c>Ravia.Host</c> or <c>Ravia.Host.iOS</c>.
/// </summary>
public interface IAppleHostHooks
{
    /// <summary>Active Apple host platform (<see cref="AppleHostPlatform.MacOS"/> or <see cref="AppleHostPlatform.iOS"/>).</summary>
    AppleHostPlatform Platform { get; }

    /// <summary>Native presenting window pointer (<c>NSWindow*</c> on macOS, <c>UIWindow*</c> on iOS, or <c>0</c> headless).</summary>
    nint PresentationWindowHandle { get; }

    /// <summary>Native presenting view controller pointer (<c>UIViewController*</c> on iOS, <c>NSViewController*</c> or <c>0</c> on macOS).</summary>
    nint PresentationViewControllerHandle { get; }

    /// <summary>Cold-launch open URL captured before UI mount, or <c>null</c>.</summary>
    Uri? InitialOpenUrl { get; }

    /// <summary>
    /// Registers a main-thread handler for <c>application:openURLs:</c> / <c>scene:openURLContexts:</c>.
    /// Return <c>true</c> to short-circuit subsequent handlers. Dispose the returned token to unregister.
    /// </summary>
    IDisposable RegisterOpenUrlHandler(Func<Uri, bool> handler);

    /// <summary>
    /// Registers a main-thread handler for <c>continueUserActivity:restorationHandler:</c> (Universal Links / Handoff).
    /// Return <c>true</c> to short-circuit subsequent handlers. Dispose the returned token to unregister.
    /// </summary>
    IDisposable RegisterContinueUserActivityHandler(Func<AppleUserActivity, bool> handler);

    /// <summary>Registers an APNs remote-notification callback receiver. Dispose the returned token to unregister.</summary>
    IDisposable RegisterRemoteNotificationHandler(IAppleRemoteNotificationHandler handler);

    /// <summary>
    /// Registers a handler for iOS <c>handleEventsForBackgroundURLSession:completionHandler:</c>.
    /// The handler receives <c>(sessionIdentifier, completionHandler)</c> and returns <c>true</c> if it took ownership of calling <c>completionHandler</c>.
    /// </summary>
    IDisposable RegisterBackgroundUrlSessionHandler(Func<string, Action, bool> handler);

    /// <summary>
    /// Creates an Apple security-scoped bookmark for <paramref name="path"/>
    /// (uses <c>NSURLBookmarkCreationWithSecurityScope</c> on macOS and standard bookmark options on iOS).
    /// </summary>
    AppleBookmarkResult TryCreateSecurityScopedBookmark(string path, bool readOnly = true);

    /// <summary>
    /// Resolves an Apple security-scoped bookmark produced by <see cref="TryCreateSecurityScopedBookmark"/>
    /// (uses <c>NSURLBookmarkResolutionWithSecurityScope</c> on macOS and <c>WithoutUI</c> on iOS).
    /// </summary>
    AppleResolvedBookmarkResult TryResolveSecurityScopedBookmark(ReadOnlySpan<byte> bookmarkData, bool readOnly = true);

    /// <summary>
    /// Begins accessing a security-scoped resource URL (<c>startAccessingSecurityScopedResource</c>)
    /// and returns a deterministic <see cref="IDisposable"/> scope that calls
    /// <c>stopAccessingSecurityScopedResource</c> on <see cref="IDisposable.Dispose"/>.
    /// </summary>
    bool TryStartAccessingSecurityScopedResource(
        string path,
        [MaybeNullWhen(false)] out IDisposable accessScope);

    /// <summary>Sets or clears <c>NSURLIsExcludedFromBackupKey</c> on <paramref name="path"/>.</summary>
    bool TrySetExcludeFromBackup(string path, bool exclude);

    /// <summary>Returns and clears a cold-launch remote notification JSON payload captured before UI mount, or <c>null</c>.</summary>
    string? TakeInitialRemoteNotificationPayload() => null;

    /// <summary>Returns a defensive copy of the most recently received APNs device token bytes, or <c>null</c>.</summary>
    byte[]? LastRemoteNotificationToken => null;
}

/// <summary>
/// Thread-safe, platform-agnostic coordinator backing <see cref="IAppleHostHooks"/> and
/// <see cref="IDeepLinkHostSource"/> on macOS, iOS, and headless tests.
/// </summary>
public sealed class AppleHostHooksCoordinator : IDeepLinkHostSource, IDisposable
{
    private readonly Lock _lock = new();
    private readonly List<Func<Uri, bool>> _openUrlHandlers = new();
    private readonly List<Func<AppleUserActivity, bool>> _userActivityHandlers = new();
    private readonly List<IAppleRemoteNotificationHandler> _remoteNotificationHandlers = new();
    private readonly List<Func<string, Action, bool>> _backgroundSessionHandlers = new();
    private readonly List<Action<DeepLinkEvent>> _deepLinkObservers = new();
    private Uri? _initialOpenUrl;
    private string? _initialRemoteNotificationPayload;
    private byte[]? _lastRemoteNotificationToken;
    private bool _disposed;

    /// <inheritdoc />
    public Uri? InitialUri
    {
        get
        {
            lock (_lock)
            {
                return _initialOpenUrl;
            }
        }
    }

    /// <summary>Returns a defensive copy of the most recently received APNs device token bytes, or <c>null</c>.</summary>
    public byte[]? LastRemoteNotificationToken
    {
        get
        {
            lock (_lock)
            {
                return _lastRemoteNotificationToken is { Length: > 0 } token
                    ? (byte[])token.Clone()
                    : null;
            }
        }
    }

    /// <summary>Captures a cold-launch remote notification JSON payload prior to UI mount without overwriting an earlier payload.</summary>
    public void CaptureInitialRemoteNotification(string payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return;
        }

        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _initialRemoteNotificationPayload ??= payloadJson;
        }
    }

    /// <summary>Returns and clears any buffered cold-launch remote notification JSON payload.</summary>
    public string? TakeInitialRemoteNotificationPayload()
    {
        lock (_lock)
        {
            string? payload = _initialRemoteNotificationPayload;
            _initialRemoteNotificationPayload = null;
            return payload;
        }
    }

    /// <summary>Captures a cold-launch URL prior to UI mount without overwriting an earlier cold-launch URL.</summary>
    public void CaptureInitialOpenUrl(Uri uri, string? sourceApplication = null)
    {
        ArgumentNullException.ThrowIfNull(uri);
        Action<DeepLinkEvent>[] observers;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _initialOpenUrl ??= uri;
            observers = _deepLinkObservers.Count > 0 ? _deepLinkObservers.ToArray() : Array.Empty<Action<DeepLinkEvent>>();
        }

        if (observers.Length > 0)
        {
            var evt = new DeepLinkEvent(uri, sourceApplication, IsInitialLaunch: true);
            for (int i = 0; i < observers.Length; i++)
            {
                observers[i](evt);
            }
        }
    }

    /// <summary>Registers a main-thread open-URL handler.</summary>
    public IDisposable RegisterOpenUrlHandler(Func<Uri, bool> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return AddHandler(_openUrlHandlers, handler);
    }

    /// <summary>Registers a main-thread <c>NSUserActivity</c> handler.</summary>
    public IDisposable RegisterContinueUserActivityHandler(Func<AppleUserActivity, bool> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return AddHandler(_userActivityHandlers, handler);
    }

    /// <summary>Registers an APNs remote-notification handler.</summary>
    public IDisposable RegisterRemoteNotificationHandler(IAppleRemoteNotificationHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return AddHandler(_remoteNotificationHandlers, handler);
    }

    /// <summary>Registers a background URL session handler.</summary>
    public IDisposable RegisterBackgroundUrlSessionHandler(Func<string, Action, bool> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return AddHandler(_backgroundSessionHandlers, handler);
    }

    /// <inheritdoc />
    public IDisposable RegisterUriObserver(Action<DeepLinkEvent> onUri)
    {
        ArgumentNullException.ThrowIfNull(onUri);
        return AddHandler(_deepLinkObservers, onUri);
    }

    /// <summary>
    /// Dispatches a runtime open-URL callback synchronously on the calling (main) thread,
    /// short-circuiting when any registered handler returns <c>true</c>, and notifying deep-link observers.
    /// </summary>
    public bool DispatchOpenUrl(Uri uri, string? sourceApplication = null, bool isInitialLaunch = false)
    {
        ArgumentNullException.ThrowIfNull(uri);
        Func<Uri, bool>[] handlers;
        Action<DeepLinkEvent>[] observers;
        lock (_lock)
        {
            if (_disposed)
            {
                return false;
            }

            if (isInitialLaunch && _initialOpenUrl is null)
            {
                _initialOpenUrl = uri;
            }

            handlers = _openUrlHandlers.Count > 0 ? _openUrlHandlers.ToArray() : Array.Empty<Func<Uri, bool>>();
            observers = _deepLinkObservers.Count > 0 ? _deepLinkObservers.ToArray() : Array.Empty<Action<DeepLinkEvent>>();
        }

        bool handled = false;
        for (int i = 0; i < handlers.Length; i++)
        {
            if (handlers[i](uri))
            {
                handled = true;
                break;
            }
        }

        if (observers.Length > 0)
        {
            var evt = new DeepLinkEvent(uri, sourceApplication, isInitialLaunch);
            for (int i = 0; i < observers.Length; i++)
            {
                observers[i](evt);
            }
        }

        return handled;
    }

    /// <summary>
    /// Dispatches an Apple <c>continueUserActivity</c> callback synchronously on the calling (main) thread,
    /// short-circuiting when any handler returns <c>true</c>, and forwarding Universal Links to deep-link observers.
    /// </summary>
    public bool DispatchContinueUserActivity(AppleUserActivity activity, bool isInitialLaunch = false)
    {
        Func<AppleUserActivity, bool>[] handlers;
        Action<DeepLinkEvent>[] observers;
        lock (_lock)
        {
            if (_disposed)
            {
                return false;
            }

            if (isInitialLaunch && activity.IsBrowsingWeb && activity.WebpageUrl is not null && _initialOpenUrl is null)
            {
                _initialOpenUrl = activity.WebpageUrl;
            }

            handlers = _userActivityHandlers.Count > 0 ? _userActivityHandlers.ToArray() : Array.Empty<Func<AppleUserActivity, bool>>();
            observers = activity.IsBrowsingWeb && activity.WebpageUrl is not null && _deepLinkObservers.Count > 0
                ? _deepLinkObservers.ToArray()
                : Array.Empty<Action<DeepLinkEvent>>();
        }

        bool handled = false;
        for (int i = 0; i < handlers.Length; i++)
        {
            if (handlers[i](activity))
            {
                handled = true;
                break;
            }
        }

        if (observers.Length > 0 && activity.WebpageUrl is not null)
        {
            var evt = new DeepLinkEvent(activity.WebpageUrl, activity.ActivityType, isInitialLaunch);
            for (int i = 0; i < observers.Length; i++)
            {
                observers[i](evt);
            }
        }

        return handled;
    }

    /// <summary>Notifies registered APNs handlers of a device token.</summary>
    public void DispatchRemoteNotificationRegistration(ReadOnlySpan<byte> deviceToken)
    {
        if (!deviceToken.IsEmpty)
        {
            byte[] copy = deviceToken.ToArray();
            lock (_lock)
            {
                if (!_disposed)
                {
                    _lastRemoteNotificationToken = copy;
                }
            }
        }

        IAppleRemoteNotificationHandler[] handlers = SnapshotHandlers(_remoteNotificationHandlers);
        for (int i = 0; i < handlers.Length; i++)
        {
            handlers[i].DidRegisterForRemoteNotifications(deviceToken);
        }
    }

    /// <summary>Notifies registered APNs handlers of a registration error.</summary>
    public void DispatchRemoteNotificationRegistrationFailed(string errorMessage)
    {
        IAppleRemoteNotificationHandler[] handlers = SnapshotHandlers(_remoteNotificationHandlers);
        for (int i = 0; i < handlers.Length; i++)
        {
            handlers[i].DidFailToRegisterForRemoteNotifications(errorMessage ?? string.Empty);
        }
    }

    /// <summary>Notifies registered APNs handlers of an incoming notification JSON payload.</summary>
    public void DispatchRemoteNotificationReceived(string payloadJson)
    {
        IAppleRemoteNotificationHandler[] handlers = SnapshotHandlers(_remoteNotificationHandlers);
        for (int i = 0; i < handlers.Length; i++)
        {
            handlers[i].DidReceiveRemoteNotification(payloadJson ?? "{}");
        }
    }

    /// <summary>
    /// Dispatches a background URL session completion callback; returns <c>true</c> if a registered handler
    /// accepted ownership of invoking <paramref name="completionHandler"/>.
    /// </summary>
    public bool DispatchBackgroundUrlSession(string sessionIdentifier, Action completionHandler)
    {
        ArgumentNullException.ThrowIfNull(sessionIdentifier);
        ArgumentNullException.ThrowIfNull(completionHandler);
        Func<string, Action, bool>[] handlers = SnapshotHandlers(_backgroundSessionHandlers);
        for (int i = 0; i < handlers.Length; i++)
        {
            if (handlers[i](sessionIdentifier, completionHandler))
            {
                return true;
            }
        }

        return false;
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
            _initialRemoteNotificationPayload = null;
            _lastRemoteNotificationToken = null;
            _openUrlHandlers.Clear();
            _userActivityHandlers.Clear();
            _remoteNotificationHandlers.Clear();
            _backgroundSessionHandlers.Clear();
            _deepLinkObservers.Clear();
        }
    }

    private IDisposable AddHandler<THandler>(List<THandler> list, THandler handler)
        where THandler : class
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return NoOpDisposable.Instance;
            }

            list.Add(handler);
        }

        return new ListRegistration<THandler>(_lock, list, handler);
    }

    private THandler[] SnapshotHandlers<THandler>(List<THandler> list)
        where THandler : class
    {
        lock (_lock)
        {
            if (_disposed || list.Count == 0)
            {
                return Array.Empty<THandler>();
            }

            return list.ToArray();
        }
    }

    private sealed class ListRegistration<THandler>(Lock syncRoot, List<THandler> list, THandler handler) : IDisposable
        where THandler : class
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                lock (syncRoot)
                {
                    _ = list.Remove(handler);
                }
            }
        }
    }

    private sealed class NoOpDisposable : IDisposable
    {
        internal static readonly NoOpDisposable Instance = new();
        public void Dispose() { }
    }
}
