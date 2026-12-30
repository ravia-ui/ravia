using Android.Content;
using Android.Content.PM;
using Ravia.Bridge;

namespace Ravia.Host.Android;

/// <summary>
/// Typed outcome returned by <see cref="IAndroidHostHooks.LaunchActivityForResultAsync"/>.
/// </summary>
/// <param name="ResultCode">Android <see cref="Result"/> code.</param>
/// <param name="Data">Optional returned <see cref="Intent"/> payload.</param>
/// <param name="IsCancelled">True when cancelled via <see cref="CancellationToken"/> or Activity destroy.</param>
public readonly record struct AndroidActivityResult(
    Result ResultCode,
    Intent? Data = null,
    bool IsCancelled = false)
{
    /// <summary>True when not cancelled and <see cref="ResultCode"/> equals <see cref="Result.Ok"/>.</summary>
    public bool Succeeded => !IsCancelled && ResultCode == Result.Ok;
}

/// <summary>
/// Typed outcome returned by <see cref="IAndroidHostHooks.RequestPermissionsAsync"/>.
/// </summary>
/// <param name="Permissions">Requested Android permission identifiers.</param>
/// <param name="GrantResults">Corresponding <see cref="Permission"/> grant outcomes.</param>
/// <param name="IsCancelled">True when cancelled via <see cref="CancellationToken"/> or Activity destroy.</param>
public readonly record struct AndroidPermissionResult(
    string[] Permissions,
    Permission[] GrantResults,
    bool IsCancelled = false)
{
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
                if (GrantResults[i] != Permission.Granted)
                {
                    return false;
                }
            }

            return true;
        }
    }
}

/// <summary>
/// Lifecycle observer attached via <see cref="IAndroidHostHooks.RegisterLifecycleObserver"/>.
/// </summary>
public interface IAndroidLifecycleObserver
{
    /// <summary>Invoked from <see cref="Activity.OnStart"/>.</summary>
    void OnStart(Activity activity) { }

    /// <summary>Invoked from <see cref="Activity.OnResume"/>.</summary>
    void OnResume(Activity activity) { }

    /// <summary>Invoked from <see cref="Activity.OnPause"/>.</summary>
    void OnPause(Activity activity) { }

    /// <summary>Invoked from <see cref="Activity.OnStop"/>.</summary>
    void OnStop(Activity activity) { }

    /// <summary>Invoked from <see cref="Activity.OnDestroy"/>.</summary>
    void OnDestroy(Activity activity) { }
}

/// <summary>
/// Typed bare-<see cref="Activity"/> Android host hooks exposed via
/// <see cref="IBridgeHostContext.TryGetHostExtension{TExtension}"/> with zero <c>AppCompatActivity</c>,
/// zero <c>AndroidX</c>, and zero <c>Microsoft.Maui.Controls</c> in core <c>Ravia.Host.Android</c>.
/// </summary>
public interface IAndroidHostHooks
{
    /// <summary>Owning bare Android <see cref="Activity"/>.</summary>
    Activity CurrentActivity { get; }

    /// <summary><c>true</c> while the owning <see cref="Activity"/> is in the started state (<c>OnStart</c> .. <c>OnStop</c>).</summary>
    bool IsStarted => CurrentActivity is { IsDestroyed: false, IsFinishing: false };

    /// <summary><c>true</c> while the owning <see cref="Activity"/> is in the resumed state (<c>OnResume</c> .. <c>OnPause</c>).</summary>
    bool IsResumed => IsStarted;

    /// <summary>Initial <see cref="Intent"/> that launched this Activity, or <c>null</c>.</summary>
    Intent? LaunchIntent { get; }

    /// <summary>Latest foldable/hinge display feature rectangles registered with this host.</summary>
    IReadOnlyList<DisplayFeatureRect> DisplayFeatures { get; }

    /// <summary>Raised whenever <see cref="SetDisplayFeatures"/> updates foldable/hinge display feature rectangles.</summary>
    event Action<IReadOnlyList<DisplayFeatureRect>>? DisplayFeaturesChanged;

    /// <summary>
    /// Launches <paramref name="intent"/> via <see cref="Activity.StartActivityForResult(Intent, int)"/>
    /// using a Ravia-owned monotonic request code (<c>0x4000..0x7FFE</c>) and awaits the result cleanly.
    /// </summary>
    Task<AndroidActivityResult> LaunchActivityForResultAsync(
        Intent intent,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Requests runtime <paramref name="permissions"/> via <see cref="Activity.RequestPermissions(string[], int)"/>
    /// using a Ravia-owned monotonic request code (<c>0x4000..0x7FFE</c>) and awaits the grant array cleanly.
    /// </summary>
    Task<AndroidPermissionResult> RequestPermissionsAsync(
        string[] permissions,
        CancellationToken cancellationToken = default);

    /// <summary>Registers a handler invoked on <see cref="Activity.OnNewIntent(Intent)"/>. Dispose to unregister.</summary>
    IDisposable RegisterNewIntentHandler(Action<Intent> handler);

    /// <summary>Registers an Activity lifecycle observer. Dispose to unregister.</summary>
    IDisposable RegisterLifecycleObserver(IAndroidLifecycleObserver observer);

    /// <summary>Updates foldable/hinge display feature rectangles (e.g., from an optional Jetpack WindowManager plugin).</summary>
    void SetDisplayFeatures(ReadOnlySpan<DisplayFeatureRect> features);

    /// <summary>Registers an observer notified when <see cref="SetDisplayFeatures"/> updates hinge/fold rects.</summary>
    IDisposable RegisterDisplayFeaturesObserver(Action<IReadOnlyList<DisplayFeatureRect>> observer);
}

internal sealed class AndroidHostHooks : IAndroidHostHooks, IAndroidPlatformLifecycleSource, IDisposable
{
    private readonly Lock _lock = new();
    private readonly AndroidActivityRequestCoordinator _coordinator = new();
    private readonly Activity _activity;
    private readonly Bundle? _savedInstanceState;
    private readonly List<Action<Intent>> _newIntentHandlers = new();
    private readonly List<IAndroidLifecycleObserver> _lifecycleObservers = new();
    private readonly List<Action<object>> _resumeObjectHandlers = new();
    private readonly List<Action<object>> _newIntentObjectHandlers = new();
    private readonly List<Action<int, string[], int[]>> _permissionResultObservers = new();
    private bool _isStarted;
    private bool _isResumed;
    private bool _disposed;

    public AndroidHostHooks(Activity activity, Bundle? savedInstanceState)
    {
        _activity = activity;
        _savedInstanceState = savedInstanceState;
        _coordinator.CaptureInitialIntentUri(activity.Intent?.DataString);
    }

    internal AndroidActivityRequestCoordinator Coordinator => _coordinator;

    public Activity CurrentActivity => _activity;

    public bool IsStarted => _isStarted;

    public bool IsResumed => _isResumed;

    public Intent? LaunchIntent => _activity.Intent;

    public IReadOnlyList<DisplayFeatureRect> DisplayFeatures => _coordinator.DisplayFeatures;

    public event Action<IReadOnlyList<DisplayFeatureRect>>? DisplayFeaturesChanged
    {
        add => _coordinator.DisplayFeaturesChanged += value;
        remove => _coordinator.DisplayFeaturesChanged -= value;
    }

    public object CurrentActivityObject => _activity;

    public object? SavedInstanceStateObject => _savedInstanceState;

    public async Task<AndroidActivityResult> LaunchActivityForResultAsync(
        Intent intent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(intent);
        // Clone Intent so caller-side `using` disposal on early cancellation cannot crash the queued UI-thread launch.
        var clonedIntent = new Intent(intent);
        bool launchScheduled = false;
        try
        {
            AndroidRawActivityResult raw = await _coordinator.LaunchActivityForResultAsync(
                requestCode =>
                {
                    launchScheduled = true;
                    _activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (cancellationToken.IsCancellationRequested || _disposed || _activity.IsDestroyed || _activity.IsFinishing)
                            {
                                _coordinator.CancelPendingActivityResult(requestCode);
                                return;
                            }

#pragma warning disable CA1422 // Bare Android.App.Activity result API (zero AppCompatActivity / AndroidX).
                            _activity.StartActivityForResult(clonedIntent, requestCode);
#pragma warning restore CA1422
                        }
                        catch
                        {
                            _coordinator.CancelPendingActivityResult(requestCode);
                        }
                        finally
                        {
                            clonedIntent.Dispose();
                        }
                    });
                },
                cancellationToken).ConfigureAwait(false);
            return new AndroidActivityResult((Result)raw.ResultCode, raw.DataObject as Intent, raw.IsCancelled);
        }
        finally
        {
            if (!launchScheduled)
            {
                clonedIntent.Dispose();
            }
        }
    }

    public async Task<AndroidPermissionResult> RequestPermissionsAsync(
        string[] permissions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        if (permissions.Length == 0)
        {
            return new AndroidPermissionResult(Array.Empty<string>(), Array.Empty<Permission>());
        }

        string[] permissionsCopy = (string[])permissions.Clone();
        AndroidRawPermissionResult raw = await _coordinator.RequestPermissionsAsync(
            requestCode => _activity.RunOnUiThread(() =>
            {
                try
                {
                    if (cancellationToken.IsCancellationRequested || _disposed || _activity.IsDestroyed || _activity.IsFinishing)
                    {
                        _coordinator.CancelPendingPermissionResult(requestCode);
                        return;
                    }

                    _activity.RequestPermissions(permissionsCopy, requestCode);
                }
                catch
                {
                    _coordinator.CancelPendingPermissionResult(requestCode);
                }
            }),
            cancellationToken).ConfigureAwait(false);
        var typedGrants = new Permission[raw.GrantResults.Length];
        for (int i = 0; i < raw.GrantResults.Length; i++)
        {
            typedGrants[i] = (Permission)raw.GrantResults[i];
        }

        return new AndroidPermissionResult(raw.Permissions, typedGrants, raw.IsCancelled);
    }

    public IDisposable RegisterNewIntentHandler(Action<Intent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return AddHandler(_newIntentHandlers, handler);
    }

    public IDisposable RegisterLifecycleObserver(IAndroidLifecycleObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        return AddHandler(_lifecycleObservers, observer);
    }

    public void SetDisplayFeatures(ReadOnlySpan<DisplayFeatureRect> features) =>
        _coordinator.SetDisplayFeatures(features);

    public IDisposable RegisterDisplayFeaturesObserver(Action<IReadOnlyList<DisplayFeatureRect>> observer) =>
        _coordinator.RegisterDisplayFeaturesObserver(observer);

    public IDisposable RegisterResumeHandler(Action<object> onResume)
    {
        ArgumentNullException.ThrowIfNull(onResume);
        return AddHandler(_resumeObjectHandlers, onResume);
    }

    public IDisposable RegisterNewIntentObjectHandler(Action<object> onNewIntent)
    {
        ArgumentNullException.ThrowIfNull(onNewIntent);
        return AddHandler(_newIntentObjectHandlers, onNewIntent);
    }

    public IDisposable RegisterPermissionResultObserver(Action<int, string[], int[]> onPermissionResult)
    {
        ArgumentNullException.ThrowIfNull(onPermissionResult);
        return AddHandler(_permissionResultObservers, onPermissionResult);
    }

    async Task<AndroidRawPermissionResult> IAndroidPlatformLifecycleSource.RequestPermissionsAsync(
        string[] permissions,
        CancellationToken cancellationToken)
    {
        AndroidPermissionResult typed = await RequestPermissionsAsync(permissions, cancellationToken).ConfigureAwait(false);
        var rawGrants = new int[typed.GrantResults.Length];
        for (int i = 0; i < typed.GrantResults.Length; i++)
        {
            rawGrants[i] = (int)typed.GrantResults[i];
        }

        return new AndroidRawPermissionResult(typed.Permissions, rawGrants, typed.IsCancelled);
    }

    internal void DispatchNewIntent(Intent? intent)
    {
        if (intent is null)
        {
            return;
        }

        _coordinator.DispatchNewIntentUri(intent.DataString);

        Action<Intent>[] typed = Snapshot(_newIntentHandlers);
        for (int i = 0; i < typed.Length; i++)
        {
            typed[i](intent);
        }

        Action<object>[] raw = Snapshot(_newIntentObjectHandlers);
        for (int i = 0; i < raw.Length; i++)
        {
            raw[i](intent);
        }
    }

    internal bool DispatchActivityResult(int requestCode, Result resultCode, Intent? data) =>
        _coordinator.TryCompleteActivityResult(requestCode, (int)resultCode, data);

    internal void DispatchPermissionResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        var rawGrants = new int[grantResults.Length];
        for (int i = 0; i < grantResults.Length; i++)
        {
            rawGrants[i] = (int)grantResults[i];
        }

        _ = _coordinator.TryCompletePermissionResult(requestCode, permissions, rawGrants);

        Action<int, string[], int[]>[] observers = Snapshot(_permissionResultObservers);
        for (int i = 0; i < observers.Length; i++)
        {
            observers[i](requestCode, permissions, rawGrants);
        }
    }

    internal void DispatchStart()
    {
        _isStarted = true;
        IAndroidLifecycleObserver[] observers = Snapshot(_lifecycleObservers);
        for (int i = 0; i < observers.Length; i++)
        {
            observers[i].OnStart(_activity);
        }
    }

    internal void DispatchResume()
    {
        _isStarted = true;
        _isResumed = true;
        IAndroidLifecycleObserver[] observers = Snapshot(_lifecycleObservers);
        for (int i = 0; i < observers.Length; i++)
        {
            observers[i].OnResume(_activity);
        }

        Action<object>[] resumeHandlers = Snapshot(_resumeObjectHandlers);
        for (int i = 0; i < resumeHandlers.Length; i++)
        {
            resumeHandlers[i](_activity);
        }
    }

    internal void DispatchPause()
    {
        _isResumed = false;
        IAndroidLifecycleObserver[] observers = Snapshot(_lifecycleObservers);
        for (int i = 0; i < observers.Length; i++)
        {
            observers[i].OnPause(_activity);
        }
    }

    internal void DispatchStop()
    {
        _isResumed = false;
        _isStarted = false;
        IAndroidLifecycleObserver[] observers = Snapshot(_lifecycleObservers);
        for (int i = 0; i < observers.Length; i++)
        {
            observers[i].OnStop(_activity);
        }
    }

    internal void DispatchDestroy()
    {
        _isResumed = false;
        _isStarted = false;
        IAndroidLifecycleObserver[] observers = Snapshot(_lifecycleObservers);
        for (int i = 0; i < observers.Length; i++)
        {
            observers[i].OnDestroy(_activity);
        }

        _coordinator.CancelAllPending();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _newIntentHandlers.Clear();
            _lifecycleObservers.Clear();
            _resumeObjectHandlers.Clear();
            _newIntentObjectHandlers.Clear();
            _permissionResultObservers.Clear();
        }

        _coordinator.Dispose();
    }

    private IDisposable AddHandler<T>(List<T> list, T item)
        where T : class
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return NoOpDisposable.Instance;
            }

            list.Add(item);
        }

        return new ListRegistration<T>(_lock, list, item);
    }

    private T[] Snapshot<T>(List<T> list)
        where T : class
    {
        lock (_lock)
        {
            return _disposed || list.Count == 0 ? Array.Empty<T>() : list.ToArray();
        }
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
