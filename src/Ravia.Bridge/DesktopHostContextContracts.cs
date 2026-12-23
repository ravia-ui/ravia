namespace Ravia.Bridge;

/// <summary>
/// Cold-path lifecycle transitions emitted by a native desktop host window on its owning UI thread
/// (<c>M9.0</c> <c>D4</c>).
/// </summary>
/// <remarks>
/// Canonical transition order: <see cref="Created"/> precedes activation/resize/DPI notifications
/// (<see cref="Activated"/>, <see cref="Deactivated"/>, <see cref="Minimized"/>, <see cref="Restored"/>,
/// <see cref="DpiChanged"/>); <see cref="Closing"/> fires at most once before <see cref="Closed"/>;
/// <see cref="Closed"/> is single-shot and terminal.
/// </remarks>
public enum HostWindowLifecycleEvent : byte
{
    /// <summary>The native OS window has been created and attached to its host context.</summary>
    Created = 0,

    /// <summary>The window became active / key.</summary>
    Activated = 1,

    /// <summary>The window resigned active / key status.</summary>
    Deactivated = 2,

    /// <summary>The window was minimized / miniaturized.</summary>
    Minimized = 3,

    /// <summary>The window was restored from minimized or maximized presentation.</summary>
    Restored = 4,

    /// <summary>The window's display DPI scale factor changed.</summary>
    DpiChanged = 5,

    /// <summary>The window is beginning teardown; new main-thread posts will be rejected.</summary>
    Closing = 6,

    /// <summary>
    /// Terminal single-shot event fired after presentation resources detach and before OS handle release.
    /// <see cref="IBridgeHostContext.ShutdownToken"/> is canceled before <see cref="Closed"/> completes.
    /// </summary>
    Closed = 7,
}

/// <summary>
/// Per-window native lifecycle subscription contract retrieved via
/// <see cref="IBridgeHostContext.TryGetHostExtension{TExtension}"/> (<c>M9.0</c> <c>D4</c>).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="WindowGeneration"/> and <see cref="IsClosed"/> reads allocate <c>0 B</c> and are safe
/// to query on steady-state paths. <see cref="Subscribe"/> and event delivery are cold-path setup/teardown
/// operations invoked on the owning UI thread.
/// </para>
/// <para>
/// Subscribing after <see cref="IsClosed"/> is <c>true</c> returns a no-op <see cref="IDisposable"/>
/// without invoking <c>handler</c>. Disposing the returned subscription (including re-entrantly inside a
/// callback) is idempotent.
/// </para>
/// </remarks>
public interface IHostWindowLifecycle
{
    /// <summary>
    /// Monotonic per-window generation identifier distinguishing recycled native OS handle values across
    /// window reopen cycles (0 B GC).
    /// </summary>
    long WindowGeneration { get; }

    /// <summary>True once the terminal <see cref="HostWindowLifecycleEvent.Closed"/> transition has completed (0 B GC).</summary>
    bool IsClosed { get; }

    /// <summary>
    /// Subscribes <paramref name="handler"/> to future window lifecycle notifications on the owning UI thread.
    /// Dispose the returned token to unsubscribe.
    /// </summary>
    IDisposable Subscribe(Action<HostWindowLifecycleEvent> handler);
}

/// <summary>
/// Thread-safe, zero-SDK coordinator implementing <see cref="IHostWindowLifecycle"/> with deterministic
/// single-shot teardown, re-entrant unsubscribe safety, and post-close suppression (<c>M9.0</c> <c>D4</c>).
/// </summary>
public sealed class HostWindowLifecycleCoordinator : IHostWindowLifecycle, IDisposable
{
    private readonly Lock _lock = new();
    private readonly List<Action<HostWindowLifecycleEvent>> _subscribers = new();
    private Queue<HostWindowLifecycleEvent>? _pendingEvents;
    private bool _createdPublished;
    private bool _closingPublished;
    private bool _closedAccepted;
    private bool _isClosed;
    private bool _dispatching;

    /// <summary>
    /// Creates a lifecycle coordinator bound to a positive monotonic <paramref name="windowGeneration"/>.
    /// </summary>
    public HostWindowLifecycleCoordinator(long windowGeneration)
    {
        if (windowGeneration <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(windowGeneration), windowGeneration, "Window generation must be positive.");
        }

        WindowGeneration = windowGeneration;
    }

    /// <inheritdoc />
    public long WindowGeneration { get; }

    /// <inheritdoc />
    public bool IsClosed => Volatile.Read(ref _isClosed);

    /// <inheritdoc />
    public IDisposable Subscribe(Action<HostWindowLifecycleEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_lock)
        {
            if (_isClosed || _closedAccepted)
            {
                return NoOpDisposable.Instance;
            }

            _subscribers.Add(handler);
        }

        return new Subscription(_lock, _subscribers, handler);
    }

    /// <summary>
    /// Publishes <paramref name="lifecycleEvent"/> synchronously to active subscribers (cold-path UI thread).
    /// Returns <c>false</c> when suppressed (non-teardown event before <see cref="HostWindowLifecycleEvent.Created"/>,
    /// duplicate <see cref="HostWindowLifecycleEvent.Created"/> or <see cref="HostWindowLifecycleEvent.Closing"/>,
    /// non-terminal event after <see cref="HostWindowLifecycleEvent.Closing"/>, or any event after
    /// <see cref="HostWindowLifecycleEvent.Closed"/>). Re-entrant publications are serialized in FIFO order so
    /// no earlier event ever delivers after terminal <see cref="HostWindowLifecycleEvent.Closed"/>.
    /// </summary>
    public bool Publish(HostWindowLifecycleEvent lifecycleEvent)
    {
        lock (_lock)
        {
            if (!TryAcceptTransitionLocked(lifecycleEvent))
            {
                return false;
            }

            if (_dispatching)
            {
                _pendingEvents ??= new Queue<HostWindowLifecycleEvent>(2);
                _pendingEvents.Enqueue(lifecycleEvent);
                return true;
            }

            _dispatching = true;
        }

        List<Exception>? exceptions = null;
        try
        {
            HostWindowLifecycleEvent current = lifecycleEvent;
            while (true)
            {
                Action<HostWindowLifecycleEvent>[] snapshot = PrepareDispatchSnapshot(current);
                for (int i = 0; i < snapshot.Length; i++)
                {
                    if (current != HostWindowLifecycleEvent.Closed && Volatile.Read(ref _isClosed))
                    {
                        break;
                    }

                    try
                    {
                        snapshot[i](current);
                    }
                    catch (Exception ex)
                    {
                        exceptions ??= new List<Exception>(1);
                        exceptions.Add(ex);
                    }
                }

                lock (_lock)
                {
                    if (_pendingEvents is { Count: > 0 })
                    {
                        current = _pendingEvents.Dequeue();
                    }
                    else
                    {
                        _dispatching = false;
                        break;
                    }
                }
            }
        }
        finally
        {
            lock (_lock)
            {
                _dispatching = false;
                _pendingEvents?.Clear();
            }
        }

        if (exceptions is { Count: 1 })
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
        }
        else if (exceptions is { Count: > 1 })
        {
            throw new AggregateException(exceptions);
        }

        return true;
    }

    private bool TryAcceptTransitionLocked(HostWindowLifecycleEvent lifecycleEvent)
    {
        if (_isClosed || _closedAccepted)
        {
            return false;
        }

        switch (lifecycleEvent)
        {
            case HostWindowLifecycleEvent.Created:
                if (_createdPublished || _closingPublished)
                {
                    return false;
                }

                _createdPublished = true;
                return true;

            case HostWindowLifecycleEvent.Closing:
                if (_closingPublished)
                {
                    return false;
                }

                _closingPublished = true;
                return true;

            case HostWindowLifecycleEvent.Closed:
                _closingPublished = true;
                _closedAccepted = true;
                return true;

            default:
                return _createdPublished && !_closingPublished;
        }
    }

    private Action<HostWindowLifecycleEvent>[] PrepareDispatchSnapshot(HostWindowLifecycleEvent lifecycleEvent)
    {
        lock (_lock)
        {
            if (lifecycleEvent == HostWindowLifecycleEvent.Closed)
            {
                if (_isClosed)
                {
                    return Array.Empty<Action<HostWindowLifecycleEvent>>();
                }

                Volatile.Write(ref _isClosed, true);
            }
            else if (_isClosed)
            {
                return Array.Empty<Action<HostWindowLifecycleEvent>>();
            }

            Action<HostWindowLifecycleEvent>[] snapshot = _subscribers.Count > 0
                ? _subscribers.ToArray()
                : Array.Empty<Action<HostWindowLifecycleEvent>>();

            if (lifecycleEvent == HostWindowLifecycleEvent.Closed)
            {
                _subscribers.Clear();
            }

            return snapshot;
        }
    }

    /// <summary>
    /// Marks the lifecycle coordinator closed and clears all subscribers without throwing.
    /// Idempotent across repeated calls.
    /// </summary>
    public void Dispose()
    {
        lock (_lock)
        {
            if (_isClosed && _closedAccepted)
            {
                return;
            }

            _closingPublished = true;
            _closedAccepted = true;
            Volatile.Write(ref _isClosed, true);
            _subscribers.Clear();
        }
    }

    private sealed class Subscription(
        Lock syncRoot,
        List<Action<HostWindowLifecycleEvent>> subscribers,
        Action<HostWindowLifecycleEvent> handler) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                lock (syncRoot)
                {
                    _ = subscribers.Remove(handler);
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

/// <summary>
/// Typed, zero-SDK macOS desktop window handle context retrieved via
/// <see cref="IBridgeHostContext.TryGetHostExtension{TExtension}"/> (<c>M9.0</c> <c>D4</c>).
/// </summary>
/// <remarks>
/// Handles are borrowed, window-scoped values valid only while the owning window has not reached
/// <see cref="HostWindowLifecycleEvent.Closed"/>.
/// </remarks>
public interface IMacOsWindowContext
{
    /// <summary>Borrowed AppKit <c>NSWindow*</c> pointer (or <c>0</c> when headless/detached).</summary>
    nint NsWindowHandle { get; }

    /// <summary>Borrowed AppKit content <c>NSView*</c> pointer (or <c>0</c> when headless/detached).</summary>
    nint NsViewHandle { get; }

    /// <summary>Monotonic window generation distinguishing recycled OS window pointers.</summary>
    long WindowGeneration { get; }
}

/// <summary>
/// Typed, zero-SDK Windows desktop window handle context retrieved via
/// <see cref="IBridgeHostContext.TryGetHostExtension{TExtension}"/> (<c>M9.0</c> <c>D4</c>).
/// </summary>
/// <remarks>
/// Handles are borrowed, window-scoped values valid only on the owning UI thread prior to
/// <see cref="HostWindowLifecycleEvent.Closed"/>.
/// </remarks>
public interface IWindowsHostContext
{
    /// <summary>Borrowed Win32 <c>HWND</c> handle (or <c>0</c> when headless/detached).</summary>
    nint Hwnd { get; }

    /// <summary>Borrowed Win32 module <c>HINSTANCE</c> handle (or <c>0</c> when unavailable).</summary>
    nint HInstance { get; }

    /// <summary>Monotonic window generation distinguishing recycled <c>HWND</c> values.</summary>
    long WindowGeneration { get; }
}

/// <summary>
/// Active Linux desktop display server protocol reported by <see cref="ILinuxHostContext"/> (<c>M9.0</c> <c>D4</c>).
/// </summary>
public enum LinuxDisplayBackend : byte
{
    /// <summary>No live display server attached (headless or unsupported environment).</summary>
    None = 0,

    /// <summary>Wayland session (<c>PrimaryHandle = wl_surface*</c>, <c>DisplayHandle = wl_display*</c>).</summary>
    Wayland = 1,

    /// <summary>X11 session (<c>PrimaryHandle = integer Window XID</c>, <c>DisplayHandle = Display*</c>).</summary>
    X11 = 2,
}

/// <summary>
/// Typed, zero-SDK Linux desktop window handle context retrieved via
/// <see cref="IBridgeHostContext.TryGetHostExtension{TExtension}"/> (<c>M9.0</c> <c>D4</c>).
/// </summary>
/// <remarks>
/// Callers must check <see cref="Backend"/> before interpreting <see cref="PrimaryHandle"/> and
/// <see cref="DisplayHandle"/>, and must check <see cref="SupportsNativeViewEmbedding"/> before
/// assuming child native-view embedding (Wayland compositors may report <c>false</c> while services
/// remain fully usable).
/// </remarks>
public interface ILinuxHostContext
{
    /// <summary>Active display server protocol (<see cref="LinuxDisplayBackend.Wayland"/>, <see cref="LinuxDisplayBackend.X11"/>, or <see cref="LinuxDisplayBackend.None"/>).</summary>
    LinuxDisplayBackend Backend { get; }

    /// <summary>
    /// Borrowed primary surface handle (<c>wl_surface*</c> on Wayland, integer X11 <c>Window</c> XID on X11,
    /// or <c>0</c> when headless). Never dereference an X11 XID.
    /// </summary>
    nint PrimaryHandle { get; }

    /// <summary>Borrowed display connection pointer (<c>wl_display*</c> on Wayland, <c>Display*</c> on X11, or <c>0</c>).</summary>
    nint DisplayHandle { get; }

    /// <summary>Monotonic window generation distinguishing recycled OS handles/XIDs.</summary>
    long WindowGeneration { get; }

    /// <summary>True when this display backend supports native child-view embedding for <c>&lt;NativeView&gt;</c>.</summary>
    bool SupportsNativeViewEmbedding { get; }
}
