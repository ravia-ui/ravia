using System.Diagnostics.CodeAnalysis;
using Android.App.Job;
using Android.Content;
using Android.OS;
using Ravia.Bridge;

namespace Ravia.Host.Android;

/// <summary>
/// Built-in Android <see cref="JobService"/> executing handlers registered in
/// <see cref="BackgroundTaskHandlerRegistry.Default"/> cleanly on both active-UI and cold post-eviction
/// headless wakeups (zero AndroidX, zero WorkManager, zero <c>Activity</c> required).
/// </summary>
[ExcludeFromCodeCoverage]
[Service(
    Name = JavaServiceClassName,
    Permission = "android.permission.BIND_JOB_SERVICE",
    Exported = false)]
public sealed class RaviaBackgroundJobService : JobService
{
    /// <summary>Stable Android manifest service class name used to filter Ravia-owned jobs.</summary>
    public const string JavaServiceClassName = "dev.raviaui.host.RaviaBackgroundJobService";

    private readonly Lock _lock = new();
    private readonly Dictionary<int, CancellationTokenSource> _activeJobs = new();

    /// <inheritdoc />
    public override bool OnStartJob(JobParameters? @params)
    {
        if (@params is null)
        {
            return false;
        }

        PersistableBundle? extras = @params.Extras;
        string? taskId = extras?.GetString(AndroidBackgroundTasks.ExtraTaskId);
        if (string.IsNullOrWhiteSpace(taskId) ||
            !BackgroundTaskHandlerRegistry.TryGet(taskId, out IBackgroundTaskHandler? handler))
        {
            return false;
        }

        int rawKind = extras?.GetInt(AndroidBackgroundTasks.ExtraKind, (int)BackgroundTaskKind.AppRefresh)
            ?? (int)BackgroundTaskKind.AppRefresh;
        BackgroundTaskKind kind = rawKind == (int)BackgroundTaskKind.Processing
            ? BackgroundTaskKind.Processing
            : BackgroundTaskKind.AppRefresh;

        IReadOnlyDictionary<string, string>? metadata = ExtractMetadata(extras);

        int jobId = @params.JobId;
        var cts = new CancellationTokenSource();
        CancellationTokenSource? previous;
        lock (_lock)
        {
            _ = _activeJobs.Remove(jobId, out previous);
            _activeJobs[jobId] = cts;
        }

        if (previous is not null)
        {
            try
            {
                previous.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        Context? appContext = ApplicationContext;
        var context = new BackgroundTaskContext(
            taskId,
            kind,
            metadata,
            headlessFactory: () => BackgroundTaskHandlerRegistry.ResolveHeadlessServices(() => CreateHeadlessAndroidBridge(appContext)));

        _ = Task.Run(async () =>
        {
            bool needsReschedule = false;
            try
            {
                BackgroundTaskExecutionResult result = await handler
                    .ExecuteAsync(context, cts.Token)
                    .ConfigureAwait(false);
                needsReschedule = result == BackgroundTaskExecutionResult.Retry;
            }
            catch (System.OperationCanceledException)
            {
                needsReschedule = true;
            }
            catch
            {
                needsReschedule = false;
            }
            finally
            {
                lock (_lock)
                {
                    if (_activeJobs.TryGetValue(jobId, out CancellationTokenSource? current) && ReferenceEquals(current, cts))
                    {
                        _ = _activeJobs.Remove(jobId);
                    }
                }

                try
                {
                    JobFinished(@params, needsReschedule);
                }
                catch
                {
                }

                cts.Dispose();
            }
        });

        return true;
    }

    /// <inheritdoc />
    public override bool OnStopJob(JobParameters? @params)
    {
        if (@params is null)
        {
            return false;
        }

        CancellationTokenSource? active;
        lock (_lock)
        {
            _ = _activeJobs.Remove(@params.JobId, out active);
        }

        if (active is not null)
        {
            try
            {
                active.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override void OnDestroy()
    {
        CancellationTokenSource[] remaining;
        lock (_lock)
        {
            remaining = new CancellationTokenSource[_activeJobs.Count];
            int idx = 0;
            foreach (CancellationTokenSource cts in _activeJobs.Values)
            {
                remaining[idx++] = cts;
            }

            _activeJobs.Clear();
        }

        for (int i = 0; i < remaining.Length; i++)
        {
            try
            {
                remaining[i].Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        base.OnDestroy();
    }

    private static IReadOnlyDictionary<string, string>? ExtractMetadata(PersistableBundle? extras)
    {
        ICollection<string>? keys = extras?.KeySet();
        if (keys is null || keys.Count == 0)
        {
            return null;
        }

        Dictionary<string, string>? metadata = null;
        foreach (string key in keys)
        {
            if (key.StartsWith(AndroidBackgroundTasks.ExtraMetadataPrefix, StringComparison.Ordinal))
            {
                string metaKey = key[AndroidBackgroundTasks.ExtraMetadataPrefix.Length..];
                if (metaKey.Length > 0)
                {
                    metadata ??= new Dictionary<string, string>(StringComparer.Ordinal);
                    metadata[metaKey] = extras!.GetString(key) ?? string.Empty;
                }
            }
        }

        return metadata;
    }

    private static IRaviaBridge CreateHeadlessAndroidBridge(Context? appContext)
    {
        var services = new RaviaBridgeServices();
        if (appContext is not null)
        {
            services.RegisterOrUpdateDefault<IBackgroundTasks>(() => new AndroidBackgroundTasks(appContext));
        }

        return services;
    }
}
