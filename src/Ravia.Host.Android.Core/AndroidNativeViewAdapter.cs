using Android.Content;
using Android.Views;

namespace Ravia.Host.Android;

/// <summary>
/// Activity and overlay lifecycle transitions forwarded to
/// <see cref="AndroidNativeViewAdapter{TProps}.OnAndroidLifecycleEvent"/> so subclasses (including
/// Jetpack Compose <c>ComposeView</c> Kotlin bridges) can drive <c>ViewTreeLifecycleOwner</c>
/// with zero <c>Xamarin.AndroidX</c> dependency in <c>Ravia.Host.Android</c>.
/// </summary>
public enum AndroidNativeViewLifecycleEvent : byte
{
    /// <summary>Host Activity or attached overlay entered the started state.</summary>
    Started = 0,

    /// <summary>Host Activity or attached overlay entered the resumed state.</summary>
    Resumed = 1,

    /// <summary>Host Activity or detached overlay left the resumed state.</summary>
    Paused = 2,

    /// <summary>Host Activity or detached overlay left the started state.</summary>
    Stopped = 3,

    /// <summary>Terminal destruction delivered at most once on <see cref="NativeViewAdapter{TProps}.Dispose"/> or <c>Activity.OnDestroy</c>.</summary>
    Destroyed = 4,
}

/// <summary>
/// Typed Android <see cref="View"/> / Jetpack Compose <c>ComposeView</c> adapter built on
/// <see cref="NativeViewAdapter{TProps}"/> over <see cref="Ravia.Bridge.NativeHostLayer.InteractiveOverlay"/>.
/// Supports both <see cref="AndroidRaviaActivity"/> (<see cref="IAndroidHostHooks"/>) and Add-to-App
/// <see cref="RaviaView"/> (via <see cref="IAndroidContextNativeHostSurface"/>) with zero
/// <c>Xamarin.AndroidX</c> or <c>Microsoft.Maui.Controls</c> references.
/// </summary>
/// <typeparam name="TProps">Value-equatable props type diffed at 0 B steady-state GC.</typeparam>
public abstract class AndroidNativeViewAdapter<TProps> :
    NativeViewAdapter<TProps>,
    IAndroidContextNativeHostSurface,
    IAndroidLifecycleObserver
    where TProps : IEquatable<TProps>
{
    private readonly IAndroidHostHooks? _hooks;
    private Context? _context;
    private View? _view;
    private IDisposable? _lifecycleRegistration;
    private bool _deliveredStarted;
    private bool _deliveredResumed;
    private bool _deliveredDestroyed;

    /// <summary>Creates an <see cref="AndroidNativeViewAdapter{TProps}"/> bound to optional <paramref name="hooks"/>.</summary>
    protected AndroidNativeViewAdapter(IAndroidHostHooks? hooks = null)
        : this(context: null, hooks: hooks)
    {
    }

    /// <summary>
    /// Creates an <see cref="AndroidNativeViewAdapter{TProps}"/> with an optional explicit
    /// <paramref name="context"/> and optional <paramref name="hooks"/>.
    /// </summary>
    protected AndroidNativeViewAdapter(Context? context, IAndroidHostHooks? hooks = null)
    {
        _context = context;
        _hooks = hooks;
    }

    /// <summary>Resolved Android <see cref="Context"/> used to create the view, or <c>null</c> until resolved.</summary>
    protected Context? AndroidContext => _context ?? _hooks?.CurrentActivity;

    /// <inheritdoc />
    public View? NativeView
    {
        get
        {
            _ = EnsureCreated();
            return _view;
        }
    }

    /// <inheritdoc />
    public View? ResolveNativeView(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context ??= context;
        _ = EnsureCreated();
        return _view;
    }

    /// <summary>Creates the Android <see cref="View"/> (or Kotlin-created <c>ComposeView</c>) using <paramref name="context"/>.</summary>
    protected abstract View CreateAndroidView(Context context);

    /// <summary>
    /// Receives deduplicated Android lifecycle transitions (<see cref="AndroidNativeViewLifecycleEvent.Started"/> /
    /// <see cref="AndroidNativeViewLifecycleEvent.Resumed"/> on attach, <see cref="AndroidNativeViewLifecycleEvent.Paused"/> /
    /// <see cref="AndroidNativeViewLifecycleEvent.Stopped"/> on detach so <c>Hidden</c> toggles can re-attach cleanly, and
    /// <see cref="AndroidNativeViewLifecycleEvent.Destroyed"/> strictly once on <see cref="NativeViewAdapter{TProps}.Dispose"/>
    /// or <c>Activity.OnDestroy</c>).
    /// </summary>
    protected virtual void OnAndroidLifecycleEvent(AndroidNativeViewLifecycleEvent evt)
    {
        _ = evt;
    }

    /// <inheritdoc />
    protected sealed override bool TryEnsureNativeViewCreated()
    {
        Context? ctx = _context ?? _hooks?.CurrentActivity;
        if (ctx is null)
        {
            return false;
        }

        _context ??= ctx;
        View? created = CreateAndroidView(ctx);
        if (created is null)
        {
            return false;
        }

        _view = created;
        return true;
    }

    /// <inheritdoc />
    protected override void OnNativeAttached(nint parentContainerHandle)
    {
        base.OnNativeAttached(parentContainerHandle);
        if (_deliveredDestroyed)
        {
            return;
        }

        if (_hooks is not null)
        {
            _lifecycleRegistration ??= _hooks.RegisterLifecycleObserver(this);
            if (_hooks.IsStarted)
            {
                EmitStarted();
            }

            if (_hooks.IsResumed)
            {
                EmitResumed();
            }

            return;
        }

        // Add-to-App RaviaView without IAndroidHostHooks: unwrap ContextWrapper to check Activity state.
        Activity? activity = TryResolveActivity(_context);
        if (activity is null || (!activity.IsDestroyed && !activity.IsFinishing))
        {
            EmitStarted();
            EmitResumed();
        }
    }

    /// <inheritdoc />
    protected override void OnNativeDetached()
    {
        // D8: Detach (e.g., Hidden="true" toggle) steps down Paused -> Stopped ONLY (never terminal Destroyed),
        // keeping Compose LifecycleRegistry cleanly re-attachable when Hidden returns to false.
        _lifecycleRegistration?.Dispose();
        _lifecycleRegistration = null;
        EmitPaused();
        EmitStopped();
        base.OnNativeDetached();
    }

    /// <inheritdoc />
    protected override void OnBeforeDisposeNativeView()
    {
        // D8: Terminal Destroyed fires once strictly on Dispose() (or Activity.OnDestroy),
        // stepping down Paused -> Stopped first while the native view peer is still live.
        _lifecycleRegistration?.Dispose();
        _lifecycleRegistration = null;
        EmitDestroyed();
    }

    /// <inheritdoc />
    protected override void DisposeNativeView()
    {
        _view?.Dispose();
    }

    /// <inheritdoc />
    protected override void OnAfterDisposeNativeView()
    {
        _view?.Dispose();
        _view = null;
        _context = null;
    }

    void IAndroidLifecycleObserver.OnStart(Activity activity)
    {
        _ = activity;
        if (IsAttached && !_deliveredDestroyed)
        {
            EmitStarted();
        }
    }

    void IAndroidLifecycleObserver.OnResume(Activity activity)
    {
        _ = activity;
        if (IsAttached && !_deliveredDestroyed)
        {
            EmitResumed();
        }
    }

    void IAndroidLifecycleObserver.OnPause(Activity activity)
    {
        _ = activity;
        EmitPaused();
    }

    void IAndroidLifecycleObserver.OnStop(Activity activity)
    {
        _ = activity;
        EmitStopped();
    }

    void IAndroidLifecycleObserver.OnDestroy(Activity activity)
    {
        _ = activity;
        EmitDestroyed();
    }

    private void EmitStarted()
    {
        if (_deliveredDestroyed || _deliveredStarted)
        {
            return;
        }

        _deliveredStarted = true;
        OnAndroidLifecycleEvent(AndroidNativeViewLifecycleEvent.Started);
    }

    private void EmitResumed()
    {
        if (_deliveredDestroyed || _deliveredResumed)
        {
            return;
        }

        if (!_deliveredStarted)
        {
            EmitStarted();
        }

        _deliveredResumed = true;
        OnAndroidLifecycleEvent(AndroidNativeViewLifecycleEvent.Resumed);
    }

    private void EmitPaused()
    {
        if (_deliveredDestroyed || !_deliveredResumed)
        {
            return;
        }

        _deliveredResumed = false;
        OnAndroidLifecycleEvent(AndroidNativeViewLifecycleEvent.Paused);
    }

    private void EmitStopped()
    {
        if (_deliveredDestroyed)
        {
            return;
        }

        if (_deliveredResumed)
        {
            EmitPaused();
        }

        if (!_deliveredStarted)
        {
            return;
        }

        _deliveredStarted = false;
        OnAndroidLifecycleEvent(AndroidNativeViewLifecycleEvent.Stopped);
    }

    private void EmitDestroyed()
    {
        if (_deliveredDestroyed)
        {
            return;
        }

        if (_deliveredResumed)
        {
            EmitPaused();
        }

        if (_deliveredStarted)
        {
            EmitStopped();
        }

        _deliveredDestroyed = true;
        OnAndroidLifecycleEvent(AndroidNativeViewLifecycleEvent.Destroyed);
    }

    private static Activity? TryResolveActivity(Context? context)
    {
        Context? cursor = context;
        int depth = 0;
        while (cursor is not null && depth++ < 16)
        {
            if (cursor is Activity activity)
            {
                return activity;
            }

            cursor = cursor is ContextWrapper wrapper ? wrapper.BaseContext : null;
        }

        return null;
    }
}
