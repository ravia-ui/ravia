using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Ravia.Bridge;

/// <summary>Category of OS-scheduled background task execution.</summary>
public enum BackgroundTaskKind : byte
{
    /// <summary>Short periodic or deferred refresh (maps to iOS <c>BGAppRefreshTaskRequest</c> / Android <c>JobScheduler</c>).</summary>
    AppRefresh = 0,

    /// <summary>Longer maintenance or sync processing (maps to iOS <c>BGProcessingTaskRequest</c> / Android <c>JobScheduler</c>).</summary>
    Processing = 1,
}

/// <summary>Outcome status of <see cref="IBackgroundTasks.ScheduleAsync"/>.</summary>
public enum BackgroundTaskScheduleStatus : byte
{
    /// <summary>The OS accepted and queued the background task request.</summary>
    Scheduled = 0,

    /// <summary>Background task scheduling is unavailable on this host (e.g., iOS Simulator or desktop macOS).</summary>
    Unavailable = 1,

    /// <summary>The OS denied scheduling (e.g., missing iOS <c>BGTaskSchedulerPermittedIdentifiers</c> or Background App Refresh disabled).</summary>
    NotPermitted = 2,

    /// <summary>The OS rejected the request due to too many pending background tasks/jobs for this app UID.</summary>
    TooManyPending = 3,

    /// <summary>The <see cref="BackgroundTaskRequest"/> failed validation (empty TaskId, negative delay, or periodic interval &lt; 15 min).</summary>
    InvalidRequest = 4,

    /// <summary>The OS returned an unexpected failure while submitting the request.</summary>
    Failed = 5,
}

/// <summary>Execution result returned by an <see cref="IBackgroundTaskHandler"/>.</summary>
public enum BackgroundTaskExecutionResult : byte
{
    /// <summary>Task completed successfully and should not be retried.</summary>
    Completed = 0,

    /// <summary>Task encountered a transient failure or OS expiration and requests OS backoff retry.</summary>
    Retry = 1,

    /// <summary>Task failed permanently and should not be rescheduled.</summary>
    Failed = 2,
}

/// <summary>
/// OS execution constraints for a scheduled background task.
/// </summary>
public readonly record struct BackgroundTaskConstraints(
    bool RequiresNetwork = false,
    bool RequiresUnmeteredNetwork = false,
    bool RequiresCharging = false,
    bool RequiresBatteryNotLow = false,
    bool RequiresDeviceIdle = false);

/// <summary>
/// Request describing a deferred or periodic OS background task.
/// </summary>
public readonly record struct BackgroundTaskRequest(
    string TaskId,
    BackgroundTaskKind Kind = BackgroundTaskKind.AppRefresh,
    TimeSpan MinimumDelay = default,
    TimeSpan? PeriodicInterval = null,
    BackgroundTaskConstraints Constraints = default,
    bool PersistAcrossReboot = false,
    IReadOnlyDictionary<string, string>? Metadata = null)
{
    /// <summary>Minimum supported periodic background interval across mobile OS schedulers (15 minutes).</summary>
    public static readonly TimeSpan MinPeriodicInterval = TimeSpan.FromMinutes(15);

    /// <summary>Validates this request, returning <c>false</c> with a diagnostic message when invalid.</summary>
    public bool TryValidate([MaybeNullWhen(true)] out string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(TaskId))
        {
            errorMessage = "Background task TaskId must be non-empty.";
            return false;
        }

        if (MinimumDelay < TimeSpan.Zero)
        {
            errorMessage = "Background task MinimumDelay cannot be negative.";
            return false;
        }

        if (PeriodicInterval.HasValue && PeriodicInterval.Value < MinPeriodicInterval)
        {
            errorMessage = $"Background task PeriodicInterval must be at least {MinPeriodicInterval.TotalMinutes:0} minutes.";
            return false;
        }

        errorMessage = null;
        return true;
    }
}

/// <summary>Result returned by <see cref="IBackgroundTasks.ScheduleAsync"/>.</summary>
public readonly record struct BackgroundTaskScheduleResult(
    BackgroundTaskScheduleStatus Status,
    string? ErrorMessage = null)
{
    /// <summary>True when <see cref="Status"/> is <see cref="BackgroundTaskScheduleStatus.Scheduled"/>.</summary>
    public bool IsScheduled => Status == BackgroundTaskScheduleStatus.Scheduled;
}

/// <summary>
/// Execution context delivered to an <see cref="IBackgroundTaskHandler"/> during both foreground-active
/// and cold post-eviction headless background wakeups.
/// </summary>
public sealed class BackgroundTaskContext
{
    private static readonly IReadOnlyDictionary<string, string> s_emptyMetadata =
        new Dictionary<string, string>(0, StringComparer.Ordinal);

    private readonly Lock _resolveLock = new();
    private readonly Func<IRaviaBridge>? _bridgeFactory;
    private readonly Func<IServiceProvider>? _servicesFactory;
    private readonly Func<(IRaviaBridge Bridge, IServiceProvider Services)>? _headlessPairFactory;
    private IRaviaBridge? _bridge;
    private IServiceProvider? _services;

    /// <summary>Creates a <see cref="BackgroundTaskContext"/> with optional lazy bridge/service factories.</summary>
    public BackgroundTaskContext(
        string taskId,
        BackgroundTaskKind kind,
        IReadOnlyDictionary<string, string>? metadata = null,
        IRaviaBridge? bridge = null,
        IServiceProvider? services = null,
        Func<IRaviaBridge>? bridgeFactory = null,
        Func<IServiceProvider>? servicesFactory = null,
        Func<(IRaviaBridge Bridge, IServiceProvider Services)>? headlessFactory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        TaskId = taskId;
        Kind = kind;
        Metadata = metadata ?? s_emptyMetadata;
        _bridge = bridge;
        _services = services;
        _bridgeFactory = bridgeFactory;
        _servicesFactory = servicesFactory;
        _headlessPairFactory = headlessFactory;
    }

    /// <summary>Identifier of the executing background task.</summary>
    public string TaskId { get; }

    /// <summary>Category of the executing background task.</summary>
    public BackgroundTaskKind Kind { get; }

    /// <summary>Optional string metadata propagated from the original <see cref="BackgroundTaskRequest"/>.</summary>
    public IReadOnlyDictionary<string, string> Metadata { get; }

    /// <summary>
    /// Lazily resolves the active UI <see cref="IRaviaBridge"/> if mounted, or a headless platform/app
    /// <see cref="IRaviaBridge"/> so cold post-eviction wakeups with zero UI never receive <c>null</c>.
    /// </summary>
    public IRaviaBridge Bridge
    {
        get
        {
            IRaviaBridge? existing = Volatile.Read(ref _bridge);
            if (existing is not null)
            {
                return existing;
            }

            lock (_resolveLock)
            {
                if (_bridge is not null)
                {
                    return _bridge;
                }

                if (_headlessPairFactory is not null)
                {
                    (IRaviaBridge b, IServiceProvider s) = _headlessPairFactory();
                    _bridge = b ?? RaviaBridgeServices.Empty;
                    _services ??= s;
                    return _bridge;
                }

                if (_bridgeFactory is not null)
                {
                    _bridge = _bridgeFactory() ?? RaviaBridgeServices.Empty;
                    return _bridge;
                }

                (IRaviaBridge resolvedBridge, IServiceProvider resolvedServices) =
                    BackgroundTaskHandlerRegistry.ResolveHeadlessServices();
                _bridge = resolvedBridge;
                _services ??= resolvedServices;
                return _bridge;
            }
        }
    }

    /// <summary>
    /// Lazily resolves the active <see cref="IServiceProvider"/> if mounted, or an app-registered
    /// headless service provider (falling back to an empty provider).
    /// </summary>
    public IServiceProvider Services
    {
        get
        {
            IServiceProvider? existing = Volatile.Read(ref _services);
            if (existing is not null)
            {
                return existing;
            }

            lock (_resolveLock)
            {
                if (_services is not null)
                {
                    return _services;
                }

                if (_headlessPairFactory is not null)
                {
                    (IRaviaBridge b, IServiceProvider s) = _headlessPairFactory();
                    _bridge ??= b;
                    _services = s;
                    return _services;
                }

                if (_servicesFactory is not null)
                {
                    _services = _servicesFactory();
                    return _services;
                }

                (IRaviaBridge resolvedBridge, IServiceProvider resolvedServices) =
                    BackgroundTaskHandlerRegistry.ResolveHeadlessServices();
                _bridge ??= resolvedBridge;
                _services = resolvedServices;
                return _services;
            }
        }
    }
}

/// <summary>Cooperative async handler executed when an OS background task fires.</summary>
public interface IBackgroundTaskHandler
{
    /// <summary>Executes the background work cooperatively honoring <paramref name="cancellationToken"/> on OS expiration.</summary>
    ValueTask<BackgroundTaskExecutionResult> ExecuteAsync(
        BackgroundTaskContext context,
        CancellationToken cancellationToken);
}

/// <summary>Registry mapping background task identifiers to <see cref="IBackgroundTaskHandler"/> instances.</summary>
public interface IBackgroundTaskRegistry
{
    /// <summary>Registers a handler object for <paramref name="taskId"/>.</summary>
    void RegisterHandler(string taskId, IBackgroundTaskHandler handler);

    /// <summary>Registers a delegate handler for <paramref name="taskId"/>.</summary>
    void RegisterHandler(
        string taskId,
        Func<BackgroundTaskContext, CancellationToken, ValueTask<BackgroundTaskExecutionResult>> handler);

    /// <summary>Unregisters the handler for <paramref name="taskId"/>, returning <c>true</c> if one existed.</summary>
    bool UnregisterHandler(string taskId);

    /// <summary>Attempts to retrieve the handler registered for <paramref name="taskId"/>.</summary>
    bool TryGetHandler(string taskId, [MaybeNullWhen(false)] out IBackgroundTaskHandler handler);

    /// <summary>Returns a snapshot of all currently registered background task IDs.</summary>
    IReadOnlyList<string> GetRegisteredTaskIds();
}

/// <summary>
/// Cross-platform OS background task scheduler (<c>BGTaskScheduler</c> on iOS, built-in <c>JobScheduler</c>
/// on Android, graceful <c>IsSupported == false</c> on macOS).
/// </summary>
public interface IBackgroundTasks : IBackgroundTaskRegistry
{
    /// <summary>True when OS background task scheduling is available on this host.</summary>
    bool IsSupported { get; }

    /// <summary>Submits a deferred or periodic background task request to the OS scheduler.</summary>
    ValueTask<BackgroundTaskScheduleResult> ScheduleAsync(
        BackgroundTaskRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Cancels a pending background task matching <paramref name="taskId"/>.</summary>
    ValueTask<bool> CancelAsync(string taskId, CancellationToken cancellationToken = default);

    /// <summary>Cancels all Ravia-owned pending background tasks without touching non-Ravia host jobs.</summary>
    ValueTask CancelAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns the task IDs of all pending Ravia-owned background tasks known to the scheduler.</summary>
    ValueTask<IReadOnlyList<string>> GetPendingTaskIdsAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Process-wide, thread-safe <see cref="IBackgroundTaskRegistry"/> enabling cold post-eviction background
/// wakeups (Android <c>JobService</c> with zero <c>Activity</c>, iOS headless <c>BGTaskScheduler</c> launch)
/// via <c>[ModuleInitializer]</c>, <c>Application.OnCreate</c>, or <c>IosRaviaAppDelegate.FinishedLaunching</c>.
/// </summary>
public sealed class BackgroundTaskHandlerRegistry : IBackgroundTaskRegistry
{
    private sealed class DelegateBackgroundTaskHandler(
        Func<BackgroundTaskContext, CancellationToken, ValueTask<BackgroundTaskExecutionResult>> handler)
        : IBackgroundTaskHandler
    {
        public ValueTask<BackgroundTaskExecutionResult> ExecuteAsync(
            BackgroundTaskContext context,
            CancellationToken cancellationToken) =>
            handler(context, cancellationToken);
    }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        internal static readonly EmptyServiceProvider Instance = new();
        public object? GetService(Type serviceType) => null;
    }

    private static readonly Lock s_serviceLock = new();
    private static Func<(IRaviaBridge Bridge, IServiceProvider Services)>? s_headlessServiceFactory;
    private static WeakReference<IRaviaBridge>? s_activeBridge;
    private static WeakReference<IServiceProvider>? s_activeServices;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, IBackgroundTaskHandler> _handlers = new(StringComparer.Ordinal);

    /// <summary>Process-wide default handler registry consulted by OS background task services.</summary>
    public static BackgroundTaskHandlerRegistry Default { get; } = new();

    /// <summary>Registers a handler object on <see cref="Default"/>.</summary>
    public static void Register(string taskId, IBackgroundTaskHandler handler) =>
        Default.RegisterHandler(taskId, handler);

    /// <summary>Registers a delegate handler on <see cref="Default"/>.</summary>
    public static void Register(
        string taskId,
        Func<BackgroundTaskContext, CancellationToken, ValueTask<BackgroundTaskExecutionResult>> handler) =>
        Default.RegisterHandler(taskId, handler);

    /// <summary>Unregisters <paramref name="taskId"/> from <see cref="Default"/>.</summary>
    public static bool Unregister(string taskId) => Default.UnregisterHandler(taskId);

    /// <summary>Attempts to look up <paramref name="taskId"/> in <see cref="Default"/>.</summary>
    public static bool TryGet(string taskId, [MaybeNullWhen(false)] out IBackgroundTaskHandler handler) =>
        Default.TryGetHandler(taskId, out handler);

    /// <summary>
    /// Configures an optional application factory providing headless <see cref="IRaviaBridge"/> and
    /// <see cref="IServiceProvider"/> instances when a background task executes with no mounted UI scene.
    /// </summary>
    public static void SetHeadlessServiceFactory(Func<(IRaviaBridge Bridge, IServiceProvider Services)>? factory)
    {
        lock (s_serviceLock)
        {
            s_headlessServiceFactory = factory;
        }
    }

    /// <summary>
    /// Records the currently active foreground host bridge and service provider (weakly referenced)
    /// so background tasks launched while the UI is alive reuse live services.
    /// </summary>
    public static void SetActiveHostServices(IRaviaBridge? bridge, IServiceProvider? services = null)
    {
        lock (s_serviceLock)
        {
            s_activeBridge = bridge is not null ? new WeakReference<IRaviaBridge>(bridge) : null;
            s_activeServices = services is not null ? new WeakReference<IServiceProvider>(services) : null;
        }
    }

    /// <summary>
    /// Resolves the best available <see cref="IRaviaBridge"/> and <see cref="IServiceProvider"/> for a
    /// background task: active UI host services first, then the app-registered headless factory,
    /// then <paramref name="platformFallbackBridge"/>, and finally <see cref="RaviaBridgeServices.Empty"/>.
    /// </summary>
    public static (IRaviaBridge Bridge, IServiceProvider Services) ResolveHeadlessServices(
        Func<IRaviaBridge>? platformFallbackBridge = null)
    {
        IRaviaBridge? activeBridge = null;
        IServiceProvider? activeServices = null;
        Func<(IRaviaBridge Bridge, IServiceProvider Services)>? factory;

        lock (s_serviceLock)
        {
            if (s_activeBridge is not null && s_activeBridge.TryGetTarget(out IRaviaBridge? liveBridge))
            {
                activeBridge = liveBridge;
            }

            if (s_activeServices is not null && s_activeServices.TryGetTarget(out IServiceProvider? liveServices))
            {
                activeServices = liveServices;
            }

            factory = s_headlessServiceFactory;
        }

        if (activeBridge is not null)
        {
            IServiceProvider sp = activeServices ?? (activeBridge as IServiceProvider) ?? EmptyServiceProvider.Instance;
            return (activeBridge, sp);
        }

        if (factory is not null)
        {
            (IRaviaBridge Bridge, IServiceProvider Services) headless = factory();
            IRaviaBridge bridge = headless.Bridge ?? RaviaBridgeServices.Empty;
            IServiceProvider sp = headless.Services ?? (bridge as IServiceProvider) ?? EmptyServiceProvider.Instance;
            return (bridge, sp);
        }

        IRaviaBridge fallbackBridge = platformFallbackBridge?.Invoke() ?? RaviaBridgeServices.Empty;
        IServiceProvider fallbackSp = (fallbackBridge as IServiceProvider) ?? EmptyServiceProvider.Instance;
        return (fallbackBridge, fallbackSp);
    }

    /// <summary>
    /// Computes a deterministic, positive 31-bit Android <c>JobScheduler</c> job ID namespaced into
    /// Ravia's reserved <c>0x5256_0000..0x5256_FFFF</c> (<c>"RV"</c>) range using FNV-1a 32-bit hashing.
    /// </summary>
    public static int ComputeStableJobId(string taskId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        uint hash = 2166136261u;
        int byteCount = Encoding.UTF8.GetByteCount(taskId);
        Span<byte> buf = byteCount <= 256 ? stackalloc byte[byteCount] : new byte[byteCount];
        int written = Encoding.UTF8.GetBytes(taskId.AsSpan(), buf);
        for (int i = 0; i < written; i++)
        {
            hash ^= buf[i];
            hash *= 16777619u;
        }

        return 0x5256_0000 | (int)(hash & 0x0000_FFFFu);
    }

    /// <inheritdoc />
    public void RegisterHandler(string taskId, IBackgroundTaskHandler handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        ArgumentNullException.ThrowIfNull(handler);
        lock (_lock)
        {
            _handlers[taskId] = handler;
        }
    }

    /// <inheritdoc />
    public void RegisterHandler(
        string taskId,
        Func<BackgroundTaskContext, CancellationToken, ValueTask<BackgroundTaskExecutionResult>> handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        ArgumentNullException.ThrowIfNull(handler);
        RegisterHandler(taskId, new DelegateBackgroundTaskHandler(handler));
    }

    /// <inheritdoc />
    public bool UnregisterHandler(string taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            return false;
        }

        lock (_lock)
        {
            return _handlers.Remove(taskId);
        }
    }

    /// <inheritdoc />
    public bool TryGetHandler(string taskId, [MaybeNullWhen(false)] out IBackgroundTaskHandler handler)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            handler = null;
            return false;
        }

        lock (_lock)
        {
            return _handlers.TryGetValue(taskId, out handler);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetRegisteredTaskIds()
    {
        lock (_lock)
        {
            if (_handlers.Count == 0)
            {
                return Array.Empty<string>();
            }

            string[] ids = new string[_handlers.Count];
            int i = 0;
            foreach (string key in _handlers.Keys)
            {
                ids[i++] = key;
            }

            return ids;
        }
    }
}
