namespace Ravia.Host;

/// <summary>A retained Metal layer can change window owners without changing size or losing its GPU device.</summary>
internal struct MobileWindowAttachment(nint window)
{
    internal nint Window { get; private set; } = window;

    internal void Move(nint next, FrameLoopController controller, ViewportMetrics metrics,
        RaviaEmbeddedRuntime? runtime = null, TouchScrollGestureRecognizer? gestures = null)
    {
        if (next == Window) return;
        bool leaving = Window != 0;
        Window = next;
        if (leaving)
        {
            controller.SetSurfaceHidden(true);
            controller.HandleWindowResignKey();
            runtime?.SetPaused(true);
            gestures?.Reset();
        }

        if (next == 0) return;
        if (controller.IsSurfaceAttached) controller.NotifyAttachmentChanged();
        controller.SetSurfaceHidden(false);
        if (runtime is null) controller.ResizeSurface(metrics, force: true);
        else runtime.RefreshWindowMetrics(metrics);
    }
}
