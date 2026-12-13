using System.Diagnostics.CodeAnalysis;
using Android.App.Job;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Ravia.Bridge;

namespace Ravia.Host.Android;

/// <summary>
/// Built-in Android <see cref="IBackgroundTasks"/> adapter over <see cref="JobScheduler"/> and
/// <see cref="RaviaBackgroundJobService"/> (API 28+, zero AndroidX, zero WorkManager, zero Kotlin).
/// Uses namespaced Ravia job IDs (<c>0x5256_0000..0x5256_FFFF</c>) and filters pending queries and
/// <see cref="CancelAllAsync"/> strictly to <see cref="RaviaBackgroundJobService"/> so brownfield
/// host WorkManager jobs are never touched.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class AndroidBackgroundTasks : IBackgroundTasks
{
    internal const string ExtraTaskId = "ravia.bg.task_id";
    internal const string ExtraKind = "ravia.bg.kind";
    internal const string ExtraMetadataPrefix = "ravia.bg.meta.";
    private const long DefaultInitialBackoffMs = 30_000L;

    private readonly Context _appContext;

    /// <summary>Creates an <see cref="AndroidBackgroundTasks"/> bound to <paramref name="context"/>.</summary>
    public AndroidBackgroundTasks(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _appContext = context.ApplicationContext ?? context;
    }

    /// <inheritdoc />
    public bool IsSupported => _appContext.GetSystemService(Context.JobSchedulerService) is JobScheduler;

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

        if (_appContext.GetSystemService(Context.JobSchedulerService) is not JobScheduler scheduler)
        {
            return ValueTask.FromResult(new BackgroundTaskScheduleResult(
                BackgroundTaskScheduleStatus.Unavailable,
                "Android JobScheduler service is unavailable."));
        }

        int jobId = BackgroundTaskHandlerRegistry.ComputeStableJobId(request.TaskId);
        using var component = new ComponentName(_appContext, Java.Lang.Class.FromType(typeof(RaviaBackgroundJobService)));
        using var extras = new PersistableBundle();
        extras.PutString(ExtraTaskId, request.TaskId);
        extras.PutInt(ExtraKind, (int)request.Kind);

        if (request.Metadata is not null)
        {
            foreach (KeyValuePair<string, string> kv in request.Metadata)
            {
                if (!string.IsNullOrEmpty(kv.Key))
                {
                    extras.PutString(ExtraMetadataPrefix + kv.Key, kv.Value ?? string.Empty);
                }
            }
        }

        try
        {
            using var builder = new JobInfo.Builder(jobId, component);
            _ = builder.SetExtras(extras);

            if (request.PeriodicInterval.HasValue)
            {
                long intervalMs = Math.Max(
                    (long)BackgroundTaskRequest.MinPeriodicInterval.TotalMilliseconds,
                    (long)request.PeriodicInterval.Value.TotalMilliseconds);
                // Android forbids SetMinimumLatency on periodic jobs — omit SetMinimumLatency here.
                _ = builder.SetPeriodic(intervalMs);
            }
            else if (request.MinimumDelay > TimeSpan.Zero)
            {
                _ = builder.SetMinimumLatency((long)request.MinimumDelay.TotalMilliseconds);
            }

            BackgroundTaskConstraints c = request.Constraints;
            NetworkType networkType = c.RequiresUnmeteredNetwork
                ? NetworkType.Unmetered
                : c.RequiresNetwork
                    ? NetworkType.Any
                    : NetworkType.None;
            _ = builder.SetRequiredNetworkType(networkType);

            if (c.RequiresCharging)
            {
                _ = builder.SetRequiresCharging(true);
            }

            if (c.RequiresBatteryNotLow)
            {
                _ = builder.SetRequiresBatteryNotLow(true);
            }

            if (c.RequiresDeviceIdle)
            {
                _ = builder.SetRequiresDeviceIdle(true);
            }
            else
            {
                // Avoid Android JobInfo.Builder IllegalArgumentException for RequiresDeviceIdle + custom backoff.
                _ = builder.SetBackoffCriteria(DefaultInitialBackoffMs, BackoffPolicy.Exponential);
            }

            if (request.PersistAcrossReboot && HasReceiveBootCompletedPermission())
            {
                _ = builder.SetPersisted(true);
            }

            using JobInfo? info = builder.Build();
            if (info is null)
            {
                return ValueTask.FromResult(new BackgroundTaskScheduleResult(
                    BackgroundTaskScheduleStatus.Failed,
                    "JobInfo.Builder.Build returned null."));
            }

            int result = scheduler.Schedule(info);
            return ValueTask.FromResult(result == JobScheduler.ResultSuccess
                ? new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.Scheduled)
                : new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.Failed, $"JobScheduler.Schedule returned {result}."));
        }
        catch (Java.Lang.IllegalStateException ex)
        {
            // Android throws IllegalStateException when an app exceeds the 100-job per-UID quota.
            return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.TooManyPending, ex.Message));
        }
        catch (Java.Lang.IllegalArgumentException ex)
        {
            return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.InvalidRequest, ex.Message));
        }
        catch (Java.Lang.SecurityException ex)
        {
            return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.NotPermitted, ex.Message));
        }
        catch (Exception ex)
        {
            return ValueTask.FromResult(new BackgroundTaskScheduleResult(BackgroundTaskScheduleStatus.Failed, ex.Message));
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> CancelAsync(string taskId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(taskId) || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(false);
        }

        if (_appContext.GetSystemService(Context.JobSchedulerService) is not JobScheduler scheduler)
        {
            return ValueTask.FromResult(false);
        }

        int jobId = BackgroundTaskHandlerRegistry.ComputeStableJobId(taskId);
        JobInfo? existing = scheduler.GetPendingJob(jobId);
        if (existing is null || !IsRaviaJob(existing))
        {
            return ValueTask.FromResult(false);
        }

        scheduler.Cancel(jobId);
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    public ValueTask CancelAllAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested ||
            _appContext.GetSystemService(Context.JobSchedulerService) is not JobScheduler scheduler)
        {
            return ValueTask.CompletedTask;
        }

        IList<JobInfo>? pending = scheduler.AllPendingJobs;
        if (pending is not null)
        {
            for (int i = 0; i < pending.Count; i++)
            {
                JobInfo job = pending[i];
                if (IsRaviaJob(job))
                {
                    scheduler.Cancel(job.Id);
                }
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<string>> GetPendingTaskIdsAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested ||
            _appContext.GetSystemService(Context.JobSchedulerService) is not JobScheduler scheduler)
        {
            return ValueTask.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        }

        IList<JobInfo>? pending = scheduler.AllPendingJobs;
        if (pending is null || pending.Count == 0)
        {
            return ValueTask.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        }

        var result = new List<string>(pending.Count);
        for (int i = 0; i < pending.Count; i++)
        {
            JobInfo job = pending[i];
            if (!IsRaviaJob(job))
            {
                continue;
            }

            string? taskId = job.Extras?.GetString(ExtraTaskId);
            if (!string.IsNullOrWhiteSpace(taskId))
            {
                result.Add(taskId);
            }
        }

        return ValueTask.FromResult<IReadOnlyList<string>>(result);
    }

    private static bool IsRaviaJob(JobInfo job) =>
        string.Equals(job.Service?.ClassName, RaviaBackgroundJobService.JavaServiceClassName, StringComparison.Ordinal);

    private bool HasReceiveBootCompletedPermission() =>
        _appContext.CheckSelfPermission(global::Android.Manifest.Permission.ReceiveBootCompleted) == Permission.Granted;
}
