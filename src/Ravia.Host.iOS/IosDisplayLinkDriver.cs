using CoreAnimation;

namespace Ravia.Host.iOS;

/// <summary>
/// Demand-driven <see cref="CADisplayLink"/> scheduler that pauses (<c>Paused = true</c>) whenever
/// <see cref="FrameLoopController.IsDirty"/> and <see cref="FrameLoopController.HasActiveAnimations"/>
/// are both false, guaranteeing 0.0% idle CPU on iOS.
/// </summary>
internal sealed class IosDisplayLinkDriver : IDisposable
{
    private readonly FrameLoopController _controller;
    private readonly CADisplayLink _displayLink;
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

    /// <summary>Pauses vsync delivery immediately (e.g., when entering background).</summary>
    public void Pause()
    {
        if (!_disposed)
        {
            _displayLink.Paused = true;
            _lastTimestamp = 0;
        }
    }

    private void OnVsync()
    {
        if (_disposed)
        {
            return;
        }

        double now = _displayLink.Timestamp;
        if (_controller.HasActiveAnimations && _lastTimestamp > 0)
        {
            float dt = (float)Math.Clamp(now - _lastTimestamp, 0.0, 0.05);
            _ = _controller.TickAnimations(dt);
        }

        _lastTimestamp = now;
        _ = _controller.StepIfDirty();

        if (!_controller.IsDirty && !_controller.HasActiveAnimations)
        {
            _displayLink.Paused = true;
            _lastTimestamp = 0;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _displayLink.Invalidate();
        _displayLink.Dispose();
    }
}
