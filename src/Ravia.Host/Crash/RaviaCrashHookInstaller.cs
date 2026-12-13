using Ravia.Bridge;

namespace Ravia.Host;

/// <summary>
/// Opt-in NativeAOT crash hook installer bridging <see cref="AppDomain.UnhandledException"/>,
/// <see cref="TaskScheduler.UnobservedTaskException"/>, <see cref="RaviaUiSynchronizationContext"/>,
/// <see cref="ComponentHost"/> (<c>&lt;ErrorBoundary&gt;</c> / <c>RunAsync</c>), and
/// <see cref="FrameLoopController"/> lifecycle/memory-pressure breadcrumbs into an <see cref="IRaviaCrashReporter"/>.
/// When <c>UseCrashReporter</c> is never called, this type is unreferenced and trims to <c>0 B</c>.
/// </summary>
public sealed class RaviaCrashHookInstaller : IDisposable
{
    private const int DedupRingSize = 4;

    [ThreadStatic]
    private static bool s_inCapture;

    private readonly Lock _dedupLock = new();
    private readonly WeakReference<Exception>?[] _dedupRing = new WeakReference<Exception>?[DedupRingSize];
    private readonly IRaviaCrashReporter _reporter;
    private readonly CrashHookOptions _options;
    private int _dedupCursor;
    private bool _appDomainAttached;
    private bool _unobservedAttached;
    private RaviaUiSynchronizationContext? _attachedSyncContext;
    private FrameLoopController? _attachedController;
    private ComponentHost? _attachedComponentHost;
    private int _disposed;

    /// <summary>
    /// Installs configured process-level crash hooks routing exceptions and breadcrumbs to <paramref name="reporter"/>.
    /// </summary>
    public RaviaCrashHookInstaller(IRaviaCrashReporter reporter, CrashHookOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(reporter);
        CrashHookOptions resolved = options ?? new CrashHookOptions();
        _reporter = reporter;
        _options = resolved;

        if (reporter.IsEnabled)
        {
            if (resolved.CaptureAppDomainUnhandled)
            {
                AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
                _appDomainAttached = true;
            }

            if (resolved.CaptureUnobservedTasks)
            {
                TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
                _unobservedAttached = true;
            }
        }
    }

    /// <summary>Reporter receiving captured exceptions and breadcrumbs.</summary>
    public IRaviaCrashReporter Reporter => _reporter;

    /// <summary>Configured hook options.</summary>
    public CrashHookOptions Options => _options;

    /// <summary>
    /// Attaches this installer to <paramref name="syncContext"/> via
    /// <see cref="RaviaUiSynchronizationContext.SetCrashErrorSink"/> without clobbering diagnostics.
    /// </summary>
    public void AttachSynchronizationContext(RaviaUiSynchronizationContext? syncContext)
    {
        if (Volatile.Read(ref _disposed) != 0 || !_reporter.IsEnabled || !_options.CaptureSynchronizationContextFaults)
        {
            return;
        }

        _attachedSyncContext = syncContext;
        syncContext?.SetCrashErrorSink(CaptureSyncContextFault);
    }

    /// <summary>
    /// Attaches this installer to <paramref name="controller"/> (and its underlying <see cref="ComponentHost"/>)
    /// for <c>&lt;ErrorBoundary&gt;</c>, <c>RunAsync</c>, lifecycle, and memory-pressure telemetry.
    /// </summary>
    public void AttachController(FrameLoopController? controller)
    {
        if (Volatile.Read(ref _disposed) != 0 || !_reporter.IsEnabled || controller is null)
        {
            return;
        }

        _attachedController = controller;
        controller.AttachCrashReporter(this);
    }

    /// <summary>Attaches directly to a <see cref="ComponentHost"/> via <see cref="ComponentHost.SetCrashErrorSink"/>.</summary>
    public void AttachComponentHost(ComponentHost? host)
    {
        if (Volatile.Read(ref _disposed) != 0 || !_reporter.IsEnabled || host is null)
        {
            return;
        }

        _attachedComponentHost = host;
        host.SetCrashErrorSink(CaptureComponentFault);
    }

    /// <summary>Sink passed to <see cref="ComponentHost.SetCrashErrorSink"/>.</summary>
    public void CaptureComponentFault(Exception exception, string source)
    {
        if (exception is null || Volatile.Read(ref _disposed) != 0 || !_reporter.IsEnabled)
        {
            return;
        }

        CrashErrorSource errorSource;
        bool handled;
        if (source is not null && source.StartsWith("ErrorBoundary", StringComparison.Ordinal))
        {
            if (!_options.CaptureErrorBoundaryFaults)
            {
                return;
            }

            errorSource = CrashErrorSource.ErrorBoundary;
            handled = true;
        }
        else if (source is not null && source.Contains("RunAsync", StringComparison.Ordinal))
        {
            if (!_options.CaptureComponentRunAsyncFaults)
            {
                return;
            }

            errorSource = CrashErrorSource.ComponentRunAsync;
            handled = false;
        }
        else
        {
            if (!_options.CaptureErrorBoundaryFaults && !_options.CaptureComponentRunAsyncFaults)
            {
                return;
            }

            errorSource = CrashErrorSource.HostCallback;
            handled = false;
        }

        if (IsDuplicateOrRecord(exception))
        {
            return;
        }

        var context = new CrashReportContext(errorSource, source, IsTerminating: false, Handled: handled);
        SafeCapture(exception, in context);
    }

    /// <summary>Sink passed to <see cref="RaviaUiSynchronizationContext.SetCrashErrorSink"/>.</summary>
    public void CaptureSyncContextFault(Exception exception, string source)
    {
        if (exception is null ||
            Volatile.Read(ref _disposed) != 0 ||
            !_reporter.IsEnabled ||
            !_options.CaptureSynchronizationContextFaults)
        {
            return;
        }

        if (IsDuplicateOrRecord(exception))
        {
            return;
        }

        var context = new CrashReportContext(
            CrashErrorSource.SynchronizationContext,
            source,
            IsTerminating: false,
            Handled: false);
        SafeCapture(exception, in context);
    }

    /// <summary>Records a zero-GC lifecycle transition breadcrumb when enabled.</summary>
    public void RecordLifecycleBreadcrumb(AppLifecycleState state)
    {
        if (Volatile.Read(ref _disposed) != 0 || !_reporter.IsEnabled || !_options.RecordLifecycleBreadcrumbs)
        {
            return;
        }

        string message = state switch
        {
            AppLifecycleState.Active => "AppLifecycleState.Active",
            AppLifecycleState.Inactive => "AppLifecycleState.Inactive",
            AppLifecycleState.Background => "AppLifecycleState.Background",
            _ => "AppLifecycleState.Unknown",
        };

        var breadcrumb = new CrashBreadcrumb("lifecycle", message, CrashBreadcrumbLevel.Info);
        SafeAddBreadcrumb(in breadcrumb);
    }

    /// <summary>Records a zero-GC memory-pressure breadcrumb when enabled.</summary>
    public void RecordMemoryPressureBreadcrumb(MemoryPressureLevel level)
    {
        if (Volatile.Read(ref _disposed) != 0 || !_reporter.IsEnabled || !_options.RecordMemoryPressureBreadcrumbs)
        {
            return;
        }

        (string message, CrashBreadcrumbLevel severity) = level switch
        {
            MemoryPressureLevel.Warning => ("MemoryPressureLevel.Warning", CrashBreadcrumbLevel.Warning),
            MemoryPressureLevel.Critical => ("MemoryPressureLevel.Critical", CrashBreadcrumbLevel.Error),
            _ => ("MemoryPressureLevel.Normal", CrashBreadcrumbLevel.Info),
        };

        var breadcrumb = new CrashBreadcrumb("memory", message, severity);
        SafeAddBreadcrumb(in breadcrumb);
    }

    /// <summary>
    /// Creates and attaches an opt-in <see cref="RaviaCrashHookInstaller"/> only when
    /// <paramref name="appConfig"/> configured a crash reporter or <paramref name="bridge"/>'s
    /// <see cref="IRaviaBridge.CrashReporter"/> is enabled. Returns <c>null</c> otherwise.
    /// </summary>
    public static RaviaCrashHookInstaller? TryCreateAndAttach(
        RaviaAppConfiguration? appConfig,
        IRaviaBridge? bridge,
        FrameLoopController? controller,
        RaviaUiSynchronizationContext? syncContext = null)
    {
        IRaviaCrashReporter? reporter = bridge?.CrashReporter;
        if (reporter is null || !reporter.IsEnabled)
        {
            return null;
        }

        CrashHookOptions options = appConfig?.CrashReporterFactory is not null
            ? appConfig.CrashHookOptions
            : new CrashHookOptions();

        var installer = new RaviaCrashHookInstaller(reporter, options);
        installer.AttachSynchronizationContext(syncContext);
        installer.AttachController(controller);
        return installer;
    }

    internal void HandleAppDomainUnhandledForTesting(object? exceptionObject, bool isTerminating) =>
        HandleAppDomainUnhandledCore(exceptionObject, isTerminating);

    internal void HandleUnobservedTaskExceptionForTesting(Exception exception) =>
        HandleUnobservedTaskCore(exception);

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_appDomainAttached)
        {
            AppDomain.CurrentDomain.UnhandledException -= OnAppDomainUnhandledException;
            _appDomainAttached = false;
        }

        if (_unobservedAttached)
        {
            TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
            _unobservedAttached = false;
        }

        _attachedSyncContext?.SetCrashErrorSink(null);
        _attachedSyncContext = null;

        _attachedController?.DetachCrashReporter(this);
        _attachedController = null;

        _attachedComponentHost?.SetCrashErrorSink(null);
        _attachedComponentHost = null;
    }

    private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        _ = sender;
        HandleAppDomainUnhandledCore(e.ExceptionObject, e.IsTerminating);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _ = sender;
        HandleUnobservedTaskCore(e.Exception);
    }

    private void HandleAppDomainUnhandledCore(object? exceptionObject, bool isTerminating)
    {
        if (Volatile.Read(ref _disposed) != 0 || !_reporter.IsEnabled || !_options.CaptureAppDomainUnhandled)
        {
            return;
        }

        Exception exception = exceptionObject as Exception
            ?? new Exception(exceptionObject?.ToString() ?? "Non-CLS unhandled exception.");

        if (!IsDuplicateOrRecord(exception))
        {
            var context = new CrashReportContext(
                CrashErrorSource.UnhandledAppDomain,
                "AppDomain.UnhandledException",
                IsTerminating: isTerminating,
                Handled: false);
            SafeCapture(exception, in context);
        }

        if (isTerminating)
        {
            SafeFlush(_options.EffectiveUnhandledFlushTimeout);
        }
    }

    private void HandleUnobservedTaskCore(Exception exception)
    {
        if (exception is null ||
            Volatile.Read(ref _disposed) != 0 ||
            !_reporter.IsEnabled ||
            !_options.CaptureUnobservedTasks)
        {
            return;
        }

        if (IsDuplicateOrRecord(exception))
        {
            return;
        }

        var context = new CrashReportContext(
            CrashErrorSource.UnobservedTask,
            "TaskScheduler.UnobservedTaskException",
            IsTerminating: false,
            Handled: false);
        SafeCapture(exception, in context);
    }

    private bool IsDuplicateOrRecord(Exception exception)
    {
        lock (_dedupLock)
        {
            for (int i = 0; i < DedupRingSize; i++)
            {
                WeakReference<Exception>? slot = _dedupRing[i];
                if (slot is not null &&
                    slot.TryGetTarget(out Exception? existing) &&
                    ReferenceEquals(existing, exception))
                {
                    return true;
                }
            }

            _dedupRing[_dedupCursor] = new WeakReference<Exception>(exception);
            _dedupCursor = (_dedupCursor + 1) & (DedupRingSize - 1);
            return false;
        }
    }

    private void SafeCapture(Exception exception, in CrashReportContext context)
    {
        if (s_inCapture)
        {
            return;
        }

        s_inCapture = true;
        try
        {
            _reporter.CaptureException(exception, in context);
        }
        catch
        {
            // Never let a faulty crash reporter crash or recurse the host.
        }
        finally
        {
            s_inCapture = false;
        }
    }

    private void SafeAddBreadcrumb(in CrashBreadcrumb breadcrumb)
    {
        if (s_inCapture)
        {
            return;
        }

        s_inCapture = true;
        try
        {
            _reporter.AddBreadcrumb(in breadcrumb);
        }
        catch
        {
            // Never let a faulty crash reporter break frame lifecycle transitions.
        }
        finally
        {
            s_inCapture = false;
        }
    }

    private void SafeFlush(TimeSpan timeout)
    {
        try
        {
            _reporter.Flush(timeout);
        }
        catch
        {
            // Never throw during AppDomain termination flush.
        }
    }
}
