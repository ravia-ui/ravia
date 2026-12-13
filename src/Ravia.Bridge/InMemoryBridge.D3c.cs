using System.Diagnostics.CodeAnalysis;

namespace Ravia.Bridge;

/// <summary>
/// Deterministic in-memory <see cref="IRestorationState"/> test double supporting
/// <see cref="SimulateProcessDeath"/> round-trips through <see cref="RaviaRestorationCodec"/>.
/// </summary>
public sealed class InMemoryRestorationState : IRestorationState, IDisposable
{
    private sealed class MemoryHostSource : IRestorationHostSource
    {
        public bool IsSupported { get; set; } = true;
        public byte[]? PersistedSnapshot { get; set; }
        public int ClearCount { get; private set; }

        public byte[]? TakeInitialSnapshot() => PersistedSnapshot;

        public IDisposable RegisterSaveHandler(Func<byte[]?> captureSnapshot)
        {
            _ = captureSnapshot;
            return NoOpDisposable.Instance;
        }

        public void ClearPersistedSnapshot()
        {
            PersistedSnapshot = null;
            ClearCount++;
        }

        private sealed class NoOpDisposable : IDisposable
        {
            internal static readonly NoOpDisposable Instance = new();
            public void Dispose() { }
        }
    }

    private readonly MemoryHostSource _source;
    private readonly HostRestorationState _inner;

    /// <summary>Creates a fresh <see cref="InMemoryRestorationState"/> with optional initial bytes and <paramref name="options"/>.</summary>
    public InMemoryRestorationState(RestorationOptions options = default, byte[]? initialSnapshot = null)
    {
        _source = new MemoryHostSource { PersistedSnapshot = initialSnapshot };
        _inner = new HostRestorationState(_source, options);
    }

    /// <summary>Controls whether <see cref="IsSupported"/> reports <c>true</c> (defaults to <c>true</c>).</summary>
    public bool IsSupported
    {
        get => _source.IsSupported;
        set => _source.IsSupported = value;
    }

    /// <summary>Most recently persisted snapshot bytes captured via <see cref="CaptureSnapshot"/> or <see cref="SimulateProcessDeath"/>.</summary>
    public byte[]? LastPersistedSnapshot => _source.PersistedSnapshot;

    /// <summary>Number of times <see cref="Clear"/> was invoked.</summary>
    public int ClearCount => _source.ClearCount;

    /// <inheritdoc />
    public bool HasRestoredState => _inner.HasRestoredState;

    /// <inheritdoc />
    public int MaxTotalBytes => _inner.MaxTotalBytes;

    /// <inheritdoc />
    public event Action? StateSaved
    {
        add => _inner.StateSaved += value;
        remove => _inner.StateSaved -= value;
    }

    /// <inheritdoc />
    public bool ContainsBucket(string bucketId) => _inner.ContainsBucket(bucketId);

    /// <inheritdoc />
    public bool TryConsumeBucket(string bucketId, [MaybeNullWhen(false)] out IRestorationReader reader) =>
        _inner.TryConsumeBucket(bucketId, out reader);

    /// <inheritdoc />
    public bool TryGetBucket(string bucketId, [MaybeNullWhen(false)] out IRestorationReader reader) =>
        _inner.TryGetBucket(bucketId, out reader);

    /// <inheritdoc />
    public IDisposable RegisterParticipant(string bucketId, Action<IRestorationWriter> onSave) =>
        _inner.RegisterParticipant(bucketId, onSave);

    /// <inheritdoc />
    public IDisposable RegisterParticipant(string bucketId, IRestorationParticipant participant) =>
        _inner.RegisterParticipant(bucketId, participant);

    /// <inheritdoc />
    public byte[] CaptureSnapshot()
    {
        byte[] bytes = _inner.CaptureSnapshot();
        _source.PersistedSnapshot = bytes;
        return bytes;
    }

    /// <inheritdoc />
    public void Clear() => _inner.Clear();

    /// <summary>
    /// Captures all currently registered participants into <c>"RVRS"</c> bytes, reloads them into the
    /// restored bucket map, and returns the serialized snapshot bytes — simulating OS background eviction
    /// followed by cold relaunch.
    /// </summary>
    public byte[] SimulateProcessDeath()
    {
        byte[] bytes = CaptureSnapshot();
        _ = _inner.LoadSnapshotBytes(bytes);
        return bytes;
    }

    /// <summary>
    /// Loads arbitrary raw snapshot bytes (including truncated/corrupt payloads for negative testing)
    /// into this in-memory restoration state. Returns <c>true</c> if decoded validly.
    /// </summary>
    public bool LoadRawSnapshot(ReadOnlySpan<byte> snapshotBytes)
    {
        _source.PersistedSnapshot = snapshotBytes.ToArray();
        return _inner.LoadSnapshotBytes(snapshotBytes);
    }

    /// <inheritdoc />
    public void Dispose() => _inner.Dispose();
}

/// <summary>Recorded background task execution entry in <see cref="InMemoryBackgroundTasks"/>.</summary>
public readonly record struct BackgroundTaskExecutionRecord(
    string TaskId,
    BackgroundTaskKind Kind,
    BackgroundTaskExecutionResult Result,
    bool WasExpired);

/// <summary>Deterministic in-memory <see cref="IBackgroundTasks"/> test double.</summary>
public sealed class InMemoryBackgroundTasks : IBackgroundTasks
{
    private readonly Lock _lock = new();
    private readonly BackgroundTaskHandlerRegistry _localRegistry = new();
    private readonly Dictionary<string, BackgroundTaskRequest> _scheduled = new(StringComparer.Ordinal);
    private readonly List<BackgroundTaskExecutionRecord> _executionHistory = new();
    private readonly IRaviaBridge? _ownerBridge;
    private readonly IServiceProvider? _ownerServices;

    /// <summary>Creates a fresh <see cref="InMemoryBackgroundTasks"/> double.</summary>
    public InMemoryBackgroundTasks(IRaviaBridge? ownerBridge = null, IServiceProvider? ownerServices = null)
    {
        _ownerBridge = ownerBridge;
        _ownerServices = ownerServices;
    }

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <summary>When <c>true</c>, <see cref="ScheduleAsync"/> returns <see cref="BackgroundTaskScheduleStatus.TooManyPending"/>.</summary>
    public bool SimulateTooManyPending { get; set; }

    /// <summary>When <c>true</c>, <see cref="ScheduleAsync"/> returns <see cref="BackgroundTaskScheduleStatus.NotPermitted"/>.</summary>
    public bool SimulateNotPermitted { get; set; }

    /// <summary>Snapshot of currently pending scheduled requests keyed by TaskId.</summary>
    public IReadOnlyDictionary<string, BackgroundTaskRequest> ScheduledRequests
    {
        get
        {
            lock (_lock)
            {
                return new Dictionary<string, BackgroundTaskRequest>(_scheduled, StringComparer.Ordinal);
            }
        }
    }

    /// <summary>Chronological record of every task executed via <see cref="TriggerAsync"/> or <see cref="TriggerExpirationAsync"/>.</summary>
    public IReadOnlyList<BackgroundTaskExecutionRecord> ExecutionHistory
    {
        get
        {
            lock (_lock)
            {
                return _executionHistory.ToArray();
            }
        }
    }

    /// <inheritdoc />
    public void RegisterHandler(string taskId, IBackgroundTaskHandler handler) =>
        _localRegistry.RegisterHandler(taskId, handler);

    /// <inheritdoc />
    public void RegisterHandler(
        string taskId,
        Func<BackgroundTaskContext, CancellationToken, ValueTask<BackgroundTaskExecutionResult>> handler) =>
        _localRegistry.RegisterHandler(taskId, handler);

    /// <inheritdoc />
    public bool UnregisterHandler(string taskId) => _localRegistry.UnregisterHandler(taskId);

    /// <inheritdoc />
    public bool TryGetHandler(string taskId, [MaybeNullWhen(false)] out IBackgroundTaskHandler handler)
    {
        if (_localRegistry.TryGetHandler(taskId, out handler))
        {
            return true;
        }

        return BackgroundTaskHandlerRegistry.Default.TryGetHandler(taskId, out handler);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetRegisteredTaskIds()
    {
        IReadOnlyList<string> local = _localRegistry.GetRegisteredTaskIds();
        IReadOnlyList<string> global = BackgroundTaskHandlerRegistry.Default.GetRegisteredTaskIds();
        if (global.Count == 0)
        {
            return local;
        }

        var merged = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < local.Count; i++)
        {
            merged.Add(local[i]);
        }

        for (int i = 0; i < global.Count; i++)
        {
            merged.Add(global[i]);
        }

        string[] result = new string[merged.Count];
        merged.CopyTo(result);
        return result;
    }

    /// <inheritdoc />
    public ValueTask<BackgroundTaskScheduleResult> ScheduleAsync(
        BackgroundTaskRequest request,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.Failed, "Cancelled."));
        }

        if (!request.TryValidate(out string? error))
        {
            return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.InvalidRequest, error));
        }

        if (!IsSupported)
        {
            return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.Unavailable, "Background tasks unavailable."));
        }

        if (SimulateNotPermitted)
        {
            return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.NotPermitted, "Background task not permitted."));
        }

        if (SimulateTooManyPending)
        {
            return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.TooManyPending, "Too many pending background tasks."));
        }

        lock (_lock)
        {
            _scheduled[request.TaskId] = request;
        }

        return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.Scheduled));
    }

    /// <inheritdoc />
    public ValueTask<bool> CancelAsync(string taskId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(taskId) || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(false);
        }

        lock (_lock)
        {
            return ValueTask.FromResult(_scheduled.Remove(taskId));
        }
    }

    /// <inheritdoc />
    public ValueTask CancelAllAsync(CancellationToken cancellationToken = default)
    {
        if (!cancellationToken.IsCancellationRequested)
        {
            lock (_lock)
            {
                _scheduled.Clear();
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<string>> GetPendingTaskIdsAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        }

        lock (_lock)
        {
            if (_scheduled.Count == 0)
            {
                return ValueTask.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
            }

            string[] ids = new string[_scheduled.Count];
            int idx = 0;
            foreach (string key in _scheduled.Keys)
            {
                ids[idx++] = key;
            }

            return ValueTask.FromResult<IReadOnlyList<string>>(ids);
        }
    }

    /// <summary>
    /// Simulates an OS wakeup executing the registered handler for <paramref name="taskId"/>.
    /// Removes non-periodic scheduled requests on <see cref="BackgroundTaskExecutionResult.Completed"/> or <see cref="BackgroundTaskExecutionResult.Failed"/>.
    /// </summary>
    public async ValueTask<BackgroundTaskExecutionResult> TriggerAsync(
        string taskId,
        CancellationToken cancellationToken = default)
    {
        return await TriggerCoreAsync(taskId, simulateExpiration: false, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Simulates an OS background time-slice expiration by passing a pre-cancelled (or immediately cancelling)
    /// <see cref="CancellationToken"/> to the handler for <paramref name="taskId"/>.
    /// </summary>
    public async ValueTask<BackgroundTaskExecutionResult> TriggerExpirationAsync(string taskId)
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        return await TriggerCoreAsync(taskId, simulateExpiration: true, cts.Token).ConfigureAwait(false);
    }

    private async ValueTask<BackgroundTaskExecutionResult> TriggerCoreAsync(
        string taskId,
        bool simulateExpiration,
        CancellationToken ct)
    {
        BackgroundTaskRequest request;
        bool hasScheduled;
        lock (_lock)
        {
            hasScheduled = _scheduled.TryGetValue(taskId, out request);
        }

        if (!TryGetHandler(taskId, out IBackgroundTaskHandler? handler))
        {
            return BackgroundTaskExecutionResult.Failed;
        }

        var context = new BackgroundTaskContext(
            taskId,
            hasScheduled ? request.Kind : BackgroundTaskKind.AppRefresh,
            hasScheduled ? request.Metadata : null,
            bridge: _ownerBridge,
            services: _ownerServices);

        BackgroundTaskExecutionResult result;
        try
        {
            result = await handler.ExecuteAsync(context, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            result = BackgroundTaskExecutionResult.Retry;
        }

        lock (_lock)
        {
            _executionHistory.Add(new BackgroundTaskExecutionRecord(
                taskId,
                context.Kind,
                result,
                WasExpired: simulateExpiration || ct.IsCancellationRequested));

            if (hasScheduled && !request.PeriodicInterval.HasValue && result != BackgroundTaskExecutionResult.Retry)
            {
                _ = _scheduled.Remove(taskId);
            }
        }

        return result;
    }
}

/// <summary>Recorded crash capture entry in <see cref="InMemoryCrashReporter"/>.</summary>
public readonly record struct CapturedCrashReport(Exception Exception, CrashReportContext Context);

/// <summary>Deterministic in-memory <see cref="IRaviaCrashReporter"/> test double.</summary>
public sealed class InMemoryCrashReporter : IRaviaCrashReporter
{
    private readonly Lock _lock = new();
    private readonly List<CapturedCrashReport> _captured = new();
    private readonly List<CrashBreadcrumb> _breadcrumbs = new();
    private readonly Dictionary<string, string> _tags = new(StringComparer.Ordinal);
    private int _flushCount;

    /// <inheritdoc />
    public bool IsEnabled { get; set; } = true;

    /// <summary>When <c>true</c>, <see cref="CaptureException"/> throws to verify crash-hook fault isolation.</summary>
    public bool ThrowOnCapture { get; set; }

    /// <summary>Optional re-entrancy test callback invoked inside <see cref="CaptureException"/>.</summary>
    public Action<Exception, CrashReportContext>? OnCaptureCallback { get; set; }

    /// <summary>Currently configured user ID.</summary>
    public string? UserId { get; private set; }

    /// <summary>Currently configured user email.</summary>
    public string? UserEmail { get; private set; }

    /// <summary>Currently configured username.</summary>
    public string? Username { get; private set; }

    /// <summary>Number of times <see cref="Flush"/> was invoked.</summary>
    public int FlushCount => Volatile.Read(ref _flushCount);

    /// <summary>Most recent timeout passed to <see cref="Flush"/>.</summary>
    public TimeSpan LastFlushTimeout { get; private set; }

    /// <summary>Snapshot of all captured exceptions.</summary>
    public IReadOnlyList<CapturedCrashReport> CapturedExceptions
    {
        get
        {
            lock (_lock)
            {
                return _captured.ToArray();
            }
        }
    }

    /// <summary>Snapshot of all recorded breadcrumbs.</summary>
    public IReadOnlyList<CrashBreadcrumb> Breadcrumbs
    {
        get
        {
            lock (_lock)
            {
                return _breadcrumbs.ToArray();
            }
        }
    }

    /// <summary>Snapshot of all currently set tags.</summary>
    public IReadOnlyDictionary<string, string> Tags
    {
        get
        {
            lock (_lock)
            {
                return new Dictionary<string, string>(_tags, StringComparer.Ordinal);
            }
        }
    }

    /// <summary>Clears all captured exceptions, breadcrumbs, tags, user info, and flush counters.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _captured.Clear();
            _breadcrumbs.Clear();
            _tags.Clear();
            UserId = null;
            UserEmail = null;
            Username = null;
            _flushCount = 0;
            LastFlushTimeout = default;
        }
    }

    /// <inheritdoc />
    public void CaptureException(Exception exception, in CrashReportContext context)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (!IsEnabled)
        {
            return;
        }

        if (ThrowOnCapture)
        {
            throw new InvalidOperationException("Simulated crash reporter failure.");
        }

        lock (_lock)
        {
            _captured.Add(new CapturedCrashReport(exception, context));
        }

        OnCaptureCallback?.Invoke(exception, context);
    }

    /// <inheritdoc />
    public void AddBreadcrumb(in CrashBreadcrumb breadcrumb)
    {
        if (!IsEnabled)
        {
            return;
        }

        lock (_lock)
        {
            _breadcrumbs.Add(breadcrumb);
        }
    }

    /// <inheritdoc />
    public void SetTag(string key, string? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        lock (_lock)
        {
            if (value is null)
            {
                _ = _tags.Remove(key);
            }
            else
            {
                _tags[key] = value;
            }
        }
    }

    /// <inheritdoc />
    public void SetUser(string? userId, string? email = null, string? username = null)
    {
        lock (_lock)
        {
            UserId = userId;
            UserEmail = email;
            Username = username;
        }
    }

    /// <inheritdoc />
    public void Flush(TimeSpan timeout)
    {
        LastFlushTimeout = timeout;
        Interlocked.Increment(ref _flushCount);
    }
}

public sealed partial class InMemoryRaviaBridge
{
    /// <summary>Strongly typed in-memory process-death state restoration double.</summary>
    public InMemoryRestorationState Restoration { get; private set; } = null!;

    /// <summary>Strongly typed in-memory background task scheduler double.</summary>
    public InMemoryBackgroundTasks BackgroundTasks { get; private set; } = null!;

    /// <summary>Strongly typed in-memory crash reporter double.</summary>
    public InMemoryCrashReporter CrashReporter { get; private set; } = null!;

    IRestorationState IRaviaBridge.Restoration => _services.Restoration;
    IBackgroundTasks IRaviaBridge.BackgroundTasks => _services.BackgroundTasks;
    IRaviaCrashReporter IRaviaBridge.CrashReporter => _services.CrashReporter;

    partial void InitializeLaneDW3c()
    {
        Restoration = new InMemoryRestorationState();
        BackgroundTasks = new InMemoryBackgroundTasks(this, this);
        CrashReporter = new InMemoryCrashReporter();
        _services.RegisterOrUpdateDefault<IRestorationState>(Restoration);
        _services.RegisterOrUpdateDefault<IBackgroundTasks>(BackgroundTasks);
        _services.RegisterOrUpdateDefault<IRaviaCrashReporter>(CrashReporter);
    }
}
