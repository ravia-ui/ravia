using Ravia.Bridge;

namespace Ravia.Host;

/// <summary>
/// Outcome returned by a platform-neutral Android activity-result request coordinated through
/// <see cref="AndroidActivityRequestCoordinator"/>.
/// </summary>
/// <param name="ResultCode">Raw Android <c>Result</c> code (<c>-1</c> = <c>RESULT_OK</c>, <c>0</c> = <c>RESULT_CANCELED</c>).</param>
/// <param name="DataObject">Optional Android <c>Intent</c> result object (typed on <c>net11.0-android</c>).</param>
/// <param name="IsCancelled">True when the request was cancelled via <see cref="CancellationToken"/> or Activity destruction.</param>
public readonly record struct AndroidRawActivityResult(
    int ResultCode,
    object? DataObject = null,
    bool IsCancelled = false)
{
    /// <summary>Android <c>Activity.RESULT_OK</c> constant (<c>-1</c>).</summary>
    public const int ResultOk = -1;

    /// <summary>Android <c>Activity.RESULT_CANCELED</c> constant (<c>0</c>).</summary>
    public const int ResultCanceled = 0;

    /// <summary>True when not cancelled and <see cref="ResultCode"/> equals <see cref="ResultOk"/>.</summary>
    public bool Succeeded => !IsCancelled && ResultCode == ResultOk;

    /// <summary>Shared cancelled result.</summary>
    public static readonly AndroidRawActivityResult Cancelled = new(ResultCanceled, null, IsCancelled: true);
}

/// <summary>
/// Outcome returned by a platform-neutral Android runtime permission request coordinated through
/// <see cref="AndroidActivityRequestCoordinator"/>.
/// </summary>
/// <param name="Permissions">Requested Android permission names.</param>
/// <param name="GrantResults">Raw Android <c>Permission</c> values (<c>0</c> = <c>Granted</c>, <c>-1</c> = <c>Denied</c>).</param>
/// <param name="IsCancelled">True when cancelled via <see cref="CancellationToken"/> or Activity destruction.</param>
public readonly record struct AndroidRawPermissionResult(
    string[] Permissions,
    int[] GrantResults,
    bool IsCancelled = false)
{
    /// <summary>Android <c>PackageManager.PERMISSION_GRANTED</c> constant (<c>0</c>).</summary>
    public const int PermissionGranted = 0;

    /// <summary>True when not cancelled and every requested permission was granted.</summary>
    public bool AllGranted
    {
        get
        {
            if (IsCancelled || Permissions.Length == 0 || GrantResults.Length < Permissions.Length)
            {
                return false;
            }

            for (int i = 0; i < Permissions.Length; i++)
            {
                if (GrantResults[i] != PermissionGranted)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Shared cancelled permission result.</summary>
    public static readonly AndroidRawPermissionResult Cancelled =
        new(Array.Empty<string>(), Array.Empty<int>(), IsCancelled: true);
}

/// <summary>
/// Platform-neutral Android Activity lifecycle bridge exposed via
/// <see cref="IBridgeHostContext.TryGetHostExtension{TExtension}"/> so <c>Ravia.Bridge.MauiEssentials</c>
/// can auto-wire <c>Platform.Init</c>, <c>OnResume</c>, <c>OnNewIntent</c>, and
/// <c>OnRequestPermissionsResult</c> without introducing a project reference to <c>Ravia.Host.Android</c>.
/// </summary>
public interface IAndroidPlatformLifecycleSource
{
    /// <summary>Active Android <c>Activity</c> instance (boxed as <see cref="object"/> on <c>net11.0</c>).</summary>
    object CurrentActivityObject { get; }

    /// <summary>Initial <c>savedInstanceState</c> <c>Bundle</c> captured during <c>OnCreate</c>, or <c>null</c>.</summary>
    object? SavedInstanceStateObject { get; }

    /// <summary>Registers a callback invoked on <c>Activity.OnResume</c> with the activity instance.</summary>
    IDisposable RegisterResumeHandler(Action<object> onResume);

    /// <summary>Registers a callback invoked on <c>Activity.OnNewIntent</c> with the <c>Intent</c> instance.</summary>
    IDisposable RegisterNewIntentObjectHandler(Action<object> onNewIntent);

    /// <summary>Registers a callback invoked on <c>Activity.OnRequestPermissionsResult</c>.</summary>
    IDisposable RegisterPermissionResultObserver(Action<int, string[], int[]> onPermissionResult);

    /// <summary>
    /// Requests runtime Android <paramref name="permissions"/> via Ravia's monotonic request-code coordinator
    /// (<c>0x4000..0x7FFE</c>) without requiring a compile-time reference to <c>Ravia.Host.Android</c>.
    /// </summary>
    Task<AndroidRawPermissionResult> RequestPermissionsAsync(
        string[] permissions,
        CancellationToken cancellationToken = default)
    {
        _ = permissions;
        _ = cancellationToken;
        return Task.FromResult(AndroidRawPermissionResult.Cancelled);
    }
}

/// <summary>
/// Platform-agnostic, 100% unit-testable coordinator managing Android bare-<c>Activity</c>
/// <c>StartActivityForResult</c> and <c>RequestPermissions</c> request codes (<c>0x4000..0x7FFE</c>,
/// leaving <c>&lt; 0x4000</c> free for <c>Maui.Essentials</c> and user codes), deep-link
/// <see cref="IDeepLinkHostSource"/> delivery, cancellation/destroy cleanup, and foldable
/// <see cref="DisplayFeatureRect"/> updates.
/// </summary>
public sealed class AndroidActivityRequestCoordinator : IDeepLinkHostSource, IDisposable
{
    /// <summary>First request code allocated exclusively by Ravia (inclusive).</summary>
    public const int MinRequestCode = 0x4000;

    /// <summary>Last request code allocated exclusively by Ravia (inclusive).</summary>
    public const int MaxRequestCode = 0x7FFE;

    private readonly Lock _lock = new();
    private readonly Dictionary<int, TaskCompletionSource<AndroidRawActivityResult>> _pendingActivityResults = new();
    private readonly Dictionary<int, TaskCompletionSource<AndroidRawPermissionResult>> _pendingPermissionResults = new();
    private readonly List<Action<DeepLinkEvent>> _deepLinkObservers = new();
    private readonly List<Action<IReadOnlyList<DisplayFeatureRect>>> _displayFeatureObservers = new();
    private DisplayFeatureRect[] _displayFeatures = Array.Empty<DisplayFeatureRect>();
    private int _nextRequestCode = MinRequestCode;
    private Uri? _initialUri;
    private bool _disposed;

    /// <inheritdoc />
    public Uri? InitialUri
    {
        get
        {
            lock (_lock)
            {
                return _initialUri;
            }
        }
    }

    /// <summary>Raised whenever <see cref="SetDisplayFeatures"/> updates foldable/hinge display feature rectangles.</summary>
    public event Action<IReadOnlyList<DisplayFeatureRect>>? DisplayFeaturesChanged;

    /// <summary>Latest foldable/hinge display feature rectangles reported to this host.</summary>
    public IReadOnlyList<DisplayFeatureRect> DisplayFeatures
    {
        get
        {
            lock (_lock)
            {
                return _displayFeatures;
            }
        }
    }

    /// <summary>Captures a cold-launch Android <c>Intent</c> data URI prior to UI mount.</summary>
    public void CaptureInitialIntentUri(string? uriString, string? sourceApplication = null)
    {
        if (string.IsNullOrWhiteSpace(uriString) || !Uri.TryCreate(uriString, UriKind.Absolute, out Uri? uri))
        {
            return;
        }

        Action<DeepLinkEvent>[] observers;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _initialUri ??= uri;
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

    /// <summary>Publishes a runtime <c>OnNewIntent</c> data URI to registered deep-link observers.</summary>
    public void DispatchNewIntentUri(string? uriString, string? sourceApplication = null)
    {
        if (string.IsNullOrWhiteSpace(uriString) || !Uri.TryCreate(uriString, UriKind.Absolute, out Uri? uri))
        {
            return;
        }

        Action<DeepLinkEvent>[] observers;
        lock (_lock)
        {
            if (_disposed || _deepLinkObservers.Count == 0)
            {
                return;
            }

            observers = _deepLinkObservers.ToArray();
        }

        var evt = new DeepLinkEvent(uri, sourceApplication, IsInitialLaunch: false);
        for (int i = 0; i < observers.Length; i++)
        {
            observers[i](evt);
        }
    }

    /// <inheritdoc />
    public IDisposable RegisterUriObserver(Action<DeepLinkEvent> onUri)
    {
        ArgumentNullException.ThrowIfNull(onUri);
        lock (_lock)
        {
            if (_disposed)
            {
                return NoOpDisposable.Instance;
            }

            _deepLinkObservers.Add(onUri);
        }

        return new ListRegistration<Action<DeepLinkEvent>>(_lock, _deepLinkObservers, onUri);
    }

    /// <summary>Registers an observer notified whenever <see cref="SetDisplayFeatures"/> updates foldable hinge rects.</summary>
    public IDisposable RegisterDisplayFeaturesObserver(Action<IReadOnlyList<DisplayFeatureRect>> observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        lock (_lock)
        {
            if (_disposed)
            {
                return NoOpDisposable.Instance;
            }

            _displayFeatureObservers.Add(observer);
        }

        return new ListRegistration<Action<IReadOnlyList<DisplayFeatureRect>>>(_lock, _displayFeatureObservers, observer);
    }

    /// <summary>Updates the active foldable/hinge display feature rectangles and notifies observers.</summary>
    public void SetDisplayFeatures(ReadOnlySpan<DisplayFeatureRect> features)
    {
        DisplayFeatureRect[] copy = features.IsEmpty ? Array.Empty<DisplayFeatureRect>() : features.ToArray();
        Action<IReadOnlyList<DisplayFeatureRect>>[] observers;
        Action<IReadOnlyList<DisplayFeatureRect>>? changedEvent;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _displayFeatures = copy;
            changedEvent = DisplayFeaturesChanged;
            observers = _displayFeatureObservers.Count > 0
                ? _displayFeatureObservers.ToArray()
                : Array.Empty<Action<IReadOnlyList<DisplayFeatureRect>>>();
        }

        changedEvent?.Invoke(copy);
        for (int i = 0; i < observers.Length; i++)
        {
            observers[i](copy);
        }
    }

    /// <summary>
    /// Allocates a unique request code in <c>[0x4000, 0x7FFE]</c>, invokes <paramref name="launcher"/>,
    /// and awaits the matching <see cref="TryCompleteActivityResult"/> reply or cancellation.
    /// </summary>
    public async Task<AndroidRawActivityResult> LaunchActivityForResultAsync(
        Action<int> launcher,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        if (cancellationToken.IsCancellationRequested)
        {
            return AndroidRawActivityResult.Cancelled;
        }

        var tcs = new TaskCompletionSource<AndroidRawActivityResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        int requestCode;
        lock (_lock)
        {
            if (_disposed)
            {
                return AndroidRawActivityResult.Cancelled;
            }

            requestCode = AllocateRequestCodeLocked();
            _pendingActivityResults[requestCode] = tcs;
        }

        using CancellationTokenRegistration cancelReg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(
                static state =>
                {
                    var (owner, code, pending) = ((AndroidActivityRequestCoordinator, int, TaskCompletionSource<AndroidRawActivityResult>))state!;
                    owner.CancelActivityResult(code, pending);
                },
                (this, requestCode, tcs))
            : default;

        try
        {
            launcher(requestCode);
        }
        catch
        {
            CancelActivityResult(requestCode, tcs);
            throw;
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// Allocates a unique request code in <c>[0x4000, 0x7FFE]</c>, invokes <paramref name="launcher"/>,
    /// and awaits the matching <see cref="TryCompletePermissionResult"/> reply or cancellation.
    /// </summary>
    public async Task<AndroidRawPermissionResult> RequestPermissionsAsync(
        Action<int> launcher,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        if (cancellationToken.IsCancellationRequested)
        {
            return AndroidRawPermissionResult.Cancelled;
        }

        var tcs = new TaskCompletionSource<AndroidRawPermissionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        int requestCode;
        lock (_lock)
        {
            if (_disposed)
            {
                return AndroidRawPermissionResult.Cancelled;
            }

            requestCode = AllocateRequestCodeLocked();
            _pendingPermissionResults[requestCode] = tcs;
        }

        using CancellationTokenRegistration cancelReg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(
                static state =>
                {
                    var (owner, code, pending) = ((AndroidActivityRequestCoordinator, int, TaskCompletionSource<AndroidRawPermissionResult>))state!;
                    owner.CancelPermissionResult(code, pending);
                },
                (this, requestCode, tcs))
            : default;

        try
        {
            launcher(requestCode);
        }
        catch
        {
            CancelPermissionResult(requestCode, tcs);
            throw;
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// Completes a pending activity-result request matching <paramref name="requestCode"/>.
    /// Ignores unknown or out-of-range (<c>&lt; 0x4000</c>) request codes cleanly so third-party
    /// callers (including <c>Maui.Essentials</c>) continue receiving their own codes.
    /// </summary>
    public bool TryCompleteActivityResult(int requestCode, int resultCode, object? dataObject)
    {
        if (requestCode < MinRequestCode || requestCode > MaxRequestCode)
        {
            return false;
        }

        TaskCompletionSource<AndroidRawActivityResult>? tcs;
        lock (_lock)
        {
            if (!_pendingActivityResults.Remove(requestCode, out tcs))
            {
                return false;
            }
        }

        return tcs.TrySetResult(new AndroidRawActivityResult(resultCode, dataObject, IsCancelled: false));
    }

    /// <summary>
    /// Completes a pending permission request matching <paramref name="requestCode"/>.
    /// Ignores unknown or out-of-range (<c>&lt; 0x4000</c>) request codes cleanly.
    /// </summary>
    public bool TryCompletePermissionResult(int requestCode, string[] permissions, int[] grantResults)
    {
        if (requestCode < MinRequestCode || requestCode > MaxRequestCode)
        {
            return false;
        }

        TaskCompletionSource<AndroidRawPermissionResult>? tcs;
        lock (_lock)
        {
            if (!_pendingPermissionResults.Remove(requestCode, out tcs))
            {
                return false;
            }
        }

        return tcs.TrySetResult(new AndroidRawPermissionResult(
            permissions ?? Array.Empty<string>(),
            grantResults ?? Array.Empty<int>(),
            IsCancelled: false));
    }

    /// <summary>Cancels a single pending activity-result request by code (e.g., if <c>StartActivityForResult</c> throws on the UI thread).</summary>
    public void CancelPendingActivityResult(int requestCode)
    {
        TaskCompletionSource<AndroidRawActivityResult>? tcs;
        lock (_lock)
        {
            if (!_pendingActivityResults.Remove(requestCode, out tcs))
            {
                return;
            }
        }

        tcs.TrySetResult(AndroidRawActivityResult.Cancelled);
    }

    /// <summary>Cancels a single pending permission request by code (e.g., if <c>RequestPermissions</c> throws on the UI thread).</summary>
    public void CancelPendingPermissionResult(int requestCode)
    {
        TaskCompletionSource<AndroidRawPermissionResult>? tcs;
        lock (_lock)
        {
            if (!_pendingPermissionResults.Remove(requestCode, out tcs))
            {
                return;
            }
        }

        tcs.TrySetResult(AndroidRawPermissionResult.Cancelled);
    }

    /// <summary>Cancels and removes all pending activity-result and permission requests (called on Activity <c>OnDestroy</c>).</summary>
    public void CancelAllPending()
    {
        TaskCompletionSource<AndroidRawActivityResult>[] actPending;
        TaskCompletionSource<AndroidRawPermissionResult>[] permPending;
        lock (_lock)
        {
            actPending = _pendingActivityResults.Count > 0
                ? new List<TaskCompletionSource<AndroidRawActivityResult>>(_pendingActivityResults.Values).ToArray()
                : Array.Empty<TaskCompletionSource<AndroidRawActivityResult>>();
            permPending = _pendingPermissionResults.Count > 0
                ? new List<TaskCompletionSource<AndroidRawPermissionResult>>(_pendingPermissionResults.Values).ToArray()
                : Array.Empty<TaskCompletionSource<AndroidRawPermissionResult>>();
            _pendingActivityResults.Clear();
            _pendingPermissionResults.Clear();
        }

        for (int i = 0; i < actPending.Length; i++)
        {
            actPending[i].TrySetResult(AndroidRawActivityResult.Cancelled);
        }

        for (int i = 0; i < permPending.Length; i++)
        {
            permPending[i].TrySetResult(AndroidRawPermissionResult.Cancelled);
        }
    }

    /// <summary>Number of currently pending activity-result + permission requests (for testing).</summary>
    public int PendingRequestCount
    {
        get
        {
            lock (_lock)
            {
                return _pendingActivityResults.Count + _pendingPermissionResults.Count;
            }
        }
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
            _deepLinkObservers.Clear();
            _displayFeatureObservers.Clear();
            DisplayFeaturesChanged = null;
        }

        CancelAllPending();
    }

    private int AllocateRequestCodeLocked()
    {
        int range = (MaxRequestCode - MinRequestCode) + 1;
        for (int attempt = 0; attempt < range; attempt++)
        {
            int candidate = _nextRequestCode++;
            if (_nextRequestCode > MaxRequestCode)
            {
                _nextRequestCode = MinRequestCode;
            }

            if (!_pendingActivityResults.ContainsKey(candidate) &&
                !_pendingPermissionResults.ContainsKey(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Exhausted AndroidActivityRequestCoordinator request code range [0x4000..0x7FFE].");
    }

    private void CancelActivityResult(int code, TaskCompletionSource<AndroidRawActivityResult> tcs)
    {
        lock (_lock)
        {
            if (_pendingActivityResults.TryGetValue(code, out TaskCompletionSource<AndroidRawActivityResult>? existing) &&
                ReferenceEquals(existing, tcs))
            {
                _ = _pendingActivityResults.Remove(code);
            }
        }

        tcs.TrySetResult(AndroidRawActivityResult.Cancelled);
    }

    private void CancelPermissionResult(int code, TaskCompletionSource<AndroidRawPermissionResult> tcs)
    {
        lock (_lock)
        {
            if (_pendingPermissionResults.TryGetValue(code, out TaskCompletionSource<AndroidRawPermissionResult>? existing) &&
                ReferenceEquals(existing, tcs))
            {
                _ = _pendingPermissionResults.Remove(code);
            }
        }

        tcs.TrySetResult(AndroidRawPermissionResult.Cancelled);
    }

    private sealed class ListRegistration<T>(Lock syncRoot, List<T> list, T item) : IDisposable
        where T : class
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                lock (syncRoot)
                {
                    _ = list.Remove(item);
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
