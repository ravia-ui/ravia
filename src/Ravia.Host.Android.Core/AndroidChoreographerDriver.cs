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
internal sealed class AndroidChoreographerDriver : Java.Lang.Object
{
    private sealed class FrameCallback(AndroidChoreographerDriver owner) : Java.Lang.Object, Choreographer.IFrameCallback
    {
        public void DoFrame(long frameTimeNanos)
        {
            if (ReferenceEquals(owner._callback, this)) owner.DoFrame(frameTimeNanos);
        }
    }

    private FrameCallback _callback;
    private void ReplaceCallback()
    {
        Pause();
        // The old callback is not disposed: Choreographer may already have extracted it into the current frame, and calling it
        // without its .NET peer recurses until the stack overflows. It ignores calls once it is replaced.
        _callback = new FrameCallback(this);
    }

    private readonly FrameLoopController _controller;
    private readonly Handler? _mainHandler;
    private readonly Java.Lang.Runnable _gestureTimerRunnable;
    private bool _frameScheduled;
    // Choreographer can drop a callback without a word; the watch notices and posts it again.
    private readonly Java.Lang.Runnable _deliveryCheck;
    private FrameDeliveryWatch _delivery;
    private bool _gestureTimerPosted;
    private long _gestureTimerStartTicks;
    private long _lastFrameNanos;
    private bool _disposed;

    public AndroidChoreographerDriver(FrameLoopController controller, Func<bool>? eligible = null)
    {
        ArgumentNullException.ThrowIfNull(controller);
        _controller = controller;
        _callback = new FrameCallback(this);
        controller.AttachmentChanged = ReplaceCallback;
        _mainHandler = Looper.MainLooper is { } looper ? new Handler(looper) : null;
        _armRecovery = new Java.Lang.Runnable(ArmRecovery);
        _deliveryCheck = new Java.Lang.Runnable(OnDeliveryCheck);
        _gestureTimerRunnable = new Java.Lang.Runnable(OnGestureTimerFired);
        controller.Recovery.Bind(RequestRecoveryFrame, Pause, eligible ?? IsEligible);
        controller.IsolationChanged += OnIsolationChanged;
    }

    private bool IsEligible() => !_disposed && _controller.SurfaceEligible;

    private void OnIsolationChanged()
    {
        if (_controller.IsSurfaceIsolated) Pause();
    }

    private long _recoveryTicket;
    private readonly Java.Lang.Runnable _armRecovery;
    private bool _arming;

    private void RequestRecoveryFrame(long ticket, long due)
    {
        if (_disposed || ticket != _controller.Recovery.Ticket || !_controller.Recovery.Eligible) return;
        _recoveryTicket = ticket;
        // Choreographer may already have extracted a cancelled callback into this frame.
        // Leave that delivery inert until the main Looper returns from the entire batch.
        _arming = true;
        if (_mainHandler is null || !_mainHandler.Post(_armRecovery)) ArmRecovery();
    }

    private void ArmRecovery()
    {
        _arming = false;
        if (_disposed || _recoveryTicket == 0 || _recoveryTicket != _controller.Recovery.Ticket ||
            !_controller.Recovery.Eligible) return;
        int delay = _controller.Recovery.DelayMilliseconds;
        PostFrame(delay);
    }

    private void PostFrame(int delayMilliseconds)
    {
        // A callback Choreographer skipped may still sit in its queue; posted twice, it would run two frames at once.
        if (_frameScheduled) Choreographer.Instance?.RemoveFrameCallback(_callback);
        _frameScheduled = true;
        if (delayMilliseconds > 0) Choreographer.Instance?.PostFrameCallbackDelayed(_callback, delayMilliseconds);
        else Choreographer.Instance?.PostFrameCallback(_callback);
        if (_mainHandler is null) return;
        long check = _delivery.Posted(System.Environment.TickCount64, delayMilliseconds);
        if (check > 0) _ = _mainHandler.PostDelayed(_deliveryCheck, check);
    }

    private void OnDeliveryCheck()
    {
        if (_disposed) return;
        if (!_delivery.Check(System.Environment.TickCount64, out long next))
        {
            if (next > 0) _ = _mainHandler?.PostDelayed(_deliveryCheck, next);
            return;
        }

        if (_recoveryTicket == 0 && !_controller.OrdinaryFrameAllowed)
        {
            Pause();
            return;
        }

        PostFrame(0);
    }

    public void RequestFrame()
    {
        if (!_controller.OrdinaryFrameAllowed) return;
        if (_disposed || _frameScheduled)
        {
            return;
        }

        PostFrame(0);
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
        _recoveryTicket = 0;
        if (_disposed)
        {
            return;
        }

        if (_arming)
        {
            _arming = false;
            _mainHandler?.RemoveCallbacks(_armRecovery);
        }

        CancelGestureTimer();
        if (_delivery.Cancelled()) _mainHandler?.RemoveCallbacks(_deliveryCheck);
        if (!_frameScheduled)
        {
            return;
        }

        _frameScheduled = false;
        _lastFrameNanos = 0;
        Choreographer.Instance?.RemoveFrameCallback(_callback);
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
        if (_arming || !_frameScheduled) return;
        _frameScheduled = false;
        _delivery.Delivered();
        if (_disposed)
        {
            return;
        }

        long ticket = _recoveryTicket;
        if (ticket != 0)
        {
            _recoveryTicket = 0;
            _controller.StepScheduledFrame(ticket);
            if (_controller.Recovery.Ticket == ticket && _controller.Recovery.Eligible)
                RequestRecoveryFrame(ticket, _controller.Recovery.Due);
            else if (_controller.IsDirty || _controller.HasActiveAnimations)
                RequestFrame();
            return;
        }

        if (!_controller.OrdinaryFrameAllowed)
        {
            Pause();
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
        if (_recoveryTicket != 0) return;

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
            _controller.IsolationChanged -= OnIsolationChanged;
            _controller.SuspendRecovery();
            _controller.AttachmentChanged = null;
            // _callback is not disposed, for the reason given in ReplaceCallback; DoFrame ignores it from here on.
            _armRecovery.Dispose();
            _deliveryCheck.Dispose();
            _gestureTimerRunnable.Dispose();
            _mainHandler?.Dispose();
            _disposed = true;
        }

        base.Dispose(disposing);
    }
}
