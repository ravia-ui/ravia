using System.Diagnostics.CodeAnalysis;

namespace Ravia.Bridge;

/// <summary>
/// Deep link or Universal/App Link URI delivered to the running application.
/// </summary>
/// <param name="Uri">Normalized absolute URI received from the OS.</param>
/// <param name="SourceApplication">Optional OS source bundle/package identifier when supplied by the platform.</param>
/// <param name="IsInitialLaunch"><c>true</c> when this URI launched the application cold.</param>
public readonly record struct DeepLinkEvent(
    Uri Uri,
    string? SourceApplication = null,
    bool IsInitialLaunch = false);

/// <summary>
/// Platform-neutral host extension source bridging OS launch/runtime URI events
/// (<c>IAppleHostHooks</c> and Android <c>Intent</c> coordinators) into <see cref="HostDeepLinkService"/>
/// without introducing cross-host assembly dependencies.
/// </summary>
public interface IDeepLinkHostSource
{
    /// <summary>Cold-launch URI captured before UI mount, or <c>null</c>.</summary>
    Uri? InitialUri { get; }

    /// <summary>Registers an observer invoked whenever a new deep link event arrives from the OS.</summary>
    IDisposable RegisterUriObserver(Action<DeepLinkEvent> onUri);
}

/// <summary>
/// NativeAOT-safe deep link service supporting custom URL schemes, iOS Universal Links, and Android App Links.
/// </summary>
public interface IDeepLinkService
{
    /// <summary>True when deep-link observation is active on the current host.</summary>
    bool IsSupported { get; }

    /// <summary>Cold-launch URI captured before UI mount (remains populated until consumed via <see cref="TryConsumeInitialUri"/>).</summary>
    Uri? InitialUri { get; }

    /// <summary>Most recently observed URI (cold-launch or runtime), or <c>null</c> if none has been received.</summary>
    Uri? LatestUri { get; }

    /// <summary>
    /// Consumes and clears the pending cold-launch <see cref="InitialUri"/> exactly once, returning <c>true</c>
    /// when a cold-launch URI was available.
    /// </summary>
    bool TryConsumeInitialUri([MaybeNullWhen(false)] out Uri uri);

    /// <summary>
    /// Subscribes <paramref name="handler"/> to subsequent runtime deep link events delivered on the host UI thread.
    /// Dispose the returned handle to unsubscribe.
    /// </summary>
    IDisposable Subscribe(Action<DeepLinkEvent> handler);
}

/// <summary>
/// Shared thread-safe <see cref="IDeepLinkService"/> implementation wired to a host <see cref="IDeepLinkHostSource"/>
/// across macOS, iOS, Android, and headless test hosts.
/// </summary>
public sealed class HostDeepLinkService : IDeepLinkService, IDisposable
{
    private readonly Lock _lock = new();
    private readonly IBridgeHostContext _hostContext;
    private readonly List<Action<DeepLinkEvent>> _subscribers = new();
    private readonly IDisposable? _sourceSubscription;
    private Uri? _initialUri;
    private Uri? _latestUri;
    private bool _initialConsumed;
    private bool _disposed;

    /// <summary>Creates a <see cref="HostDeepLinkService"/> bound to <paramref name="hostContext"/> and <paramref name="source"/>.</summary>
    public HostDeepLinkService(IBridgeHostContext hostContext, IDeepLinkHostSource source)
    {
        ArgumentNullException.ThrowIfNull(hostContext);
        ArgumentNullException.ThrowIfNull(source);
        _hostContext = hostContext;
        _initialUri = source.InitialUri;
        _latestUri = source.InitialUri;
        _sourceSubscription = source.RegisterUriObserver(Publish);
    }

    /// <inheritdoc />
    public bool IsSupported => true;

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

            _subscribers.Add(handler);
        }

        return new Subscription(this, handler);
    }

    /// <summary>
    /// Publishes <paramref name="deepLink"/> to active subscribers, marshaling delivery onto the host UI thread
    /// via <see cref="IBridgeHostContext.TryPostMainThreadAction"/> whenever called off-thread.
    /// </summary>
    public void Publish(DeepLinkEvent deepLink)
    {
        if (deepLink.Uri is null)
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

            if (deepLink.IsInitialLaunch && _initialUri is null && !_initialConsumed)
            {
                _initialUri = deepLink.Uri;
            }

            _latestUri = deepLink.Uri;
            if (_subscribers.Count == 0)
            {
                return;
            }

            snapshot = _subscribers.ToArray();
        }

        if (_hostContext.IsMainThread)
        {
            DispatchSnapshot(snapshot, deepLink);
            return;
        }

        _ = _hostContext.TryPostMainThreadAction(() => DispatchSnapshot(snapshot, deepLink));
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
            _subscribers.Clear();
        }

        _sourceSubscription?.Dispose();
    }

    private void DispatchSnapshot(Action<DeepLinkEvent>[] snapshot, DeepLinkEvent deepLink)
    {
        for (int i = 0; i < snapshot.Length; i++)
        {
            bool stillSubscribed;
            lock (_lock)
            {
                stillSubscribed = !_disposed && _subscribers.Contains(snapshot[i]);
            }

            if (stillSubscribed)
            {
                snapshot[i](deepLink);
            }
        }
    }

    private void Unsubscribe(Action<DeepLinkEvent> handler)
    {
        lock (_lock)
        {
            _ = _subscribers.Remove(handler);
        }
    }

    private sealed class Subscription(HostDeepLinkService owner, Action<DeepLinkEvent> handler) : IDisposable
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
