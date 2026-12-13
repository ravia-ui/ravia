using System.Diagnostics.CodeAnalysis;

namespace Ravia.Bridge;

/// <summary>Allocation-free fallback <see cref="IRestorationState"/> for hosts without state restoration configured.</summary>
public sealed class UnsupportedRestorationState : IRestorationState
{
    private static readonly byte[] s_emptySnapshot = RaviaRestorationCodec.EncodeBuckets(
        Array.Empty<(string, Dictionary<string, RaviaRestorationCodec.DecodedEntry>)>(),
        RaviaRestorationCodec.HeaderBytes);

    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedRestorationState Instance { get; } = new();

    private UnsupportedRestorationState()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public bool HasRestoredState => false;

    /// <inheritdoc />
    public int MaxTotalBytes => RestorationOptions.DefaultMaxTotalBytes;

    /// <inheritdoc />
    public event Action? StateSaved
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public bool ContainsBucket(string bucketId) => false;

    /// <inheritdoc />
    public bool TryConsumeBucket(string bucketId, [MaybeNullWhen(false)] out IRestorationReader reader)
    {
        reader = null;
        return false;
    }

    /// <inheritdoc />
    public bool TryGetBucket(string bucketId, [MaybeNullWhen(false)] out IRestorationReader reader)
    {
        reader = null;
        return false;
    }

    /// <inheritdoc />
    public IDisposable RegisterParticipant(string bucketId, Action<IRestorationWriter> onSave)
    {
        _ = bucketId;
        _ = onSave;
        return NoOpDisposable.Instance;
    }

    /// <inheritdoc />
    public IDisposable RegisterParticipant(string bucketId, IRestorationParticipant participant)
    {
        _ = bucketId;
        _ = participant;
        return NoOpDisposable.Instance;
    }

    /// <inheritdoc />
    public byte[] CaptureSnapshot() => s_emptySnapshot;

    /// <inheritdoc />
    public void Clear() { }

    private sealed class NoOpDisposable : IDisposable
    {
        internal static readonly NoOpDisposable Instance = new();
        public void Dispose() { }
    }
}

/// <summary>Allocation-free fallback <see cref="IBackgroundTasks"/> for unsupported hosts.</summary>
public sealed class UnsupportedBackgroundTasks : IBackgroundTasks
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedBackgroundTasks Instance { get; } = new();

    private UnsupportedBackgroundTasks()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public void RegisterHandler(string taskId, IBackgroundTaskHandler handler) =>
        BackgroundTaskHandlerRegistry.Default.RegisterHandler(taskId, handler);

    /// <inheritdoc />
    public void RegisterHandler(
        string taskId,
        Func<BackgroundTaskContext, CancellationToken, ValueTask<BackgroundTaskExecutionResult>> handler) =>
        BackgroundTaskHandlerRegistry.Default.RegisterHandler(taskId, handler);

    /// <inheritdoc />
    public bool UnregisterHandler(string taskId) =>
        BackgroundTaskHandlerRegistry.Default.UnregisterHandler(taskId);

    /// <inheritdoc />
    public bool TryGetHandler(string taskId, [MaybeNullWhen(false)] out IBackgroundTaskHandler handler) =>
        BackgroundTaskHandlerRegistry.Default.TryGetHandler(taskId, out handler);

    /// <inheritdoc />
    public IReadOnlyList<string> GetRegisteredTaskIds() =>
        BackgroundTaskHandlerRegistry.Default.GetRegisteredTaskIds();

    /// <inheritdoc />
    public ValueTask<BackgroundTaskScheduleResult> ScheduleAsync(
        BackgroundTaskRequest request,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        if (!request.TryValidate(out string? error))
        {
            return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.InvalidRequest, error));
        }

        return ValueTask.FromResult(new BackgroundTaskScheduleResult(
            BackgroundTaskScheduleStatus.Unavailable,
            "OS background task scheduling is not available on this host."));
    }

    /// <inheritdoc />
    public ValueTask<bool> CancelAsync(string taskId, CancellationToken cancellationToken = default)
    {
        _ = taskId;
        _ = cancellationToken;
        return ValueTask.FromResult(false);
    }

    /// <inheritdoc />
    public ValueTask CancelAllAsync(CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<string>> GetPendingTaskIdsAsync(CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return ValueTask.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
    }
}

/// <summary>Allocation-free no-op <see cref="IRaviaCrashReporter"/> used when crash reporting is not configured.</summary>
public sealed class NullCrashReporter : IRaviaCrashReporter
{
    /// <summary>Shared singleton instance.</summary>
    public static NullCrashReporter Instance { get; } = new();

    private NullCrashReporter()
    {
    }

    /// <inheritdoc />
    public bool IsEnabled => false;

    /// <inheritdoc />
    public void CaptureException(Exception exception, in CrashReportContext context) { }

    /// <inheritdoc />
    public void AddBreadcrumb(in CrashBreadcrumb breadcrumb) { }

    /// <inheritdoc />
    public void SetTag(string key, string? value) { }

    /// <inheritdoc />
    public void SetUser(string? userId, string? email = null, string? username = null) { }

    /// <inheritdoc />
    public void Flush(TimeSpan timeout) { }
}
