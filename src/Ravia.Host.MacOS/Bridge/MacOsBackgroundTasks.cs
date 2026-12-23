using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// Graceful macOS desktop <see cref="IBackgroundTasks"/> adapter reporting <see cref="IsSupported"/> = <c>false</c>
/// (with zero background timers and 0.0% idle CPU) while forwarding handler registrations into
/// <see cref="BackgroundTaskHandlerRegistry.Default"/> for cross-platform call-site compatibility.
/// </summary>
public sealed class MacOsBackgroundTasks : IBackgroundTasks
{
    /// <summary>Shared singleton instance.</summary>
    public static MacOsBackgroundTasks Instance { get; } = new();

    /// <summary>Creates a <see cref="MacOsBackgroundTasks"/> adapter.</summary>
    public MacOsBackgroundTasks()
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
            "OS background task scheduling (BGTaskScheduler/JobScheduler) is only available on mobile hosts."));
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
