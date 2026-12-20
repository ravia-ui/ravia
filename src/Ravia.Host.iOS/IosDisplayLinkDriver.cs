using System.Diagnostics;
using CoreAnimation;

namespace Ravia.Host.iOS;

/// <summary>
/// Demand-driven <see cref="CADisplayLink"/> scheduler that pauses (<c>Paused = true</c>) whenever
/// <see cref="FrameLoopController.IsDirty"/> and <see cref="FrameLoopController.HasActiveAnimations"/>
/// are both false, guaranteeing 0.0% idle CPU on iOS (with one-shot <see cref="NSTimer"/> wakeup for
/// armed long-press gestures).
/// </summary>
internal sealed class IosDisplayLinkDriver : IDisposable
{
    private readonly FrameLoopController _controller;
    private readonly Action<NSTimer> _onRecoveryTimer;
    private CADisplayLink _displayLink;
    private int _attachment;

    private CADisplayLink CreateLink()
    {
        int attachment = ++_attachment;
        var link = CADisplayLink.Create(() =>
        {
            if (attachment == _attachment) OnVsync();
        });
        link.Paused = true;
        link.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
        return link;
    }

    private void ReplaceLink()
    {
        Pause();
        _displayLink.Invalidate();
        _displayLink.Dispose();
        _displayLink = CreateLink();
    }
    private NSTimer? _gestureTimer;
    private long _gestureTimerStartTicks;
    private double _lastTimestamp;
    private bool _disposed;

    public IosDisplayLinkDriver(FrameLoopController controller, Func<bool>? eligible = null)
    {
        ArgumentNullException.ThrowIfNull(controller);
        _controller = controller;
        _onRecoveryTimer = OnRecoveryTimer;
        _displayLink = CreateLink();
        controller.AttachmentChanged = ReplaceLink;
        controller.Recovery.Bind(RequestRecoveryFrame, Pause, eligible ?? IsEligible);
        controller.IsolationChanged += OnIsolationChanged;
    }

    private bool IsEligible() => !_disposed && _controller.SurfaceEligible;

    private void OnIsolationChanged()
    {
        if (_controller.IsSurfaceIsolated) Pause();
    }

    private long _recoveryTicket;

    private void RequestRecoveryFrame(long ticket, long due)
    {
        if (_disposed || ticket != _controller.Recovery.Ticket || !_controller.Recovery.Eligible) return;
        _recoveryTicket = ticket;
        int delay = _controller.Recovery.DelayMilliseconds;
        if (delay == 0)
        {
            _displayLink.Paused = false;
            return;
        }

        _recoveryTimer = NSTimer.CreateScheduledTimer(delay / 1000.0, _onRecoveryTimer);
    }

    private NSTimer? _recoveryTimer;

    private void OnRecoveryTimer(NSTimer timer)
    {
        if (timer != _recoveryTimer) return;
        _recoveryTimer = null;
        timer.Dispose();
        if (!_disposed && _recoveryTicket != 0 && _recoveryTicket == _controller.Recovery.Ticket)
            _displayLink.Paused = false;
    }

    /// <summary>Wakes the <see cref="CADisplayLink"/> for demand-driven rendering or animation ticks.</summary>
    public void RequestFrame()
    {
        if (!_controller.OrdinaryFrameAllowed) return;
        if (_disposed)
        {
            return;
        }

        if (_displayLink.Paused)
        {
            _lastTimestamp = 0;
            _displayLink.Paused = false;
        }
    }

    /// <summary>Arms or cancels a one-shot <see cref="NSTimer"/> for demand-driven gesture timers (0.0% idle CPU).</summary>
    public void SyncGestureTimer()
    {
        if (_disposed)
        {
            return;
        }

        float delay = _controller.NextGestureTimerDelaySeconds;
        if (delay < 0f)
        {
            CancelGestureTimer();
            return;
        }

        if (_gestureTimer is null)
        {
            _gestureTimerStartTicks = Stopwatch.GetTimestamp();
            _gestureTimer = NSTimer.CreateScheduledTimer(Math.Max(0.005, delay), OnGestureTimerFired);
        }
    }

    /// <summary>Pauses vsync delivery immediately (e.g., when entering background).</summary>
    public void Pause()
    {
        _recoveryTicket = 0;
        _recoveryTimer?.Invalidate();
        _recoveryTimer?.Dispose();
        _recoveryTimer = null;
        if (!_disposed)
        {
            _displayLink.Paused = true;
            _lastTimestamp = 0;
            CancelGestureTimer();
        }
    }

    private void OnGestureTimerFired(NSTimer timer)
    {
        _ = timer;
        CancelGestureTimer();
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
        if (_gestureTimer is not null)
        {
            _gestureTimer.Invalidate();
            _gestureTimer.Dispose();
            _gestureTimer = null;
        }
    }

    private void OnVsync()
    {
        if (_disposed)
        {
            return;
        }

        long ticket = _recoveryTicket;
        if (ticket != 0)
        {
            _recoveryTicket = 0;
            _displayLink.Paused = true;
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

        double now = _displayLink.Timestamp;
        if (_lastTimestamp > 0)
        {
            float dt = (float)Math.Clamp(now - _lastTimestamp, 0.0, 0.05);
            if (_controller.HasActiveAnimations)
            {
                _ = _controller.TickAnimations(dt);
            }

            _ = _controller.TickGestureTimers(dt);
        }

        _lastTimestamp = now;
        _ = _controller.StepIfDirty();
        if (_recoveryTicket != 0) return;

        if (!_controller.IsDirty && !_controller.HasActiveAnimations)
        {
            _displayLink.Paused = true;
            _lastTimestamp = 0;
            SyncGestureTimer();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _controller.IsolationChanged -= OnIsolationChanged;
        _controller.AttachmentChanged = null;
        _controller.SuspendRecovery();
        _disposed = true;
        CancelGestureTimer();
        _displayLink.Invalidate();
        _displayLink.Dispose();
    }
}
