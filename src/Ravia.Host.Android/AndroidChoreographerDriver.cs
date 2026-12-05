using System.Diagnostics;
using Android.OS;
using Android.Views;

namespace Ravia.Host.Android;

/// <summary>
/// Demand-driven <see cref="Choreographer.IFrameCallback"/> scheduler posting a single next-frame
/// callback strictly while <see cref="FrameLoopController.IsDirty"/> or
/// <see cref="FrameLoopController.HasActiveAnimations"/> is true (0.0% idle CPU on Android, with
/// one-shot <see cref="Handler.PostDelayed(Java.Lang.IRunnable, long)"/> wakeup for armed long-press gestures).
/// </summary>
internal sealed class AndroidChoreographerDriver : Java.Lang.Object, Choreographer.IFrameCallback
{
    private readonly FrameLoopController _controller;
    private readonly Handler? _mainHandler;
    private readonly Java.Lang.Runnable _gestureTimerRunnable;
    private bool _frameScheduled;
    private bool _gestureTimerPosted;
    private long _gestureTimerStartTicks;
    private long _lastFrameNanos;
    private bool _disposed;

    public AndroidChoreographerDriver(FrameLoopController controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        _controller = controller;
        _mainHandler = Looper.MainLooper is { } looper ? new Handler(looper) : null;
        _gestureTimerRunnable = new Java.Lang.Runnable(OnGestureTimerFired);
    }

    public void RequestFrame()
    {
        if (_disposed || _frameScheduled)
        {
            return;
        }

        _frameScheduled = true;
        Choreographer.Instance?.PostFrameCallback(this);
    }

    public void SyncGestureTimer()
    {
        if (_disposed || _mainHandler is null)
        {
            return;
        }

        float delay = _controller.NextGestureTimerDelaySeconds;
        if (delay < 0f)
        {
            CancelGestureTimer();
            return;
        }

        if (!_gestureTimerPosted)
        {
            _gestureTimerPosted = true;
            _gestureTimerStartTicks = Stopwatch.GetTimestamp();
            long delayMs = Math.Max(5L, (long)Math.Ceiling(delay * 1000.0));
            _ = _mainHandler.PostDelayed(_gestureTimerRunnable, delayMs);
        }
    }

    public void Pause()
    {
        if (_disposed)
        {
            return;
        }

        CancelGestureTimer();
        if (!_frameScheduled)
        {
            return;
        }

        _frameScheduled = false;
        _lastFrameNanos = 0;
        Choreographer.Instance?.RemoveFrameCallback(this);
    }

    private void OnGestureTimerFired()
    {
        _gestureTimerPosted = false;
        if (_disposed)
        {
            return;
        }

        float elapsed = (float)Stopwatch.GetElapsedTime(_gestureTimerStartTicks).TotalSeconds;
        if (_controller.TickGestureTimers(elapsed) || _controller.IsDirty)
        {
            RequestFrame();
        }

        SyncGestureTimer();
    }

    private void CancelGestureTimer()
    {
        if (_gestureTimerPosted)
        {
            _gestureTimerPosted = false;
            _mainHandler?.RemoveCallbacks(_gestureTimerRunnable);
        }
    }

    public void DoFrame(long frameTimeNanos)
    {
        _frameScheduled = false;
        if (_disposed)
        {
            return;
        }

        if (_lastFrameNanos > 0)
        {
            float dt = (float)Math.Clamp((frameTimeNanos - _lastFrameNanos) * 1e-9, 0.0, 0.05);
            if (_controller.HasActiveAnimations)
            {
                _ = _controller.TickAnimations(dt);
            }

            _ = _controller.TickGestureTimers(dt);
        }

        _lastFrameNanos = frameTimeNanos;
        _ = _controller.StepIfDirty();

        if (_controller.IsDirty || _controller.HasActiveAnimations)
        {
            RequestFrame();
        }
        else
        {
            _lastFrameNanos = 0;
            SyncGestureTimer();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            Pause();
            _gestureTimerRunnable.Dispose();
            _mainHandler?.Dispose();
            _disposed = true;
        }

        base.Dispose(disposing);
    }
}
