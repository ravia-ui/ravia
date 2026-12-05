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
    private readonly CADisplayLink _displayLink;
    private NSTimer? _gestureTimer;
    private long _gestureTimerStartTicks;
    private double _lastTimestamp;
    private bool _disposed;

    public IosDisplayLinkDriver(FrameLoopController controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        _controller = controller;
        _displayLink = CADisplayLink.Create(OnVsync);
        _displayLink.Paused = true;
        _displayLink.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
    }

    /// <summary>Wakes the <see cref="CADisplayLink"/> for demand-driven rendering or animation ticks.</summary>
    public void RequestFrame()
    {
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

        _disposed = true;
        CancelGestureTimer();
        _displayLink.Invalidate();
        _displayLink.Dispose();
    }
}
