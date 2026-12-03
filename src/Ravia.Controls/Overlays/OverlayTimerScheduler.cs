namespace Ravia.Controls;

/// <summary>
/// One-shot delayed wakeup scheduler used by <see cref="OverlayController"/> for <c>&lt;Snackbar&gt;</c>
/// auto-dismissal without per-frame polling (preserving 0.0% idle CPU while a snackbar sits static).
/// Inject a deterministic fake in unit tests.
/// </summary>
public interface IOverlayTimerScheduler
{
    /// <summary>
    /// Schedules <paramref name="callback"/> to fire once after <paramref name="delay"/>.
    /// Disposing the returned handle cancels any pending callback.
    /// </summary>
    IDisposable ScheduleOnce(TimeSpan delay, Action callback);
}

/// <summary>
/// Default production <see cref="IOverlayTimerScheduler"/> backed by a single one-shot
/// <see cref="Timer"/> (<see cref="Timeout.InfiniteTimeSpan"/> period) causing 0 GPU frames while idle.
/// </summary>
public sealed class ThreadPoolOverlayTimerScheduler : IOverlayTimerScheduler
{
    /// <summary>Shared stateless singleton instance.</summary>
    public static ThreadPoolOverlayTimerScheduler Instance { get; } = new();

    private ThreadPoolOverlayTimerScheduler()
    {
    }

    /// <inheritdoc />
    public IDisposable ScheduleOnce(TimeSpan delay, Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        TimeSpan clamped = delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
        return new OneShotTimerHandle(clamped, callback);
    }

    private sealed class OneShotTimerHandle : IDisposable
    {
        private Timer? _timer;
        private Action? _callback;

        public OneShotTimerHandle(TimeSpan delay, Action callback)
        {
            _callback = callback;
            _timer = new Timer(OnElapsed, this, delay, Timeout.InfiniteTimeSpan);
        }

        private static void OnElapsed(object? state)
        {
            var self = (OneShotTimerHandle)state!;
            Action? cb = Interlocked.Exchange(ref self._callback, null);
            Timer? timer = Interlocked.Exchange(ref self._timer, null);
            timer?.Dispose();
            cb?.Invoke();
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _callback, null);
            Timer? timer = Interlocked.Exchange(ref _timer, null);
            timer?.Dispose();
        }
    }
}
