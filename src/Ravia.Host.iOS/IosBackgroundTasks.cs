using System.Diagnostics.CodeAnalysis;
using BackgroundTasks;
using Ravia.Bridge;

namespace Ravia.Host.iOS;

/// <summary>
/// Native iOS <see cref="IBackgroundTasks"/> adapter wrapping <see cref="BGTaskScheduler"/>
/// (<see cref="BGAppRefreshTaskRequest"/> and <see cref="BGProcessingTaskRequest"/>) with a static
/// duplicate-ID registration guard, cooperative <see cref="BGTask.ExpirationHandler"/> cancellation,
/// headless <see cref="BackgroundTaskContext"/> service resolution, and graceful Simulator/unentitled mapping.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class IosBackgroundTasks : IBackgroundTasks
{
    private static readonly Lock s_registrationLock = new();
    private static readonly HashSet<string> s_registeredTaskIds = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> s_taskMetadata = new(StringComparer.Ordinal);

    /// <summary>Shared iOS <see cref="IBackgroundTasks"/> singleton instance.</summary>
    public static IosBackgroundTasks Instance { get; } = new();

    private IosBackgroundTasks()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <summary>
    /// Registers launch handlers for <paramref name="taskIds"/> with <see cref="BGTaskScheduler.Shared"/>.
    /// Must be invoked before <see cref="UIApplicationDelegate.FinishedLaunching(UIApplication, NSDictionary?)"/> returns.
    /// Duplicate IDs are deduplicated safely so <c>NSInternalInconsistencyException</c> is never raised.
    /// </summary>
    public static void RegisterLaunchHandlers(IEnumerable<string> taskIds)
    {
        ArgumentNullException.ThrowIfNull(taskIds);
        foreach (string rawId in taskIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                continue;
            }

            string taskId = rawId.Trim();
            bool shouldRegister;
            lock (s_registrationLock)
            {
                shouldRegister = s_registeredTaskIds.Add(taskId);
            }

            if (!shouldRegister)
            {
                continue;
            }

            try
            {
                _ = BGTaskScheduler.Shared.Register(taskId, null, OnTaskLaunched);
            }
            catch
            {
                // Ignore unpermitted/duplicate/simulator scheduler errors during launch registration.
            }
        }
    }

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
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.Failed, "Cancelled."));
        }

        if (!request.TryValidate(out string? error))
        {
            return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.InvalidRequest, error));
        }

        lock (s_registrationLock)
        {
            if (request.Metadata is not null && request.Metadata.Count > 0)
            {
                s_taskMetadata[request.TaskId] = new Dictionary<string, string>(request.Metadata, StringComparer.Ordinal);
            }
            else
            {
                _ = s_taskMetadata.Remove(request.TaskId);
            }
        }

        BGTaskRequest bgRequest;
        if (request.Kind == BackgroundTaskKind.Processing)
        {
            var processing = new BGProcessingTaskRequest(request.TaskId)
            {
                RequiresNetworkConnectivity = request.Constraints.RequiresNetwork || request.Constraints.RequiresUnmeteredNetwork,
                RequiresExternalPower = request.Constraints.RequiresCharging,
            };
            bgRequest = processing;
        }
        else
        {
            bgRequest = new BGAppRefreshTaskRequest(request.TaskId);
        }

        try
        {
            TimeSpan delay = request.MinimumDelay > TimeSpan.Zero
                ? request.MinimumDelay
                : request.PeriodicInterval ?? TimeSpan.Zero;
            if (delay > TimeSpan.Zero)
            {
                bgRequest.EarliestBeginDate = NSDate.FromTimeIntervalSinceNow(delay.TotalSeconds);
            }

#pragma warning disable CA1422 // Synchronous Submit(BGTaskRequest, out NSError?) required for iOS 16–26 compatibility.
            if (BGTaskScheduler.Shared.Submit(bgRequest, out NSError? nsError))
            {
                return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.Scheduled));
            }
#pragma warning restore CA1422

            return ValueTask.FromResult(MapSchedulerError(nsError));
        }
        catch (Exception ex)
        {
            return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.Failed, ex.Message));
        }
        finally
        {
            bgRequest.Dispose();
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> CancelAsync(string taskId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(taskId) || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(false);
        }

        try
        {
            lock (s_registrationLock)
            {
                _ = s_taskMetadata.Remove(taskId);
            }

            BGTaskScheduler.Shared.Cancel(taskId);
            return ValueTask.FromResult(true);
        }
        catch
        {
            return ValueTask.FromResult(false);
        }
    }

    /// <inheritdoc />
    public ValueTask CancelAllAsync(CancellationToken cancellationToken = default)
    {
        if (!cancellationToken.IsCancellationRequested)
        {
            lock (s_registrationLock)
            {
                s_taskMetadata.Clear();
            }

            try
            {
                BGTaskScheduler.Shared.CancelAll();
            }
            catch
            {
                // Best-effort cancellation.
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

        var tcs = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            BGTaskScheduler.Shared.GetPending(requests =>
            {
                if (requests is null || requests.Length == 0)
                {
                    _ = tcs.TrySetResult(Array.Empty<string>());
                    return;
                }

                string[] ids = new string[requests.Length];
                for (int i = 0; i < requests.Length; i++)
                {
                    ids[i] = requests[i].Identifier ?? string.Empty;
                }

                _ = tcs.TrySetResult(ids);
            });
        }
        catch
        {
            _ = tcs.TrySetResult(Array.Empty<string>());
        }

        return new ValueTask<IReadOnlyList<string>>(tcs.Task);
    }

    private static void OnTaskLaunched(BGTask task)
    {
        string taskId = task.Identifier ?? string.Empty;
        if (!BackgroundTaskHandlerRegistry.TryGet(taskId, out IBackgroundTaskHandler? handler))
        {
            task.SetTaskCompleted(false);
            return;
        }

        BackgroundTaskKind kind = task is BGProcessingTask
            ? BackgroundTaskKind.Processing
            : BackgroundTaskKind.AppRefresh;

        IReadOnlyDictionary<string, string>? metadata;
        lock (s_registrationLock)
        {
            _ = s_taskMetadata.TryGetValue(taskId, out metadata);
        }

        var cts = new CancellationTokenSource();
        task.ExpirationHandler = () =>
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        };

        var context = new BackgroundTaskContext(
            taskId,
            kind,
            metadata,
            headlessFactory: static () => BackgroundTaskHandlerRegistry.ResolveHeadlessServices(CreateHeadlessIosBridge));

        _ = Task.Run(async () =>
        {
            bool succeeded = false;
            try
            {
                BackgroundTaskExecutionResult result = await handler
                    .ExecuteAsync(context, cts.Token)
                    .ConfigureAwait(false);
                succeeded = result == BackgroundTaskExecutionResult.Completed;
            }
            catch
            {
                succeeded = false;
            }
            finally
            {
                try
                {
                    task.SetTaskCompleted(succeeded);
                }
                catch
                {
                }

                cts.Dispose();
            }
        });
    }

    private static IRaviaBridge CreateHeadlessIosBridge()
    {
        var services = new RaviaBridgeServices();
        services.RegisterOrUpdateDefault<IBackgroundTasks>(Instance, ownsLifetime: false);
        return services;
    }

    private static BackgroundTaskScheduleResult MapSchedulerError(NSError? error)
    {
        if (error is null)
        {
            return new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.Failed, "BGTaskScheduler.Submit failed.");
        }

        long code = (long)error.Code;
        BackgroundTaskScheduleStatus status = code switch
        {
            (long)BGTaskSchedulerErrorCode.Unavailable => BackgroundTaskScheduleStatus.Unavailable,
            (long)BGTaskSchedulerErrorCode.TooManyPendingTaskRequests => BackgroundTaskScheduleStatus.TooManyPending,
            (long)BGTaskSchedulerErrorCode.NotPermitted => BackgroundTaskScheduleStatus.NotPermitted,
            _ => BackgroundTaskScheduleStatus.Failed,
        };

        return new BackgroundTaskScheduleResult(status, error.LocalizedDescription);
    }
}
