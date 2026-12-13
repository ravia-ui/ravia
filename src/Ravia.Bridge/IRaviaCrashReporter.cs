namespace Ravia.Bridge;

/// <summary>Severity level for crash reporting breadcrumbs.</summary>
public enum CrashBreadcrumbLevel : byte
{
    /// <summary>Verbose diagnostic breadcrumb.</summary>
    Debug = 0,

    /// <summary>Informational lifecycle or navigation breadcrumb.</summary>
    Info = 1,

    /// <summary>Non-fatal warning breadcrumb (e.g., low memory pressure).</summary>
    Warning = 2,

    /// <summary>Recoverable error breadcrumb.</summary>
    Error = 3,

    /// <summary>Fatal or critical termination breadcrumb.</summary>
    Fatal = 4,
}

/// <summary>Origin subsystem where an exception was intercepted for crash reporting.</summary>
public enum CrashErrorSource : byte
{
    /// <summary>Captured from <see cref="AppDomain.UnhandledException"/>.</summary>
    UnhandledAppDomain = 0,

    /// <summary>Captured from <see cref="TaskScheduler.UnobservedTaskException"/>.</summary>
    UnobservedTask = 1,

    /// <summary>Captured from <c>RaviaUiSynchronizationContext.Post</c>.</summary>
    SynchronizationContext = 2,

    /// <summary>Captured by a Ravia <c>&lt;ErrorBoundary&gt;</c> fault catch.</summary>
    ErrorBoundary = 3,

    /// <summary>Captured from an unhandled <c>RaviaComponent.RunAsync</c> task fault.</summary>
    ComponentRunAsync = 4,

    /// <summary>Captured from a native platform host callback.</summary>
    HostCallback = 5,

    /// <summary>Reported explicitly by application code.</summary>
    Manual = 6,
}

/// <summary>
/// Value-type diagnostic breadcrumb passed by <c>in</c> reference to avoid heap allocation on hot paths.
/// </summary>
public readonly record struct CrashBreadcrumb(
    string Category,
    string Message,
    CrashBreadcrumbLevel Level = CrashBreadcrumbLevel.Info,
    DateTimeOffset TimestampUtc = default);

/// <summary>
/// Value-type context metadata describing where and how a crash exception occurred.
/// </summary>
public readonly record struct CrashReportContext(
    CrashErrorSource Source,
    string? Origin = null,
    bool IsTerminating = false,
    bool Handled = false);

/// <summary>
/// Configuration flags controlling which runtime hooks <c>RaviaCrashHookInstaller</c> wires up.
/// </summary>
public readonly record struct CrashHookOptions(
    bool CaptureAppDomainUnhandled = true,
    bool CaptureUnobservedTasks = true,
    bool CaptureSynchronizationContextFaults = true,
    bool CaptureErrorBoundaryFaults = true,
    bool CaptureComponentRunAsyncFaults = true,
    bool RecordLifecycleBreadcrumbs = true,
    bool RecordMemoryPressureBreadcrumbs = true,
    TimeSpan UnhandledFlushTimeout = default)
{
    /// <summary>Creates default <see cref="CrashHookOptions"/> with all 7 capture and breadcrumb hooks enabled.</summary>
    public CrashHookOptions()
        : this(
            CaptureAppDomainUnhandled: true,
            CaptureUnobservedTasks: true,
            CaptureSynchronizationContextFaults: true,
            CaptureErrorBoundaryFaults: true,
            CaptureComponentRunAsyncFaults: true,
            RecordLifecycleBreadcrumbs: true,
            RecordMemoryPressureBreadcrumbs: true,
            UnhandledFlushTimeout: default)
    {
    }

    /// <summary>Default flush timeout used on terminating crashes (2 seconds).</summary>
    public static readonly TimeSpan DefaultUnhandledFlushTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Effective flush timeout, defaulting to <see cref="DefaultUnhandledFlushTimeout"/> when non-positive.</summary>
    public TimeSpan EffectiveUnhandledFlushTimeout =>
        UnhandledFlushTimeout > TimeSpan.Zero ? UnhandledFlushTimeout : DefaultUnhandledFlushTimeout;
}

/// <summary>
/// Zero-dependency crash reporting seam implemented by application adapters (such as Sentry NativeAOT)
/// or test doubles. When unused, <c>RaviaCrashHookInstaller</c> is never referenced and trims to 0 B.
/// </summary>
public interface IRaviaCrashReporter
{
    /// <summary>True when this reporter actively records exceptions and breadcrumbs.</summary>
    bool IsEnabled { get; }

    /// <summary>Records an intercepted <paramref name="exception"/> with its <paramref name="context"/>.</summary>
    void CaptureException(Exception exception, in CrashReportContext context);

    /// <summary>Appends a lightweight diagnostic <paramref name="breadcrumb"/> to the crash trail.</summary>
    void AddBreadcrumb(in CrashBreadcrumb breadcrumb);

    /// <summary>Sets or clears (when <paramref name="value"/> is <c>null</c>) a structured tag.</summary>
    void SetTag(string key, string? value);

    /// <summary>Sets or clears active user context metadata for subsequent crash reports.</summary>
    void SetUser(string? userId, string? email = null, string? username = null);

    /// <summary>Flushes buffered crash events up to <paramref name="timeout"/> (invoked on terminating crashes).</summary>
    void Flush(TimeSpan timeout);
}
