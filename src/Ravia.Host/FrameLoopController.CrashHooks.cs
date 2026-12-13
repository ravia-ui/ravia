namespace Ravia.Host;

public sealed partial class FrameLoopController
{
    private RaviaCrashHookInstaller? _crashHookInstaller;

    /// <summary>
    /// Attaches an opt-in <see cref="RaviaCrashHookInstaller"/> to this controller and its underlying
    /// <see cref="ComponentHost"/> (<see cref="ComponentHost.SetCrashErrorSink"/>) without clobbering
    /// <c>Ravia.Diagnostics</c>. Zero GC overhead on normal render/input frames.
    /// </summary>
    public void AttachCrashReporter(RaviaCrashHookInstaller? installer)
    {
        if (ReferenceEquals(_crashHookInstaller, installer))
        {
            return;
        }

        if (_crashHookInstaller is not null)
        {
            _scene.DiagnosticsComponentHost?.SetCrashErrorSink(null);
        }

        _crashHookInstaller = installer;
        if (installer is not null)
        {
            _scene.DiagnosticsComponentHost?.SetCrashErrorSink(installer.CaptureComponentFault);
        }
    }

    internal void DetachCrashReporter(RaviaCrashHookInstaller installer)
    {
        if (!ReferenceEquals(_crashHookInstaller, installer))
        {
            return;
        }

        _crashHookInstaller = null;
        _scene.DiagnosticsComponentHost?.SetCrashErrorSink(null);
    }

    private void RecordLifecycleCrashBreadcrumb(AppLifecycleState state)
    {
        RaviaCrashHookInstaller? installer = _crashHookInstaller;
        if (installer is not null)
        {
            installer.RecordLifecycleBreadcrumb(state);
        }
    }

    private void RecordMemoryPressureCrashBreadcrumb(MemoryPressureLevel level)
    {
        RaviaCrashHookInstaller? installer = _crashHookInstaller;
        if (installer is not null)
        {
            installer.RecordMemoryPressureBreadcrumb(level);
        }
    }
}
