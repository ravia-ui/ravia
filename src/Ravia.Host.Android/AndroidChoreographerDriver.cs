using Android.Views;

namespace Ravia.Host.Android;

/// <summary>
/// Demand-driven <see cref="Choreographer.IFrameCallback"/> scheduler posting a single next-frame
/// callback strictly while <see cref="FrameLoopController.IsDirty"/> or
/// <see cref="FrameLoopController.HasActiveAnimations"/> is true (0.0% idle CPU on Android).
/// </summary>
internal sealed class AndroidChoreographerDriver : Java.Lang.Object, Choreographer.IFrameCallback
{
    private readonly FrameLoopController _controller;
    private bool _frameScheduled;
    private long _lastFrameNanos;
    private bool _disposed;

    public AndroidChoreographerDriver(FrameLoopController controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        _controller = controller;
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

    public void Pause()
    {
        if (_disposed || !_frameScheduled)
        {
            return;
        }

        _frameScheduled = false;
        _lastFrameNanos = 0;
        Choreographer.Instance?.RemoveFrameCallback(this);
    }

    public void DoFrame(long frameTimeNanos)
    {
        _frameScheduled = false;
        if (_disposed)
        {
            return;
        }

        if (_controller.HasActiveAnimations && _lastFrameNanos > 0)
        {
            float dt = (float)Math.Clamp((frameTimeNanos - _lastFrameNanos) * 1e-9, 0.0, 0.05);
            _ = _controller.TickAnimations(dt);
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
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            Pause();
            _disposed = true;
        }

        base.Dispose(disposing);
    }
}
