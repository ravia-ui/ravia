using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Navigation;

/// <summary>
/// Thread-safe, NativeAOT-compatible coordinator bridging <see cref="IDeepLinkService"/> cold-launch
/// and runtime Universal/App Link events into a <see cref="ShellNavigationController"/> or
/// <see cref="NavigationController"/> via <see cref="DeepLinkRouteResolver"/>.
/// </summary>
/// <remarks>
/// Concurrent URIs arriving while an asynchronous <see cref="ICanDeactivate"/> leave guard is pending are
/// serialized through a single active runner using a latest-wins buffer. If the user cancels navigation
/// (returning <c>false</c> from the leave guard), any buffered burst URI is dropped so the user is not
/// immediately re-prompted.
/// </remarks>
public sealed class UniversalLinkCoordinator : IDisposable
{
    private readonly Lock _sync = new();
    private readonly ShellNavigationController? _shell;
    private readonly NavigationController? _navigator;
    private readonly UniversalLinkOptions? _options;
    private readonly CancellationTokenSource _disposeCts = new();
    private IDeepLinkService? _boundService;
    private IDisposable? _subscription;
    private bool _isDispatching;
    private Uri? _pendingLatestUri;
    private volatile bool _disposed;

    /// <summary>Creates a coordinator routing external URIs into <paramref name="shell"/>.</summary>
    public UniversalLinkCoordinator(
        ShellNavigationController shell,
        UniversalLinkOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(shell);
        _shell = shell;
        _options = options;
    }

    /// <summary>Creates a coordinator routing external URIs into a single-stack <paramref name="navigator"/>.</summary>
    public UniversalLinkCoordinator(
        NavigationController navigator,
        UniversalLinkOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(navigator);
        _navigator = navigator;
        _options = options;
    }

    /// <summary>True once <see cref="EnsureBound"/> has attached this coordinator to an <see cref="IDeepLinkService"/>.</summary>
    public bool IsBound
    {
        get
        {
            lock (_sync)
            {
                return _boundService is not null;
            }
        }
    }

    /// <summary>Optional configured <see cref="UniversalLinkOptions"/> policy.</summary>
    public UniversalLinkOptions? Options => _options;

    /// <summary>The <see cref="IDeepLinkService"/> currently bound via <see cref="EnsureBound"/>, or <c>null</c>.</summary>
    internal IDeepLinkService? BoundService
    {
        get
        {
            lock (_sync)
            {
                return _boundService;
            }
        }
    }

    /// <summary>
    /// Idempotently binds this coordinator to <paramref name="deepLinks"/>, subscribing to live runtime
    /// events and consuming any pending cold-launch <see cref="IDeepLinkService.InitialUri"/> exactly once.
    /// Returns <c>true</c> on the first successful bind, or <c>false</c> if already bound or disposed.
    /// </summary>
    public bool EnsureBound(IDeepLinkService deepLinks)
    {
        ArgumentNullException.ThrowIfNull(deepLinks);
        lock (_sync)
        {
            if (_disposed || _boundService is not null)
            {
                return false;
            }

            _boundService = deepLinks;
        }

        IDisposable subscription = deepLinks.Subscribe(OnDeepLinkEvent);
        bool shouldDisposeSub = false;
        lock (_sync)
        {
            if (_disposed)
            {
                shouldDisposeSub = true;
            }
            else
            {
                _subscription = subscription;
            }
        }

        if (shouldDisposeSub)
        {
            subscription.Dispose();
            return false;
        }

        if (deepLinks.TryConsumeInitialUri(out Uri? initialUri))
        {
            EnqueueUri(initialUri);
        }

        return true;
    }

    /// <summary>
    /// Validates <paramref name="uri"/> via <see cref="DeepLinkRouteResolver"/> and navigates the target
    /// controller, invoking <see cref="UniversalLinkOptions.OnNavigated"/> or
    /// <see cref="UniversalLinkOptions.OnRejected"/> as appropriate.
    /// </summary>
    public ValueTask<bool> HandleUriAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return ValueTask.FromResult(false);
        }

        if (!DeepLinkRouteResolver.TryResolveRoutePath(uri, _options, out string? routePath, out DeepLinkRejectionReason reason))
        {
            if (uri is not null)
            {
                _options?.OnRejected?.Invoke(uri, reason);
            }

            return ValueTask.FromResult(false);
        }

        RouteRegistry registry = _shell is not null ? _shell.Registry : _navigator!.Registry;
        if (!registry.CanMatch(routePath))
        {
            _options?.OnRejected?.Invoke(uri, DeepLinkRejectionReason.UnmatchedRoute);
            return ValueTask.FromResult(false);
        }

        NavTransitionKind transition = _options?.Transition ?? NavTransitionKind.Auto;
        CancellationTokenSource? linkedCts = null;
        CancellationToken effectiveToken;
        lock (_sync)
        {
            if (_disposed)
            {
                return ValueTask.FromResult(false);
            }

            if (cancellationToken.CanBeCanceled)
            {
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCts.Token);
                effectiveToken = linkedCts.Token;
            }
            else
            {
                effectiveToken = _disposeCts.Token;
            }
        }

        if (effectiveToken.IsCancellationRequested)
        {
            linkedCts?.Dispose();
            return ValueTask.FromResult(false);
        }

        ValueTask<bool> navTask;
        try
        {
            navTask = _shell is not null
                ? _shell.NavigateDeepLinkAsync(routePath, transition, effectiveToken)
                : _navigator!.NavigateDeepLinkAsync(routePath, transition, effectiveToken);
        }
        catch
        {
            linkedCts?.Dispose();
            throw;
        }

        if (navTask.IsCompletedSuccessfully)
        {
            linkedCts?.Dispose();
            bool navigated = navTask.Result;
            NotifyOutcome(uri, routePath, navigated);
            return ValueTask.FromResult(navigated);
        }

        return AwaitNavigationAsync(navTask, uri, routePath, linkedCts);
    }

    /// <summary>Unsubscribes from <see cref="IDeepLinkService"/>, cancels in-flight navigations, and drops any queued pending URI.</summary>
    public void Dispose()
    {
        IDisposable? sub;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _pendingLatestUri = null;
            sub = _subscription;
            _subscription = null;
        }

        try
        {
            _disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }

        sub?.Dispose();
        lock (_sync)
        {
            _disposeCts.Dispose();
        }
    }

    private void OnDeepLinkEvent(DeepLinkEvent deepLink)
    {
        if (deepLink.Uri is not null)
        {
            EnqueueUri(deepLink.Uri);
        }
    }

    private void EnqueueUri(Uri uri)
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (_isDispatching)
            {
                _pendingLatestUri = uri;
                return;
            }

            _isDispatching = true;
        }

        DispatchLoop(uri);
    }

    private void DispatchLoop(Uri currentUri)
    {
        while (true)
        {
            ValueTask<bool> task;
            bool navigated;
            try
            {
                task = HandleUriAsync(currentUri);
                if (!task.IsCompleted)
                {
                    _ = ContinueDispatchLoopAsync(task);
                    return;
                }

                navigated = task.GetAwaiter().GetResult();
            }
            catch
            {
                navigated = false;
            }

            if (!TryDequeueNext(navigated, out Uri? nextUri))
            {
                return;
            }

            currentUri = nextUri;
        }
    }

    private async Task ContinueDispatchLoopAsync(ValueTask<bool> inFlightTask)
    {
        while (true)
        {
            bool navigated;
            try
            {
                navigated = await inFlightTask.ConfigureAwait(true);
            }
            catch
            {
                navigated = false;
            }

            if (!TryDequeueNext(navigated, out Uri? nextUri))
            {
                return;
            }

            try
            {
                inFlightTask = HandleUriAsync(nextUri);
            }
            catch
            {
                _ = TryDequeueNext(previousNavigated: false, out Uri? ignoredUri);
                _ = ignoredUri;
                return;
            }
        }
    }

    private bool TryDequeueNext(bool previousNavigated, [MaybeNullWhen(false)] out Uri nextUri)
    {
        lock (_sync)
        {
            if (_disposed || !previousNavigated)
            {
                _pendingLatestUri = null;
                _isDispatching = false;
                nextUri = null;
                return false;
            }

            if (_pendingLatestUri is not null)
            {
                nextUri = _pendingLatestUri;
                _pendingLatestUri = null;
                return true;
            }

            _isDispatching = false;
            nextUri = null;
            return false;
        }
    }

    private async ValueTask<bool> AwaitNavigationAsync(
        ValueTask<bool> navTask,
        Uri uri,
        string routePath,
        CancellationTokenSource? linkedCts)
    {
        try
        {
            bool navigated = await navTask.ConfigureAwait(true);
            NotifyOutcome(uri, routePath, navigated);
            return navigated;
        }
        catch (OperationCanceledException) when (_disposed)
        {
            return false;
        }
        finally
        {
            linkedCts?.Dispose();
        }
    }

    private void NotifyOutcome(Uri uri, string routePath, bool navigated)
    {
        if (_disposed)
        {
            return;
        }

        if (navigated)
        {
            _options?.OnNavigated?.Invoke(uri, routePath);
        }
        else
        {
            _options?.OnRejected?.Invoke(uri, DeepLinkRejectionReason.CancelledByLeaveGuard);
        }
    }
}
