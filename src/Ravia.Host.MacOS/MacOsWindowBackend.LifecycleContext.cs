using Ravia.Bridge;

namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsWindowBackend
{
    private const float DpiChangeEpsilon = 0.0001f;
    private static long s_nextWindowGeneration;

    private readonly long _windowGeneration = AllocateNextWindowGeneration();
    private readonly HostWindowLifecycleCoordinator _lifecycle;
    private readonly MacOsWindowContextSnapshot _macOsWindowContext;

    internal long WindowGeneration => _windowGeneration;

    internal HostWindowLifecycleCoordinator Lifecycle => _lifecycle;

    internal IMacOsWindowContext MacOsWindowContext => _macOsWindowContext;

    public bool HasPendingMainThreadActions => Volatile.Read(ref _hasPendingMainThreadActions) != 0;

    internal static long AllocateNextWindowGeneration() => Interlocked.Increment(ref s_nextWindowGeneration);

    private static void PopAutoreleasePool(nint pool) => ObjCRuntime.AutoreleasePoolPop(pool);

    /// <summary>
    /// Begins window teardown before scene unmount and presentation disposal (<c>M9.1D</c> <c>D4.2</c>):
    /// rejects new UI-thread posts, cancels the window's <see cref="IBridgeHostContext.ShutdownToken"/>,
    /// and publishes single-shot <see cref="HostWindowLifecycleEvent.Closing"/> while native OS handles
    /// remain valid through Step 4 presentation teardown.
    /// </summary>
    public void BeginClosing()
    {
        _shouldClose = true;
        TryCancelShutdownToken();
        lock (_mainThreadQueueLock)
        {
            _mainThreadActions?.Clear();
            Volatile.Write(ref _hasPendingMainThreadActions, 0);
        }

        try
        {
            EndRelativePointer();
        }
        finally
        {
            try
            {
                _ = _lifecycle.Publish(HostWindowLifecycleEvent.Closing);
            }
            finally
            {
                PostWakeup();
            }
        }
    }

    internal void PublishLifecycleEvent(HostWindowLifecycleEvent evt) =>
        _ = _lifecycle.Publish(evt);

    internal void PublishDpiChangedIfNeeded(float previousDpiScale, float currentDpiScale)
    {
        if (MathF.Abs(previousDpiScale - currentDpiScale) > DpiChangeEpsilon)
        {
            _ = _lifecycle.Publish(HostWindowLifecycleEvent.DpiChanged);
        }
    }

    internal static MacOsWindowContextSnapshot CreateContextSnapshotForTesting(
        Func<nint> getWindow,
        Func<nint> getView,
        HostWindowLifecycleCoordinator lifecycle) =>
        new(getWindow, getView, lifecycle);

    /// <summary>
    /// Borrowed, window-scoped <see cref="IMacOsWindowContext"/> snapshot that zeroes handles
    /// strictly when <see cref="IHostWindowLifecycle.IsClosed"/> becomes <c>true</c> (<c>M9.1D</c> <c>D4.2</c>).
    /// </summary>
    internal sealed class MacOsWindowContextSnapshot : IMacOsWindowContext
    {
        private readonly Func<nint> _getWindow;
        private readonly Func<nint> _getView;
        private readonly IHostWindowLifecycle _lifecycle;

        internal MacOsWindowContextSnapshot(MacOsWindowBackend owner)
            : this(() => owner._window, () => owner._view, owner._lifecycle)
        {
        }

        internal MacOsWindowContextSnapshot(
            Func<nint> getWindow,
            Func<nint> getView,
            IHostWindowLifecycle lifecycle)
        {
            _getWindow = getWindow;
            _getView = getView;
            _lifecycle = lifecycle;
        }

        public nint NsWindowHandle => _lifecycle.IsClosed ? 0 : _getWindow();

        public nint NsViewHandle => _lifecycle.IsClosed ? 0 : _getView();

        public long WindowGeneration => _lifecycle.WindowGeneration;
    }
}
